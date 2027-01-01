import { env, exports } from "cloudflare:workers";
import { beforeEach, describe, expect, it, vi } from "vitest";
import { prune } from "../src/index";
import { atLeast, errorGroup, hasReportTxt, isSupported, MAX_ZIP_BYTES, parseSummary, readZipText, storeVersions, ZIPS_PER_PROBLEM } from "../src/logs";
import { zip } from "./zip";

const CHARACTER = "c".repeat(64);
const DAY = 24 * 60 * 60 * 1000;
let requestNumber = 0;

const QST_ZIP = zip({ "report.txt": "QST v16.0.0.3", "questionable-recent.log": "line" });
// Written by .NET's ZipArchive (deflated, like the plugin's), not by the helper above.
const DOTNET_ZIP = Uint8Array.from(atob(
  "UEsDBBQAAAAIAEi3e11050NrJgAAACYAAAAKAAAAcmVwb3J0LnR4dAsMDlEoMzTTMwBCY4WS1OIShZzMvFSFtPwihaLUgvyiEr2SihIAUEsDBBQAAAAIAEi3e132sR+QMwAAADQAAAAYAAAAZGFsYW11ZC1xdWVzdGlvbmFibGUubG9nCwwOUSgzNNMzAEJjhZLU4hKFnMy8VIW0/CKFlMScxNzSFN3CUqBwZn5eYlJOql5OfjoAUEsDBBQAAAAIAEi3e108qVElMgAAADMAAAAXAAAAcXVlc3Rpb25hYmxlLXJlY2VudC5sb2cLDA5RKDM00zMAQmOFktTiEoWczLxUhbT8IoXCUiA3Mz8vMSknVbcoNTk1r0QvJz8dAFBLAQIUABQAAAAIAEi3e11050NrJgAAACYAAAAKAAAAAAAAAAAAAAAAAAAAAAByZXBvcnQudHh0UEsBAhQAFAAAAAgASLd7XfaxH5AzAAAANAAAABgAAAAAAAAAAAAAAAAATgAAAGRhbGFtdWQtcXVlc3Rpb25hYmxlLmxvZ1BLAQIUABQAAAAIAEi3e108qVElMgAAADMAAAAXAAAAAAAAAAAAAAAAALcAAABxdWVzdGlvbmFibGUtcmVjZW50LmxvZ1BLBQYAAAAAAwADAMMAAAAeAQAAAAA="),
  c => c.charCodeAt(0));

// Deflated like the plugin's, with a report.json for quest 1189.
const SUMMARY_ZIP = Uint8Array.from(atob(
  "UEsDBBQAAAAIAKJQgl2DHCQQFAAAACwBAAAKAAAAcmVwb3J0LnR4dAsMDlEoMzTTMwBCQwuuwFEubi4AUEsDBBQAAAAIAKJQgl2EQaHd6wAAAHUBAAALAAAAcmVwb3J0Lmpzb25lkNFOwyAUhu/3FCe92ZrMphQ7y7J4b6JeaF/g2B5tsw4qHGaM8d2Fsguj4QL+n+8DwtcKIDuTdaPR2R4ysSvKMESTbeMOejahZutpycdR9xE7sU3AuyfHiygalSpHodQdhVakgmkOoVzCjDxEXgpFsqtRVlhj/SKTO2omix1fXnN3iWkzrO3Ixn7Gk2WVOnTHSLYWzzRt7g17B8+MuodNVdZ5ntRgGhu5B5znUb+1Az0RTifojJ96vWawhN0A//w9PBr4K1njmeADHbwaH0g20AYYfl+fw+G6aJTawpUoVBXn8K03t0W2+v4BUEsBAhQDFAAAAAgAolCCXYMcJBAUAAAALAEAAAoAAAAAAAAAAAAAAIABAAAAAHJlcG9ydC50eHRQSwECFAMUAAAACACiUIJdhEGh3esAAAB1AQAACwAAAAAAAAAAAAAAgAE8AAAAcmVwb3J0Lmpzb25QSwUGAAAAAAIAAgBxAAAAUAEAAAAA"),
  c => c.charCodeAt(0));
