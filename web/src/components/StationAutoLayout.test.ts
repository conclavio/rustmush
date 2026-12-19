// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import StationLayoutStudio from "./StationLayoutStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";
import { extractStationBlueprint } from "$lib/content/station-layout-editor";
import { analyzeStationWalkability } from "$lib/content/station-walkability";

describe("StationLayoutStudio Auto-Tidy Deck & Wing Stamp", () => {
  it("resolves overlaps via Auto-Tidy Deck and stamps connected Market Wing", async () => {
    let latestDoc: JsonValue = {
      manifest: { id: "neighborhood.auto_test", version: 1, kind: "neighborhood" },
      entries: {
        "struct.main": {
          kind: "structure",
          def: { name: "Auto Station", floors: [{ index: 0, name: "Main", z_offset_m: 0 }] },
        },
        "room.a": {
          kind: "room",
          def: {
            name: "Room A",
            kind: "indoor",
            short_desc: "A",
            desc: "Riveted steel gallery on the main concourse deck.",
            surface: { floor: ["struct.main", 0] },
            footprint: { rect: [[0, 0], [20, 15]] },
          },
        },
        "room.b": {
          kind: "room",
          def: {
            name: "Room B",
            kind: "indoor",
            short_desc: "B",
            desc: "Adjacent steel vestibule on the main concourse deck.",
            surface: { floor: ["struct.main", 0] },
            footprint: { rect: [[5, 5], [25, 20]] },
          },
        },
      },
    };

    const view = render(StationLayoutStudio, {
      props: {
        documentJson: latestDoc,
        catalog: emptyCatalog(),
        onChange: (next: JsonValue) => {
          latestDoc = next;
          view.rerender({
            documentJson: latestDoc,
            catalog: emptyCatalog(),
            onChange: (n: JsonValue) => {
              latestDoc = n;
            },
          });
        },
      },
    });

    await fireEvent.click(screen.getByRole("button", { name: "Auto-Tidy Deck" }));
    const bp1 = extractStationBlueprint(latestDoc)!;
    expect(analyzeStationWalkability(bp1).overlappingPairs.length).toBe(0);

    await fireEvent.click(screen.getByRole("button", { name: "Stamp Wing" }));
    const bp2 = extractStationBlueprint(latestDoc)!;
    expect(bp2.rooms.length).toBe(5);
    expect(bp2.items.length).toBe(1);
  });
});
