// The terminal client, for `run.mjs`. A test of `mush-net-ssh` draws its screens into cells, and
// `web/screens/terminal.mjs` makes pictures of them.
import { spawnSync } from "node:child_process";
import { readFileSync, rmSync } from "node:fs";
import { join } from "node:path";
import { fileURLToPath } from "node:url";

import { noBrowser } from "./web.mjs";

const root = fileURLToPath(new URL("../..", import.meta.url));
const TEST = "test -p mush-net-ssh --lib tui::screens::take_the_pictures -- --exact --ignored";

export async function missing() {
  if (spawnSync("cargo", ["--version"]).status !== 0) return "there is no cargo";
  return noBrowser();
}

export async function takeAll(ids, dir) {
  const cells = join(dir, "cells.json");
  const env = { ...process.env, SCREENS_OUT: cells, SCREENS_IDS: [...ids].join() };
  // What cargo says goes to the screen: the first build takes some minutes.
  const { status } = spawnSync("cargo", TEST.split(" "), { cwd: root, env, stdio: ["ignore", "ignore", "inherit"] });
  if (status !== 0) return [...ids].map((id) => ({ id, size: "120x36", ok: false, why: "cargo could not run the test that draws it" }));
  const screens = JSON.parse(readFileSync(cells, "utf8"));
  rmSync(cells);
  const { draw } = await import("../../web/screens/terminal.mjs");
  return draw(screens, dir);
}
