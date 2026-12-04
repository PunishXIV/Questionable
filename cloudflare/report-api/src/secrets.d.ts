// Secrets aren't in wrangler.jsonc, so `wrangler types` doesn't know them.
interface Env {
  CHARACTER_SALT: string;
  DISCORD_WEBHOOK_URL?: string;
}

declare namespace Cloudflare {
  interface Env {
    CHARACTER_SALT: string;
    DISCORD_WEBHOOK_URL?: string;
  }
}
