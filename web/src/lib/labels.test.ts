import { expect, it } from "vitest";

import { labelLines, type MapLabel } from "./labels";

const label = (x: number, y: number, text: string, size = 10): MapLabel => ({ x, y, text, size });

it("moves a name down that would lie over another, and leaves the others where they are", () => {
  expect(labelLines([label(0, 14, "kirkwood"), label(0, 10, "ceres"), label(4, 12, "pallas")])).toEqual([30, 10, 20]);
  expect(labelLines([label(0, 10, "ceres"), label(100, 10, "mars"), label(0, 40, "luna")])).toEqual([10, 10, 40]);
});

it("ends for lines that are no whole numbers", () => {
  expect(labelLines([label(0, 60.1, "phobos"), label(0, 62, "deimos")])[1]).toBeCloseTo(70.1);
  expect(labelLines([label(0, 32, "deimos")], [label(0, 31.148757313210442, "6 min")])[0]).toBeCloseTo(41.148757);
  for (let at = 0; at < 2000; at += 1) {
    const y = (at * 600) / 1999;
    expect(labelLines([label(0, y, "phobos"), label(0, y + 0.7, "deimos"), label(0, y + 1.3, "mars")])[2]).toBeCloseTo(y + 20);
  }
});

it("goes round a name that stays", () => {
  expect(labelLines([label(0, 12, "ceres")], [label(5, 10, "6 min")])).toEqual([20]);
});
