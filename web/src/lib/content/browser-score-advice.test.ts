// A browser score is advice: it shows no letter, and it never says that content is ready. Only the
// server's Check says that (Q-53-20 of doc 53). This test reads the studio's own sources, so that no
// panel, summary or copied report brings a letter or a "ready" back. The Unity twin of this test is
// TacSimBrowserScoreAdviceTests.cs.
import { readdirSync, readFileSync } from "node:fs";
import path from "node:path";
import { describe, expect, it } from "vitest";

const CONTENT = __dirname;
const COMPONENTS = path.resolve(__dirname, "../../components");

/** The studio: every model in this folder, and every component that uses one. */
function studioSources(): Array<{ name: string; text: string }> {
  const models = readdirSync(CONTENT)
    .filter((f) => f.endsWith(".ts") && !f.endsWith(".test.ts"))
    .map((f) => path.join(CONTENT, f));
  const components = readdirSync(COMPONENTS)
    .filter((f) => f.endsWith(".svelte"))
    .map((f) => path.join(COMPONENTS, f))
    .filter((p) => readFileSync(p, "utf8").includes("lib/content/"));
  return [...models, ...components].map((p) => ({
    name: path.basename(p),
    text: readFileSync(p, "utf8")
      .replace(/\/\*[\s\S]*?\*\/|<!--[\s\S]*?-->/g, " ")
      .replace(/(^|\s)\/\/.*$/gm, "$1"),
  }));
}

const RULES: Array<[why: string, pattern: RegExp]> = [
  ["a letter as the type of a grade", /"[ABCDF]"(?:\s*\|\s*"[ABCDF]"){2,}/],
  ["a letter made from a score", /[<>]=?\s*[\d.]+\)?\s*\?\s*"[ABCDF]"|\breturn "[ABCDF]"/],
  ["a grade letter in the words", /\bGrade:?\s+(?:[ABCDF]\b|\$?\{)/],
  ["a grade in the words", /\{[^{}]*[gG]rade\}/],
  ["a pack that is called ready", /\b(?:release|ship|fleet|PR|publish)[- ]ready\b|\bready for (?:PR|release)\b/i],
  ["a verdict that says ready", /["'`>·(]\s*Ready\s*["'`<·)]|\?\s*"ready"\s*:|\}\s+ready\b/],
];

/** Words and numbers that share the name: the quality of ore in a hold, and three states that are words. */
const NOT_A_LETTER = [
  "{stk.grade}",
  "{cargo.grade}",
  "{conductReport.cargoGrade}",
  "{safetyGrade}",
  "{p.grade}",
  "{dashboard.overallGrade}",
  "{relayFailover.grade}",
];

function shownVerdicts(text: string): string[] {
  const clean = NOT_A_LETTER.reduce((t, word) => t.replaceAll(word, "{}"), text);
  return RULES.flatMap(([why, pattern]) => {
    const hit = pattern.exec(clean);
    return hit ? [`${why}: ${hit[0].replace(/\s+/g, " ")}`] : [];
  });
}

describe("the scores of the studio are advice (Q-53-20)", () => {
  it("shows no grade letter and calls nothing ready", () => {
    const sources = studioSources();
    expect(sources.map((s) => s.name)).toEqual(
      expect.arrayContaining(["pr-readiness.ts", "CatalogStudio.svelte", "WorkspacePrDrawer.svelte"]),
    );
    const found = sources.flatMap((s) => shownVerdicts(s.text).map((hit) => `${s.name}: ${hit}`));
    expect(found).toEqual([]);
  }, 30_000);

  it("knows each shape that a letter or a ready verdict had", () => {
    for (const old of [
      'export type ArenaReadinessGrade = "A" | "B" | "C" | "D" | "F";',
      'if (score >= 90) return "A";',
      'const grade = score >= 90 ? "A" : "B";',
      "`Arena Suite Grade ${grade} (${score}%)`",
      "Hardpoint Readiness (Loadout {loadout.loadoutReadinessGrade} · 74%)",
      "`Arena '${id}' is not release-ready`",
      '{cab.readyForRelease ? "Release Ready" : cab.nextPriorityAction}',
      '{wave.readyToOpen ? "Ready" : "Blocked"}',
      '`| ${row.readyForRelease ? "ready" : "blocked"} |`',
      "`${readyCount}/${total} ready · 0e/0w`",
    ]) {
      expect(shownVerdicts(old), old).not.toEqual([]);
    }
  });
});
