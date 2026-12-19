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
    expect(onChange).toHaveBeenCalledTimes(1);
    const updated = (onChange.mock.calls[0]?.[0] ?? {}) as Record<
      string,
      Record<string, unknown>
    >;
    const rows = updated.doll?.rows as string[] | undefined;
    expect(rows?.[2]).toContain("FF");
  });
});
