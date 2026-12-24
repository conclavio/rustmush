// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { analyzeSpaceFitPackReadiness } from "$lib/content/space-fit-audit";
import { emptyCatalog, type UnitCatalogEntry } from "$lib/content/store";
import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";
import CatalogStudio from "./CatalogStudio.svelte";

const SPACE_FIT_DOC: JsonValue = {
  manifest: { id: "tacsim.pack.space_fits", version: 1, kind: "rules_definition", requires: [] },
  entries: {
    "tacsim.space_fit.dray": {
      kind: "space_fit",
      def: {
        label: "Dray bulk hauler",
        unit: "tacsim.unit.dray",
        pixel_model: "freighter",
        decoys: 4,
        rcs: {
          trans_dv_mmps_per_frame: 40,
          attitude_rate_mdeg_s_per_frame: 200,
          roll_rate_mdeg_s_per_frame: 240,
          damp_trans_mmps_per_frame: 4,
          damp_attitude_mdeg_s_per_frame: 20,
          damp_roll_mdeg_s_per_frame: 120,
        },
        mounts: [
          { id: "laser_1", mount: "tacsim.space_mount.turret_laser", modes: ["offence", "defence"], mode: "offence" },
          { id: "pdc_1", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 },
          { id: "pdc_2", mount: "tacsim.space_mount.rotary_pd", magazine: 2000 },
        ],
      },
    },
  },
};

