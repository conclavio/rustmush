// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import ShipUnitStudio from "./ShipUnitStudio.svelte";
import { emptyCatalog } from "$lib/content/store";

const UNIT_DOC = {
  manifest: { id: "tacsim.pack.line_tank", version: 1, kind: "rules_definition", digest: "0".repeat(64) },
  entries: {
    "tacsim.unit.line_tank": {
      kind: "unit",
      def: {
        label: "Line Tank",
        class: "armour",
        sections: [{ id: "hull", internals: 400, facets: [{ id: "front", armor: 1000 }] }],
        components: [{ id: "cannon", section: "hull", role: { kind: "weapon", weapon: "tacsim.weapon.cannon_105" } }],
      },
    },
  },
};

describe("ShipUnitStudio Fleet Balance Tab", () => {
  it("switches to Fleet Balance tab and renders scatter plot and fleet comparison table", async () => {
    const cat = emptyCatalog();
    cat.units = [
      {
        pack_id: "tacsim.pack.heavy_mk1",
        repo_path: "units/heavy_mk1.json",
        unit_id: "tacsim.unit.heavy_mk1",
        label: "Heavy Tank",
        class: "armour",
        is_ship: false,
        total_armor: 1400,
        total_internals: 500,
        section_count: 5,
        weapon_count: 2,
        interior_room_count: 0,
        dry_mass_t: 65,
      },
    ];
    const { getByRole, getByLabelText, getByText } = render(ShipUnitStudio, {
      documentJson: UNIT_DOC,
      catalog: cat,
      onChange: vi.fn(),
    });

    await fireEvent.click(getByRole("button", { name: /Fleet Balance/ }));
    expect(getByLabelText("Fleet balance scatter plot")).toBeTruthy();
    expect(getByText("Heavy Tank")).toBeTruthy();
    expect(getByText(/Class Percentile:/)).toBeTruthy();
  });
});
