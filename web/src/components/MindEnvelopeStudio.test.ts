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

  it("duplicates and removes mind envelope presets while protecting the last remaining preset", async () => {
    const onChange = vi.fn();
    const { getByRole, rerender } = render(CatalogStudio, {
      props: {
        documentJson: ENVELOPE_DOC,
        catalog: null,
        onChange,
      },
    });

    await fireEvent.click(getByRole("button", { name: "Duplicate Preset" }));
    const withCopy = onChange.mock.calls[0]![0] as {
      profiles: Record<string, { role: string; leash_m: number }>;
    };
    expect(withCopy.profiles["Escort_copy"]).toEqual({ role: "escort", leash_m: 999 });

    await rerender({
      documentJson: withCopy as unknown as JsonValue,
      catalog: null,
      onChange,
    });
    await fireEvent.click(getByRole("button", { name: "Remove Preset" }));
    const afterRemove = onChange.mock.calls[1]![0] as {
      profiles: Record<string, unknown>;
    };
    expect(Object.keys(afterRemove.profiles)).toEqual(["Escort", "Transit"]);

    // Single-preset document disables Remove Preset
    const singlePresetDoc: JsonValue = {
      ...(ENVELOPE_DOC as Record<string, JsonValue>),
      profiles: { Escort: { role: "escort", leash_m: 150 } },
    };
    await rerender({ documentJson: singlePresetDoc, catalog: null, onChange });
    expect((getByRole("button", { name: "Remove Preset" }) as HTMLButtonElement).disabled).toBe(true);
  });

  it("adds presets, edits slider/choice preset values, edits schema widget bounds, and edits doctrine manifest fields", async () => {
    const onChange = vi.fn();
    const { getByRole, getByLabelText, getByPlaceholderText, rerender } = render(CatalogStudio, {
      props: {
        documentJson: ENVELOPE_DOC,
        catalog: null,
        onChange,
      },
    });

    // Switch active preset pill to Transit
    await fireEvent.click(getByRole("button", { name: "Transit" }));
    // Change choice dropdown inside Transit preset
    await fireEvent.change(getByLabelText("Role choice"), { target: { value: "escort" } });
    const afterChoice = onChange.mock.calls.at(-1)?.[0] as { profiles: Record<string, { role: string }> };
    expect(afterChoice.profiles.Transit?.role).toBe("escort");

    // Change slider inside Transit preset
    await fireEvent.input(getByLabelText("Charge leash slider"), { target: { value: "250" } });
    const afterSlider = onChange.mock.calls.at(-1)?.[0] as { profiles: Record<string, { leash_m: number }> };
    expect(afterSlider.profiles.Transit?.leash_m).toBe(250);

    // Add a new preset via "+ Add Preset"
    await fireEvent.input(getByPlaceholderText("New preset name..."), { target: { value: "Picket" } });
    await fireEvent.click(getByRole("button", { name: "+ Add Preset" }));
    const afterAdd = onChange.mock.calls.at(-1)?.[0] as { profiles: Record<string, unknown> };
    expect(afterAdd.profiles.Picket).toBeTruthy();

    // Toggle "Edit Widget Bounds" and edit Max bound
    await fireEvent.click(getByRole("button", { name: "Edit Widget Bounds" }));
    const maxInput = getByLabelText("Max") as HTMLInputElement;
    await fireEvent.input(maxInput, { target: { value: "500" } });
    const afterBound = onChange.mock.calls.at(-1)?.[0] as {
      schema: { sections: Array<{ fields: Array<{ widget: { max: number } }> }> };
    };
    expect(afterBound.schema.sections[0]?.fields[1]?.widget.max).toBe(500);

    // Rerender as a Doctrine Manifest and edit Name, Declared Core Class, and Ops Ceiling
    const manifestDoc: JsonValue = {
      name: "Escort Doctrine",
      role: "escort",
      content_id: "territorial_force.escort",
      declared_class: "I",
      ops_ceiling: 1500,
      source_sha256: "a".repeat(64),
      functions: ["think"],
    };
    await rerender({ documentJson: manifestDoc, catalog: null, onChange });
    await fireEvent.input(getByLabelText("Doctrine Name"), { target: { value: "Heavy Escort Doctrine" } });
    expect((onChange.mock.calls.at(-1)?.[0] as Record<string, unknown>).name).toBe("Heavy Escort Doctrine");

    await fireEvent.change(getByLabelText("Declared Core Class"), { target: { value: "II" } });
    const afterClass = onChange.mock.calls.at(-1)?.[0] as Record<string, unknown>;
    expect(afterClass.declared_class).toBe("II");
    expect(afterClass.ops_ceiling).toBe(3000);

    await fireEvent.input(getByLabelText("Ops Ceiling"), { target: { value: "2250" } });
    expect((onChange.mock.calls.at(-1)?.[0] as Record<string, unknown>).ops_ceiling).toBe(2250);
  });

  it("generates step-snapped Aggressive/Balanced/Defensive posture presets and stamps new combat mind templates", async () => {
    let envDoc: JsonValue = {
      declared_class: "II",
      mind_abi: "tacsim.mind.v2",
      schema: {
        sections: [
          {
            id: "combat",
            label: "Combat",
            station: "weapons",
            fields: [
              { id: "stand_off_m", label: "Stand-Off", widget: { kind: "slider", min: 200, max: 1000, step: 100, default: 600, unit: "m" } },
              { id: "doctrine_mode", label: "Mode", widget: { kind: "choice", choices: ["hold", "screen", "assault"], default: "screen" } },
              { id: "emcon_auto", label: "EMCON", widget: { kind: "toggle", default: true } },
            ],
          },
        ],
      },
      presets: {},
    };
    const { getByRole, rerender } = render(CatalogStudio, {
      props: {
        documentJson: envDoc,
        catalog: null,
        onChange: (next: JsonValue) => {
          envDoc = next;
        },
      },
    });

    await fireEvent.click(getByRole("button", { name: "+ Aggressive" }));
    const aggPresets = (envDoc as { presets: Record<string, Record<string, unknown>> }).presets;
    expect(aggPresets.aggressive).toEqual({
      stand_off_m: 800,
      doctrine_mode: "assault",
      emcon_auto: true,
    });

    // Switch to MindScript and stamp Flanker Template
    let mindDoc: JsonValue = { kind: "mind_script", repo_path: "minds/flanker.rhai", source: "fn think(v, c) { hold(); }" };
    await rerender({
      documentJson: mindDoc,
      catalog: null,
      onChange: (next: JsonValue) => {
        mindDoc = next;
      },
    });
    await fireEvent.click(getByRole("button", { name: "Flanker Template" }));
    expect((mindDoc as { source: string }).source).toContain("flanker_engage");
  });

  it("applies Class I / II / III core-tier doctrine manifest presets", async () => {
    const onChange = vi.fn();
    const manifestDoc: JsonValue = {
      name: "Picket Doctrine",
      mind_abi: "v1",
      declared_class: "I",
      ops_ceiling: 1500,
    };
    const { getByRole } = render(CatalogStudio, {
      props: {
        documentJson: manifestDoc,
        catalog: null,
        onChange,
      },
    });
    await fireEvent.click(getByRole("button", { name: "Class III (4500 ops)" }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = onChange.mock.calls[0]![0] as {
      declared_class: string;
      ops_ceiling: number;
      functions: string[];
      profiles: unknown[];
    };
    expect(updated.declared_class).toBe("III");
    expect(updated.ops_ceiling).toBe(4500);
    expect(updated.functions).toHaveLength(6);
    expect(updated.profiles).toHaveLength(4);
  });

  it("audits Mind Script call-graph & memory hygiene and prunes unreachable helpers in one click", async () => {
    const dirtySrc = [
      "fn helper_live(v) { return best_hostile(v); }",
      "fn dead_legacy(v) { return range_to(v, 0); }",
      "fn dead_chain(v) { return dead_legacy(v); }",
      "fn think(v, c) { let f = helper_live(v); if f != () { lock(f.id); } hold(); }",
    ].join("\n");
    let mindDoc: JsonValue = { kind: "mind_script", repo_path: "minds/hygiene.rhai", source: dirtySrc };
    const { getByRole, getByTestId, rerender } = render(CatalogStudio, {
      props: {
        documentJson: mindDoc,
        catalog: null,
        onChange: (next: JsonValue) => {
          mindDoc = next;
        },
      },
    });

    const boxBefore = getByTestId("mind-callgraph-audit");
    expect(boxBefore.textContent).toContain("Reachable 2/4 fns");
    expect(boxBefore.textContent).toContain("DEAD_FUNCTION");

    await fireEvent.click(getByRole("button", { name: "Prune Dead Functions (2)" }));
    await rerender({
      documentJson: mindDoc,
      catalog: null,
      onChange: (next: JsonValue) => {
        mindDoc = next;
      },
    });

    const boxAfter = getByTestId("mind-callgraph-audit");
    expect(boxAfter.textContent).toContain("100% (Grade A)");
    expect(boxAfter.textContent).toContain("Reachable 2/2 fns");
    expect((mindDoc as { source: string }).source).not.toContain("dead_legacy");
  });

  it("renders unified Mind Suite Readiness bar and heals broken mind envelope to Grade A (100%) in one click", async () => {
    let envDoc: JsonValue = {
      declared_class: "IV",
      schema: {
        sections: [
          {
            id: "helm",
            label: "Helm",
            station: "helm",
            fields: [
              { id: "band_m", label: "Band", widget: { kind: "slider", min: 400, max: 100, step: 0, default: 999 } },
            ],
          },
        ],
      },
      presets: {},
    };
    const { getByTestId, queryByTestId, rerender } = render(CatalogStudio, {
      props: {
        documentJson: envDoc,
        catalog: null,
        onChange: (next: JsonValue) => {
          envDoc = next;
        },
      },
    });

    const barBefore = getByTestId("mind-suite-readiness-bar");
    expect(barBefore.textContent).toContain("Mind Suite Readiness:");
    expect(barBefore.textContent).not.toContain("Grade A (100%)");

    await fireEvent.click(getByTestId("mind-suite-heal-btn"));
    await rerender({
      documentJson: envDoc,
      catalog: null,
      onChange: (next: JsonValue) => {
        envDoc = next;
      },
    });

    const barAfter = getByTestId("mind-suite-readiness-bar");
    expect(barAfter.textContent).toContain("Grade A (100%)");
    expect(barAfter.textContent).toContain("1 preset(s)");
    expect(queryByTestId("mind-suite-heal-btn")).toBeNull();
  });

  it("renders Fleet-Wide Mind Doctrine Compatibility & ABI Matrix across active and staged minds (PR 260)", () => {
    const activeManifest: JsonValue = {
      name: "Scout Picket",
      content_id: "house.scout_picket",
      declared_class: "I",
      ops_ceiling: 1500,
      mind_abi: "rhai=1.26.0;api=10;stock=3",
      functions: ["think"],
      memory_keys: [],
    };
    const stagedFiles = [
      {
        id: "mind.vanguard",
        repoPath: "minds/house/vanguard.manifest.json",
        currentDoc: {
          name: "Line Vanguard",
          content_id: "house.line_vanguard",
          declared_class: "II",
          ops_ceiling: 3000,
          mind_abi: "rhai=1.26.0;api=10;stock=3",
          functions: ["think"],
          memory_keys: [],
        } as JsonValue,
        baselineDoc: null,
        latchedVersion: null,
        checked: false,
        refusals: [],
        digest: null,
        preserveHistorical: false,
      },
    ];
    const { getByTestId } = render(CatalogStudio, {
      props: {
        documentJson: activeManifest,
        catalog: null,
        stagedFiles: stagedFiles as never,
        onChange: vi.fn(),
      },
    });
    const matrixBar = getByTestId("mind-fleet-matrix-bar");
    expect(matrixBar.textContent).toContain("Mind Fleet Grade");
    expect(matrixBar.textContent).toContain("2 doctrine(s)");
    expect(matrixBar.textContent).toContain("2/2 ABI OK");
    expect(matrixBar.textContent).toContain("2/3 classes");
  });
});