const LOTUS_ERROR = "MappingTheRealm couldn't reach Lotus Stand (205): No MappingTheRealm route was found to T205 (Lotus Stand) <4.899, -1.929, -0.17>.";

function summaryZip(summary: Record<string, unknown>): Uint8Array {
  return zip({ "report.txt": "QST v16.0.0.18", "report.json": JSON.stringify(summary) });
}

function upload(body: BodyInit, query = `quest=1130&character=${CHARACTER}&kind=mtr&version=16.1.0.11`): Promise<Response> {
  return exports.default.fetch(`https://reports.test/v2/logs?${query}`, {
    method: "POST",
    headers: { "Content-Type": "application/zip", "CF-Connecting-IP": `zip-${++requestNumber}` },
    body,
  });
}

async function sha256Hex(text: string): Promise<string> {
  const digest = await crypto.subtle.digest("SHA-256", new TextEncoder().encode(text));
  return [...new Uint8Array(digest)].map(b => b.toString(16).padStart(2, "0")).join("");
}

async function token(name: string, role: string): Promise<string> {
  const value = `${name}-token`;
  await env.DB.prepare("INSERT INTO admins (name, token_hash, role) VALUES (?, ?, ?)")
    .bind(name, await sha256Hex(value), role).run();
  return value;
}

function admin(path: string, bearer: string, init: RequestInit = {}): Promise<Response> {
  return exports.default.fetch(`https://reports.test${path}`, {
    ...init,
    headers: { Authorization: `Bearer ${bearer}`, "CF-Connecting-IP": `admin-${++requestNumber}`, ...init.headers },
  });
}

beforeEach(async () => {
  const { results } = await env.DB.prepare("SELECT code FROM zips").all<{ code: string }>();
  if (results.length > 0) {
    await env.ZIPS.delete(results.map(x => x.code));
  }
  await env.DB.batch([env.DB.prepare("DELETE FROM zips"), env.DB.prepare("DELETE FROM admins")]);
});

