import { expect, it } from "vitest";

import { labelLines, type MapLabel } from "./labels";

const label = (x: number, y: number, text: string, size = 10): MapLabel => ({ x, y, text, size });

it("moves a name down that would lie over another, and leaves the others where they are", () => {
  expect(labelLines([label(0, 14, "kirkwood"), label(0, 10, "ceres"), label(4, 12, "pallas")])).toEqual([30, 10, 20]);
  expect(labelLines([label(0, 10, "ceres"), label(100, 10, "mars"), label(0, 40, "luna")])).toEqual([10, 10, 40]);
});

it("goes round a name that stays", () => {
  expect(labelLines([label(0, 12, "ceres")], [label(5, 10, "6 min")])).toEqual([20]);
});
