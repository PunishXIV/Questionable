import type { ZipNotice } from "./discord";
import { CHARACTER, QUEST } from "./validate";

export const MAX_ZIP_BYTES = 10 * 1024 * 1024;
const ZIP_RETENTION_DAYS = 30;
const DAY_MS = 24 * 60 * 60 * 1000;
const LIST_LIMIT = 100;
export const ZIPS_PER_PROBLEM = 3;
// No 0/O, 1/I/L: players read the code off the chat and type it into Discord.
const CODE_ALPHABET = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
const VERSION = /^\d{1,5}(\.\d{1,5}){1,3}$/;
const PLUGIN_LIST_URL = "https://puni.sh/api/plugins";
const PLUGIN_LIST_TIMEOUT_MS = 5000;
const VERSIONS_KEY = "versions.json";
const ZIP_KINDS = ["path", "mtr", "death", "step", "other", "artisan", "autoduty", "feesh", "gatherchill", "knightshopper", "vnavmesh"] as const;

const ZIP_COLUMNS = "code, quest_id, kind, version, size, created_at, sequence, step, path, interaction, territory, task, error, error_group, mtr_version, failure_code, target_territory, stored";
// report.json is a few hundred bytes; anything far bigger isn't ours.
const MAX_SUMMARY_BYTES = 64 * 1024;
const MAX_ERROR_LENGTH = 4000;
const MAX_GROUP_LENGTH = 300;
const GROUP_LIMIT = 500;
// MTR's errors name zones in the player's language, so their text can't group them.
const GROUP = `COALESCE(problem,
  error_group || ' | ' || COALESCE(quest_id || ' ' || sequence || '/' || step, quest_id, 'no quest'))`;

interface ZipRow {
  code: string;
  quest_id: string | null;
  kind: string | null;
  version: string | null;
  size: number;
  created_at: number;
  sequence: number | null;
  step: number | null;
  path: string | null;
  interaction: string | null;
  territory: number | null;
  task: string | null;
  error: string | null;
  error_group: string | null;
  mtr_version: string | null;
  failure_code: string | null;
  target_territory: number | null;
  stored: number;
}

// The fields of the zip's report.json the Worker keeps; quest, kind and version come from the query, as before.
export interface ZipSummary {
  sequence: number | null;
  step: number | null;
  path: string | null;
  interaction: string | null;
  territory: number | null;
  task: string | null;
  error: string | null;
  mtrVersion: string | null;
  failureCode: string | null;
  targetTerritory: number | null;
}

interface ZipEntry {
  name: string;
  method: number;
  compressedSize: number;
  size: number;
  offset: number;
}

function json(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { "Content-Type": "application/json" } });
}

function newCode(): string {
  const bytes = crypto.getRandomValues(new Uint8Array(6));
  return [...bytes].map(b => CODE_ALPHABET[b % CODE_ALPHABET.length]).join("");
}

// Only Questionable's own zips have a report.txt at the top.
export function hasReportTxt(bytes: Uint8Array): boolean {
  return zipEntries(bytes)?.some(x => x.name === "report.txt") ?? false;
}

// Reads the zip's central directory; null when it isn't a well-formed zip.
function zipEntries(bytes: Uint8Array): ZipEntry[] | null {
  if (bytes.length < 22 || bytes[0] !== 0x50 || bytes[1] !== 0x4b || bytes[2] !== 0x03 || bytes[3] !== 0x04) {
    return null;
  }

  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  let end = -1;
  for (let i = bytes.length - 22; i >= Math.max(0, bytes.length - 22 - 0xffff); i--) {
    if (view.getUint32(i, true) === 0x06054b50) {
      end = i;
      break;
    }
  }
  if (end < 0) {
    return null;
  }

  const entries: ZipEntry[] = [];
  const count = view.getUint16(end + 10, true);
  let at = view.getUint32(end + 16, true);
  for (let i = 0; i < count; i++) {
    if (at + 46 > bytes.length || view.getUint32(at, true) !== 0x02014b50) {
      return null;
    }
    const nameLength = view.getUint16(at + 28, true);
    const extraLength = view.getUint16(at + 30, true);
    const commentLength = view.getUint16(at + 32, true);
    if (at + 46 + nameLength > bytes.length) {
      return null;
    }
    entries.push({
      name: new TextDecoder().decode(bytes.subarray(at + 46, at + 46 + nameLength)),
      method: view.getUint16(at + 10, true),
      compressedSize: view.getUint32(at + 20, true),
      size: view.getUint32(at + 24, true),
      offset: view.getUint32(at + 42, true),
    });
    at += 46 + nameLength + extraLength + commentLength;
  }
  return entries;
}

