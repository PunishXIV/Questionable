// Authored with LLM assistance, changes must be reviewed and owned by a human.
// Initial version reviewed and owned by @Kagekazu
import { PATH, QUEST } from "./validate";

const WINDOW_MS = 30 * 24 * 60 * 60 * 1000;
const ADMIN_REPORT_LIMIT = 200;
const STATUS_TTL_SECONDS = 600;
// Next to the zips; those keys are always 6 characters without a dot.
const STATUS_KEY = "status.json";
const QUEST_LIST_URL = "https://github.com/PunishXIV/Questionable/releases/download/paths-latest/quests.json";
const QUEST_LIST_TIMEOUT_MS = 5000;

export interface PathStatus {
  worked: number;
  total: number;
  recentWorked: number;
  recentProblems: number;
  lastReportAt: number | null;
  lastWorkedAt: number | null;
  fifthWorkedAt: number | null;
  lastProblemAt: number | null;
  lastProblemVersion: string | null;
  verifiedAt: number | null;
  repeatStopAt: number | null;
}

type StatusRow = PathStatus & { quest_id: string; path_hash: string };
type EventRow = {
  id: number; path_hash: string; kind: string; sequence: number | null; step: number | null;
  versions: string | null; actions: string | null; created_at: number;
  resolved_at: number | null; resolved_by: string | null; current: number;
};

function reply(body: unknown, status = 200): Response {
  return Response.json(body, { status, headers: { "Cache-Control": "no-store" } });
}

function cachedResponse(body: string | ReadableStream): Response {
  return new Response(body, {
    headers: { "Content-Type": "application/json", "Cache-Control": `public, max-age=${STATUS_TTL_SECONDS}` },
  });
}

// The aggregate reads every report, so it runs on a schedule and everyone gets the stored result.
export async function storeStatus(env: Env): Promise<string> {
  const body = await (await getStatus(env)).text();
  await env.ZIPS.put(STATUS_KEY, body);
  return body;
}

export async function getStoredStatus(env: Env): Promise<Response> {
  const stored = await env.ZIPS.get(STATUS_KEY);
  return cachedResponse(stored?.body ?? await storeStatus(env));
}

function record(body: unknown): body is Record<string, unknown> {
  return typeof body === "object" && body !== null && !Array.isArray(body);
}

function questId(value: unknown): value is string {
  return typeof value === "string" && QUEST.test(value);
}

function eventId(value: unknown, allowZero = false): value is number {
  return typeof value === "number" && Number.isSafeInteger(value) && value >= (allowZero ? 0 : 1);
}

// Every quest with a path, published with the live path bundle; empty when it can't be read.
export async function questList(): Promise<string[]> {
  try {
    const response = await fetch(QUEST_LIST_URL, {
      cf: { cacheEverything: true, cacheTtlByStatus: { "200-299": STATUS_TTL_SECONDS, "300-599": 0 } },
      signal: AbortSignal.timeout(QUEST_LIST_TIMEOUT_MS),
    });
    const list: unknown = response.ok ? await response.json() : null;
    return Array.isArray(list) ? list.filter(questId) : [];
  } catch (error) {
    console.error(error);
    return [];
  }
}

export async function getQuestList(): Promise<Response> {
  const quests = await questList();
  return quests.length > 0 ? cachedResponse(JSON.stringify({ quests })) : reply({ quests });
}

export async function getStatus(env: Env, now?: number): Promise<Response> {
  // A slow older query must not look newer than a fresh response after an admin action.
  const at = now ?? Date.now();
  const cutoff = at - WINDOW_MS;
  const { results } = await env.DB.prepare(`
    WITH latest AS (
      SELECT e.quest_id, e.path_hash, e.worked, e.versions, e.created_at,
        e.worked = 0 AND e.resolved_at IS NULL AS open,
        ROW_NUMBER() OVER (PARTITION BY e.quest_id, e.path_hash, e.worked, e.resolved_at IS NULL
          ORDER BY e.created_at DESC, e.id DESC) AS position
      FROM reports r JOIN report_events e ON e.id = r.meaningful_id
    ), history AS (
      SELECT quest_id, path_hash, SUM(worked) AS worked, COUNT(*) AS total,
        SUM(worked = 1 AND created_at >= ?1) AS recentWorked, SUM(open AND created_at >= ?1) AS recentProblems,
        MAX(created_at) AS lastReportAt,
        MAX(CASE WHEN worked = 1 THEN created_at END) AS lastWorkedAt,
        MAX(CASE WHEN worked = 1 AND position = 5 THEN created_at END) AS fifthWorkedAt,
        MAX(CASE WHEN open THEN created_at END) AS lastProblemAt,
        MAX(CASE WHEN open AND position = 1 AND json_valid(versions) THEN json_extract(versions, '$.Questionable') END) AS lastProblemVersion
      FROM latest GROUP BY quest_id, path_hash
    ), stops AS (
      -- Players stopping by hand at the same sequence is how an unreported break shows up (1005).
      SELECT e.quest_id, e.path_hash, MAX(e.created_at) AS at
      FROM reports r JOIN report_events e ON e.id = r.event_id
      WHERE e.worked = 0 AND e.kind = 'playerStopped' AND e.resolved_at IS NULL AND e.created_at >= ?1
      GROUP BY e.quest_id, e.path_hash, e.sequence HAVING COUNT(DISTINCT e.character) >= 3
    ), repeated AS (
      SELECT quest_id, path_hash, MAX(at) AS repeatStopAt FROM stops GROUP BY quest_id, path_hash
    ), keys AS (
      SELECT quest_id, path_hash FROM history UNION SELECT quest_id, path_hash FROM verifications
      UNION SELECT quest_id, path_hash FROM repeated
    )
    SELECT k.quest_id, k.path_hash, COALESCE(h.worked, 0) AS worked, COALESCE(h.total, 0) AS total,
      COALESCE(h.recentWorked, 0) AS recentWorked, COALESCE(h.recentProblems, 0) AS recentProblems,
      h.lastReportAt, h.lastWorkedAt, h.fifthWorkedAt, h.lastProblemAt, h.lastProblemVersion,
      v.verified_at AS verifiedAt, rs.repeatStopAt
    FROM keys k
    LEFT JOIN history h USING (quest_id, path_hash)
    LEFT JOIN verifications v USING (quest_id, path_hash)
    LEFT JOIN repeated rs USING (quest_id, path_hash)`)
    .bind(cutoff).all<StatusRow>();

  const quests: Record<string, Record<string, PathStatus>> = {};
  for (const { quest_id, path_hash, ...status } of results) {
    (quests[quest_id] ??= {})[path_hash] = status;
  }
  return reply({ at, quests });
}

