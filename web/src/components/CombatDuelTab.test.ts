// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import ShipUnitStudio from "./ShipUnitStudio.svelte";
import { buildNewUnitDraft } from "$lib/content/studio-wizards";

describe("ShipUnitStudio Combat Duel & TTK tab", () => {
  it("switches to Combat Duel & TTK tab and renders breach, TTK, and space torpedo screen estimator", async () => {
    const corvette = buildNewUnitDraft({
      slug: "test_corvette",
      label: "Test Corvette",
      archetype: "corvette",
    });

    render(ShipUnitStudio, {
      documentJson: corvette.primary.doc,
      onChange: vi.fn(),
    });

    await fireEvent.click(screen.getByRole("button", { name: /Combat Duel/i }));
    expect(screen.getByLabelText("Combat duel and time-to-kill simulator")).toBeTruthy();
    expect(screen.getByText(/Warship Screen \(Stops Salvo\)/i)).toBeTruthy();
  });
});