// One small text file from the zip, stored or deflated; null if it's missing, too big or broken.
export async function readZipText(bytes: Uint8Array, name: string): Promise<string | null> {
  const entry = zipEntries(bytes)?.find(x => x.name === name);
  if (!entry || entry.size > MAX_SUMMARY_BYTES || entry.compressedSize > MAX_SUMMARY_BYTES) {
    return null;
  }
  const view = new DataView(bytes.buffer, bytes.byteOffset, bytes.byteLength);
  if (entry.offset + 30 > bytes.length || view.getUint32(entry.offset, true) !== 0x04034b50) {
    return null;
  }
  // The local header's own name and extra lengths can differ from the central directory's.
  const start = entry.offset + 30 + view.getUint16(entry.offset + 26, true) + view.getUint16(entry.offset + 28, true);
  if (start + entry.compressedSize > bytes.length) {
    return null;
  }
  const data = bytes.slice(start, start + entry.compressedSize);
  try {
    if (entry.method === 0) {
      return new TextDecoder("utf-8", { fatal: true, ignoreBOM: false }).decode(data);
    }
    if (entry.method !== 8) {
      return null;
    }
    // Stops reading past the limit, whatever size the directory claims.
    const reader = new Blob([data]).stream().pipeThrough(new DecompressionStream("deflate-raw")).getReader();
    const chunks: Uint8Array[] = [];
    let total = 0;
    for (;;) {
      const { done, value } = await reader.read();
      if (done) {
        break;
      }
      total += value.byteLength;
      if (total > MAX_SUMMARY_BYTES) {
        await reader.cancel();
        return null;
      }
      chunks.push(value);
    }
    const out = new Uint8Array(total);
    let at = 0;
    for (const chunk of chunks) {
      out.set(chunk, at);
      at += chunk.byteLength;
    }
    return new TextDecoder("utf-8", { fatal: true, ignoreBOM: false }).decode(out);
  } catch {
    return null;
  }
}

// Players' clients write report.json, so every field is checked and anything unexpected is dropped.
export function parseSummary(text: string | null): ZipSummary {
  let raw: Record<string, unknown> = {};
  try {
    const parsed: unknown = text === null ? null : JSON.parse(text);
    if (parsed !== null && typeof parsed === "object" && !Array.isArray(parsed)) {
      raw = parsed as Record<string, unknown>;
    }
  } catch {
    // An unreadable summary still leaves a usable zip.
  }
  const int = (value: unknown, max: number) => Number.isInteger(value) && (value as number) >= 0 && (value as number) <= max
    ? value as number : null;
  const str = (value: unknown, max: number) => typeof value === "string" && value.trim().length > 0
    ? value.trim().slice(0, max) : null;
  const path = str(raw.path, 16);
  const interaction = str(raw.interaction, 40);
  const mtrVersion = str(raw.mtrVersion, 23);
  const failureCode = str(raw.failureCode, 40);
  return {
    sequence: int(raw.sequence, 255),
    step: int(raw.step, 65535),
    path: path !== null && /^[0-9a-f]{16}$/.test(path) ? path : null,
    interaction: interaction !== null && /^[A-Za-z]+$/.test(interaction) ? interaction : null,
    territory: int(raw.territory, 65535),
    task: str(raw.task, 300),
    error: str(raw.error, MAX_ERROR_LENGTH),
    mtrVersion: mtrVersion !== null && VERSION.test(mtrVersion) ? mtrVersion : null,
    failureCode: failureCode !== null && /^[A-Za-z]+$/.test(failureCode) ? failureCode : null,
    targetTerritory: int(raw.targetTerritory, 65535),
  };
}

// Takes out what changes between runs of the same failure: positions, numbers, distances.
export function errorGroup(error: string | null): string | null {
  if (error === null) {
    return null;
  }
  const group = error.split(/\r?\n/)[0]
    .replace(/<[^>]*>/g, "<…>")
    .replace(/\d+(?:[.,]\d+)*/g, "#")
    .replace(/\s+/g, " ")
    .trim()
    .slice(0, MAX_GROUP_LENGTH);
  return group.length > 0 ? group : null;
}

