// Takes a picture of every window of the clients, against their recorded servers, and makes a page that shows them side
// by side. `docs/interface/09-screens.md` has the whole of it.
//
//   node scripts/screens/run.mjs [--client web,terminal,unity] [--only <id or group>] [--out <dir>] [--compare <other out dir>]
import { existsSync, mkdirSync, readFileSync, rmSync, writeFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { fileURLToPath } from "node:url";

import { choose, changedFiles, mergeRows, options, page } from "./parts.mjs";
import * as terminal from "./terminal.mjs";
import * as unity from "./unity.mjs";
import * as web from "./web.mjs";

const root = fileURLToPath(new URL("../..", import.meta.url));
/** Each has `missing()`, which says why the client cannot run here or gives null, and `takeAll(ids, dir)`. */
const CLIENTS = { web, terminal, unity };

async function main() {
  const wants = options(process.argv.slice(2), Object.keys(CLIENTS));
  if (wants.problem) {
    console.error(`${wants.problem}\nusage: run.mjs [--client web,terminal,unity] [--only <id or group>] [--out <dir>] [--compare <other out dir>]`);
    return 2;
  }
  const list = JSON.parse(readFileSync(join(root, "docs/interface/screens.json"), "utf8"));
  const chosen = choose(list, wants.only);
  if (chosen.length === 0) {
    console.error(`No screen has the id or the group "${wants.only}".`);
    return 2;
  }
  const out = resolve(wants.out ?? join(root, "screens"));
  const before = wants.compare ? resolve(wants.compare) : null;
  if (before === out || (before && !existsSync(before))) {
    console.error(before === out ? "The pictures to compare with need a folder of their own." : `There is no folder ${before}.`);
    return 2;
  }

  let failed = 0;
  for (const name of wants.clients) {
    const ids = new Set(chosen.filter(({ clients }) => clients[name] === true).map(({ id }) => id));
    if (ids.size === 0) {
      console.log(`${name}: has none of these screens.`);
      continue;
    }
    const missing = await CLIENTS[name].missing();
    if (missing) {
      console.log(`${name}: left out, ${missing}.`);
      // Whoever names a client wants its pictures.
      if (wants.named) failed += 1;
      continue;
    }
    const dir = join(out, name);
    mkdirSync(dir, { recursive: true });
    const index = join(dir, "index.json");
    const old = existsSync(index) ? JSON.parse(readFileSync(index, "utf8")).pictures : [];
    for (const row of old) {
      if (!ids.has(row.id)) continue;
      for (const file of [row.file, ...(row.full ?? [])]) if (file) rmSync(join(dir, file), { force: true });
    }
    const started = Date.now();
    console.log(`${name}: ${ids.size} screens`);
    const rows = await CLIENTS[name].takeAll(ids, dir);
    const known = new Set(list.map(({ id }) => id));
    writeFileSync(index, `${JSON.stringify({ client: name, pictures: mergeRows(old, rows, known) }, null, 2)}\n`);
    for (const row of rows.filter(({ ok }) => !ok)) console.log(`  FAILED ${row.id}@${row.size}: ${row.why}`);
    const bad = rows.filter(({ ok }) => !ok).length;
    failed += bad;
    console.log(`${name}: ${rows.length - bad} of ${rows.length} pictures taken in ${Math.round((Date.now() - started) / 1000)} s`);
  }

  const names = Object.keys(CLIENTS);
  const taken = Object.fromEntries(names.map((name) => [name, readIndex(join(out, name))]));
  const earlier = before && Object.fromEntries(names.map((name) => [name, readIndex(join(before, name))]));
  const changed = before ? changedFiles(out, before, taken) : new Set();
  if (before) console.log(`${changed.size} pictures differ from those in ${before}`);
  mkdirSync(out, { recursive: true });
  writeFileSync(join(out, "index.html"), page({ list, taken, earlier, out, before, changed }));
  console.log(`The page: ${join(out, "index.html")}`);
  return failed > 0 ? 1 : 0;
}

const readIndex = (dir) => {
  const file = join(dir, "index.json");
  return existsSync(file) ? JSON.parse(readFileSync(file, "utf8")).pictures : [];
};

process.exit(await main());
