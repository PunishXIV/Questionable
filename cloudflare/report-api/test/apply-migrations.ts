import { applyD1Migrations } from "cloudflare:test";
import { env } from "cloudflare:workers";
import { vi } from "vitest";

vi.spyOn(globalThis, "fetch").mockImplementation(async () => new Response(null, { status: 204 }));

await applyD1Migrations(env.DB, env.TEST_MIGRATIONS);