describe("zip uploads", () => {
  it("stores a zip and gives back a code", async () => {
    const response = await upload(QST_ZIP);
    expect(response.status).toBe(200);
    const { code } = await response.json<{ code: string }>();
    expect(code).toMatch(/^[A-HJKMNP-Z2-9]{6}$/);

    const row = await env.DB.prepare("SELECT quest_id, kind, version, size, character FROM zips WHERE code = ?")
      .bind(code).first<{ quest_id: string; kind: string; version: string; size: number; character: string }>();
    expect(row).toMatchObject({ quest_id: "1130", kind: "mtr", version: "16.1.0.11", size: QST_ZIP.byteLength });
    expect(row!.character).toBe(await sha256Hex(`test-salt:${CHARACTER}`));
    expect(new Uint8Array(await (await env.ZIPS.get(code))!.arrayBuffer())).toEqual(QST_ZIP);
  });

  it("rejects anything that isn't a Questionable zip", async () => {
    expect((await upload("just text")).status).toBe(400);
    expect((await upload(zip({ "other.txt": "x" }))).status).toBe(400);
    expect((await upload(QST_ZIP, `quest=nope&character=${CHARACTER}`)).status).toBe(400);
    expect((await upload(QST_ZIP, "quest=1130&character=short")).status).toBe(400);
    expect((await upload(QST_ZIP, `quest=1130&character=${CHARACTER}&kind=nonsense`)).status).toBe(400);
    expect((await env.DB.prepare("SELECT COUNT(*) AS n FROM zips").first<{ n: number }>())!.n).toBe(0);
  });

  it.each(["15.756.3.1673", "16.0.1.2", "16.1.0.10", "16.2.0.0", "16.2.0.6", "16.1.0.301", "16.1.0.1001", "16.2.0.1724"])("refuses zips from %s", async version => {
    const old = await upload(QST_ZIP, `quest=1130&character=${CHARACTER}&kind=mtr&version=${version}`);
    expect(old.status).toBe(400);
    expect(await old.json()).toEqual({ error: "unsupported Questionable version" });
  });

  it.each(["16.1.0.11", "16.1.1.0", "16.2.0.7", "16.2.0.10", "16.2.0.99", "16.3.0.0"])("takes zips from %s", async version => {
    expect((await upload(QST_ZIP, `quest=1130&character=${CHARACTER}&kind=mtr&version=${version}`)).status).toBe(200);
  });

  it("follows the plugin list's versions", async () => {
    vi.spyOn(console, "error").mockImplementation(() => {});
    const list = (plugin: object) => vi.spyOn(globalThis, "fetch").mockImplementation(async () =>
      Response.json([{ InternalName: "Other", AssemblyVersion: "1.0.0.0" }, { InternalName: "Questionable", ...plugin }]));
    const supported = async (...versions: string[]) => {
      const results = await Promise.all(versions.map(x => isSupported(env, x)));
      return versions.filter((_, i) => results[i]);
    };
    const before = await (await env.ZIPS.get("versions.json"))!.text();
    try {
      list({ AssemblyVersion: "16.1.0.12", TestingAssemblyVersion: "16.2.0.9" });
      await storeVersions(env);
      expect(await supported("16.1.0.11", "16.1.0.12", "16.1.0.13", "16.2.0.8", "16.2.0.9", "16.2.0.10")).toEqual(
        ["16.1.0.12", "16.1.0.13", "16.2.0.9", "16.2.0.10"]);

      list({});
      await storeVersions(env);
      vi.spyOn(globalThis, "fetch").mockRejectedValue(new Error("down"));
      await storeVersions(env);
      expect(await supported("16.1.0.11", "16.1.0.12")).toEqual(["16.1.0.12"]);

      // Testing went live; its old number can stay on the list.
      list({ AssemblyVersion: "16.2.0.12", TestingAssemblyVersion: "16.2.0.9" });
      await storeVersions(env);
      expect(await supported("16.1.0.12", "16.2.0.9", "16.2.0.12", "16.3.0.0")).toEqual(["16.2.0.12", "16.3.0.0"]);

      list({ AssemblyVersion: "16.2.0.12" });
      await storeVersions(env);
      expect(await supported("16.1.0.12", "16.2.0.11", "16.2.0.12")).toEqual(["16.2.0.12"]);

      await env.ZIPS.delete("versions.json");
      expect(await supported("16.2.0.11")).toEqual([]);
      await env.ZIPS.delete("versions.json");
      vi.spyOn(globalThis, "fetch").mockRejectedValue(new Error("down"));
      expect(await supported("16.2.0.11")).toEqual(["16.2.0.11"]);
    } finally {
      vi.restoreAllMocks();
      await env.ZIPS.put("versions.json", before);
    }
  });

  it("rejects zips over the size limit", async () => {
    const big = new Uint8Array(MAX_ZIP_BYTES + 1);
    big.set(QST_ZIP);
    expect((await upload(big)).status).toBe(413);
  });

  it("accepts a zip without a quest", async () => {
    const response = await upload(DOTNET_ZIP, `character=${CHARACTER}&kind=step`);
    expect(response.status).toBe(200);
    const { code } = await response.json<{ code: string }>();
    expect(await env.DB.prepare("SELECT quest_id FROM zips WHERE code = ?").bind(code).first<string>("quest_id")).toBeNull();
  });

  it("keeps the fields of a deflated report.json", async () => {
    const { code } = await (await upload(SUMMARY_ZIP, `quest=1189&character=${CHARACTER}&kind=mtr&version=16.1.0.12`)).json<{ code: string }>();
    const row = await env.DB.prepare("SELECT sequence, step, path, interaction, territory, task, error, error_group FROM zips WHERE code = ?")
      .bind(code).first();
    expect(row).toEqual({
      sequence: 1, step: 0, path: "319e3c5a32a5a5b3", interaction: "Interact", territory: 132, task: "Travel(Lotus Stand (205))",
      error: LOTUS_ERROR,
      error_group: "MappingTheRealm couldn't reach Lotus Stand (#): No MappingTheRealm route was found to T# (Lotus Stand) <…>.",
    });
  });

  it("stores zips without a report.json as before", async () => {
    const { code } = await (await upload(QST_ZIP)).json<{ code: string }>();
    const row = await env.DB.prepare("SELECT sequence, error, error_group FROM zips WHERE code = ?").bind(code).first();
    expect(row).toEqual({ sequence: null, error: null, error_group: null });
  });

  it("drops report.json fields that don't fit", () => {
    expect(parseSummary(JSON.stringify({
      sequence: 300, step: -1, path: "not-a-path", interaction: "Inter act", territory: 1.5, task: 4, error: "  ",
      mtrVersion: "2.0-beta", failureCode: "No Route", targetTerritory: 70000,
    }))).toEqual({
      sequence: null, step: null, path: null, interaction: null, territory: null, task: null, error: null,
      mtrVersion: null, failureCode: null, targetTerritory: null,
    });
    expect(parseSummary("[1, 2]").error).toBeNull();
    expect(parseSummary("{ broken").error).toBeNull();
    expect(parseSummary(null).error).toBeNull();
    expect(parseSummary(JSON.stringify({ error: "x".repeat(5000) })).error).toHaveLength(4000);
  });

  it("reads report.json only when it is small", async () => {
    expect(await readZipText(SUMMARY_ZIP, "report.json")).toContain("Lotus Stand");
    expect(await readZipText(summaryZip({ error: "e" }), "report.json")).toBe(JSON.stringify({ error: "e" }));
    expect(await readZipText(zip({ "report.txt": "x", "report.json": "y".repeat(70 * 1024) }), "report.json")).toBeNull();
    expect(await readZipText(QST_ZIP, "report.json")).toBeNull();
  });

  it("groups errors that differ only in numbers", () => {
    expect(errorGroup("Step 2/4 (Moving, T959 -> T959): Flight made no movement progress at <545.3, -15.7, -224.5>, 435.11 yalms away"))
      .toBe("Step #/# (Moving, T# -> T#): Flight made no movement progress at <…>, # yalms away");
    expect(errorGroup("Unable to use action Trample\n   at Stack()")).toBe("Unable to use action Trample");
    expect(errorGroup(null)).toBeNull();
  });

  it("finds report.txt only in a real central directory", () => {
    expect(hasReportTxt(QST_ZIP)).toBe(true);
    expect(hasReportTxt(DOTNET_ZIP)).toBe(true);
    expect(hasReportTxt(new TextEncoder().encode("PK\x03\x04 report.txt"))).toBe(false);
  });
});

