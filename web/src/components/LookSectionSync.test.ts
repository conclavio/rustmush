// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import LookStudio from "./LookStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import { auditLookUnitBinding, parseUnitLook, validateUnitLook } from "$lib/content/look-editor";

describe("LookStudio unit-section cross-check and 1-click legend sync", () => {
  it("flags orphan tank sections and missing weapon badges on a ship look, then syncs to 100% once the author accepts", async () => {
    const catalog = emptyCatalog();
    catalog.units = [
      {
        pack_id: "tacsim.pack.corvette",
        repo_path: "units/corvette.json",
        unit_id: "tacsim.unit.corvette",
        label: "Corvette",
        class: "capital",
        is_ship: true,
        total_armor: 1000,
        total_internals: 1250,
        section_count: 3,
        sections: ["hull", "hold", "drive"],
        section_facets: {
          hull: ["front", "left", "right", "rear", "top"],
          hold: ["left", "right", "top"],
          drive: [],
        },
        weapon_count: 1,
        weapon_slots: ["pd_laser"],
        interior_room_count: 7,
        dry_mass_t: 240,
      },
    ];

    const mismatchedLook = {
      units: ["tacsim.unit.corvette"],
      label: "Patrol Corvette",
      short: "CV",
      size_cm: [6000, 1800],
      weapons: {},
      doll: {
        view: "top",
        rows: [
          "....HHHH....",
          "....TTTT....",
        ],
        legend: {
          H: { section: "hull", facet: "front" },
          T: { section: "turret" },
        },
      },
    };

    let latestDoc: unknown = mismatchedLook;
    const onChange = vi.fn((next: unknown) => {
      latestDoc = next;
    });

    render(LookStudio, {
      documentJson: mismatchedLook,
      catalog,
      onChange,
    });

    const auditBox = screen.getByTestId("look-unit-binding-audit");
    expect(auditBox.textContent).toContain("ORPHAN_DOLL_SECTION");
    expect(auditBox.textContent).toContain("UNCOVERED_UNIT_SECTION");
    expect(auditBox.textContent).toContain("MISSING_WEAPON_SHORT_LABEL");

    await fireEvent.click(screen.getByRole("button", { name: /Sync Doll & Weapons to Unit/i }));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);

    const parsedAfter = parseUnitLook(latestDoc as never);
    expect(parsedAfter).not.toBeNull();
    expect(validateUnitLook(parsedAfter!).filter((i) => i.severity === "error")).toHaveLength(0);
    const reportAfter = auditLookUnitBinding(parsedAfter, catalog.units);
    expect(reportAfter.bindingScore).toBe(100);
    expect(reportAfter.findings).toHaveLength(0);
    expect(parsedAfter!.weapons.pd_laser).toBe("LSR");
  });
});
