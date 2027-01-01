import { env } from "cloudflare:workers";
import { createScheduledController } from "cloudflare:test";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import worker from "../src/index";
import {
  type DailyCounts, isSummaryTime, newlyVerified, notifyZip, postDailySummary, statusGroups, summaryMessage, verifiedMessage,
  type ZipNotice, zipMessage,
} from "../src/discord";
import { postZip, ZIPS_PER_PROBLEM } from "../src/logs";
import type { PathStatus } from "../src/status";
import { zip } from "./zip";

const DAY = 24 * 60 * 60 * 1000;
const NOW = 1_000 * DAY;
const WEBHOOK = "https://discord.test/api/webhooks/1/token";
const CHARACTER = "c".repeat(64);

const NOTICE: ZipNotice = {
  code: "ABC234", quest: "1189", kind: "mtr", version: "16.1.0.11", size: 4096,
  sequence: 2, step: 3, territory: 205, task: "MoveTo", error: "No route was found",
};

type Sent = { url: string; body: { embeds: { title: string; description?: string; fields: { name: string; value: string }[] }[]; allowed_mentions: unknown } };

// Answers Discord and XIVAPI, and records what went to Discord.
function mockFetch(quests: string[] = []): Sent[] {
  const sent: Sent[] = [];
  vi.spyOn(globalThis, "fetch").mockImplementation(async (input, init) => {
    const url = input instanceof Request ? input.url : String(input);
    if (url.startsWith("https://v2.xivapi.com/")) {
      return Response.json({ rows: [{ row_id: 65536 + 1189, fields: { Name: "The Lotus Stand" } }] });
    }
    if (url.endsWith("/paths-latest/quests.json")) {
      return Response.json(quests);
    }
    if (url === "https://puni.sh/api/plugins") {
      return Response.json([]);
    }
    sent.push({ url, body: JSON.parse(String(init?.body)) });
    return new Response(null, { status: 204 });
  });
  return sent;
}

function withWebhook(): Env {
  return { ...env, DISCORD_WEBHOOK_URL: WEBHOOK };
}

beforeEach(async () => {
  await env.DB.batch([
    env.DB.prepare("DELETE FROM reports"),
    env.DB.prepare("DELETE FROM report_events"),
    env.DB.prepare("DELETE FROM verifications"),
    env.DB.prepare("DELETE FROM paths"),
    env.DB.prepare("DELETE FROM zips"),
  ]);
});

afterEach(() => {
  vi.restoreAllMocks();
});

