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

  it("supports paper-doll Eyedropper, mirror-aware Flood Fill, Shift, and Flip H", async () => {
    const catalog = emptyCatalog();
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByLabelText, getByRole, getByTitle } = render(LookStudio, {
      documentJson: TANK_LOOK,
      catalog,
      onChange,
      onStatus,
    });

    const cells = getByLabelText("Damage paper-doll cell grid").querySelectorAll("button.doll-cell");
    // Eyedropper picks 'H' from row 1 col 2 (index 8 in 6x3 grid)
    await fireEvent.click(getByRole("button", { name: "Eyedropper" }));
    await fireEvent.mouseDown(cells[8]!);
    expect(onStatus).toHaveBeenCalledWith("Sampled paper-doll glyph 'H' at (2, 1).");
    expect(onChange).toHaveBeenCalledTimes(0);

    // Flood fill top-left '.' (index 0) with sampled 'H' (Mirror X enabled by default fills both top corners)
    await fireEvent.click(getByRole("button", { name: "Fill" }));
    await fireEvent.mouseDown(cells[0]!);
    expect(onChange).toHaveBeenCalledTimes(1);
    const filledDoc = onChange.mock.calls[0]![0] as { doll: { rows: string[] } };
    expect(filledDoc.doll.rows[0]).toBe("HHFFHH");
    expect(filledDoc.doll.rows[1]).toBe("HLHHHR");

    // Shift right 1 cell and Flip H
    await fireEvent.click(getByTitle("Shift doll right 1 cell"));
    const shiftedDoc = onChange.mock.calls[1]![0] as { doll: { rows: string[] } };
    expect(shiftedDoc.doll.rows[0]).toBe("...FF.");

    await fireEvent.click(getByRole("button", { name: "Flip H" }));
    const flippedDoc = onChange.mock.calls[2]![0] as { doll: { rows: string[] } };
    expect(flippedDoc.doll.rows[1]).toBe("RHHHL.");
  });

  it("detaches baked models with Clear Model and auto-fits paper-doll to bound catalog unit sections", async () => {
    const catalog = emptyCatalog();
    catalog.units = [
      {
        pack_id: "tacsim.pack.strider",
        repo_path: "units/strider.json",
        unit_id: "tacsim.unit.line_tank",
        label: "Strider Walker",
        class: "walker",
        is_ship: false,
        total_armor: 900,
        total_internals: 300,
        section_count: 6,
        sections: ["head", "torso", "left_arm", "right_arm", "left_leg", "right_leg"],
        weapon_count: 2,
        interior_room_count: 0,
        dry_mass_t: 45,
      },
    ];
    let currentDoc: Record<string, unknown> = TANK_LOOK;
    const onChange = vi.fn((next: unknown) => {
      currentDoc = next as Record<string, unknown>;
    });
    const { getByRole, rerender } = render(LookStudio, {
      documentJson: currentDoc as typeof TANK_LOOK,
      catalog,
      onChange,
    });

    await fireEvent.click(getByRole("button", { name: "Clear Model" }));
    expect(currentDoc.model).toBeUndefined();

    await rerender({ documentJson: currentDoc as typeof TANK_LOOK, catalog, onChange });
    await fireEvent.click(getByRole("button", { name: "Auto-Fit Doll" }));
    const doll = currentDoc.doll as { view: string; legend: Record<string, { section: string }> };
    expect(doll.view).toBe("upright");
    const sections = Object.values(doll.legend).map((l) => l.section);
    expect(sections).toContain("head");
    expect(sections).toContain("torso");
  });

  it("stamps archetype paper-dolls, renders semantic symmetry heatmap, and repairs asymmetry with Mirror L->R", async () => {
    const catalog = emptyCatalog();
    const asymmetricLook = {
      ...TANK_LOOK,
      doll: {
        ...TANK_LOOK.doll,
        rows: ["..FF..", "LHHHH.", "..BB.."],
      },
    };
    const onChange = vi.fn();
    const { getByTestId, getByLabelText, getByRole } = render(LookStudio, {
      documentJson: asymmetricLook,
      catalog,
      onChange,
    });

    const heatmap = getByTestId("doll-coverage-heatmap");
    expect(heatmap.textContent).toContain("Semantic Symmetry:");
    expect(heatmap.textContent).toContain("asymmetric");

    // Mirror L->R restores semantic R opposite L
    await fireEvent.click(getByRole("button", { name: "Mirror L→R" }));
    const mirroredDoc = onChange.mock.calls[0]![0] as { doll: { rows: string[] } };
    expect(mirroredDoc.doll.rows[1]).toBe("LHHHHR");

    // Stamp freighter_hull archetype
    const stampSelect = getByLabelText("Paper-doll archetype stamp") as HTMLSelectElement;
    await fireEvent.change(stampSelect, { target: { value: "freighter_hull" } });
    await fireEvent.click(getByRole("button", { name: "Stamp Archetype" }));
    const stampedDoc = onChange.mock.calls[1]![0] as {
      doll: { rows: string[]; legend: Record<string, { section: string }> };
    };
    expect(stampedDoc.doll.rows).toHaveLength(10);
    expect(stampedDoc.doll.legend.C?.section).toBe("cargo");
  });

  it("displays Catalog Look Coverage matrix summary and scaffold badge in LookStudio (PR 248)", () => {
    const catalog = emptyCatalog();
    catalog.units = [
      {
        pack_id: "tacsim.pack.line_tank",
        repo_path: "units/line_tank.json",
        unit_id: "tacsim.unit.line_tank",
        label: "Line Tank",
        class: "armour",
        is_ship: false,
        total_armor: 600,
        total_internals: 200,
        section_count: 2,
        weapon_count: 2,
        interior_room_count: 0,
        dry_mass_t: 45,
      },
      {
        pack_id: "tacsim.pack.scout_drone",
        repo_path: "units/scout_drone.json",
        unit_id: "tacsim.unit.scout_drone",
        label: "Scout Drone",
        class: "drone",
        is_ship: false,
        total_armor: 100,
        total_internals: 80,
        section_count: 1,
        weapon_count: 1,
        interior_room_count: 0,
        dry_mass_t: 4,
      },
    ];
    catalog.looks = [
      {
        id: "look.line_tank",
        repo_path: "looks/line_tank.json",
        label: "Line Tank",
        short: "TNK",
        model: "",
        size_cm: [520, 320],
        units: ["tacsim.unit.line_tank"],
        has_doll: true,
        doll_view: "top",
        doll_size: [14, 8],
        has_sprites: true,
      },
    ];
    const { getByTestId } = render(LookStudio, {
      documentJson: TANK_LOOK,
      catalog,
      onChange: vi.fn(),
    });
    const bar = getByTestId("catalog-look-coverage-bar");
    expect(bar.textContent).toContain("1/2 ground (50%)");
    expect(bar.textContent).toContain("1 scaffold(s) needed");
  });
});
