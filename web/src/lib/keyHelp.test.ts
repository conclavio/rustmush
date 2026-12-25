import { readdirSync, readFileSync, statSync } from "node:fs";
import { join, relative, resolve } from "node:path";
import { describe, expect, it } from "vitest";

import { KEY_HELP, type KeyGroupId } from "./keyHelp";
import { BUILTIN_SCREENS, CHART_SCREEN, MARKET_SCREEN, QUARRY_SCREEN, UNIT_SCREEN } from "./stores/screens.svelte";

const SRC = resolve(process.cwd(), "src");
const read = (file: string): string => readFileSync(join(SRC, file), "utf8");

/** Where a file takes keys, and the groups of the help that show them. */
const TAKES: Readonly<Record<string, readonly KeyGroupId[]>> = {
  "components/CockpitScreen.svelte": ["picture"],
  "components/ComposeModal.svelte": ["window"],
  "components/Composer.svelte": ["box"],
  "components/Game.svelte": ["everywhere", "window"],
  "components/GenericView.svelte": ["window"],
  "components/GuideView.svelte": ["window"],
  "components/InputBar.svelte": ["box"],
  "components/LazyPanel.svelte": ["window"],
  "components/MarketForm.svelte": ["window"],
  "components/QuarryScreen.svelte": ["window"],
  "components/QuestDialogModal.svelte": ["window"],
  "components/ReplayScreen.svelte": ["replay"],
  "components/SecondPressAsk.svelte": ["window"],
  "components/RequestModal.svelte": ["window"],
  "components/TacsimMinimap.svelte": ["window"],
  "components/TacsimPortModals.svelte": ["window"],
  "components/TacsimSceneDeck.svelte": ["bridge", "docking", "walking", "window"],
  "lib/keys.ts": ["everywhere"],
  "lib/picture.ts": ["picture", "bridge", "docking"],
  "lib/tacsim/space-fire.ts": ["bridge"],
  "lib/tacsim/stage3d.ts": ["walking"],
};
/** The Content Studio has keys and a help of its own. */
const STUDIO = /Studio|^SpriteSheetEditor|^WorkspacePr|^GlobalSearch|^PackDependency/;

const KEY =
  /^(.|Enter|Escape|Tab|Backspace|Delete|Insert|Spacebar|Home|End|Page(Up|Down)|Arrow(Up|Down|Left|Right)|[Ff]\d{1,2}|Key[A-Z]|Digit\d|Shift(Left|Right))$/;

/** The functions that take the name of a key. */
const TABLES: Readonly<Record<string, readonly string[]>> = {
  "lib/picture.ts": ["pictureKey", "spacePictureKey"],
  "lib/tacsim/space-fire.ts": ["resolveSpaceBridgeHotkey"],
  "lib/keys.ts": ["navIntent", "bareIntent"],
};

/** The body of `function name`, up to the line that ends it. */
function body(source: string, name: string): string {
  const at = source.indexOf(`function ${name}(`);
  expect(at, name).toBeGreaterThan(-1);
  return source.slice(at, source.indexOf("\n}\n", at));
}

/** The keys that a source compares with: `ev.key === "x"`, and the cases of the functions that take a key. */
function keysIn(file: string): string[] {
  const source = read(file).replaceAll("\r\n", "\n");
  const found = [...source.matchAll(/\.(?:key|code)(?:\.toLowerCase\(\))? [!=]== "([^"]+)"/g)].map(([, key]) => key!);
  for (const name of TABLES[file] ?? []) {
    const cases = body(source, name).matchAll(/case "([^"]+)":|\bkey(?:\.toLowerCase\(\))? === "([^"]+)"/g);
    for (const [, one, two] of cases) found.push((one ?? two)!);
  }
  return found.filter((key) => KEY.test(key));
}

/** The name of a key as the help has it. */
function named(key: string): string {
  if (key === "Spacebar") return " ";
  if (/^Shift./.test(key)) return "Shift";
  if (/^Key[A-Z]$/.test(key)) return key.slice(3).toLowerCase();
  return /^f\d+$/.test(key) ? key.toUpperCase() : key;
}

const helpOf = (groups: readonly KeyGroupId[]): Set<string> =>
  new Set(groups.flatMap((id) => KEY_HELP[id].rows.flatMap((row): readonly string[] => row.keys)));

function sources(dir = SRC): string[] {
  return readdirSync(dir).flatMap((name) => {
    const path = join(dir, name);
    if (statSync(path).isDirectory()) return ["fixtures", "designer", "content", "proto"].includes(name) ? [] : sources(path);
    if (!/\.(svelte|ts)$/.test(name) || name.endsWith(".test.ts") || STUDIO.test(name)) return [];
    return [relative(SRC, path).replaceAll("\\", "/")];
  });
}

describe("the key table", () => {
  it("has every key that the client takes", () => {
    const missing: string[] = [];
    for (const file of sources()) {
      const keys = keysIn(file);
      if (keys.length === 0) continue;
      const groups = TAKES[file];
      if (!groups) {
        missing.push(`${file} takes ${keys.join(" ")}: name its group here`);
        continue;
      }
      const help = helpOf(groups);
      for (const key of keys) if (!help.has(named(key))) missing.push(`${file}: ${key}`);
    }
    expect(missing).toEqual([]);
    expect(Object.keys(TAKES).filter((file) => keysIn(file).length === 0)).toEqual([]);
  });

  it("has the keys of the bridge, as all three clients have them", () => {
    const table = JSON.parse(read("lib/fixtures/space/bridge_keys.json")) as Record<"orders" | "view" | "docking", { keys: string[] }[]>;
    const event = (key: string): string =>
      key === "Space" ? " " : /^(Up|Down|Left|Right)$/.test(key) ? `Arrow${key}` : key.replace("Shift+", "");
    const parts = [
      ["orders", "bridge"],
      ["view", "bridge"],
      ["docking", "docking"],
    ] as const;
    for (const [rows, group] of parts) {
      const help = helpOf([group]);
      for (const { keys } of table[rows]) for (const key of keys) expect(help.has(event(key)), `${group}: ${key}`).toBe(true);
    }
  });

  it("says something of every key of a screen", () => {
    const screens = [...BUILTIN_SCREENS, CHART_SCREEN.def, MARKET_SCREEN.def, QUARRY_SCREEN.def, UNIT_SCREEN.def];
    for (const def of screens) {
      for (const { key, label } of [...def.keys, ...(def.altKeys ?? [])]) expect(label, `${def.id} ${key}`).not.toBe("");
    }
  });
});
