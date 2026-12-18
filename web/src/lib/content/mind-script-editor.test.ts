import { describe, expect, it } from "vitest";
import { analyzeMindScript, buildMindStarterTemplate } from "./mind-script-editor";

describe("mind-script-editor", () => {
  it("analyzes Rhai mind scripts for think entry, host APIs, trace tags, and Class I/II/III op headroom", () => {
    const src = buildMindStarterTemplate("escort");
    const analysis = analyzeMindScript(src);
    expect(analysis.hasThinkFn).toBe(true);
    expect(analysis.apiCalls).toContain("lock");
    expect(analysis.apiCalls).toContain("fire");
    expect(analysis.apiCalls).toContain("space_mount");
    expect(analysis.traceTags).toContain("escort_engage");
    expect(analysis.recommendedClass).toBe("I");
    expect(analysis.warnings).toEqual([]);
  });

  it("flags missing think function and unbounded loops", () => {
    const bad = "loop { let x = 1; }";
    const analysis = analyzeMindScript(bad);
    expect(analysis.hasThinkFn).toBe(false);
    expect(analysis.warnings.some((w) => w.includes("think"))).toBe(true);
    expect(analysis.warnings.some((w) => w.includes("loop"))).toBe(true);
  });
});