describe("CatalogStudio Space Fit Screen & RCS Damping Audit", () => {
  it("takes a mount and a hull from other staged packs, and offers no heal", async () => {
    const doc = JSON.parse(
      JSON.stringify(SPACE_FIT_DOC)
        .replace("tacsim.space_mount.turret_laser", "tacsim.space_mount.heavy_beam")
        .replace(/"unit":"[^"]*"/, '"unit":"tacsim.unit.gunboat"')
        .replace('"requires":[]', '"requires":[{"id":"tacsim.pack.space_mounts","version":1}]'),
    ) as JsonValue;
    const staged = (id: string, entries: JsonValue): StagedWorkspaceFile => ({
      id, repoPath: `${id}.json`, baselineDoc: null, currentDoc: { manifest: { id, version: 1 }, entries },
      checked: true, digest: null, refusals: [], cascade: false, latchedVersion: null, preserveHistorical: false,
    });
    const laser = { modes: { offence: { cycle_ms: 5000 }, defence: { cycle_ms: 4000 } } };
    const onChange = vi.fn();
    const props = {
      documentJson: doc,
      catalog: { ...emptyCatalog(), units: [{ unit_id: "tacsim.unit.dray", is_ship: true } as UnitCatalogEntry] },
      stagedFiles: [
        staged("tacsim.pack.heavy_beam", {
          "tacsim.space_mount.heavy_beam": { kind: "space_mount", def: { label: "Heavy beam", family: { laser } } },
        }),
        staged("tacsim.pack.gunboat", { "tacsim.unit.gunboat": { kind: "unit", def: { label: "Gunboat" } } }),
      ],
      onChange,
    };
    const { queryByTestId, queryByRole, getByDisplayValue, rerender } = render(CatalogStudio, { props });
    expect(queryByTestId("space-fit-heal-pack-btn")).toBeNull();
    expect(queryByRole("button", { name: "Heal Space Fit" })).toBeNull();

    // An edit of the slot keeps it a laser's.
    await fireEvent.change(getByDisplayValue("laser_1"), { target: { value: "beam_1" } });
    expect(JSON.stringify(onChange.mock.calls[0]![0])).toBe(JSON.stringify(doc).replace("laser_1", "beam_1"));

    await rerender({ ...props, stagedFiles: [] });
    expect(queryByTestId("space-fit-heal-pack-btn")).toBeTruthy();
  });

  it("flags unbalanced RCS damping, balances to 50%, upgrades hauler screen, and pins the mounts pack", async () => {
    const onChange = vi.fn();
    const { getByRole, getByTestId, getByText } = render(CatalogStudio, {
      props: {
        documentJson: SPACE_FIT_DOC,
        catalog: null,
        onChange,
      },
    });

    expect(getByText(/Salvo Screen: Hauler Screen/i)).toBeTruthy();
    expect(getByText(/RCS_DAMPING_UNBALANCED/i)).toBeTruthy();
    expect(getByTestId("space-fit-pack-readiness-bar").textContent).toMatch(/Fleet advice score \d+%/);

    await fireEvent.click(getByRole("button", { name: /Balance RCS Damping/i }));
    // It shows its changes first (Q-53-21).
    expect(onChange).not.toHaveBeenCalled();
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(1);

    await fireEvent.click(getByRole("button", { name: /Flip Laser to Defense/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(2);

    await fireEvent.click(getByTestId("space-fit-heal-pack-btn"));
    expect(onChange).toHaveBeenCalledTimes(2);
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect(onChange).toHaveBeenCalledTimes(3);
    const healedDoc = onChange.mock.calls[2]![0] as JsonValue;
    const after = analyzeSpaceFitPackReadiness(healedDoc);
    expect(after.totalErrors).toBe(0);
    expect(after.missingSpaceMountsRequire).toBe(false);
    // The unbalanced damping is legal, so the healer leaves it to the button above.
    const rcsOf = (doc: JsonValue): unknown =>
      (doc as { entries: Record<string, { def: { rcs: unknown } }> }).entries["tacsim.space_fit.dray"]!.def.rcs;
    expect(rcsOf(healedDoc)).toEqual(rcsOf(SPACE_FIT_DOC));
  });

  it("renders Space Ordnance Matrix bar across active space_fit + staged space_mount pack and copies Markdown (PR 270)", async () => {
    const mountsDoc: JsonValue = {
      manifest: { id: "tacsim.pack.space_mounts", version: 1, kind: "rules_definition", requires: [] },
      entries: {
        "tacsim.space_mount.turret_laser": {
          kind: "space_mount",
          def: {
            label: "Dual-mode turret laser",
            family: {
              laser: {
                base_damage: 30,
                falloff_half_m: 25000,
                max_range_m: 150000,
                defence_range_m: 45000,
                heat_per_shot_permille: 140,
                modes: { offence: { cycle_ms: 5000 }, defence: { cycle_ms: 4000 } },
              },
            },
          },
        },
        "tacsim.space_mount.rotary_pd": {
          kind: "space_mount",
          def: {
            label: "Point-defense rotary",
            family: {
              point_defence: {
                envelope_m: 4000,
                burst_rounds: 50,
                cycle_ms: 500,
                damage_per_burst: 50,
              },
            },
          },
        },
      },
    };

    const stagedFiles = [
      {
        id: "tacsim.pack.space_mounts",
        repoPath: "space/mounts.json",
        baselineDoc: mountsDoc,
        currentDoc: mountsDoc,
        checked: true,
        digest: "m1",
        refusals: [],
        cascade: false,
        latchedVersion: 1,
        preserveHistorical: false,
      },
    ];

    const { getByTestId } = render(CatalogStudio, {
      props: {
        documentJson: SPACE_FIT_DOC,
        catalog: null,
        stagedFiles,
        onChange: vi.fn(),
      },
    });

    const bar = getByTestId("catalog-space-ordnance-bar");
    expect(bar.textContent).toContain("Space Ordnance Matrix:");
    expect(bar.textContent).toContain("1 fit(s) × 2 mount(s)");
    expect(bar.textContent).toContain("3/3 slots linked");

    await fireEvent.click(getByTestId("copy-space-ordnance-md-btn"));
    expect(getByTestId("space-ordnance-copy-note").textContent).toMatch(/Space Ordnance Matrix \(\.md\)/);
  });
});
