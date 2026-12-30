import { getStatus, questList, type PathStatus } from "./status";

export const DASHBOARD_URL = "https://qst-reports.kagekazu.workers.dev/";
const DAY_MS = 24 * 60 * 60 * 1000;
// Same window as the status page.
const RECENT_MS = 30 * DAY_MS;
const MAX_ERROR_LENGTH = 1000;
const TOP_QUESTS = 5;
const TOP_ERRORS = 3;
const MAX_VERIFIED = 40;
const NAME_TIMEOUT_MS = 3000;
const SUMMARY_TIME_ZONE = "Europe/Brussels";
const LOCAL_HOUR = new Intl.DateTimeFormat("en-GB", { timeZone: SUMMARY_TIME_ZONE, hour: "2-digit", hourCycle: "h23" });

export function isSummaryTime(at: number): boolean {
  return LOCAL_HOUR.format(new Date(at)) === "00";
}

const RED = 0xe5484d;
const AMBER = 0xf5a524;
const GREEN = 0x30a46c;
const BLURPLE = 0x5865f2;

export interface DiscordMessage {
  embeds: Record<string, unknown>[];
  allowed_mentions: { parse: string[] };
}

export interface ZipNotice {
  code: string;
  quest: string | null;
  kind: string | null;
  version: string | null;
  size: number;
  sequence: number | null;
  step: number | null;
  territory: number | null;
  task: string | null;
  error: string | null;
}

export interface StatusBody {
  at: number;
  quests: Record<string, Record<string, PathStatus>>;
}

export interface DailyCounts {
  problems: number;
  worked: number;
  zips: number;
  problemQuests: { quest: string; count: number }[];
  errorGroups: { group: string; count: number; quest: string | null; sequence: number | null; step: number | null }[];
  mtrGroups: { group: string; count: number }[];
  issues: number;
  stops: number;
  review: number;
  verified: number;
}

function message(embed: Record<string, unknown>): DiscordMessage {
  // Error text comes from players: never let it ping anyone.
  return { embeds: [embed], allowed_mentions: { parse: [] } };
}

// Player text goes in a code block, so it can't close the block or run past Discord's limits.
function codeBlock(text: string, max = MAX_ERROR_LENGTH): string {
  const clipped = text.length > max ? text.slice(0, max - 1) + "…" : text;
  return "```\n" + clipped.replaceAll("```", "`​``") + "\n```";
}

function questLabel(quest: string | null, names: Record<string, string>): string {
  if (quest === null) {
    return "between quests";
  }
  const name = names[quest];
  return name ? `${name} (${quest})` : quest;
}

// Quest names from XIVAPI, like the status page; ids it doesn't know just stay ids.
export async function questNames(quests: (string | null)[]): Promise<Record<string, string>> {
  const ids = [...new Set(quests)].filter((q): q is string => q !== null && /^\d+$/.test(q)).map(q => 65536 + Number(q));
  if (ids.length === 0) {
    return {};
  }
  try {
    const reply = await fetch(`https://v2.xivapi.com/api/sheet/Quest?limit=500&fields=Name&rows=${ids.join(",")}`,
      { signal: AbortSignal.timeout(NAME_TIMEOUT_MS) });
    if (!reply.ok) {
      return {};
    }
    const { rows } = await reply.json() as { rows: { row_id: number; fields: { Name?: string } }[] };
    const names: Record<string, string> = {};
    for (const row of rows) {
      const name = row.fields.Name?.replace(/[-]/g, "").trim();
      if (name) {
        names[String(row.row_id - 65536)] = name;
      }
    }
    return names;
  } catch {
    return {};
  }
}

export function zipMessage(zip: ZipNotice, names: Record<string, string> = {}): DiscordMessage {
  const fields = [
    { name: "Quest", value: questLabel(zip.quest, names), inline: true },
    { name: "Problem", value: zip.kind ?? "–", inline: true },
    { name: "QST version", value: zip.version ?? "–", inline: true },
  ];
  if (zip.sequence !== null || zip.step !== null) {
    fields.push({ name: "Step", value: `sequence ${zip.sequence ?? "?"}, step ${zip.step ?? "?"}`, inline: true });
  }
  if (zip.territory !== null) {
    fields.push({ name: "Territory", value: String(zip.territory), inline: true });
  }
  if (zip.task) {
    fields.push({ name: "Task", value: codeBlock(zip.task, 200), inline: false });
  }
  return message({
    title: `Error zip ${zip.code}`,
    url: DASHBOARD_URL,
    color: RED,
    description: zip.error ? codeBlock(zip.error) : undefined,
    fields,
    footer: { text: `${Math.max(1, Math.round(zip.size / 1024))} KB` },
  });
}

