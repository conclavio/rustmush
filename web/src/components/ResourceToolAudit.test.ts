// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import type { JsonValue } from "$lib/proto";
import type { StagedWorkspaceFile } from "$lib/content/workspace-pr";

describe("CatalogStudio Resource Cross-Reference & Mining Tool Sortie Studio (PR 48)", () => {
  it("flags duplicate resource codes, and mends only a code that the server refuses", async () => {
    const resDoc: JsonValue = {
      version: 1,
      resources: [
        { id: "tacsim.metals", family: "metals", code: "met", label: "Metals", scale: 0, note: "" },
        { id: "tacsim.volatiles", family: "volatiles", code: "MET", label: "Volatiles", scale: 0, note: "" },
        { id: "tacsim.rare", family: "rare_elements", code: "", label: "Rare elements", scale: 0, note: "" },
      ],
    };
    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(CatalogStudio, {
      props: { documentJson: resDoc, catalog: null, onChange },
    });

    const box = getByTestId("resource-table-audit");
    expect(box.textContent).toContain("DUPLICATE_RESOURCE_CODE");

    await fireEvent.click(getByRole("button", { name: /Normalize Resource Codes/i }));
    await fireEvent.click(document.querySelector('[data-testid="heal-accept-btn"]')!);
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Array<{ code: string }>
    >;
    expect(updated.resources?.map((r) => r.code)).toEqual(["met", "MET", "RAR"]);
  });

  it("renders Mining Tool Sortie Endurance & Coverage and repairs scanner quiet > sound radius", async () => {
    const scanDoc: JsonValue = {
      version: 1,
      id: "tacsim.tool.scanner_mk1",
      label: "Mk1 survey mast",
      role: {
        scanner: {
          scan_s: 600,
          scan_radius_cells: 48,
          mast_cm: 250,
          scan_cu: 1000,
          sound_s: 1200,
          sound_radius_cells: 16,
          quiet_radius_cells: 24,
          sound_cu: 2000,
        },
      },
    };
    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(CatalogStudio, {
      props: { documentJson: scanDoc, catalog: null, onChange },
    });

    const box = getByTestId("tool-sortie-audit");
    expect(box.textContent).toContain("970m");
    expect(box.textContent).toContain("QUIET_EXCEEDS_SOUND_RADIUS");

    await fireEvent.click(getByRole("button", { name: /Normalize Tool Bounds/i }));
    await fireEvent.click(document.querySelector('[data-testid="heal-accept-btn"]')!);
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Record<string, Record<string, number>>
    >;
    expect(updated.role?.scanner?.quiet_radius_cells).toBe(8);
  });

  it("renders 9-cell Mining Tool Field Envelope Benchmark and upgrades to the optimal preset once the author accepts", async () => {
    let drillDoc: JsonValue = {
      version: 1,
      id: "tacsim.tool.slow_drill",
      label: "Worn Drill",
      role: {
        drill: { cycle_s: 3600, rock_factor: 2, energy_cu: 4000, yield_t: { lean: 1, fair: 1, rich: 2 } },
      },
    };
    const { getByRole, getByTestId, rerender } = render(CatalogStudio, {
      props: {
        documentJson: drillDoc,
        catalog: null,
        onChange: (next: JsonValue) => {
          drillDoc = next;
        },
      },
    });

    const benchBefore = getByTestId("mining-tool-benchmark");
    expect(benchBefore.textContent).toContain("38% (Rank #4)");
    expect(benchBefore.textContent).toContain("Fast Regolith Auger");

    const authored = structuredClone(drillDoc);
    await fireEvent.click(getByRole("button", { name: /Apply Optimal Preset/i }));
    // It shows the new figures first (Q-53-21).
    expect(drillDoc).toEqual(authored);
    await fireEvent.click(getByTestId("heal-accept-btn"));
    await rerender({
      documentJson: drillDoc,
      catalog: null,
      onChange: (next: JsonValue) => {
        drillDoc = next;
      },
    });

    const benchAfter = getByTestId("mining-tool-benchmark");
    expect(benchAfter.textContent).toContain("100% (Rank #1)");
  });

  it("renders the resource table and mining tool readiness bars and offers no full heal", async () => {
    const resDoc: JsonValue = {
      version: 1,
      resources: [
        { id: "tacsim.metals", family: "metals", code: "met", label: "Metals", scale: -2 },
        { id: "tacsim.metals", family: "metals", code: "MET", label: "", scale: 0 },
      ],
    };
    const onChangeRes = vi.fn();
    const resView = render(CatalogStudio, {
      props: { documentJson: resDoc, catalog: null, onChange: onChangeRes },
    });
    expect(resView.getByTestId("resource-table-readiness-bar").textContent).toMatch(/Resource table advice score \d+%/);
    expect(resView.queryByTestId("resource-table-heal-btn")).toBeNull();

    const badTool: JsonValue = {
      version: 1,
      id: "",
      label: "Tiny Battery",
      role: {
        battery: {
          capacity_cu: 2000,
          bay_recharge_cu_per_ic_hour: 100,
          drive_cu_per_nominal_cell: 0,
          reserve_permille: 400,
        },
      },
    };
    const onChangeTool = vi.fn();
    const toolView = render(CatalogStudio, {
      props: { documentJson: badTool, catalog: null, onChange: onChangeTool },
    });
    expect(toolView.getByTestId("mining-tool-readiness-bar").textContent).toContain("Tool advice score 30%");
    expect(toolView.queryByTestId("mining-tool-heal-btn")).toBeNull();
  });

  it("renders multi-pack Field-Ops Suite Matrix across staged battery/drill/scanner/resources packs and copies Markdown", async () => {
    const batDoc: JsonValue = {
      version: 1,
      id: "tacsim.tool.battery_mk1",
      label: "Mk1 rig battery",
      role: { battery: { capacity_cu: 100000, bay_recharge_cu_per_ic_hour: 50000, drive_cu_per_nominal_cell: 15, reserve_permille: 50 } },
    };
    const drillDoc: JsonValue = {
      version: 1,
      id: "tacsim.tool.drill_core_mk1",
      label: "Mk1 core drill",
      role: { drill: { cycle_s: 1800, rock_factor: 2, energy_cu: 2000, yield_t: { lean: 1, fair: 2, rich: 3 } } },
    };
    const scanDoc: JsonValue = {
      version: 1,
      id: "tacsim.tool.scanner_mk1",
      label: "Mk1 survey mast",
      role: { scanner: { scan_s: 600, scan_radius_cells: 48, mast_cm: 250, scan_cu: 1000, sound_s: 1200, sound_radius_cells: 16, quiet_radius_cells: 8, sound_cu: 2000 } },
    };
    const resDoc: JsonValue = {
      version: 1,
      resources: [{ id: "tacsim.metals", family: "metals", code: "MET", label: "Metals", scale: 0 }],
    };
    const stagedFiles: StagedWorkspaceFile[] = [
      { id: "tacsim.tool.drill_core_mk1", repoPath: "tools/drill_core_mk1.json", baselineDoc: null, currentDoc: drillDoc, checked: true, digest: "a", refusals: [], cascade: false, latchedVersion: 1, preserveHistorical: false },
      { id: "tacsim.tool.scanner_mk1", repoPath: "tools/scanner_mk1.json", baselineDoc: null, currentDoc: scanDoc, checked: true, digest: "b", refusals: [], cascade: false, latchedVersion: 1, preserveHistorical: false },
      { id: "resources", repoPath: "resources.json", baselineDoc: null, currentDoc: resDoc, checked: true, digest: "c", refusals: [], cascade: false, latchedVersion: 1, preserveHistorical: false },
    ];

    const { getByTestId } = render(CatalogStudio, {
      props: { documentJson: batDoc, catalog: null, stagedFiles, onChange: vi.fn() },
    });

    const bar = getByTestId("catalog-field-ops-suite-bar");
    expect(bar.textContent).toContain("Field-Ops Suite Matrix");
    expect(bar.textContent).toContain("4/4 packs");
    expect(bar.textContent).toContain("Tools 3/3");
    expect(bar.textContent).toContain("Paired 47 cycles / 141t (23.5h)");
    await fireEvent.click(getByTestId("copy-field-ops-suite-md-btn"));
    expect(getByTestId("field-ops-suite-copy-note").textContent).toContain("Field-Ops Suite (.md)");
  });
});