// One statement: with a separate count, uploads at the same moment could all be left out.
async function leaveOut(env: Env, code: string): Promise<boolean> {
  const { meta } = await env.DB.prepare(`UPDATE zips SET stored = 0 WHERE code = ?
    AND (kind IN ('artisan', 'autoduty', 'feesh', 'gatherchill', 'knightshopper')
      OR (SELECT COUNT(*) FROM zips kept WHERE kept.problem = zips.problem AND kept.stored = 1) > ?)`)
    .bind(code, ZIPS_PER_PROBLEM).run();
  return meta.changes > 0;
}

export async function postZip(request: Request, env: Env, url: URL,
  hashCharacter: (character: string) => Promise<string>, onStored?: (zip: ZipNotice) => void): Promise<Response> {
  // Errors between quests have no quest.
  const quest = url.searchParams.get("quest");
  const character = url.searchParams.get("character") ?? "";
  const kind = url.searchParams.get("kind");
  const version = url.searchParams.get("version");
  if ((quest !== null && !QUEST.test(quest)) || !CHARACTER.test(character) ||
    (kind !== null && !(ZIP_KINDS as readonly string[]).includes(kind)) ||
    (version !== null && !VERSION.test(version))) {
    return json({ error: "invalid parameters" }, 400);
  }
  if (version !== null && !await isSupported(env, version)) {
    return json({ error: "unsupported Questionable version" }, 400);
  }

  const declared = request.headers.get("Content-Length");
  if (declared !== null && Number(declared) > MAX_ZIP_BYTES) {
    return json({ error: "too large" }, 413);
  }
  const bytes = new Uint8Array(await request.arrayBuffer());
  if (bytes.byteLength > MAX_ZIP_BYTES) {
    return json({ error: "too large" }, 413);
  }
  if (!hasReportTxt(bytes)) {
    return json({ error: "not a Questionable zip" }, 400);
  }

  const summary = parseSummary(await readZipText(bytes, "report.json"));
  const group = errorGroup(summary.error);
  const hashed = await hashCharacter(character);
  const now = Date.now();
  for (let attempt = 0; attempt < 3; attempt++) {
    const code = newCode();
    const inserted = await env.DB.prepare(`
      INSERT INTO zips (code, character, quest_id, kind, version, size, created_at,
        sequence, step, path, interaction, territory, task, error, error_group, mtr_version, failure_code, target_territory)
      VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?, ?) ON CONFLICT (code) DO NOTHING`)
      .bind(code, hashed, quest, kind, version, bytes.byteLength, now, summary.sequence, summary.step, summary.path,
        summary.interaction, summary.territory, summary.task, summary.error, group, summary.mtrVersion, summary.failureCode,
        summary.targetTerritory)
      .run();
    if (inserted.meta.changes === 1) {
      try {
        if (await leaveOut(env, code)) {
          return json({ code });
        }
        await env.ZIPS.put(code, bytes, { httpMetadata: { contentType: "application/zip" } });
      } catch (error) {
        await env.DB.prepare("DELETE FROM zips WHERE code = ?").bind(code).run();
        throw error;
      }
      onStored?.({ code, quest, kind, version, size: bytes.byteLength, sequence: summary.sequence, step: summary.step,
        territory: summary.territory, task: summary.task, error: summary.error });
      return json({ code });
    }
  }
  return json({ error: "internal error" }, 500);
}

interface Versions {
  live: string;
  testing: string;
}

// When the plugin list can't be read, the last stored versions stay.
export async function storeVersions(env: Env): Promise<Versions | null> {
  try {
    const response = await fetch(PLUGIN_LIST_URL, { signal: AbortSignal.timeout(PLUGIN_LIST_TIMEOUT_MS) });
    const plugins = await response.json<{ InternalName: string; AssemblyVersion: string; TestingAssemblyVersion?: string }[]>();
    const plugin = plugins.find(x => x.InternalName === "Questionable");
    const live = plugin?.AssemblyVersion ?? "";
    const testing = plugin?.TestingAssemblyVersion ?? live;
    if (!VERSION.test(live) || !VERSION.test(testing)) {
      throw new Error("no Questionable versions in the plugin list");
    }
    await env.ZIPS.put(VERSIONS_KEY, JSON.stringify({ live, testing }));
    return { live, testing };
  } catch (error) {
    console.error(error);
    return null;
  }
}

