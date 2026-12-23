// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render } from "@testing-library/svelte";
import LookStudio from "./LookStudio.svelte";
import { emptyCatalog } from "$lib/content/store";
import type { JsonValue } from "$lib/proto";

describe("LookStudio Silhouette & Palette Contrast Auditor (PR 49)", () => {
  it("surfaces off-center paper-doll warning and centers it in one click", async () => {
    const doc: JsonValue = {
      id: "offcenter_rig",
      label: "Offcenter Rig",
      short: "RIG",
      size_cm: [400, 300],
      units: ["tacsim.unit.line_tank"],
      doll: {
        view: "top",
        legend: { F: ["hull", "front"] },
        rows: [
          "FF........",
          "FF........",
          "..........",
          "..........",
          "..........",
          "..........",
        ],
      },
    };
    const onChange = vi.fn();
    const { getByRole, getByTestId } = render(LookStudio, {
      props: { documentJson: doc, catalog: emptyCatalog(), onChange },
    });

    const panel = getByTestId("look-silhouette-audit");
    expect(panel.textContent).toContain("OFF_CENTER_DOLL");
    expect(panel.textContent).toContain("Silhouette & Palette Readability");

    await fireEvent.click(getByRole("button", { name: /Auto-Center Frames/i }));
    await fireEvent.click(document.querySelector('[data-testid="heal-accept-btn"]')!);
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Record<string, unknown>
    >;
    const rows = updated.doll?.rows as string[] | undefined;
    expect(rows?.[2]).toContain("FF");
  });

  it("renders the visual readiness score and offers no full heal", async () => {
    const doc: JsonValue = {
      id: "broken_rig",
      label: "Broken Rig",
      short: "BRK",
      size_cm: [500, 300],
      units: ["tacsim.unit.line_tank"],
      doll: {
        view: "top",
        legend: {
          L: { section: "hull", facet: "left" },
          R: { section: "hull", facet: "right" },
        },
        rows: ["LLL.......", "LLLLLL....", "LLLLLL....", "LLL......."],
      },
      sprites: {
        size: [8, 6],
        anchor: [1, 5],
        palette: { s: "steel-dark", u: "rubber-light" },
        facings: {
          front: {
            still: ["........", "suQ.....", "ssu.....", "suu.....", "........", "........"],
            moving: [],
          },
          rear: {
            still: ["........", "........", "........", "........", "........", "........"],
            moving: [],
          },
        },
      },
    };
    const onChange = vi.fn();
    const onStatus = vi.fn();
    const { getByTestId, queryByTestId } = render(LookStudio, {
      props: { documentJson: doc, catalog: emptyCatalog(), onChange, onStatus },
    });

    const bar = getByTestId("look-visual-readiness-bar");
    expect(bar.textContent).toContain("Visual Readiness Grade F");
    expect(bar.textContent).toContain("Missing facings: right");

    expect(queryByTestId("look-heal-visual-btn")).toBeNull();
  });
});
