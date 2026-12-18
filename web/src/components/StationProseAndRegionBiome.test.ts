// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import StationLayoutStudio from "./StationLayoutStudio.svelte";
import CorridorStudio from "./CorridorStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";

describe("Station Theme Prose Linter & Region Biome Studio", () => {
  it("flags banned theme terms inside StationLayoutStudio and lets designer jump to offending room", async () => {
    const stationDoc: JsonValue = {
      manifest: { id: "neighborhood.test_station", version: 1, kind: "neighborhood" },
      entries: {
        "struct.main": {
          kind: "structure",
          def: { name: "Test Station", floors: [{ index: 0, name: "Main", z_offset_m: 0 }] },
        },
        "room.bad": {
          kind: "room",
          def: {
            name: "Gantry Hall",
            kind: "indoor",
            short_desc: "Bulkhead passage",
            desc: "You see a warp freighter moored at the berth.",
            surface: { floor: ["struct.main", 0] },
            footprint: [[0, 0], [20, 0], [20, 15], [0, 15]],
          },
        },
      },
    };

    render(StationLayoutStudio, {
      props: {
        documentJson: stationDoc,
        catalog: emptyCatalog(),
        onChange: () => {},
      },
    });

    const proseBtn = screen.getByRole("button", { name: /Prose \d+%/i });
    await fireEvent.click(proseBtn);
    expect(screen.getByLabelText("Station theme prose linter")).toBeTruthy();
    expect(screen.getByText(/banned theme term "warp"/i)).toBeTruthy();
  });

  it("renders RegionBiomePanel for Sol region in CorridorStudio and tests sample prose live", async () => {
    const regionDoc: JsonValue = {
      manifest: { id: "region.ceres_freeport", version: 1, kind: "region" },
      entries: {
        "region.ceres_freeport": {
          kind: "region",
          def: {
            name: "Ceres",
            kind: "surface",
            body: "ceres",
            extent: [[0, 0], [400, 400]],
            datum_m: 0,
            ground_resolution_cm: 1000,
            background: { surface: "regolith", relief_cm: 20, relief_period_cm: 1000, seed: 2350 },
            theme: { name: "TacSim 2350", banned: ["warp", "hyperspace"], desc_length: "medium", pov_rules: "Present tense" },
          },
        },
      },
    };

    render(CorridorStudio, {
      props: {
        documentJson: regionDoc,
        catalog: emptyCatalog(),
        onChange: () => {},
      },
    });

    expect(screen.getByLabelText("Region biome terrain profile")).toBeTruthy();
    const sandbox = screen.getByPlaceholderText(/Type sample room prose/i);
    await fireEvent.input(sandbox, { target: { value: "A ship jumps through hyperspace." } });
    expect(screen.getByText(/Banned term\(s\) matched: hyperspace/i)).toBeTruthy();
  });
});
