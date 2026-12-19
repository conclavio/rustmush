// @vitest-environment jsdom
import { fireEvent, render } from "@testing-library/svelte";
import { describe, expect, it, vi } from "vitest";
import type { JsonValue } from "$lib/proto";
import CatalogStudio from "./CatalogStudio.svelte";

const ENVELOPE_DOC: JsonValue = {
  schema: {
    sections: [
      {
        id: "conduct",
        label: "Safe Conduct",
        station: "helm",
        fields: [
          {
            id: "role",
            label: "Role",
            widget: {
              kind: "choice",
              choices: ["escort", "transit"],
              default: "escort",
              help: "Convoy role.",
            },
          },
          {
            id: "leash_m",
            label: "Charge leash",
            widget: {
              kind: "slider",
              min: 50,
              max: 400,
              step: 50,
              default: 150,
              scale: 1,
              unit: "m",
              help: "Maximum leash distance.",
            },
          },
        ],
      },
    ],
  },
  presets: {},
  profiles: {
    Escort: { role: "escort", leash_m: 999 },
    Transit: { role: "transit", leash_m: 150 },
  },
  declared_class: "II",
  mind_abi: "rhai=1.26.0;api=10;stock=3",
};

describe("CatalogStudio MindEnvelopeStudio integration", () => {
  it("renders preset comparison, flags out-of-range slider, and clamps in one click", async () => {
    const onChange = vi.fn();
    const { getByRole, getByText } = render(CatalogStudio, {
      props: {
        documentJson: ENVELOPE_DOC,
        catalog: null,
        onChange,
      },
    });

    expect(getByText(/Preset Comparison Matrix/i)).toBeTruthy();
    expect(getByText(/PRESET_OUT_OF_RANGE/i)).toBeTruthy();

    await fireEvent.click(getByRole("button", { name: /Clamp & Sync Presets/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const patched = onChange.mock.calls[0]?.[0] as Record<
      string,
      Record<string, Record<string, unknown>>
    >;
    expect(patched.profiles?.Escort?.leash_m).toBe(400);
  });

  it("renders house doctrine manifest warnings and normalizes in one click", async () => {
    const onChange = vi.fn();
    const manifestDoc: JsonValue = {
      name: "Overbudget Drill",
      content_id: "territorial_force.overbudget",
      declared_class: "I",
      ops_ceiling: 4500,
      source_sha256: "A".repeat(64),
      functions: ["march"],
    };
    const { getByRole, getByText } = render(CatalogStudio, {
      props: {
        documentJson: manifestDoc,
        catalog: null,
        onChange,
      },
    });

    expect(getByText(/missing entrypoint 'think'/i)).toBeTruthy();
    await fireEvent.click(getByRole("button", { name: /Normalize Doctrine/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const patched = onChange.mock.calls[0]?.[0] as Record<string, unknown>;
    expect(patched.ops_ceiling).toBe(1500);
    expect(patched.functions).toEqual(["march", "think"]);
    expect(patched.source_sha256).toBe("a".repeat(64));
  });
});