export async function getReportPage(env: Env, quest: unknown): Promise<Response> {
  if (!questId(quest)) {
    return reply({ error: "quest" }, 400);
  }

  // Read the watermark and rows together. Verification never resolves reports newer than this view.
  const [snapshot, rows] = await env.DB.batch([
    env.DB.prepare("SELECT COALESCE(MAX(id), 0) AS snapshot FROM report_events"),
    env.DB.prepare(`
      SELECT e.*, CASE WHEN EXISTS (
        SELECT 1 FROM reports r WHERE r.meaningful_id = e.id
      ) THEN 1 ELSE 0 END AS current
      FROM report_events e WHERE e.quest_id = ? AND e.worked = 0
      ORDER BY e.id DESC LIMIT ?`).bind(quest, ADMIN_REPORT_LIMIT),
  ]);
  const reports = (rows.results as EventRow[]).map(row => ({
    id: row.id,
    path: row.path_hash,
    kind: row.kind,
    sequence: row.sequence,
    step: row.step,
    versions: row.versions ? JSON.parse(row.versions) : null,
    actions: row.actions ? JSON.parse(row.actions) : null,
    at: row.created_at,
    resolvedAt: row.resolved_at,
    resolvedBy: row.resolved_by,
    current: row.current === 1,
  }));
  return reply({ snapshot: (snapshot.results[0] as { snapshot: number }).snapshot, reports });
}

export async function resolveReport(env: Env, admin: string, body: unknown): Promise<Response> {
  if (!record(body) || !questId(body.quest) || !eventId(body.id)) {
    return reply({ error: "quest/id" }, 400);
  }
  const result = await env.DB.prepare(`
    UPDATE report_events SET resolved_at = COALESCE(resolved_at, ?), resolved_by = COALESCE(resolved_by, ?)
    WHERE quest_id = ? AND id = ? AND worked = 0`)
    .bind(Date.now(), admin, body.quest, body.id).run();
  return result.meta.changes > 0 ? reply({ ok: true }) : reply({ error: "report not found" }, 404);
}

export async function verifyPath(env: Env, admin: string, body: unknown): Promise<Response> {
  if (!record(body) || !questId(body.quest) || typeof body.path !== "string" || !PATH.test(body.path) ||
      !eventId(body.snapshot, true)) {
    return reply({ error: "quest/path/snapshot" }, 400);
  }
  const last = await env.DB.prepare("SELECT COALESCE(MAX(id), 0) AS id FROM report_events").first<{ id: number }>();
  if (body.snapshot > (last?.id ?? 0)) {
    return reply({ error: "snapshot is newer than reports" }, 409);
  }

  const now = Date.now();
  await env.DB.batch([
    env.DB.prepare("INSERT INTO paths (quest_id, path_hash, first_seen) VALUES (?, ?, ?) ON CONFLICT DO NOTHING")
      .bind(body.quest, body.path, now),
    env.DB.prepare(`
      UPDATE report_events SET resolved_at = ?, resolved_by = ?
      WHERE quest_id = ? AND path_hash = ? AND id <= ? AND worked = 0 AND resolved_at IS NULL`)
      .bind(now, admin, body.quest, body.path, body.snapshot),
    env.DB.prepare(`
      INSERT INTO verifications (quest_id, path_hash, verified_at, verified_by, through_id) VALUES (?, ?, ?, ?, ?)
      ON CONFLICT (quest_id, path_hash) DO UPDATE SET
        verified_at = excluded.verified_at, verified_by = excluded.verified_by, through_id = excluded.through_id`)
      .bind(body.quest, body.path, now, admin, body.snapshot),
  ]);
  return reply({ ok: true });
}
