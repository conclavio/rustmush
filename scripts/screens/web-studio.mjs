// Studio entry point for Web Client catalog captures (invoked by tools/tacsim-shot WebCatalogRunner).
// Uses web/screens/take.mjs in studio-streaming mode (progress.jsonl + per-screen .state.json).
import { mkdirSync, writeFileSync } from "node:fs";
import { join } from "node:path";

import { takeAll } from "../../web/screens/take.mjs";

const outDir = process.env.SCREENS_OUT;
if (!outDir) {
  console.error("SCREENS_OUT is required.");
  process.exit(2);
}

mkdirSync(outDir, { recursive: true });
const rawIds = process.env.SCREENS_IDS ?? "";
const wanted = new Set(rawIds.split(",").map((s) => s.trim()).filter(Boolean));

const rows = await takeAll(wanted, outDir, {
  sizes: process.env.SCREENS_SIZES,
  studioState: true,
  cancelFile: process.env.SCREENS_CANCEL_FILE,
  browserExe: process.env.SCREENS_BROWSER_EXE,
});

writeFileSync(join(outDir, "index.json"), `${JSON.stringify({ client: "web", models: true, pictures: rows }, null, 2)}\n`);
const failed = rows.filter((r) => !r.ok).length;
process.exit(failed > 0 ? 1 : 0);