describe("zip cap", () => {
  const hovering = (quest: number, zone = 153, name = "South Shroud") => upload(summaryZip({
    error: `MappingTheRealm couldn't reach ${name} (${zone}) (PathToInteractableById): Step 1/1: local navigation stopped following the path at <${quest}, 2, 3>. No landable position within interaction range was reached.`,
  }), `quest=${quest}&character=${CHARACTER}&kind=mtr&version=16.1.0.12`);
  const codeOf = async (response: Response) => (await response.json<{ code: string }>()).code;
  const files = async () => (await env.ZIPS.list()).objects.map(x => x.key).filter(x => x !== "versions.json");

  it("keeps a few zips per problem and zone, and every report", async () => {
    const kept = [];
    for (let quest = 1; quest <= ZIPS_PER_PROBLEM; quest++) {
      kept.push(await codeOf(await hovering(quest)));
    }
    const extra = await codeOf(await hovering(2, 153, "Forêt du sud"));
    expect(extra).toMatch(/^[A-HJKMNP-Z2-9]{6}$/);
    expect((await files()).sort()).toEqual([...kept].sort());

    const viewer = await token("knightmore", "viewer");
    const list = async (query: string) => (await admin(`/v2/admin/logs${query}`, viewer)).json<{ zips: { code: string; stored: number }[]; total: number }>();
    expect((await list("")).total).toBe(ZIPS_PER_PROBLEM);
    expect((await list("?quest=2")).zips.map(x => x.stored).sort()).toEqual([0, 1]);
    expect((await list(`?code=${extra}`)).zips).toMatchObject([{ code: extra, stored: 0 }]);
    const download = await admin(`/v2/admin/logs/${extra}`, viewer);
    expect(new Uint8Array(await download.arrayBuffer())).toEqual(new Uint8Array(await (await env.ZIPS.get(kept[1]))!.arrayBuffer()));
  });

  it("counts other zones, problems and kinds apart", async () => {
    for (let quest = 1; quest <= ZIPS_PER_PROBLEM + 1; quest++) {
      await hovering(quest);
      await upload(summaryZip({ error: "Unable to use action Trample" }), `quest=${quest}&character=${CHARACTER}&kind=step`);
      await upload(QST_ZIP);
    }
    const before = (await files()).length;
    expect(before).toBe(ZIPS_PER_PROBLEM + 2 * (ZIPS_PER_PROBLEM + 1));
    await hovering(1, 1187, "Urqopacha");
    await upload(summaryZip({ error: "MappingTheRealm couldn't reach South Shroud (153) (PathToInteractableById): No MappingTheRealm route was found to T153." }));
    await upload(summaryZip({ error: "MappingTheRealm couldn't reach South Shroud (153) (PathToInteractableById): Something new." }));
    expect(await files()).toHaveLength(before + 3);
    const { results } = await env.DB.prepare("SELECT DISTINCT problem FROM zips WHERE problem IS NOT NULL ORDER BY problem").all<{ problem: string }>();
    expect(results.map(x => x.problem)).toEqual([
      "MappingTheRealm couldn't reach South Shroud (#) (PathToInteractableById): Something new. | 153",
      "landing | 1187", "landing | 153", "no route | 153",
    ]);
  });

  it("keeps only the report for other plugins' errors", async () => {
    const codes = [];
    for (const kind of ["artisan", "autoduty", "feesh", "gatherchill", "knightshopper"]) {
      codes.push(await codeOf(await upload(QST_ZIP, `quest=604&character=${CHARACTER}&kind=${kind}&version=16.1.0.12`)));
    }
    expect(await files()).toEqual([]);

    const viewer = await token("knightmore", "viewer");
    const { zips } = await (await admin("/v2/admin/logs", viewer)).json<{ zips: { code: string; stored: number }[] }>();
    expect(zips.map(x => x.code).sort()).toEqual([...codes].sort());
    expect(zips.every(x => x.stored === 0)).toBe(true);
    expect((await admin(`/v2/admin/logs/${codes[0]}`, viewer)).status).toBe(404);
  });

  it("starts keeping zips again once they are deleted", async () => {
    const kept = [];
    for (let quest = 1; quest <= ZIPS_PER_PROBLEM; quest++) {
      kept.push(await codeOf(await hovering(quest)));
    }
    const extra = await codeOf(await hovering(9));
    const owner = await token("kage", "admin");
    for (const code of kept.slice(1)) {
      await admin(`/v2/admin/logs/${code}`, owner, { method: "DELETE" });
    }
    expect((await admin(`/v2/admin/logs/${extra}`, owner)).status).toBe(200);
    await admin(`/v2/admin/logs/${kept[0]}`, owner, { method: "DELETE" });
    expect((await env.DB.prepare("SELECT code FROM zips").all()).results).toEqual([]);
    const next = await codeOf(await hovering(9));
    expect(await files()).toEqual([next]);
  });
});

