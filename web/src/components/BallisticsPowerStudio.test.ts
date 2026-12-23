// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";

describe("CatalogStudio Resolution, Ammunition, Core & Plant visualizers", () => {
  it("renders direct-fire hit probability SVG curve for resolution.json", () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.resolution", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.resolution.stock": {
          kind: "resolution",
          def: {
            label: "Stock direct-fire",
            hit_curve: [[0, 0], [1000, 350], [16000, 980]],
            error_terms: { shooter_speed: 1000, target_lateral_speed: 800, gunnery: 1000, sensor_condition: 500 },
            p_min: 10,
            p_max: 950,
          },
        },
      },
    };
    render(CatalogStudio, { props: { documentJson: doc, catalog: emptyCatalog(), onChange: () => {} } });
    expect(screen.getByLabelText("Direct-fire hit probability curve")).toBeTruthy();
    expect(screen.getByText(/Probe:/i)).toBeTruthy();
  });

  it("applies direct-fire resolution curve presets in one click", async () => {
    const onChange = vi.fn();
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.resolution", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.resolution.stock": {
          kind: "resolution",
          def: {
            label: "Stock direct-fire",
            hit_curve: [[0, 0], [1000, 350], [16000, 980]],
            error_terms: { shooter_speed: 1000, target_lateral_speed: 800, gunnery: 1000, sensor_condition: 500 },
            p_min: 10,
            p_max: 950,
          },
        },
      },
    };
    render(CatalogStudio, { props: { documentJson: doc, catalog: emptyCatalog(), onChange } });
    await fireEvent.click(screen.getByRole("button", { name: "Precision" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as {
      entries: { "tacsim.resolution.stock": { def: { p_max: number; error_terms: { shooter_speed: number } } } };
    };
    expect(updated.entries["tacsim.resolution.stock"].def.p_max).toBe(970);
    expect(updated.entries["tacsim.resolution.stock"].def.error_terms.shooter_speed).toBe(600);
  });

  it("renders armor breach matrix for ammunition and capability tiles for compute cores", () => {
    const ammoDoc: JsonValue = {
      manifest: { id: "tacsim.pack.he_105", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.ammunition.he_105": {
          kind: "ammunition",
          def: { label: "105 mm HE", damage: 120, penetration_class: "he", count_per_load: 24 },
        },
      },
    };
    const r1 = render(CatalogStudio, { props: { documentJson: ammoDoc, catalog: emptyCatalog(), onChange: () => {} } });
    expect(screen.getByLabelText("Armor breach benchmark matrix")).toBeTruthy();
    expect(screen.getByLabelText("Kill-shot armor penetration matrix")).toBeTruthy();
    expect(screen.getByText(/2,880 dmg/)).toBeTruthy();
    expect(screen.getByText(/4 br \/ 5 kill/)).toBeTruthy();
    r1.unmount();

    const coreDoc: JsonValue = {
      manifest: { id: "tacsim.pack.cores", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.core.command": {
          kind: "core",
          def: { label: "command core", class: "III", governed: true },
        },
      },
    };
    render(CatalogStudio, { props: { documentJson: coreDoc, catalog: emptyCatalog(), onChange: () => {} } });
    expect(screen.getByText("4,500")).toBeTruthy();
    expect(screen.getByText(/Class III · Governed/)).toBeTruthy();
  });

  it("applies ammunition beam preset (with 1/5th armor rule) and power plant hull mass-budget presets", async () => {
    const onAmmoChange = vi.fn();
    const ammoDoc: JsonValue = {
      manifest: { id: "tacsim.pack.laser_charge", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.ammunition.laser_charge": {
          kind: "ammunition",
          def: { label: "laser charge", damage: 120, penetration_class: "beam", count_per_load: 500 },
        },
      },
    };
    const r1 = render(CatalogStudio, { props: { documentJson: ammoDoc, catalog: emptyCatalog(), onChange: onAmmoChange } });
    expect(screen.getByText(/Beam 1\/5th Armor \(24 dmg\/hit\)/i)).toBeTruthy();
    expect(screen.getByText(/17 br \/ 19 kill/)).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "ATGM" }));
    expect(onAmmoChange).toHaveBeenCalledTimes(1);
    r1.unmount();

    const onPlantChange = vi.fn();
    const plantDoc: JsonValue = {
      manifest: { id: "tacsim.pack.plants", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.plant.vehicle_mk1": {
          kind: "plant",
          def: { label: "vehicle power plant", mass_kg: 1800, states: ["off", "starting", "online"] },
        },
      },
    };
    render(CatalogStudio, { props: { documentJson: plantDoc, catalog: emptyCatalog(), onChange: onPlantChange } });
    expect(screen.getByLabelText("Power plant hull mass-budget fit")).toBeTruthy();
    expect(screen.getByText(/4\/6 hulls/)).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Hauler 30t" }));
    expect(onPlantChange).toHaveBeenCalledTimes(1);
  });

  it("renders Pack Readiness scorecard and heals a broken compute core without adding stock cores", async () => {
    const firstDoc: JsonValue = {
      manifest: { id: "tacsim.pack.cores", version: 1, kind: "rules_definition" },
      entries: {
        "tacsim.core.doctrine": {
          kind: "core",
          def: { label: "doctrine core", class: "I", governed: "yes" },
        },
      },
    };
    let currentDoc: JsonValue = firstDoc;
    const handleChange = (next: JsonValue) => {
      currentDoc = next;
    };
    const { getByTestId, queryByTestId, rerender } = render(CatalogStudio, {
      props: { documentJson: currentDoc, catalog: emptyCatalog(), onChange: handleChange },
    });

    const barBefore = getByTestId("ballistics-power-readiness-bar");
    expect(barBefore.textContent).not.toContain("score: 100%");
    await fireEvent.click(getByTestId("ballistics-power-heal-btn"));
    // The change is shown first (Q-53-21).
    expect(currentDoc).toBe(firstDoc);
    expect(getByTestId("heal-preview").textContent).toContain("governed");
    await fireEvent.click(getByTestId("heal-accept-btn"));

    await rerender({ documentJson: currentDoc, catalog: emptyCatalog(), onChange: handleChange });
    const barAfter = getByTestId("ballistics-power-readiness-bar");
    expect(barAfter.textContent).toContain("Pack advice score: 100%");
    expect(barAfter.textContent).toContain("Cores: 1/3 classes");
    expect(queryByTestId("ballistics-power-heal-btn")).toBeNull();
  });
});
