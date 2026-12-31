import { expect, it } from "vitest";

import { withGoodNames } from "./reference";

it("gives the goods of a recipe their names, and leaves a word that is no good", () => {
  expect(withGoodNames("5 metals + 1 carbon_ore → 1 dray hull")).toBe("5 metal concentrate + 1 carbon ore, run-of-mine → 1 dray hull");
});
