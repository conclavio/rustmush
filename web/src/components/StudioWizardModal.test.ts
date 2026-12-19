// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import StudioWizardModal from "./StudioWizardModal.svelte";

describe("StudioWizardModal.svelte", () => {
  it("generates a new station + companion cast bundle on submit", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, { onGenerate, onClose: vi.fn() });

    expect(screen.getByLabelText("New Content Creation Wizard")).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.primary.repoPath).toContain("atlas/neighborhood.");
    expect(res.companions).toHaveLength(1);
  });

  it("stages companion Region Biome pack when Region checkbox is checked", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, { onGenerate, onClose: vi.fn() });

    await fireEvent.click(screen.getByLabelText(/Region Biome pack/i));
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.companions).toHaveLength(2);
    expect(res.companions[1].repoPath).toContain("atlas/region.");
  });

  it("switches to Ship / Unit domain and generates a unit pack", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, { onGenerate, onClose: vi.fn() });

    await fireEvent.click(screen.getByRole("button", { name: "New Ship / Unit" }));
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.primary.repoPath).toContain("units/");
  });

  it("switches to New Unit Look domain (and supports initialDomain='look') to stage a fitted look + sprite sheet", async () => {
    const onGenerate = vi.fn();
    render(StudioWizardModal, {
      initialDomain: "look",
      onGenerate,
      onClose: vi.fn(),
    });

    expect(screen.getByLabelText("Bound Unit ID")).toBeTruthy();
    await fireEvent.click(screen.getByRole("button", { name: /Generate & Stage/i }));
    expect(onGenerate).toHaveBeenCalledTimes(1);
    const res = onGenerate.mock.calls[0]![0];
    expect(res.primary.tab).toBe("looks");
    expect(res.primary.repoPath).toBe("crates/mush-pixel/looks/vanguard_tank.json");
    expect((res.primary.doc as { units?: string[] }).units).toEqual([
      "tacsim.unit.vanguard_tank",
    ]);
  });
});
