// What `run.mjs` decides, and the page that it makes. `web/screens/run.test.ts` tests it.
import { existsSync, readFileSync } from "node:fs";
import { isAbsolute, join, relative } from "node:path";
import { pathToFileURL } from "node:url";

import { samePicture } from "./png.mjs";

/** The command line, or `problem` with what is wrong with it. */
export function options(args, clients) {
  const wants = { clients, named: false };
  for (let at = 0; at < args.length; at += 2) {
    const [flag, value] = [args[at], args[at + 1]];
    if (!["--client", "--only", "--out", "--compare"].includes(flag)) return { problem: `Unknown option ${flag}.` };
    if (!value || value.startsWith("--")) return { problem: `${flag} needs a value.` };
    if (flag === "--client") {
      wants.clients = value.split(",");
      wants.named = true;
      const unknown = wants.clients.find((name) => !clients.includes(name));
      if (unknown !== undefined) return { problem: `There is no client "${unknown}".` };
    } else {
      wants[flag.slice(2)] = value;
    }
  }
  return wants;
}

/** The screens with that id or in that group. All of them when nothing is named. */
export function choose(list, only) {
  if (!only) return list;
  const word = only.toLowerCase();
  return list.filter(({ id, group }) => id === word || group.toLowerCase() === word);
}

/** The rows of the last runs, with those of this run in place of the same screens. A screen that left the list goes. */
export function mergeRows(old, rows, known) {
  const now = new Set(rows.map(({ id }) => id));
  return [...old.filter(({ id }) => known.has(id) && !now.has(id)), ...rows].sort((a, b) => (a.id < b.id ? -1 : a.id > b.id ? 1 : 0));
}

const files = (row) => [row.file, ...(row.full ?? [])].filter(Boolean);

/** The pictures, as `<client>/<file>`, that are not the same in the other folder, or are not there. */
export function changedFiles(out, before, taken) {
  const changed = new Set();
  for (const [client, rows] of Object.entries(taken)) {
    for (const file of rows.flatMap(files)) {
      const other = join(before, client, file);
      if (!existsSync(other) || !samePicture(readFileSync(join(out, client, file)), readFileSync(other))) changed.add(`${client}/${file}`);
    }
  }
  return changed;
}

const text = (words) => String(words).replace(/[&<>"]/g, (sign) => ({ "&": "&amp;", "<": "&lt;", ">": "&gt;", '"': "&quot;" })[sign]);
const anchor = (group) => group.toLowerCase().replace(/[^a-z0-9]+/g, "-");

/** From the page to a picture. A folder on another drive has no relative path. */
function address(from, dir, client, file) {
  const path = relative(from, join(dir, client, file));
  if (isAbsolute(path)) return pathToFileURL(path).href;
  return path.split(/[\\/]/).map(encodeURIComponent).join("/");
}

/** The page. It works from disk, and each picture opens whole on a click. */
export function page({ list, taken, earlier, out, before, changed }) {
  const clients = Object.keys(taken);
  const picture = (dir, client, file, words) => {
    const src = address(out, dir, client, file);
    return `<a href="${text(src)}" target="_blank"><img loading="lazy" src="${text(src)}" alt="${text(words)}"></a>`;
  };
  const cell = (screen, client) => {
    const has = screen.clients[client];
    if (has !== true) return `<td class="none">${text(has)}</td>`;
    const rows = taken[client].filter(({ id }) => id === screen.id);
    if (rows.length === 0) return `<td class="none">no picture yet</td>`;
    const old = new Set(earlier?.[client].flatMap(files));
    const shown = rows.map((row) => {
      const why = row.ok ? "" : `<p class="bad">${text(row.size)} failed: ${text(row.why)}</p>`;
      return why + files(row).map((file) => {
        const differs = changed.has(`${client}/${file}`);
        const was = before && differs ? (old.has(file) ? picture(before, client, file, `${file}, before`) : "<em>new</em>") : "";
        const mark = differs ? ` <b class="changed">changed</b>` : "";
        return `<figure${file === row.file ? "" : ` class="full"`}><figcaption>${text(file)}${mark}</figcaption><div>${was}${picture(out, client, file, file)}</div></figure>`;
      }).join("");
    });
    return `<td>${shown.join("")}</td>`;
  };
  const touched = (screen) =>
    clients.some((client) => taken[client].some((row) => row.id === screen.id && files(row).some((file) => changed.has(`${client}/${file}`))));
  const groups = [...new Set(list.map(({ group }) => group))];
  const head = `<tr><th>Screen</th>${clients.map((client) => `<th>${text(client)}</th>`).join("")}</tr>`;
  const sections = groups.map((group) => {
    const rows = list.filter((screen) => screen.group === group).map((screen) =>
      `<tr id="${text(screen.id)}"${touched(screen) ? ` class="touched"` : ""}><th><code>${text(screen.id)}</code><p>${text(screen.title)}</p></th>${clients.map((client) => cell(screen, client)).join("")}</tr>`);
    return `<h2 id="${anchor(group)}">${text(group)}</h2>\n<table>${head}\n${rows.join("\n")}\n</table>`;
  });
  const marked = list.filter(touched).map(({ id }) => `<a href="#${text(id)}">${text(id)}</a>`);
  return `<!doctype html>
<html lang="en">
<meta charset="utf-8">
<title>Screens</title>
<style>
body { margin: 0; background: #22252b; color: #e8e8ea; font: 14px/1.4 system-ui, sans-serif; }
nav { position: sticky; top: 0; z-index: 1; padding: 8px 12px; background: #15171b; display: flex; flex-wrap: wrap; gap: 4px 14px; }
a { color: #9cc4ff; }
h2, main > p { margin: 24px 12px 6px; scroll-margin-top: 90px; }
table { width: 100%; border-collapse: collapse; table-layout: fixed; }
th, td { border: 1px solid #3a3e47; padding: 8px; vertical-align: top; text-align: left; }
th:first-child { width: 170px; overflow-wrap: anywhere; }
tr { scroll-margin-top: 90px; }
th p { margin: 4px 0 0; font-weight: normal; }
figure { margin: 0 0 10px; }
figure div { display: flex; gap: 6px; align-items: flex-start; }
figure a { flex: 1 1 0; min-width: 0; }
figure img { display: block; width: 100%; }
figure.full img { height: 240px; object-fit: cover; object-position: top; }
figcaption, .none { color: #a0a4ad; font-size: 12px; }
.changed { color: #ffd24a; } .bad { color: #ff8f8f; } .touched > th:first-child { box-shadow: inset 4px 0 #ffd24a; }
</style>
<nav>${groups.map((group) => `<a href="#${anchor(group)}">${text(group)}</a>`).join("")}</nav>
<main>
${before ? `<p>${changed.size} pictures differ. The left one of two is from before. ${marked.join(", ")}</p>` : ""}
${sections.join("\n")}
</main>
</html>
`;
}
