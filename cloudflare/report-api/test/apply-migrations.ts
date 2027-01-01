import { applyD1Migrations } from "cloudflare:test";
import { env } from "cloudflare:workers";

await applyD1Migrations(env.DB, env.TEST_MIGRATIONS);
await env.ZIPS.put("versions.json", JSON.stringify({ live: "16.1.0.11", testing: "16.2.0.7" }));