describe("zip messages", () => {
  it("shows the zip's quest, problem, step and error", () => {
    const { embeds: [embed], allowed_mentions } = zipMessage(NOTICE, { "1189": "The Lotus Stand" });
    expect(allowed_mentions).toEqual({ parse: [] });
    expect(embed.title).toBe("Error zip ABC234");
    expect(embed.description).toBe("```\nNo route was found\n```");
    expect(embed.fields).toEqual(expect.arrayContaining([
      { name: "Quest", value: "The Lotus Stand (1189)", inline: true },
      { name: "Problem", value: "mtr", inline: true },
      { name: "Step", value: "sequence 2, step 3", inline: true },
    ]));
  });

  it("keeps player text inside its code block and under Discord's limits", () => {
    const { embeds: [embed] } = zipMessage({ ...NOTICE, error: "```@everyone" + "x".repeat(5000) });
    const description = embed.description as string;
    expect(description.length).toBeLessThan(1100);
    expect(description.match(/```/g)).toHaveLength(2);
  });

  it("says when a zip came from between quests", () => {
    const { embeds: [embed] } = zipMessage({ ...NOTICE, quest: null, error: null });
    expect(embed.description).toBeUndefined();
    expect(embed.fields).toContainEqual({ name: "Quest", value: "between quests", inline: true });
  });
});

describe("zip notices", () => {
  it("posts a stored zip to the webhook", async () => {
    const sent = mockFetch();
    await notifyZip(withWebhook(), NOTICE);
    expect(sent).toHaveLength(1);
    expect(sent[0].url).toBe(WEBHOOK);
    expect(sent[0].body.embeds[0].fields[0].value).toBe("The Lotus Stand (1189)");
  });

  it("sends nothing without a webhook", async () => {
    const sent = mockFetch();
    await notifyZip(env, NOTICE);
    await postDailySummary(env, NOW);
    expect(sent).toHaveLength(0);
  });

  it("survives Discord failing", async () => {
    vi.spyOn(globalThis, "fetch").mockRejectedValue(new Error("down"));
    vi.spyOn(console, "error").mockImplementation(() => {});
    await expect(notifyZip(withWebhook(), NOTICE)).resolves.toBeUndefined();
  });

  it("hands the upload's details to the notice", async () => {
    const stored: ZipNotice[] = [];
    const body = zip({
      "report.txt": "QST v16.0.0.19",
      "report.json": JSON.stringify({ sequence: 2, step: 3, territory: 205, task: "MoveTo", error: "No route was found" }),
    });
    const response = await postZip(
      new Request("https://reports.test/v2/logs", { method: "POST", body }), env,
      new URL(`https://reports.test/v2/logs?quest=1189&character=${CHARACTER}&kind=mtr&version=16.1.0.11`),
      async character => character, zip => stored.push(zip));

    expect(response.status).toBe(200);
    const { code } = await response.json<{ code: string }>();
    expect(stored).toEqual([{ ...NOTICE, code, size: body.byteLength }]);
  });

  it("stays quiet about a zip that isn't kept", async () => {
    const stored: ZipNotice[] = [];
    const body = zip({ "report.txt": "QST", "report.json": JSON.stringify({ territory: 999, error: "No complete path" }) });
    for (let i = 0; i <= ZIPS_PER_PROBLEM; i++) {
      await postZip(new Request("https://reports.test/v2/logs", { method: "POST", body }), env,
        new URL(`https://reports.test/v2/logs?quest=1189&character=${CHARACTER}&kind=mtr&version=16.1.0.11`),
        async character => character, zip => stored.push(zip));
    }
    expect(stored).toHaveLength(ZIPS_PER_PROBLEM);
  });
});

describe("daily summary", () => {
  const status = (overrides: Partial<PathStatus>): PathStatus => ({
    worked: 0, total: 0, recentWorked: 0, recentProblems: 0, lastReportAt: null, lastWorkedAt: null,
    fifthWorkedAt: null, lastProblemAt: null, lastProblemVersion: null, verifiedAt: null, repeatStopAt: null, ...overrides,
  });

  it("sorts quests like the status page", () => {
    expect(statusGroups({
      "1": { a: status({ lastReportAt: NOW, lastProblemAt: NOW }) },
      "2": { a: status({ lastReportAt: NOW, fifthWorkedAt: NOW }) },
      "3": { a: status({ lastReportAt: NOW - 40 * DAY, verifiedAt: NOW - 40 * DAY }) },
      // Only the newest path counts: the old problem was on a path that's since been replaced.
      "4": { old: status({ lastReportAt: NOW - 2 * DAY, lastProblemAt: NOW - 2 * DAY }), new: status({ lastReportAt: NOW }) },
      // Players stopping by hand at the same step outweigh a verification.
      "5": { a: status({ lastReportAt: NOW, verifiedAt: NOW, repeatStopAt: NOW }) },
      // A real problem outweighs the stops.
      "8": { a: status({ lastReportAt: NOW, lastProblemAt: NOW, repeatStopAt: NOW }) },
    }, NOW, ["1", "5", "6", "A7"])).toEqual({ issues: 2, stops: 1, review: 4, verified: 1 });
  });

  it("counts the last day's reports and zips", async () => {
    const sent = mockFetch(["1189", "1190", "1191"]);
    const insert = (character: string, worked: number, kind: string | null, at: number) =>
      env.DB.prepare(`INSERT INTO reports (character, quest_id, path_hash, worked, kind, created_at)
        VALUES (?, '1189', '1111111111111111', ?, ?, ?)`).bind(character, worked, kind, at);
    const zipRow = (code: string, group: string, at: number, step = 1, kind = "step") =>
      env.DB.prepare(`INSERT INTO zips (code, character, quest_id, size, created_at, error, error_group, sequence, step, kind)
        VALUES (?, 'x', '1189', 1, ?, ?, ?, 2, ?, ?)`).bind(code, at, group, group, step, kind);
    await env.DB.batch([
      insert("a", 0, "mtr", NOW - DAY / 2),
      insert("b", 0, "mtr", NOW - DAY / 2),
      insert("c", 0, "playerStopped", NOW - DAY / 2),
      insert("d", 1, null, NOW - DAY / 2),
      insert("e", 0, "mtr", NOW - 3 * DAY),
      zipRow("AAAAAA", "Too far away", NOW - DAY / 2),
      zipRow("BBBBBB", "Too far away", NOW - DAY / 2),
      zipRow("CCCCCC", "Too far away", NOW - DAY / 2, 5),
      zipRow("DDDDDD", "couldn't reach The Ruby Sea (613) (PathTo): No route was found", NOW - DAY / 2, 1, "mtr"),
      zipRow("EEEEEE", "couldn't reach Mer de Rubis (613) (PathTo): No route was found", NOW - DAY / 2, 1, "mtr"),
    ]);

    await postDailySummary(withWebhook(), NOW);

    expect(sent).toHaveLength(1);
    const fields = Object.fromEntries(sent[0].body.embeds[0].fields.map(f => [f.name, f.value]));
    expect(fields["Last 24 hours"]).toBe("2 problem reports · 1 worked · 5 error zips");
    expect(fields["Status page"]).toBe("1 with issues · 0 where players stop · 2 need verification · 0 verified");
    expect(fields["Most problems"]).toBe("The Lotus Stand (1189): 2");
    expect(fields["Repeated errors"]).toBe("2× The Lotus Stand (1189), sequence 2, step 1 ```\nToo far away\n```");
    expect(fields["Repeated MTR errors (problem | zone)"]).toBe("2× ```\nno route | 613\n```");
  });

  it("skips a day with nothing in it", async () => {
    const sent = mockFetch();
    await postDailySummary(withWebhook(), NOW);
    expect(sent).toHaveLength(0);
  });

  it("leaves out empty sections", () => {
    const counts: DailyCounts = {
      problems: 0, worked: 3, zips: 0, problemQuests: [], errorGroups: [], mtrGroups: [], issues: 0, stops: 0, review: 1, verified: 2,
    };
    expect(summaryMessage(counts).embeds[0].fields).toHaveLength(2);
  });
});

describe("verified paths", () => {
  const path = (values: Partial<PathStatus>): PathStatus => ({
    worked: 0, total: 0, recentWorked: 0, recentProblems: 0, lastReportAt: NOW, lastWorkedAt: null, fifthWorkedAt: null,
    lastProblemAt: null, lastProblemVersion: null, verifiedAt: null, repeatStopAt: null, ...values,
  });

  it("names a quest once, when one of its paths turns verified", () => {
    const good = path({ fifthWorkedAt: NOW });
    const before = { "1": { a: path({}) }, "2": { a: good }, "3": { a: path({ lastProblemAt: NOW, fifthWorkedAt: NOW }) }, "4": { a: path({}) } };
    const after = { "1": { a: good }, "2": { a: good, b: path({}) }, "3": { a: good }, "4": { a: path({}) }, "5": { a: path({ verifiedAt: NOW }) } };
    expect(newlyVerified({ at: NOW, quests: before }, { at: NOW, quests: after })).toEqual(["1", "3", "5"]);
  });

  it("cuts a long list short", () => {
    const [embed] = verifiedMessage(Array.from({ length: 43 }, (_, i) => String(i))).embeds;
    expect(embed.title).toBe("43 paths verified");
    expect(String(embed.description).split("\n").slice(-2)).toEqual(["39", "and 3 more"]);
  });

  it("posts from the status refresh, and only once", async () => {
    const refresh = () => worker.scheduled(createScheduledController({ scheduledTime: Date.now(), cron: "5,15,25,35,45,55 * * * *" }), withWebhook());
    const sent = mockFetch();
    await refresh();
    await env.DB.batch(["a", "b", "c", "d", "e"].map(character => env.DB.prepare(`INSERT INTO reports (character, quest_id, path_hash, worked, created_at)
      VALUES (?, '1189', '1111111111111111', 1, ?)`).bind(character, Date.now())));
    await refresh();
    await refresh();

    expect(sent.map(s => [s.body.embeds[0].title, s.body.embeds[0].description])).toEqual([["Path verified", "The Lotus Stand (1189)"]]);
  });
});

describe("summary time", () => {
  it("is midnight in Brussels, summer or winter", () => {
    expect(isSummaryTime(Date.UTC(2026, 11, 4, 23))).toBe(true);
    expect(isSummaryTime(Date.UTC(2026, 11, 4, 22))).toBe(false);
    expect(isSummaryTime(Date.UTC(2027, 6, 4, 22))).toBe(true);
    expect(isSummaryTime(Date.UTC(2027, 6, 4, 23))).toBe(false);
  });

  it("posts only from the midnight run", async () => {
    const run = (at: number, cron: string) =>
      worker.scheduled(createScheduledController({ scheduledTime: at, cron }), withWebhook());
    const sent = mockFetch();
    await env.DB.prepare(`INSERT INTO reports (character, quest_id, path_hash, worked, kind, created_at)
      VALUES ('a', '1189', '1111111111111111', 0, 'mtr', ?)`).bind(Date.UTC(2026, 11, 4, 20)).run();

    await run(Date.UTC(2026, 11, 4, 22), "0 22 * * *");
    expect(sent).toHaveLength(0);

    await run(Date.UTC(2026, 11, 4, 23), "0 23 * * *");
    expect(sent).toHaveLength(1);
  });
});
