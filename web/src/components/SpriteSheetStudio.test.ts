// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import LookStudio from "./LookStudio.svelte";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";

const EMPTY_CATALOG = emptyCatalog();

describe("LookStudio Sprite Sheet & Animation tab", () => {
  it("switches to Sprite Sheet mode, creates a valid starter sheet, upgrades to 8 facings, and steps playback", async () => {
    let latestDoc: JsonValue = {
      units: ["tacsim.unit.line_tank"],
      label: "Line Tank",
      short: "TNK",
      size_cm: [620, 260],
      weapons: { cannon_105: "105" },
    };

    const handleChange = (next: JsonValue) => {
      latestDoc = next;
      view.rerender({
        documentJson: latestDoc,
        catalog: EMPTY_CATALOG,
        onChange: handleChange,
      });
    };

    const view = render(LookStudio, {
      props: {
        documentJson: latestDoc,
        catalog: EMPTY_CATALOG,
        onChange: handleChange,
      },
    });

    await fireEvent.click(screen.getByRole("tab", { name: "Sprite Sheet & Animation" }));
    expect(screen.getByText(/Sprite Sheet Pixel Editor/i)).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "Vehicle Sheet" }));
    expect((latestDoc as Record<string, unknown>).sprites).toBeTruthy();
    expect(screen.getByText("Sheet Valid")).toBeTruthy();

    // Paint pixel (0,0) on front still frame
    const cells = screen.getByRole("grid", { name: "Sprite pixel canvas" }).querySelectorAll("button");
    expect(cells.length).toBe(16 * 14);
    await fireEvent.mouseDown(cells[0]!);

    // Step animation preview & switch team swatch
    await fireEvent.click(screen.getByRole("button", { name: "Step Frame" }));
    expect(screen.getByText("Step 1")).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Crimson" }));

    // Upgrade to 8-way facings
    await fireEvent.click(screen.getByRole("button", { name: "Upgrade to 8 Facings" }));
    const sprites = (latestDoc as Record<string, Record<string, unknown>>).sprites!;
    expect(Object.keys(sprites.facings as Record<string, unknown>).length).toBe(8);

    // Fill tool, Eyedropper, & frame transform controls
    await fireEvent.click(screen.getByRole("button", { name: "Eyedropper" }));
    await fireEvent.mouseDown(cells[0]!);
    await fireEvent.click(screen.getByRole("button", { name: "Fill" }));
    await fireEvent.click(screen.getByRole("button", { name: "Flip H" }));
  });

  it("repairs invalid sprite sheets and syncs muzzles to bound catalog unit weapon slots", async () => {
    const catalog = emptyCatalog();
    catalog.units.push({
      pack_id: "tacsim.unit.line_tank",
      repo_path: "units/line_tank.json",
      unit_id: "tacsim.unit.line_tank",
      label: "Line Tank",
      class: "line",
      is_ship: false,
      total_armor: 1200,
      total_internals: 450,
      section_count: 2,
      sections: ["hull", "turret"],
      section_facets: {},
      weapon_count: 2,
      weapon_slots: ["cannon_105", "coax_mg"],
      interior_room_count: 0,
      dry_mass_t: 48,
    });

    let latestDoc: JsonValue = {
      units: ["tacsim.unit.line_tank"],
      label: "Line Tank",
      short: "TNK",
      size_cm: [620, 260],
      weapons: { cannon_105: "105" },
      sprites: {
        size: [4, 4],
        anchor: [99, 99],
        palette: { t: "team" },
        facings: {
          front: {
            still: ["..t.", ".tt.", ".tt.", "...."],
            moving: [["..t.", ".tt.", ".tt.", "...."]],
            muzzles: { wrong_gun: [2, 1] },
          },
          rear: {
            still: ["..t.", ".tt.", ".tt.", "...."],
            moving: [
              ["..t.", ".tt.", ".tt.", "...."],
              ["..t.", ".tt.", ".tt.", "...."],
            ],
          },
          right: {
            still: ["..t.", ".tt.", ".tt.", "...."],
            moving: [
              ["..t.", ".tt.", ".tt.", "...."],
              ["..t.", ".tt.", ".tt.", "...."],
            ],
          },
        },
      },
    };

    const brokenDoc = latestDoc;
    const view = render(LookStudio, {
      props: {
        documentJson: latestDoc,
        catalog,
        onChange: (next: JsonValue) => {
          latestDoc = next;
          view.rerender({
            documentJson: latestDoc,
            catalog,
            onChange: (n: JsonValue) => {
              latestDoc = n;
            },
          });
        },
      },
    });

    await fireEvent.click(screen.getByRole("tab", { name: "Sprite Sheet & Animation" }));
    expect(screen.getByRole("button", { name: "Repair Sheet" })).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Repair Sheet" }));
    expect(latestDoc).toBe(brokenDoc);
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    expect(screen.getByText("Sheet Valid")).toBeTruthy();

    expect(screen.getByTestId("sprite-muzzle-audit")).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Sync Muzzles" }));
    expect(screen.getByTestId("heal-preview").textContent).toContain("muzzles");
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    const frontMuzzles = (
      (latestDoc as Record<string, unknown>).sprites as {
        facings: { front: { muzzles: Record<string, number[]> } };
      }
    ).facings.front.muzzles;
    expect(frontMuzzles.cannon_105).toEqual([2, 1]);
    expect(frontMuzzles.coax_mg).toBeDefined();
  });

  it("mirrors right facing frames and muzzle X coordinates onto left facing in one click", async () => {
    let latestDoc: JsonValue = {
      units: ["tacsim.unit.line_tank"],
      label: "Line Tank",
      short: "TNK",
      size_cm: [620, 260],
      sprites: {
        size: [4, 4],
        anchor: [2, 3],
        palette: { t: "team" },
        facings: {
          front: {
            still: ["..t.", ".tt.", ".tt.", "...."],
            moving: [
              ["..t.", ".tt.", ".tt.", "...."],
              ["..t.", ".tt.", ".tt.", "...."],
            ],
          },
          rear: {
            still: ["..t.", ".tt.", ".tt.", "...."],
            moving: [
              ["..t.", ".tt.", ".tt.", "...."],
              ["..t.", ".tt.", ".tt.", "...."],
            ],
          },
          right: {
            still: ["t...", "tt..", "....", "...."],
            moving: [
              ["t...", "tt..", "....", "...."],
              [".t..", "tt..", "....", "...."],
            ],
            muzzles: { cannon_105: [3, 1] },
          },
        },
        wreck: [["..t.", ".tt.", "....", "...."]],
      },
    };

    const handleChange = (next: JsonValue) => {
      latestDoc = next;
      view.rerender({
        documentJson: latestDoc,
        catalog: EMPTY_CATALOG,
        onChange: handleChange,
      });
    };

    const view = render(LookStudio, {
      props: {
        documentJson: latestDoc,
        catalog: EMPTY_CATALOG,
        onChange: handleChange,
      },
    });

    await fireEvent.click(screen.getByRole("tab", { name: "Sprite Sheet & Animation" }));
    await fireEvent.click(screen.getByRole("tab", { name: "right" }));
    await fireEvent.click(screen.getByRole("button", { name: "Mirror → left" }));

    const leftFacing = (
      (latestDoc as Record<string, unknown>).sprites as {
        facings: { left: { still: string[]; muzzles: Record<string, number[]> } };
      }
    ).facings.left;
    expect(leftFacing.still[0]).toBe("...t");
    expect(leftFacing.still[1]).toBe("..tt");
    expect(leftFacing.muzzles.cannon_105).toEqual([0, 1]);
  });

  it("creates corvette/freighter/turret starter sheets and boosts low-contrast monochrome sprites to 100%", async () => {
    const flatRows = [
      "........",
      ".mmmmmm.",
      ".mmmmmm.",
      ".mmmmmm.",
      ".mmmmmm.",
      ".mmmmmm.",
      ".mmmmmm.",
      "........",
    ];
    let latestDoc: JsonValue = {
      units: ["tacsim.unit.corvette"],
      label: "Corvette",
      short: "CRV",
      size_cm: [3200, 1200],
      sprites: {
        size: [8, 8],
        anchor: [4, 7],
        palette: { m: "steel" },
        facings: {
          front: { still: [...flatRows], moving: [[...flatRows], [...flatRows]] },
          rear: { still: [...flatRows], moving: [[...flatRows], [...flatRows]] },
          right: { still: [...flatRows], moving: [[...flatRows], [...flatRows]] },
        },
        wreck: [[...flatRows]],
      },
    };

    const handleChange = (next: JsonValue) => {
      latestDoc = next;
      view.rerender({
        documentJson: latestDoc,
        catalog: EMPTY_CATALOG,
        onChange: handleChange,
      });
    };

    const view = render(LookStudio, {
      props: {
        documentJson: latestDoc,
        catalog: EMPTY_CATALOG,
        onChange: handleChange,
      },
    });

    await fireEvent.click(screen.getByRole("tab", { name: "Sprite Sheet & Animation" }));
    expect(screen.getByTestId("sprite-contrast-bar").textContent).toContain("Contrast 0%");
    await fireEvent.click(screen.getByRole("button", { name: "Boost Contrast" }));
    expect(screen.getByTestId("sprite-contrast-bar").textContent).toContain("Contrast 100%");

    // Stamp Corvette starter sheet
    await fireEvent.click(screen.getByRole("button", { name: "Corvette Sheet" }));
    expect(screen.getByText("Sheet Valid")).toBeTruthy();
    expect(screen.getByTestId("sprite-contrast-bar").textContent).toContain("Contrast 100%");
  });

  it("applies faction livery schemes and auto-animates static moving frames via 8-facing consistency bar", async () => {
    let latestDoc: JsonValue = {
      units: ["tacsim.unit.line_tank"],
      label: "Line Tank",
      short: "TNK",
      size_cm: [620, 260],
      weapons: { cannon_105: "105" },
    };

    const handleChange = (next: JsonValue) => {
      latestDoc = next;
      view.rerender({
        documentJson: latestDoc,
        catalog: EMPTY_CATALOG,
        onChange: handleChange,
      });
    };

    const view = render(LookStudio, {
      props: {
        documentJson: latestDoc,
        catalog: EMPTY_CATALOG,
        onChange: handleChange,
      },
    });

    await fireEvent.click(screen.getByRole("tab", { name: "Sprite Sheet & Animation" }));
    await fireEvent.click(screen.getByRole("button", { name: "Vehicle Sheet" }));
    expect(screen.getByTestId("sprite-consistency-bar").textContent).toContain("8-Facing 85%");
    expect(screen.getByTestId("sprite-contrast-bar").textContent).toContain("Team 34%");

    // Apply Faction Parade livery -> boosts team pixels to 41%
    await fireEvent.click(screen.getByRole("button", { name: "Faction Parade" }));
    expect(screen.getByTestId("sprite-contrast-bar").textContent).toContain("Team 41%");

    // Restore Standard Hull livery -> back to 34%
    await fireEvent.click(screen.getByRole("button", { name: "Standard Hull" }));
    expect(screen.getByTestId("sprite-contrast-bar").textContent).toContain("Team 34%");

    // Upgrade to 8 facings -> 100% consistency, then make front static via Copy Still on Move #1
    await fireEvent.click(screen.getByRole("button", { name: "Upgrade to 8 Facings" }));
    expect(screen.getByTestId("sprite-consistency-bar").textContent).toContain("8-Facing 100%");

    await fireEvent.click(screen.getByRole("button", { name: "Move #1" }));
    await fireEvent.click(screen.getByRole("button", { name: "Copy Still" }));
    expect(screen.getByTestId("sprite-consistency-bar").textContent).toContain("8-Facing 90%");

    // One-click Animate Static Frames restores 100% consistency
    await fireEvent.click(screen.getByRole("button", { name: "Animate Static Frames" }));
    expect(screen.getByTestId("sprite-consistency-bar").textContent).toContain("8-Facing 100%");
  });
});
