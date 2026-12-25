// How the cells of the terminal client become a page: each run at its place, with the colors of a terminal.
import { expect, it } from "vitest";

// @ts-expect-error: a script without types.
import { page } from "./terminal.mjs";

const font = { wide: 0.5, high: 1.16 };
const drawn = (screen: object): string => page({ width: 3, height: 2, cursor: null, picture: null, ...screen }, font).html;
/** The style of what has these words. */
const of = (html: string, words: string): string => new RegExp(`<b style="([^"]*)">${words}</b>`).exec(html)![1]!;

it("puts each run at its cell, and rounds a line down so that the lines of a box touch", () => {
  const rows = [[[0, "┌", "Reset", "Reset", ""]], [[0, "│", "Reset", "Reset", ""], [1, "ab", "Yellow", "Reset", "b"]]];
  const { html, viewport } = page({ width: 3, height: 2, rows, cursor: [2, 1], picture: null }, font);
  // Letters of 20 pixels, in a font that is 23.2 high at that size.
  expect(viewport).toEqual({ width: 30, height: 46 });
  expect(of(html, "│")).toContain("left:0px;top:23px");
  expect(of(html, "ab")).toBe("left:10px;top:23px;color:#c19c00;font-weight:700");
  expect(html).toContain("left:20px;top:23px;width:2px");
});

it("has the colors of a terminal: its names, the 256, whole ones, and what is reversed or dim", () => {
  const rows = [[
    [0, "a", "Red", "Reset", "r"], [1, "b", "196", "3", ""], [2, "c", "#010203", "Reset", "d"],
  ], [[0, "&<", "240", "Reset", ""]]];
  const html = drawn({ rows });
  // Reversed, the letter has the color of the paper, and stands on that of the letter.
  expect(of(html, "a")).toContain("color:#0c0c0c");
  expect(html).toContain("width:10px;background:#c50f1f");
  expect(of(html, "b")).toContain("color:rgb(255,0,0)");
  expect(html).toContain("width:10px;background:#c19c00");
  expect(of(html, "c")).toContain("color-mix(in srgb, #010203 60%, #0c0c0c)");
  expect(of(html, "&amp;&lt;")).toContain("color:rgb(88,88,88)");
});

it("says where pixel graphics lie, which the cells do not hold", () => {
  expect(drawn({ rows: [[], []] })).not.toContain("pixel graphics");
  expect(drawn({ rows: [[], []], picture: [0, 1, 3, 1] })).toContain("left:0px;top:23px;width:30px;height:23px");
});
