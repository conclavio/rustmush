// Holds the pictures of the web client to the list that the three clients share, and their page out of the client.
import { existsSync, readFileSync } from "node:fs";
import { dirname, relative, resolve } from "node:path";

import { expect, it } from "vitest";

import { CAPTURES } from "./captures";

type Screen = { id: string; title: string; group: string; clients: Record<string, true | string> };
const web = resolve(import.meta.dirname, "..");
const LIST = JSON.parse(readFileSync(resolve(web, "../docs/interface/screens.json"), "utf8")) as Screen[];

it("takes a picture of each screen that the list says the web has, and of no other", () => {
  expect(CAPTURES.map(({ id }) => id).sort()).toEqual(LIST.filter(({ clients }) => clients["web"] === true).map(({ id }) => id).sort());
});

it("has an id of its own for each screen, and a reason where a client has none", () => {
  expect(new Set(LIST.map(({ id }) => id)).size).toBe(LIST.length);
  for (const { id, title, group, clients } of LIST) {
    expect(id).toMatch(/^[a-z0-9]+(-[a-z0-9]+)*$/);
    expect(title && group, id).toBeTruthy();
    expect(Object.keys(clients), id).toEqual(["web", "terminal", "unity"]);
    for (const has of Object.values(clients)) expect(has === true || (typeof has === "string" && has.length > 5), id).toBe(true);
    // `part of <id> here` names a screen that the client does have.
    for (const [client, has] of Object.entries(clients)) {
      const other = /^part of (\S+) here$/.exec(String(has))?.[1];
      if (other) expect(LIST.find((one) => one.id === other)?.clients[client], `${id} on ${client}`).toBe(true);
    }
  }
});

/** The files of ours that a file reaches: what it imports, now or on demand. */
function imports(file: string): string[] {
  const code = readFileSync(file, "utf8");
  const names = [...code.matchAll(/(?:\bfrom|\bimport)\s*\(?\s*["']([^"']+)["']/g)].map(([, name]) => name!.replace(/\?.*$/, ""));
  return names.flatMap((name) => {
    const base = name.startsWith("$lib") ? resolve(web, `src/lib${name.slice(4)}`) : name.startsWith(".") ? resolve(dirname(file), name) : null;
    const found = base && [base, `${base}.ts`, `${base}/index.ts`].find((path) => /\.(ts|svelte)$/.test(path) && existsSync(path));
    return found ? [found] : [];
  });
}

it("is not in the production build", () => {
  // The build starts at `index.html` alone, and that at `main.ts`.
  expect(readFileSync(resolve(web, "vite.config.ts"), "utf8")).not.toMatch(/\binput\b/);
  const [, main] = /<script type="module" src="\/([^"]+)"/.exec(readFileSync(resolve(web, "index.html"), "utf8"))!;
  const reached = new Set([resolve(web, main!)]);
  for (const file of reached) for (const next of imports(file)) reached.add(next);
  const names = [...reached].map((file) => relative(web, file).replaceAll("\\", "/"));
  expect(names).toContain("src/components/TacsimPortModals.svelte");
  expect(names.filter((name) => name.startsWith("screens/") || /fixtures\/recorded/.test(name))).toEqual([]);
});
