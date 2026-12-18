// @vitest-environment jsdom
import { describe, expect, it } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import LookStudio from "./LookStudio.svelte";
import type { JsonValue } from "$lib/proto";
import { emptyCatalog } from "$lib/content/store";

const EMPTY_CATALOG = emptyCatalog();

describe("LookStudio Sprite Sheet & Animation tab", () => {
  it("switches to Sprite Sheet mode, creates a valid starter sheet, upgrades to 8 facings, and steps playback", async () => {
    let latestDoc: JsonValue = {
      units: ["tacsim.unit.line_tank"],
      label: "Line Tank",
      short: "TNK",
      size_cm: [620, 260],
      weapons: { cannon_105: "105" },
    };

    const view = render(LookStudio, {
      props: {
        documentJson: latestDoc,
        catalog: EMPTY_CATALOG,
        onChange: (next: JsonValue) => {
          latestDoc = next;
          view.rerender({
            documentJson: latestDoc,
            catalog: EMPTY_CATALOG,
            onChange: (n: JsonValue) => {
              latestDoc = n;
            },
          });
        },
      },
    });

    await fireEvent.click(screen.getByRole("tab", { name: "Sprite Sheet & Animation" }));
    expect(screen.getByText(/Sprite Sheet Pixel Editor/i)).toBeTruthy();

    await fireEvent.click(screen.getByRole("button", { name: "Vehicle Sheet" }));
    expect((latestDoc as Record<string, unknown>).sprites).toBeTruthy();
    expect(screen.getByText("Sheet Valid")).toBeTruthy();

    // Paint pixel (0,0) on front still frame
    const cells = screen.getByRole("grid", { name: "Sprite pixel canvas" }).querySelectorAll("button");
    expect(cells.length).toBe(16 * 14);
    await fireEvent.mouseDown(cells[0]!);

    // Step animation preview & switch team swatch
    await fireEvent.click(screen.getByRole("button", { name: "Step Frame" }));
    expect(screen.getByText("Step 1")).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: "Crimson" }));

    // Upgrade to 8-way facings
    await fireEvent.click(screen.getByRole("button", { name: "Upgrade to 8 Facings" }));
    const sprites = (latestDoc as Record<string, Record<string, unknown>>).sprites!;
    expect(Object.keys(sprites.facings as Record<string, unknown>).length).toBe(8);
  });
});
