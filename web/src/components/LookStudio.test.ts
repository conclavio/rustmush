// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import LookStudio from "./LookStudio.svelte";
import { emptyCatalog } from "$lib/content/store";

const TANK_LOOK = {
  units: ["tacsim.unit.line_tank"],
  label: "Tracked tank",
  short: "TK",
  model: "mc.st.tank_lvl2",
  size_cm: [700, 250],
  weapons: { cannon: "105" },
  doll: {
    view: "top",
    rows: ["..FF..", ".LHHHR", "..BB.."],
    legend: {
      F: { section: "hull", facet: "front" },
      B: { section: "hull", facet: "rear" },
      L: { section: "hull", facet: "left" },
      R: { section: "hull", facet: "right" },
      H: { section: "hull" },
    },
  },
};

describe("LookStudio", () => {
  it("renders paper-doll grid painter, paints with mirror symmetry, and binds baked models", async () => {
    const catalog = emptyCatalog();
    catalog.models = [
      {
        id: "mc.st.tank_lvl2",
        size_cm: [700, 250],
        asset_pack: "Tanks",
        bytes: 1_152_240,
        has_sheet: true,
      },
      {
        id: "mc.st.tank_laser",
        size_cm: [720, 260],
        asset_pack: "Tanks",
        bytes: 1_166_990,
        has_sheet: true,
      },
    ];
    catalog.units = [
      {
        pack_id: "tacsim.pack.line_tank",
        repo_path: "units/line_tank.json",
        unit_id: "tacsim.unit.line_tank",
        label: "Line tank",
        class: "armour",
        is_ship: false,
        total_armor: 2320,
        total_internals: 670,
        section_count: 5,
        weapon_count: 2,
        interior_room_count: 0,
        dry_mass_t: 45,
      },
    ];

    const onChange = vi.fn();
    const { getByLabelText, getAllByRole, getByText } = render(LookStudio, {
      documentJson: TANK_LOOK,
      catalog,
      onChange,
    });

    expect(getByText("Look Valid")).toBeTruthy();
    const grid = getByLabelText("Damage paper-doll cell grid");
    const cells = grid.querySelectorAll("button.doll-cell");
    expect(cells.length).toBe(18);

    // Paint cell (0,0) with active brush 'F' (Mirror X enabled by default)
    await fireEvent.mouseDown(cells[0]!);
    expect(onChange).toHaveBeenCalled();
    const latestDoc = onChange.mock.calls[0]![0] as { doll: { rows: string[] } };
    expect(latestDoc.doll.rows[0]).toBe("F.FF.F");

    // Click Bind + Size on second model
    const bindSizeBtns = getAllByRole("button", { name: "Bind + Size" });
    await fireEvent.click(bindSizeBtns[1]!);
    const modelDoc = onChange.mock.calls[1]![0] as { model: string; size_cm: number[] };
    expect(modelDoc.model).toBe("mc.st.tank_laser");
    expect(modelDoc.size_cm).toEqual([720, 260]);
  });
});
