// The web client, for `run.mjs`. Its pictures are taken by `web/screens/take.mjs`.
import { existsSync } from "node:fs";
import { fileURLToPath } from "node:url";

const inWeb = (path) => fileURLToPath(new URL(`../../web/${path}`, import.meta.url));

/** Why there is no browser to take a picture with, or null. */
export async function noBrowser() {
  if (!existsSync(inWeb("node_modules/@playwright/test"))) return "web/ has no packages (run npm ci in web/)";
  const { browser } = await import("../../web/screens/take.mjs");
  if (!existsSync(browser())) return "Playwright has no Chromium (run npx playwright install chromium in web/)";
  return null;
}

export async function missing() {
  const no = await noBrowser();
  if (no) return no;
  if (!existsSync(inWeb("src/lib/pixel/mush_pixel.wasm"))) return "web/ lacks its generated files (run npm run wasm in web/)";
  return null;
}

export async function takeAll(ids, dir) {
  const web = await import("../../web/screens/take.mjs");
  return web.takeAll(ids, dir);
}
