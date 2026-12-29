import { expect, it } from "vitest";

import { roomDesks } from "./shops";

it("gives each shop of a room a desk beside that of the room's service", () => {
  const desks = (entryId: string, name: string) => roomDesks("neighborhood.ceres_freeport", { entryId, name }).map((desk) => desk.deskKey);
  expect(desks("room.c07_exchange", "Exchange Hall")).toEqual(["ui:open_shop:metals", "ui:open_shop:ice"]);
  expect(desks("room.c14_dockmaster", "Dockmaster's Office")).toEqual(["ui:open_sailing", "ui:open_shop:arms"]);
  expect(desks("room.c05_registry", "Registry")).toEqual(["ui:open_coop", "ui:open_shop:assay"]);
  // A counter in a room that had no desk before.
  expect(desks("room.p11_service", "Service Counter")).toEqual(["ui:open_shop:parts", "ui:open_shop:rounds"]);
  expect(desks("room.c03_arrivals", "Port Watch Arrivals")).toEqual([]);
});

it("does not name the keeper at a desk, for a kept world may not have that person", () => {
  const [, arms] = roomDesks("neighborhood.ceres_freeport", { entryId: "room.c14_dockmaster", name: "Dockmaster's Office" });
  expect(`${arms!.title} ${arms!.subtitle}`).not.toContain("Ines");
});