// Older builds report problems that are already fixed, and copies with an old version (15.756.3.1673) don't match our code.
export async function isSupported(env: Env, version: string): Promise<boolean> {
  // Changed builds add digits (16.1.0.301 is 16.1.0.3) and would count as newer. shortcut: also refuses ours once a line reaches .100.
  if (/\.\d{3,}$/.test(version)) {
    return false;
  }
  const stored = await env.ZIPS.get(VERSIONS_KEY);
  const current = stored ? await stored.json<Versions>() : await storeVersions(env);
  if (!current) {
    return true;
  }
  const line = (x: string) => x.split(".", 2).join(".");
  return atLeast(version, current.live) && (line(version) === line(current.live) || atLeast(version, current.testing));
}

// Dotted versions compare part by part, so 16.0.0.10 is newer than 16.0.0.9.
export function atLeast(version: string, min: string): boolean {
  const have = version.split(".").map(Number);
  const want = min.split(".").map(Number);
  if (have.some(Number.isNaN)) {
    return false;
  }
  for (let i = 0; i < Math.max(have.length, want.length); i++) {
    const a = have[i] ?? 0;
    const b = want[i] ?? 0;
    if (a !== b) {
      return a > b;
    }
  }
  return true;
}

// Quest, problem, version and error group filters, shared by the zip list and the error groups.
async function zipFilters(env: Env, params: URLSearchParams): Promise<{ where: string[]; binds: (string | number)[] } | Response> {
  const where: string[] = [];
  const binds: (string | number)[] = [];
  const quest = params.get("quest");
  if (quest !== null) {
    where.push("quest_id = ?");
    binds.push(quest);
  }
  // "none" lists zips from clients that didn't send a problem yet.
  const kind = params.get("kind");
  if (kind === "none") {
    where.push("kind IS NULL");
  } else if (kind === "notmtr") {
    where.push("kind IS NOT 'mtr'");
  } else if (kind !== null) {
    if (!(ZIP_KINDS as readonly string[]).includes(kind)) {
      return json({ error: "invalid parameters" }, 400);
    }
    where.push("kind = ?");
    binds.push(kind);
  }
  // "from" and "mtr" keep zips from this QST or MTR version or newer; D1 can't compare dotted versions, so the matching ones are listed first.
  for (const [name, column] of [["from", "version"], ["mtr", "mtr_version"]]) {
    const from = params.get(name);
    if (from === null) {
      continue;
    }
    if (!/^\d{1,5}(\.\d{1,5}){0,3}$/.test(from)) {
      return json({ error: "invalid parameters" }, 400);
    }
    const { results: versions } = await env.DB.prepare(`SELECT DISTINCT ${column} AS version FROM zips WHERE ${column} IS NOT NULL`)
      .all<{ version: string }>();
    const newer = versions.map(x => x.version).filter(x => atLeast(x, from));
    // Matches nothing, without a separate empty reply for each caller.
    where.push(newer.length === 0 ? "0" : `${column} IN (${newer.map(() => "?").join(", ")})`);
    binds.push(...newer);
  }
  const group = params.get("group");
  if (group !== null) {
    where.push(`${GROUP} = ?`);
    binds.push(group);
  }
  return { where, binds };
}

export async function listZips(env: Env, params: URLSearchParams): Promise<Response> {
  const code = params.get("code");
  if (code !== null) {
    const { results } = await env.DB.prepare(`SELECT ${ZIP_COLUMNS} FROM zips WHERE code = ?`).bind(code.toUpperCase()).all<ZipRow>();
    return json({ zips: results, next: null, total: results.length });
  }

  const filters = await zipFilters(env, params);
  if (filters instanceof Response) {
    return filters;
  }
  const { where, binds } = filters;
  if (!params.has("quest") && !params.has("group")) {
    where.push("(stored = 1 OR problem IS NULL)");
  }
  const total = await env.DB.prepare(`SELECT COUNT(*) AS n FROM zips ${where.length > 0 ? `WHERE ${where.join(" AND ")}` : ""}`)
    .bind(...binds).first<number>("n");
  // created_at:code of the last zip on the previous page; the code keeps zips from the same millisecond apart.
  const before = params.get("before");
  if (before !== null) {
    const match = /^(\d{1,15}):([A-Z0-9]{6})$/.exec(before);
    if (!match) {
      return json({ error: "invalid parameters" }, 400);
    }
    const at = Number(match[1]);
    where.push("(created_at < ? OR (created_at = ? AND code < ?))");
    binds.push(at, at, match[2]);
  }

  const filter = where.length > 0 ? `WHERE ${where.join(" AND ")}` : "";
  const { results } = await env.DB.prepare(
    `SELECT ${ZIP_COLUMNS} FROM zips ${filter} ORDER BY created_at DESC, code DESC LIMIT ?`).bind(...binds, LIST_LIMIT).all<ZipRow>();
  const last = results.at(-1);
  return json({ zips: results, next: results.length === LIST_LIMIT && last ? `${last.created_at}:${last.code}` : null, total: total ?? 0 });
}

