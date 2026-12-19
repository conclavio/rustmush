// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { render, screen } from "@testing-library/svelte";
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
    expect(screen.getByText(/2,880 dmg/)).toBeTruthy();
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
});
