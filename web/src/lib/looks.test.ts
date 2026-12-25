// The looks that the windows share: a token that is used is one that the client has, and a desk in the trade window gets
// the classes of the window. A browser says nothing about either, and draws gray buttons and see-through sheets.
import { readdirSync, readFileSync } from "node:fs";
import { resolve } from "node:path";

import { compile } from "svelte/compiler";
import { expect, it } from "vitest";

import { buildCargoDensityCubeOutOptimizer, buildOuterSystemBodiesAtlas, buildPolityCustomsDutyAdvisor, buildSpaceOrdnanceReadinessAdvisor } from "./tacsim/economy";
import { GOODS } from "./tacsim/reference";

const web = process.cwd();
const COMPONENTS = resolve(web, "src/components");
const read = (path: string): string => readFileSync(path, "utf8");
const names = (text: string, find: RegExp): Set<string> => new Set([...text.matchAll(find)].map(([, name]) => name!));

it("uses no color or font token that the client does not have", () => {
  const theme = names(read(resolve(web, "src/app.css")), /(--[\w-]+)\s*:/g);
  const lost = readdirSync(COMPONENTS, { recursive: true, encoding: "utf8" })
    .filter((file) => file.endsWith(".svelte"))
    .flatMap((file) => {
      const text = read(resolve(COMPONENTS, file));
      const own = names(text, /(--[\w-]+)\s*[:=]/g);
      return [...names(text, /var\((--[\w-]+)\s*\)/g)].filter((name) => !theme.has(name) && !own.has(name)).map((name) => `${file} ${name}`);
    });
  expect(lost).toEqual([]);
});

