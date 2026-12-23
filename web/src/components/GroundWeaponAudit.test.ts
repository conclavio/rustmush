// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import type { JsonValue } from "$lib/proto";

describe("CatalogStudio Ground Weapon Cadence & Loader Audit", () => {
  it("flags CC.2 cycle floor and beam muzzle violations and normalizes them once the author accepts", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.laser_mk1", version: 1 },
      entries: {
        "tacsim.weapon.laser_mk1": {
          kind: "weapon",
          def: {
            label: "Mk1 pulse laser",
            delivery: "beam",
            bands: [
              { max_range_cm: 240000, dispersion_mrad: 0 },
              { max_range_cm: 120000, dispersion_mrad: 5 },
            ],
            cycle_ms: 2000,
            ammunition: "tacsim.ammunition.laser_charge",
            burst_rounds: 1,
            muzzle_speed_cms: 90000,
            heat_per_shot: 20,
          },
        },
      },
    };
    const onChange = vi.fn();

    render(CatalogStudio, { props: { documentJson: doc, onChange } });

    const box = screen.getByTestId("ground-weapon-audit");
    expect(box.textContent).toContain("CYCLE_BELOW_CC2_FLOOR");
    expect(box.textContent).toContain("BEAM_NONZERO_MUZZLE");
    expect(box.textContent).toContain("BANDS_NOT_ASCENDING");

    await fireEvent.click(screen.getByRole("button", { name: "Normalize Weapon Bounds" }));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]?.[0] as Record<string, unknown>;
    const entries = updated.entries as Record<string, Record<string, unknown>>;
    const def = entries["tacsim.weapon.laser_mk1"]?.def as Record<string, unknown>;
    expect(def.cycle_ms).toBe(5000);
    expect(def.muzzle_speed_cms).toBe(0);
    const bands = def.bands as Array<Record<string, number>>;
    expect(bands[0]?.max_range_cm).toBe(120000);
    expect(bands[1]?.max_range_cm).toBe(240000);
    expect(bands[1]?.dispersion_mrad).toBe(1);
  });

  it("shows the first minute's lockouts as information, with no button that cuts the heat", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.laser_hot", version: 1 },
      entries: {
        "tacsim.weapon.laser_hot": {
          kind: "weapon",
          def: {
            label: "Hot Pulse Laser",
            delivery: "beam",
            bands: [
              { max_range_cm: 120000, dispersion_mrad: 2 },
              { max_range_cm: 240000, dispersion_mrad: 4 },
            ],
            cycle_ms: 5000,
            ammunition: "tacsim.ammunition.laser_charge",
            burst_rounds: 1,
            muzzle_speed_cms: 0,
            heat_per_shot: 20,
          },
        },
      },
    };
    const onChange = vi.fn();

    render(CatalogStudio, { props: { documentJson: doc, onChange } });
    const envBox = screen.getByTestId("weapon-thermal-envelope");
    expect(envBox.textContent).toContain("91.7%");
    expect(envBox.textContent).toContain("3 lockouts/min");
    expect(envBox.textContent).toContain("60/60 · cools 3/s");
    expect(envBox.textContent).toMatch(/advice score (9\d|100)%/);
    expect(envBox.querySelector("button")).toBeNull();
  });

  it("renders weapon arsenal readiness bar and pins the missing ammo pack once the author accepts, leaving the heat", async () => {
    const doc: JsonValue = {
      manifest: { id: "tacsim.pack.arsenal_ui", version: 1, requires: [] },
      entries: {
        "tacsim.weapon.laser_over": {
          kind: "weapon",
          def: {
            label: "Overcharged Laser",
            delivery: "beam",
            bands: [{ max_range_cm: 120000, dispersion_mrad: 2 }],
            cycle_ms: 5000,
            ammunition: "tacsim.ammunition.laser_charge",
            burst_rounds: 2,
            muzzle_speed_cms: 0,
            heat_per_shot: 61,
          },
        },
      },
    };
    const onChange = vi.fn();
    render(CatalogStudio, { props: { documentJson: doc, onChange } });

    const bar = screen.getByTestId("weapon-arsenal-readiness-bar");
    expect(bar.textContent).toMatch(/Arsenal advice score \d+%/);
    expect(bar.textContent).toContain("Missing requires: tacsim.pack.laser_charge");
    expect(bar.textContent).toContain("1 pull-overheat");

    await fireEvent.click(screen.getByTestId("weapon-heal-arsenal-btn"));
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);
    const healed = onChange.mock.calls[0]?.[0] as {
      manifest: { requires: Array<{ id: string; version: number }> };
      entries: { "tacsim.weapon.laser_over": { def: { heat_per_shot: number } } };
    };
    expect(healed.entries["tacsim.weapon.laser_over"].def.heat_per_shot).toBe(61);
    expect(healed.manifest.requires).toEqual([{ id: "tacsim.pack.laser_charge", version: 1 }]);
  });

  it("renders Multi-Pack Weapon Matrix across active + staged ground weapons and exports Markdown", async () => {
    const cannonDoc: JsonValue = {
      manifest: { id: "tacsim.pack.cannon_105", version: 1, requires: [{ id: "tacsim.pack.he_105", version: 1 }] },
      entries: {
        "tacsim.weapon.cannon_105": {
          kind: "weapon",
          def: {
            label: "105 mm cannon",
            delivery: "direct",
            bands: [{ max_range_cm: 300000, dispersion_mrad: 6 }],
            cycle_ms: 15000,
            ammunition: "tacsim.ammunition.he_105",
            burst_rounds: 1,
            muzzle_speed_cms: 100000,
            heat_per_shot: 0,
          },
        },
      },
    };
    const laserDoc: JsonValue = {
      manifest: { id: "tacsim.pack.laser_mk1", version: 1, requires: [{ id: "tacsim.pack.laser_charge", version: 1 }] },
      entries: {
        "tacsim.weapon.laser_mk1": {
          kind: "weapon",
          def: {
            label: "Mk1 pulse laser",
            delivery: "beam",
            bands: [{ max_range_cm: 240000, dispersion_mrad: 5 }],
            cycle_ms: 5000,
            ammunition: "tacsim.ammunition.laser_charge",
            burst_rounds: 1,
            muzzle_speed_cms: 0,
            heat_per_shot: 20,
          },
        },
      },
    };

    render(CatalogStudio, {
      props: {
        documentJson: cannonDoc,
        stagedFiles: [
          {
            id: "tacsim.pack.laser_mk1",
            repoPath: "weapons/laser_mk1.json",
            baselineDoc: null,
            currentDoc: laserDoc,
            checked: true,
            digest: null,
            refusals: [],
            cascade: false,
            latchedVersion: null,
            preserveHistorical: false,
          },
        ],
        onChange: vi.fn(),
      },
    });

    const bar = screen.getByTestId("catalog-weapon-arsenal-bar");
    expect(bar.textContent).toContain("Multi-Pack Weapon Matrix:");
    expect(bar.textContent).toContain("2 weapon(s) in 2 pack(s)");
    expect(bar.textContent).toContain("1 direct / 1 beam");
    expect(bar.textContent).toContain("Ranges 2/3");

    await fireEvent.click(screen.getByTestId("copy-weapon-arsenal-md-btn"));
    expect(screen.getByTestId("weapon-arsenal-copy-note").textContent).toContain("Arsenal Matrix (.md)");
  });
});
