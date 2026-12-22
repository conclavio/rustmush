// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import { analyzeSpaceFitPackReadiness } from "$lib/content/space-fit-audit";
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
  it("flags unbalanced RCS damping, balances to 50%, upgrades hauler screen, and pins the mounts pack in one click", async () => {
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
    expect(getByTestId("space-fit-pack-readiness-bar").textContent).toMatch(/Fleet Readiness Grade/i);

    await fireEvent.click(getByRole("button", { name: /Balance RCS Damping/i }));
    expect(onChange).toHaveBeenCalledTimes(1);

    await fireEvent.click(getByRole("button", { name: /Flip Laser to Defense/i }));
    expect(onChange).toHaveBeenCalledTimes(2);

    await fireEvent.click(getByTestId("space-fit-heal-pack-btn"));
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
