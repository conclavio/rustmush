import { existsSync, readFileSync } from "node:fs";
import { resolve } from "node:path";
import ts from "typescript";
import { describe, expect, it } from "vitest";

import { TRADE_HELP_PAGES } from "./tradeHelp";

/** The exported functions of a source that take arguments and use none of them. */
function ignoresItsArguments(source: string): string[] {
  const file = ts.createSourceFile("source.ts", source, ts.ScriptTarget.Latest, true);
  const ignoring: string[] = [];
  for (const fn of file.statements) {
    if (!ts.isFunctionDeclaration(fn) || !fn.name || !fn.body || fn.parameters.length === 0) continue;
    const params = new Set<string>();
    const names = (n: ts.Node): void => {
      if (ts.isIdentifier(n)) params.add(n.text);
      else if (ts.isObjectBindingPattern(n) || ts.isArrayBindingPattern(n)) {
        for (const e of n.elements) if (ts.isBindingElement(e)) names(e.name);
      }
    };
    for (const p of fn.parameters) names(p.name);
    const reads = (n: ts.Node): boolean => {
      if (ts.isIdentifier(n) && params.has(n.text)) {
        const isName =
          (ts.isPropertyAssignment(n.parent) || ts.isPropertyAccessExpression(n.parent)) && n.parent.name === n;
        if (!isName) return true;
      }
      return ts.forEachChild(n, reads) ?? false;
    };
    if (!reads(fn.body)) ignoring.push(fn.name.text);
  }
  return ignoring;
}

describe("rules text lives in the help pages (Q-53-3)", () => {
  it("has a page in docs/help for every tab's help link", () => {
    for (const page of Object.values(TRADE_HELP_PAGES)) {
      expect(existsSync(resolve(process.cwd(), "../docs/help", `${page}.md`)), page).toBe(true);
    }
  });

  it("sees a builder that only returns fixed text", () => {
    const card = "export function buildCard(_trade: Trade | null) { return { _trade: 1, note: 'A rule.' }; }";
    const planner = "export function buildPlan({ trade }: { trade: Trade }) { return { note: trade.venueId }; }";
    expect(ignoresItsArguments(card + planner)).toEqual(["buildCard"]);
  });

  it.each(["economy.ts", "economyLines.ts"])("has no builder in %s that ignores all its arguments", (name) => {
    const source = readFileSync(resolve(process.cwd(), "src/lib/tacsim", name), "utf8");
    expect(ignoresItsArguments(source)).toEqual([]);
  });
});