// The status page's rules (evaluate() in dashboard.ts).
function pathState(s: PathStatus, now: number): "issues" | "stops" | "review" | "verified" | null {
  const recent = (at: number | null) => at !== null && at >= now - RECENT_MS;
  if (s.lastReportAt === null && s.verifiedAt === null && s.repeatStopAt === null) {
    return null;
  }
  if (recent(s.lastProblemAt)) {
    return "issues";
  }
  if (recent(s.repeatStopAt)) {
    return "stops";
  }
  return recent(s.verifiedAt) || recent(s.fifthWorkedAt) ? "verified" : "review";
}

// Per path: a quest's newest path switches between versions, and would turn verified again and again.
export function newlyVerified(before: StatusBody, after: StatusBody): string[] {
  const verified = ({ at, quests }: StatusBody, quest: string, path: string) => {
    const status = quests[quest]?.[path];
    return status !== undefined && pathState(status, at) === "verified";
  };
  return Object.keys(after.quests).filter(quest =>
    Object.keys(after.quests[quest]).some(path => verified(after, quest, path) && !verified(before, quest, path)));
}

export function verifiedMessage(quests: string[], names: Record<string, string> = {}): DiscordMessage {
  const lines = quests.slice(0, MAX_VERIFIED).map(quest => questLabel(quest, names));
  if (quests.length > MAX_VERIFIED) {
    lines.push(`and ${quests.length - MAX_VERIFIED} more`);
  }
  return message({
    title: quests.length === 1 ? "Path verified" : `${quests.length} paths verified`,
    url: DASHBOARD_URL,
    color: GREEN,
    description: lines.join("\n"),
  });
}

// Counts each quest's newest path.
export function statusGroups(quests: Record<string, Record<string, PathStatus>>, now: number, all: string[] = []):
  { issues: number; stops: number; review: number; verified: number } {
  // A quest nobody has reported still needs verification.
  const counts = { issues: 0, stops: 0, review: all.filter(quest => !(quest in quests)).length, verified: 0 };
  for (const paths of Object.values(quests)) {
    const s = Object.values(paths).sort((a, b) =>
      (b.lastReportAt ?? b.verifiedAt ?? 0) - (a.lastReportAt ?? a.verifiedAt ?? 0))[0];
    const state = s && pathState(s, now);
    if (state) {
      counts[state]++;
    }
  }
  return counts;
}

export async function dailyCounts(env: Env, now: number): Promise<DailyCounts> {
  const since = now - DAY_MS;
  // Manual stops aren't problems, as on the status page.
  const reports = await env.DB.prepare(`
    SELECT SUM(CASE WHEN worked = 0 THEN 1 ELSE 0 END) AS problems, SUM(worked) AS worked
    FROM report_events WHERE created_at >= ? AND (worked = 1 OR kind IS NULL OR kind != 'playerStopped')`)
    .bind(since).first<{ problems: number | null; worked: number | null }>();
  const zips = await env.DB.prepare("SELECT COUNT(*) AS n FROM zips WHERE created_at >= ?")
    .bind(since).first<{ n: number }>();
  const { results: problemQuests } = await env.DB.prepare(`
    SELECT quest_id AS quest, COUNT(*) AS count FROM report_events
    WHERE created_at >= ? AND worked = 0 AND (kind IS NULL OR kind != 'playerStopped')
    GROUP BY quest_id ORDER BY count DESC, quest_id LIMIT ?`)
    .bind(since, TOP_QUESTS).all<{ quest: string; count: number }>();
  const { results: errorGroups } = await env.DB.prepare(`
    SELECT error_group AS "group", COUNT(*) AS count, quest_id AS quest, sequence, step FROM zips
    WHERE created_at >= ? AND error_group IS NOT NULL AND problem IS NULL
    GROUP BY error_group, quest_id, sequence, step HAVING COUNT(*) > 1 ORDER BY count DESC, error_group, quest_id LIMIT ?`)
    .bind(since, TOP_ERRORS).all<DailyCounts["errorGroups"][number]>();
  const { results: mtrGroups } = await env.DB.prepare(`
    SELECT problem AS "group", COUNT(*) AS count FROM zips
    WHERE created_at >= ? AND problem IS NOT NULL
    GROUP BY problem HAVING COUNT(*) > 1 ORDER BY count DESC, problem LIMIT ?`)
    .bind(since, TOP_ERRORS).all<DailyCounts["mtrGroups"][number]>();

  const { quests } = await (await getStatus(env, now)).json() as { quests: Record<string, Record<string, PathStatus>> };
  return {
    problems: reports?.problems ?? 0,
    worked: reports?.worked ?? 0,
    zips: zips?.n ?? 0,
    problemQuests,
    errorGroups,
    mtrGroups,
    ...statusGroups(quests, now, await questList()),
  };
}

