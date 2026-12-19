// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import CatalogStudio from "./CatalogStudio.svelte";
import type { JsonValue } from "$lib/proto";

describe("CatalogStudio Resource Cross-Reference & Mining Tool Sortie Studio (PR 48)", () => {
  it("flags duplicate resource codes and normalizes them in one click", async () => {
    const resDoc: JsonValue = {
      version: 1,
      resources: [
        { id: "tacsim.metals", family: "metals", code: "met", label: "Metals", scale: 0, note: "" },
        { id: "tacsim.volatiles", family: "volatiles", code: "MET", label: "Volatiles", scale: 0, note: "" },
      ],
    };
    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(CatalogStudio, {
      props: { documentJson: resDoc, catalog: null, onChange },
    });

    const box = getByTestId("resource-table-audit");
    expect(box.textContent).toContain("DUPLICATE_RESOURCE_CODE");

    await fireEvent.click(getByRole("button", { name: /Normalize Resource Codes/i }));
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Array<{ code: string }>
    >;
    expect(updated.resources?.[0]?.code).toBe("MET");
    expect(updated.resources?.[1]?.code).toBe("MET2");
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
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Record<string, Record<string, number>>
    >;
    expect(updated.role?.scanner?.quiet_radius_cells).toBe(8);
  });
});
