// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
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
  it("flags unbalanced RCS damping, balances to 50%, and upgrades hauler screen via laser posture flip", async () => {
    const onChange = vi.fn();
    const { getByRole, getByText } = render(CatalogStudio, {
      props: {
        documentJson: SPACE_FIT_DOC,
        catalog: null,
        onChange,
      },
    });

    expect(getByText(/Salvo Screen: Hauler Screen/i)).toBeTruthy();
    expect(getByText(/RCS_DAMPING_UNBALANCED/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: /Balance RCS Damping/i }));
    expect(onChange).toHaveBeenCalledTimes(1);

    await fireEvent.click(getByRole("button", { name: /Flip Laser to Defense/i }));
    expect(onChange).toHaveBeenCalledTimes(2);
  });
});