describe("zip cap cleanup", () => {
  it("keeps newer reports when the kept zips expire", async () => {
    const send = async () => (await (await upload(summaryZip({ territory: 153, error: "No complete path" }))).json<{ code: string }>()).code;
    for (let i = 0; i < ZIPS_PER_PROBLEM; i++) {
      await send();
    }
    await env.DB.prepare("UPDATE zips SET created_at = ?").bind(Date.now() - 31 * DAY).run();
    const extra = await send();
    await prune(env, Date.now());
    const { code: other } = await (await upload(QST_ZIP)).json<{ code: string }>();
    await admin(`/v2/admin/logs/${other}`, await token("kage", "admin"), { method: "DELETE" });
    const next = await send();
    const { results } = await env.DB.prepare("SELECT code, stored FROM zips ORDER BY stored").all();
    expect(results).toEqual([{ code: extra, stored: 0 }, { code: next, stored: 1 }]);
  });
});

describe("zip admin", () => {
  it("lists and downloads zips for admins and viewers", async () => {
    const { code } = await (await upload(QST_ZIP)).json<{ code: string }>();
    await upload(QST_ZIP, `quest=5215&character=${CHARACTER}`);
    const viewer = await token("knightmore", "viewer");

    const latest = await (await admin("/v2/admin/logs", viewer)).json<{ zips: { code: string }[] }>();
    expect(latest.zips).toHaveLength(2);
    const byQuest = await (await admin("/v2/admin/logs?quest=1130", viewer)).json<{ zips: { code: string }[] }>();
    expect(byQuest.zips.map(x => x.code)).toEqual([code]);
    const byCode = await (await admin(`/v2/admin/logs?code=${code.toLowerCase()}`, viewer)).json<{ zips: { code: string }[] }>();
    expect(byCode.zips.map(x => x.code)).toEqual([code]);

    const download = await admin(`/v2/admin/logs/${code}`, viewer);
    expect(download.status).toBe(200);
    expect(download.headers.get("Content-Disposition")).toContain(`QST-${code}.zip`);
    expect(new Uint8Array(await download.arrayBuffer())).toEqual(QST_ZIP);
    expect((await admin("/v2/admin/logs/ZZZZZZ", viewer)).status).toBe(404);
  });

  it("groups zips by error and lists one group", async () => {
    const lotus = (at: string) => summaryZip({ error: LOTUS_ERROR.replace("<4.899, -1.929, -0.17>", at) });
    const { code } = await (await upload(lotus("<1, 2, 3>"))).json<{ code: string }>();
    await upload(lotus("<4, 5, 6>"), `quest=1191&character=${"d".repeat(64)}&kind=mtr&version=16.1.0.12`);
    await upload(summaryZip({ error: "Unable to use action Trample" }), `quest=3038&character=${CHARACTER}&kind=step&version=16.1.0.12`);
    await upload(QST_ZIP);
    const viewer = await token("knightmore", "viewer");

    const { groups } = await (await admin("/v2/admin/logs/groups", viewer)).json<{ groups: Record<string, unknown>[] }>();
    expect(groups).toHaveLength(2);
    expect(groups[0]).toMatchObject({
      group: "no route | ",
      zips: 2, quests: 2, players: 2, kinds: ["mtr"],
    });
    expect(groups[1]).toMatchObject({ group: "Unable to use action Trample | 3038", zips: 1, kinds: ["step"] });

    const step = await (await admin("/v2/admin/logs/groups?kind=step", viewer)).json<{ groups: unknown[] }>();
    expect(step.groups).toHaveLength(1);
    const newer = await (await admin("/v2/admin/logs/groups?from=16.1.0.12", viewer)).json<{ groups: { zips: number }[] }>();
    expect(newer.groups.map(x => x.zips)).toEqual([1, 1]);
    const none = await (await admin("/v2/admin/logs/groups?from=17", viewer)).json<{ groups: unknown[] }>();
    expect(none.groups).toEqual([]);

    const inGroup = await (await admin(`/v2/admin/logs?group=${encodeURIComponent(groups[0].group as string)}`, viewer))
      .json<{ zips: { code: string; error: string }[]; total: number }>();
    expect(inGroup.total).toBe(2);
    expect(inGroup.zips.map(x => x.code)).toContain(code);
    expect(inGroup.zips[0].error).toContain("Lotus Stand");
    expect((await admin("/v2/admin/logs/groups", "wrong")).status).toBe(401);
  });

  it("groups MTR errors across languages", async () => {
    const reach = (zone: string, error: string, extra = {}) => upload(summaryZip({
      error: `MappingTheRealm couldn't reach ${zone} (613) (PathToArea): ${error}`, ...extra,
    }));
    await reach("The Ruby Sea", "Could not reach ground within 15 yalms of <1, 2, 3> after 3 route attempt(s) from 17 ground candidate(s).");
    await reach("紅玉海", "Could not reach ground within 0.5 yalms of <4, 5, 6> after 1 route attempt(s) from 9 ground candidate(s).");
    await reach("红玉海", "Something new.", { failureCode: "UnknownLocation", targetTerritory: 614 });
    const viewer = await token("knightmore", "viewer");
    const { groups } = await (await admin("/v2/admin/logs/groups", viewer)).json<{ groups: { group: string; zips: number; example: string }[] }>();
    expect(groups.map(x => [x.group, x.zips])).toEqual([["no ground | 613", 2], ["UnknownLocation | 614", 1]]);
    expect(groups[0].example).toContain("The Ruby Sea");
    const inGroup = await (await admin(`/v2/admin/logs?group=${encodeURIComponent("no ground | 613")}`, viewer)).json<{ total: number }>();
    expect(inGroup.total).toBe(2);
  });

  it("groups our errors by quest step", async () => {
    const far = (npc: number, quest: number | null, sequence: number | null, step: number | null) => upload(
      summaryZip({ error: `Too far away to interact with ${npc}`, ...(sequence !== null && { sequence, step }) }),
      `${quest === null ? "" : `quest=${quest}&`}character=${CHARACTER}&kind=step&version=16.1.0.12`);
    await far(1, 2473, 3, 1);
    await far(2, 2473, 3, 1);
    await far(1, 2473, 3, 0);
    await far(1, 1619, 3, 1);
    await far(1, null, null, null);
    await upload(summaryZip({ error: LOTUS_ERROR, sequence: 1, step: 1 }));
    const viewer = await token("knightmore", "viewer");
    const { groups } = await (await admin("/v2/admin/logs/groups?kind=notmtr", viewer))
      .json<{ groups: { group: string; zips: number; quest: string | null; sequence: number | null; step: number | null }[] }>();
    expect(groups.map(x => [x.group, x.zips]).sort()).toEqual([
      ["Too far away to interact with # | 1619 3/1", 1], ["Too far away to interact with # | 2473 3/0", 1],
      ["Too far away to interact with # | 2473 3/1", 2], ["Too far away to interact with # | no quest", 1],
    ]);
    expect(groups[0]).toMatchObject({ quest: "2473", sequence: 3, step: 1 });
    const inGroup = await (await admin(`/v2/admin/logs?group=${encodeURIComponent(groups[0].group)}`, viewer)).json<{ total: number }>();
    expect(inGroup.total).toBe(2);
    const mtr = await (await admin("/v2/admin/logs/groups?kind=mtr", viewer)).json<{ groups: Record<string, unknown>[] }>();
    expect(mtr.groups).toMatchObject([{ quest: null, sequence: null, step: null }]);
  });

  it("filters by MTR version", async () => {
    await upload(summaryZip({ error: LOTUS_ERROR, mtrVersion: "2.0.0.5", failureCode: "NoRoute", targetTerritory: 205 }));
    await upload(summaryZip({ error: LOTUS_ERROR, mtrVersion: "2.0.0.10" }));
    await upload(summaryZip({ error: LOTUS_ERROR }));
    const viewer = await token("knightmore", "viewer");
    const list = async (query: string) => (await admin(`/v2/admin/logs${query}`, viewer))
      .json<{ zips: { mtr_version: string; failure_code: string; target_territory: number }[]; total: number }>();
    expect((await list("")).total).toBe(3);
    expect((await list("?mtr=2")).total).toBe(2);
    expect((await list("?mtr=2.0.0.6")).zips.map(x => x.mtr_version)).toEqual(["2.0.0.10"]);
    expect((await list("?mtr=2.0.0.5")).zips.find(x => x.mtr_version === "2.0.0.5"))
      .toMatchObject({ failure_code: "NoRoute", target_territory: 205 });
    expect((await admin("/v2/admin/logs?mtr=new", viewer)).status).toBe(400);
  });

  it("needs a token", async () => {
    expect((await admin("/v2/admin/logs", "wrong")).status).toBe(401);
  });

  it("filters by problem and pages past 100", async () => {
    const viewer = await token("knightmore", "viewer");
    const rows = [];
    for (let i = 0; i < 101; i++) {
      // Two zips share each millisecond, so the cursor has to tell them apart.
      rows.push(env.DB.prepare("INSERT INTO zips (code, character, quest_id, kind, version, size, created_at) VALUES (?, ?, ?, ?, ?, ?, ?)")
        .bind(`Z${String(i).padStart(5, "0")}`, "c", "1130", i % 2 === 0 ? "mtr" : null, "16.0.0.4", 1, 1000 + Math.floor(i / 2)));
    }
    await env.DB.batch(rows);

    const first = await (await admin("/v2/admin/logs", viewer)).json<{ zips: { code: string }[]; next: string | null; total: number }>();
    expect(first.zips).toHaveLength(100);
    expect(first.total).toBe(101);
    expect(first.next).not.toBeNull();
    const second = await (await admin(`/v2/admin/logs?before=${first.next}`, viewer)).json<{ zips: { code: string }[]; next: string | null; total: number }>();
    expect(second.zips).toHaveLength(1);
    expect(second.total).toBe(101);
    expect(second.next).toBeNull();
    expect(new Set([...first.zips, ...second.zips].map(x => x.code)).size).toBe(101);

    const mtr = await (await admin("/v2/admin/logs?kind=mtr", viewer)).json<{ zips: { code: string }[]; total: number }>();
    expect(mtr.zips).toHaveLength(51);
    expect(mtr.total).toBe(51);
    const none = await (await admin("/v2/admin/logs?kind=none", viewer)).json<{ zips: { code: string }[] }>();
    expect(none.zips).toHaveLength(50);
    expect((await admin("/v2/admin/logs?kind=stuck", viewer)).status).toBe(400);
    expect((await admin("/v2/admin/logs?before=oops", viewer)).status).toBe(400);
  });

  it("filters by QST version from a given one up", async () => {
    const viewer = await token("knightmore", "viewer");
    const rows = ["16.0.0.3", "16.0.0.4", "16.0.0.10", null].map((version, i) =>
      env.DB.prepare("INSERT INTO zips (code, character, quest_id, kind, version, size, created_at) VALUES (?, ?, ?, ?, ?, ?, ?)")
        .bind(`V0000${i}`, "c", "1130", "mtr", version, 1, 1000 + i));
    await env.DB.batch(rows);

    const newer = await (await admin("/v2/admin/logs?from=16.0.0.4&kind=mtr", viewer)).json<{ zips: { version: string }[] }>();
    expect(newer.zips.map(x => x.version)).toEqual(["16.0.0.10", "16.0.0.4"]);
    const none = await (await admin("/v2/admin/logs?from=17", viewer)).json<{ zips: unknown[] }>();
    expect(none.zips).toHaveLength(0);
    expect((await admin("/v2/admin/logs?from=latest", viewer)).status).toBe(400);
    expect(atLeast("16.0.0.10", "16.0.0.9")).toBe(true);
    expect(atLeast("16.0.0", "16.0.0.1")).toBe(false);
    expect(atLeast("beta", "1")).toBe(false);
  });

  it("lets admins, not viewers, delete a zip", async () => {
    const { code } = await (await upload(QST_ZIP)).json<{ code: string }>();
    const viewer = await token("knightmore", "viewer");
    const owner = await token("kage", "admin");

    expect((await admin(`/v2/admin/logs/${code}`, viewer, { method: "DELETE" })).status).toBe(403);
    expect((await admin(`/v2/admin/logs/${code.toLowerCase()}`, owner, { method: "DELETE" })).status).toBe(200);
    expect(await env.ZIPS.get(code)).toBeNull();
    expect((await env.DB.prepare("SELECT code FROM zips").all()).results).toHaveLength(0);
    expect((await admin(`/v2/admin/logs/${code}`, owner, { method: "DELETE" })).status).toBe(404);
  });

  it("keeps viewers from resolving or verifying", async () => {
    const viewer = await token("knightmore", "viewer");
    const response = await admin("/v2/admin/resolve", viewer, {
      method: "POST",
      headers: { "Content-Type": "application/json" },
      body: JSON.stringify({ quest: "1130", id: 1 }),
    });
    expect(response.status).toBe(403);
  });
});

describe("zip cleanup", () => {
  it("deletes zips older than 30 days from both stores", async () => {
    const { code: old } = await (await upload(QST_ZIP)).json<{ code: string }>();
    const { code: fresh } = await (await upload(QST_ZIP)).json<{ code: string }>();
    await env.DB.prepare("UPDATE zips SET created_at = ? WHERE code = ?").bind(Date.now() - 31 * DAY, old).run();

    await prune(env, Date.now());

    const { results } = await env.DB.prepare("SELECT code FROM zips").all<{ code: string }>();
    expect(results.map(x => x.code)).toEqual([fresh]);
    expect(await env.ZIPS.get(old)).toBeNull();
    expect(await env.ZIPS.get(fresh)).not.toBeNull();
  });
});
