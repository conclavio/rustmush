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
  it("shows a house mind's controls and presets, with nothing to edit", async () => {
    const onChange = vi.fn();
    const { container, getByRole, getByText, getByTestId, queryByTestId } = render(CatalogStudio, {
      props: { documentJson: ENVELOPE_DOC, catalog: null, onChange },
    });

    expect(getByText(/Preset Comparison Matrix/i)).toBeTruthy();
    expect(getByText(/PRESET_OUT_OF_RANGE/i)).toBeTruthy();
    expect(getByTestId("house-mind-note").textContent).toContain("edit the three files together");
    expect(queryByTestId("mind-suite-heal-btn")).toBeNull();
    const studio = container.querySelector(".env-studio")!;
    expect(studio.querySelectorAll("input, select, textarea")).toHaveLength(0);

    await fireEvent.click(getByRole("button", { name: "Transit" }));
    expect(getByText("Charge leash", { selector: ".ctrl-label" }).nextElementSibling?.textContent).toContain("150");
    expect(onChange).not.toHaveBeenCalled();
  });

  it("shows a house manifest's warnings and digests, with nothing to edit", () => {
    const { container, getByText, getByTestId, queryByText } = render(CatalogStudio, {
      props: {
        documentJson: {
          name: "Overbudget Drill",
          content_id: "territorial_force.overbudget",
          declared_class: "I",
          ops_ceiling: 4500,
          source_sha256: "a".repeat(64),
          functions: ["march"],
        },
        catalog: null,
        onChange: vi.fn(),
      },
    });
    expect(getByText(/missing entrypoint 'think'/i)).toBeTruthy();
    expect(getByText("a".repeat(64))).toBeTruthy();
    expect(getByTestId("house-mind-note")).toBeTruthy();
    expect(queryByText(/Core Class Presets/i)).toBeNull();
    expect(container.querySelector(".env-studio")!.querySelectorAll("input, select, textarea")).toHaveLength(0);
  });

  it("edits a stock manifest without leaving the server's six fields", async () => {
    let doc: JsonValue = {
      name: "Standard",
      role: "line",
      api: 3,
      stock: 3,
      rated_class: "I",
      ops_ceiling: 1500,
    };
    const fields = Object.keys(doc);
    const onChange = (next: JsonValue) => {
      doc = next;
    };
    const { getByLabelText, queryByText, rerender } = render(CatalogStudio, {
      props: { documentJson: doc, catalog: null, onChange },
    });
    expect(queryByText(/Core Class Presets/i)).toBeNull();

    await fireEvent.input(getByLabelText("Doctrine Name"), { target: { value: "Heavy Line" } });
    await rerender({ documentJson: doc, catalog: null, onChange });
    await fireEvent.input(getByLabelText("Role"), { target: { value: "escort" } });
    await rerender({ documentJson: doc, catalog: null, onChange });
    await fireEvent.change(getByLabelText("Declared Core Class"), { target: { value: "II" } });
    expect(doc).toMatchObject({ rated_class: "II", ops_ceiling: 3000 });
    await rerender({ documentJson: doc, catalog: null, onChange });
    await fireEvent.input(getByLabelText("Ops Ceiling"), { target: { value: "2250" } });
    expect(doc).toEqual({ name: "Heavy Line", role: "escort", api: 3, stock: 3, rated_class: "II", ops_ceiling: 2250 });
    expect(Object.keys(doc as object)).toEqual(fields);
  });

  it("stamps a mind template on a stock script and keeps a house script read only", async () => {
    let mindDoc: JsonValue = { kind: "mind_script", repo_path: "minds/flanker.rhai", source: "fn think(v, c) { hold(); }" };
    const onChange = (next: JsonValue) => {
      mindDoc = next;
    };
    const { getByLabelText, getByRole, queryByRole, rerender } = render(CatalogStudio, {
      props: { documentJson: mindDoc, catalog: null, onChange },
    });
    await fireEvent.click(getByRole("button", { name: "Flanker Template" }));
    expect((mindDoc as { source: string }).source).toContain("flanker_engage");

    await rerender({
      documentJson: { kind: "mind_script", repo_path: "minds/house/safe_conduct.rhai", source: "fn dead() { }\n" },
      catalog: null,
      onChange,
    });
    expect((getByLabelText("Rhai tactical mind script editor") as HTMLTextAreaElement).readOnly).toBe(true);
    expect(queryByRole("button", { name: /Template|Heal|Prune/ })).toBeNull();
  });

  it("audits Mind Script call-graph & memory hygiene and prunes unreachable helpers once the author accepts", async () => {
    const dirtySrc = [
      "fn helper_live(v) { return contact(v, 1); }",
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
    // It shows the script that it would leave first (Q-53-21).
    expect((mindDoc as { source: string }).source).toBe(dirtySrc);
    await fireEvent.click(getByTestId("heal-accept-btn"));
    await rerender({
      documentJson: mindDoc,
      catalog: null,
      onChange: (next: JsonValue) => {
        mindDoc = next;
      },
    });

    const boxAfter = getByTestId("mind-callgraph-audit");
    expect(boxAfter.textContent).toContain("100%");
    expect(boxAfter.textContent).toContain("Reachable 2/2 fns");
    expect((mindDoc as { source: string }).source).not.toContain("dead_legacy");
  });

  it("shows a script heal as a list of changes and applies it only when accepted", async () => {
    let doc: JsonValue = { kind: "mind_script", repo_path: "minds/a.rhai", source: "fn aim(v) { hold(); }\n" };
    const onChange = vi.fn((next: JsonValue) => {
      doc = next;
    });
    const { getByTestId, queryByTestId, rerender } = render(CatalogStudio, {
      props: { documentJson: doc, catalog: null, onChange },
    });
    expect(getByTestId("mind-suite-readiness-bar").textContent).toMatch(/Advice score: \d+%/);
    expect(getByTestId("mind-suite-readiness-bar").textContent).not.toContain("Grade");

    await fireEvent.click(getByTestId("mind-suite-heal-btn"));
    expect(getByTestId("heal-preview").textContent).toContain("source");
    await fireEvent.click(getByTestId("heal-cancel-btn"));
    expect(queryByTestId("heal-preview")).toBeNull();
    expect(onChange).not.toHaveBeenCalled();

    await fireEvent.click(getByTestId("mind-suite-heal-btn"));
    await fireEvent.click(getByTestId("heal-accept-btn"));
    expect((doc as { source: string }).source).toContain("fn think(v, c)");
    expect((doc as { source: string }).source).toContain("fn aim(v)");
    await rerender({ documentJson: doc, catalog: null, onChange });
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
    expect(matrixBar.textContent).toContain("Mind fleet advice score");
    expect(matrixBar.textContent).toContain("2 doctrine(s)");
    expect(matrixBar.textContent).toContain("2/2 ABI OK");
    expect(matrixBar.textContent).toContain("2/3 classes");
  });
});