export function summaryMessage(counts: DailyCounts, names: Record<string, string> = {}): DiscordMessage {
  const fields = [
    { name: "Last 24 hours", value: `${counts.problems} problem reports · ${counts.worked} worked · ${counts.zips} error zips`, inline: false },
    { name: "Status page", value: `${counts.issues} with issues · ${counts.stops} where players stop · ${counts.review} need verification · ${counts.verified} verified`, inline: false },
  ];
  if (counts.problemQuests.length > 0) {
    fields.push({
      name: "Most problems",
      value: counts.problemQuests.map(q => `${questLabel(q.quest, names)}: ${q.count}`).join("\n"),
      inline: false,
    });
  }
  if (counts.errorGroups.length > 0) {
    fields.push({
      name: "Repeated errors",
      value: counts.errorGroups.map(g => `${g.count}× ${questLabel(g.quest, names)}${
        g.step === null ? "" : `, sequence ${g.sequence}, step ${g.step}`} ${codeBlock(g.group, 200)}`).join("\n"),
      inline: false,
    });
  }
  if (counts.mtrGroups.length > 0) {
    fields.push({
      name: "Repeated MTR errors (problem | zone)",
      value: counts.mtrGroups.map(g => `${g.count}× ${codeBlock(g.group, 200)}`).join("\n"),
      inline: false,
    });
  }
  return message({
    title: "Daily report summary",
    url: DASHBOARD_URL,
    color: counts.problems > 0 ? AMBER : BLURPLE,
    fields,
  });
}

export async function send(env: Env, payload: DiscordMessage): Promise<void> {
  if (!env.DISCORD_WEBHOOK_URL) {
    return;
  }
  const reply = await fetch(env.DISCORD_WEBHOOK_URL, {
    method: "POST",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(payload),
  });
  if (!reply.ok) {
    console.error(`Discord webhook failed: ${reply.status} ${await reply.text()}`);
  }
}

// Runs after the upload has answered; a Discord failure never fails the upload.
export async function notifyZip(env: Env, zip: ZipNotice): Promise<void> {
  if (!env.DISCORD_WEBHOOK_URL) {
    return;
  }
  try {
    await send(env, zipMessage(zip, await questNames([zip.quest])));
  } catch (error) {
    console.error(error);
  }
}

// Compares the stored status with the one that replaces it.
export async function postVerified(env: Env, before: string, after: string): Promise<void> {
  if (!env.DISCORD_WEBHOOK_URL) {
    return;
  }
  try {
    const quests = newlyVerified(JSON.parse(before), JSON.parse(after));
    if (quests.length > 0) {
      await send(env, verifiedMessage(quests, await questNames(quests.slice(0, MAX_VERIFIED))));
    }
  } catch (error) {
    console.error(error);
  }
}

export async function postDailySummary(env: Env, now: number): Promise<void> {
  if (!env.DISCORD_WEBHOOK_URL) {
    return;
  }
  try {
    const counts = await dailyCounts(env, now);
    // Nothing came in: skip the post rather than fill the channel with zeroes.
    if (counts.problems + counts.worked + counts.zips === 0) {
      return;
    }
    await send(env, summaryMessage(counts, await questNames([...counts.problemQuests, ...counts.errorGroups].map(q => q.quest))));
  } catch (error) {
    console.error(error);
  }
}