it("gives the desks in the trade window each class that they take from it", () => {
  const [markup, style] = read(resolve(COMPONENTS, "TacsimPortModals.svelte")).split("<style>") as [string, string];
  const selectors = [...style.matchAll(/^\s*([^{}/*@]+)\{/gm)].map(([, one]) => one!);
  const shared = names(selectors.filter((one) => one.includes(":global(")).join(" "), /\.([a-z][\w-]*)/g);
  const inWindow = names(selectors.join(" "), /\.([a-z][\w-]*)/g);
  // The desks, and what they draw themselves with.
  const desks = new Set<string>();
  const follow = (text: string): void => {
    for (const file of names(text, /import \w+ from "\.\/(\w+\.svelte)"/g)) {
      // A window of its own, with looks of its own.
      if (desks.has(file) || /^Tacsim\w+Modal\.svelte$/.test(file)) continue;
      desks.add(file);
      follow(read(resolve(COMPONENTS, file)));
    }
  };
  follow(markup);
  expect(desks.size).toBeGreaterThan(10);
  const plain = [...desks].flatMap((file) => {
    const [body, own = ""] = read(resolve(COMPONENTS, file)).split("<style>") as [string, string?];
    const used = new Set([...names(body, /class="([^"{]*)/g)].flatMap((all) => all.split(/\s+/)));
    return [...used].filter((name) => inWindow.has(name) && !shared.has(name) && !names(own, /\.([a-z][\w-]*)/g).has(name)).map((name) => `${file} .${name}`);
  });
  expect(plain).toEqual([]);
});

it("keeps what waits, the focus and the help page of the trade window in sight", () => {
  const file = resolve(COMPONENTS, "TacsimPortModals.svelte");
  const css = compile(read(file), { filename: file }).css!.code.replace(/\/\*[^]*?\*\//g, "");
  const rules = [...css.matchAll(/([^{}]+)\{([^{}]*)\}/g)].map(([, selector, body]) => ({ selector: selector!.trim(), body: body! }));
  // The line of a first press is another component's, so the dock's rule must hold for any child.
  expect(rules.find(({ body }) => body.includes("sticky") && body.includes("bottom: -1rem"))?.selector).toMatch(/^\.reply-dock\.svelte-\w+:has\(\*\)$/);
  // A cut corner cuts a frame around the box too, so the frame is inside.
  const classes = (some: typeof rules): Set<string> => names(some.map(({ selector }) => selector).join(" "), /\.((?!svelte-)[a-z][\w-]*)/g);
  const cut = classes(rules.filter(({ body }) => body.includes("clip-path")));
  const inside = classes(rules.filter(({ selector, body }) => selector.includes(":focus-visible") && /outline-offset: -/.test(body)));
  expect(cut.size).toBeGreaterThan(4);
  expect([...cut].filter((name) => !inside.has(name))).toEqual([]);
  // The help page is dark in each theme, so no color of its words goes by the theme.
  expect(rules.filter(({ selector, body }) => selector.includes(".help-text") && /(^|[\s;])color: var\(/.test(body))).toEqual([]);
}, 60_000);

const components = (): { file: string; body: string; style: string }[] =>
  readdirSync(COMPONENTS, { recursive: true, encoding: "utf8" })
    .filter((file) => file.endsWith(".svelte"))
    .map((file) => {
      const [body, style = ""] = read(resolve(COMPONENTS, file)).split("<style>") as [string, string?];
      return { file, body, style: style.replace(/\/\*[^]*?\*\//g, "") };
    });

it("asks for an ellipsis only where a browser draws one", () => {
  // The words of a flex box are cut at its edge without a mark.
  const cut = components().flatMap(({ file, style }) =>
    [...style.matchAll(/([^{}]+)\{([^{}]*)\}/g)]
      .filter(([, , rule]) => rule!.includes("text-overflow: ellipsis") && /display: (inline-)?flex/.test(rule!))
      .map(([, selector]) => `${file} ${selector!.trim()}`),
  );
  expect(cut).toEqual([]);
});

it("names no decision and no paragraph of the development plan on the screen", () => {
  // The findings of the studio's audits are printed as they stand.
  const audits = readdirSync(resolve(web, "src/lib/content"))
    .filter((file) => file.endsWith(".ts") && !file.endsWith(".test.ts"))
    .map((file) => ({ file, body: read(resolve(web, "src/lib/content", file)) }));
  const named = [...components(), ...audits].flatMap(({ file, body }) =>
    body
      .replace(/<!--[^]*?-->|\/\*[^]*?\*\/|(^|[^:"'`])\/\/.*$/gm, "")
      .split("\n")
      .filter((line) => /\b[DQB]-\d+|§\s?\d|\bDoc \d+/.test(line))
      .map((line) => `${file} ${line.trim()}`),
  );
  expect(named).toEqual([]);
});

it("names a good in the trade window by its name, and by its id only in a command or a key", () => {
  const { body } = components().find(({ file }) => file === "TacsimPortModals.svelte")!;
  // `Restock provisions` and `Restock propellant` are the words of the gauges beside them, and of the other screens.
  const shown = body.match(/(?<![$=])\{[\w.!?]*(?:goodId|(?:good|ore|commodity)Slug)\b(?!\.replace| ===)[^}(]*\}/gi) ?? [];
  expect(shown.filter((one) => !/restockNeed\./i.test(one))).toEqual([]);
});

it("names a good by its name in the sentences of the trade desks too", () => {
  const ids = Object.keys(GOODS).filter((id) => /[_.]/.test(id));
  const id = new RegExp(`(?<!\\w)(${ids.join("|").replaceAll(".", "\\.")})(?!\\w)`);
  const code = read(resolve(web, "src/lib/tacsim/economy.ts")).replace(/^\s*(\/\/|\/?\*).*$/gm, "");
  const lines = [...code.matchAll(/`[^`]*`|"[^"\n]*"/g)].map(([one]) => one.slice(1, -1).replace(/\$\{[^}]*\}/g, ""));
  // A line that starts with a plus sign is a command, which takes the id.
  const raw = lines.filter((line) => line.includes(" ") && !line.startsWith("+") && id.test(line));
  expect(lines.length).toBeGreaterThan(1_000);
  expect(raw).toEqual([]);

  const hold = { cargoKg: 0, cargoMaxKg: 100_000, cargoL: 0, cargoMaxL: 120_000 };
  for (const hull of ["dray", "corvette", "raider_heavy", "halcyon"]) {
    const { advisoryNote, screenAdvisory } = buildSpaceOrdnanceReadinessAdvisor({ hullUnit: `tacsim.unit.${hull}` });
    expect(advisoryNote).not.toMatch(id);
    expect(advisoryNote).toContain(hull === "dray" ? "decoy canister, crated" : "space torpedoes, canistered (");
    // The sentence about the screen has the word `torpedo`, which is an id too, and keeps it in the window.
    expect(advisoryNote.endsWith(screenAdvisory)).toBe(true);
    if (hull !== "dray") expect(screenAdvisory).toContain("a lone 2-torpedo salvo");
  }
  const { body } = components().find(({ file }) => file === "TacsimPortModals.svelte")!;
  expect(body).toContain("{liveSpaceOrdnanceReadiness.advisoryNote}");
  // A button says what it is for in parentheses: a recipe, a port, a site or a cluster, by its name.
  expect(body.match(/\(\{[\w.?!]*\.(?:recipeId|worksRecipeId|portId|buyPortId|sellPortId|clusterId|portWord)\b[^{}(\n]*\}\)/g) ?? []).toEqual([]);
  // What a desk says of the best recipe has the name of the recipe.
  expect(code.match(/statusLabel(?::| =) `.*[iI]d\}.*/g) ?? []).toEqual([]);
  expect(buildOuterSystemBodiesAtlas({}).advisoryNote).not.toMatch(id);
  const customs = buildPolityCustomsDutyAdvisor({ stowage: { ...hold, cargoLines: [{ good: "strategic_ore", qty: 2 }] } });
  expect(customs.advisoryNote).toContain("2t of strategic ore, run-of-mine on board/locker");
  expect(buildCargoDensityCubeOutOptimizer({ stowage: hold }).advisoryNote).toContain("52t of yard fittings, crated or 47t of instrument boards, crated.");
});

it("lets the column of the scene and the pane of the studio scroll, and presses nothing in them flat", () => {
  const styles = new Map(components().map(({ file, style }) => [file, style]));
  for (const [file, pane] of [["SceneScreen.svelte", ".column"], ["ContentStudio.svelte", ".editor-pane"]] as const) {
    const rule = (selector: string): string => styles.get(file)!.split(`  ${selector} {`)[1]?.split("}")[0] ?? "";
    expect(rule(pane), file).toContain("overflow-y: auto");
    expect(rule(`${pane} > :global(*)`), file).toContain("flex-shrink: 0");
  }
});