// Zips that failed the same way, most zips first; players counts characters, which tells one tester from many.
export async function listGroups(env: Env, params: URLSearchParams): Promise<Response> {
  const filters = await zipFilters(env, params);
  if (filters instanceof Response) {
    return filters;
  }
  const where = ["error_group IS NOT NULL", ...filters.where].join(" AND ");
  const { results } = await env.DB.prepare(`
    SELECT ${GROUP} AS "group", COUNT(*) AS zips, COUNT(DISTINCT quest_id) AS quests, COUNT(DISTINCT character) AS players,
      GROUP_CONCAT(DISTINCT kind) AS kinds, MIN(created_at) AS first, MAX(created_at) AS latest, MIN(error) AS example,
      MIN(CASE WHEN problem IS NULL THEN quest_id END) AS quest, MIN(CASE WHEN problem IS NULL THEN sequence END) AS sequence,
      MIN(CASE WHEN problem IS NULL THEN step END) AS step
    FROM zips WHERE ${where}
    GROUP BY ${GROUP} ORDER BY zips DESC, latest DESC LIMIT ?`)
    .bind(...filters.binds, GROUP_LIMIT).all<{
      group: string; zips: number; quests: number; players: number; kinds: string | null; first: number; latest: number; example: string;
      quest: string | null; sequence: number | null; step: number | null;
    }>();
  return json({ groups: results.map(x => ({ ...x, kinds: x.kinds === null ? [] : x.kinds.split(",") })) });
}

export async function downloadZip(env: Env, code: string): Promise<Response> {
  if (!/^[A-Z0-9]{6}$/.test(code)) {
    return json({ error: "not found" }, 404);
  }
  const kept = await env.DB.prepare(`
    SELECT other.code FROM zips own JOIN zips other ON other.problem = own.problem AND other.stored = 1
    WHERE own.code = ? AND own.stored = 0
    ORDER BY other.quest_id IS own.quest_id DESC, other.created_at DESC LIMIT 1`).bind(code).first<string>("code");
  const object = await env.ZIPS.get(kept ?? code);
  if (!object) {
    return json({ error: "not found" }, 404);
  }
  return new Response(object.body, {
    headers: {
      "Content-Type": "application/zip",
      "Content-Disposition": `attachment; filename="QST-${code}.zip"`,
    },
  });
}

export async function deleteZip(env: Env, code: string): Promise<Response> {
  if (!/^[A-Z0-9]{6}$/.test(code)) {
    return json({ error: "not found" }, 404);
  }
  // Object first: a row left behind is still pruned after 30 days, an orphaned object never is.
  await env.ZIPS.delete(code);
  const deleted = await env.DB.prepare("DELETE FROM zips WHERE code = ? RETURNING problem, stored").bind(code)
    .first<{ problem: string | null; stored: number }>();
  if (deleted?.stored === 1 && deleted.problem !== null) {
    await env.DB.prepare(`DELETE FROM zips WHERE problem = ?1 AND stored = 0
      AND NOT EXISTS (SELECT 1 FROM zips kept WHERE kept.problem = ?1 AND kept.stored = 1)`).bind(deleted.problem).run();
  }
  return deleted ? json({ deleted: code }) : json({ error: "not found" }, 404);
}

export async function pruneZips(env: Env, now: number): Promise<void> {
  const before = now - ZIP_RETENTION_DAYS * DAY_MS;
  const { results } = await env.DB.prepare("SELECT code FROM zips WHERE created_at < ?").bind(before).all<{ code: string }>();
  // R2 deletes at most 1000 keys per call.
  for (let i = 0; i < results.length; i += 1000) {
    await env.ZIPS.delete(results.slice(i, i + 1000).map(x => x.code));
  }
  await env.DB.prepare("DELETE FROM zips WHERE created_at < ?").bind(before).run();
}
