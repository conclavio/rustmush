// @vitest-environment jsdom
import { describe, expect, it, vi } from "vitest";
import { fireEvent, render, screen } from "@testing-library/svelte";
import HealPreview from "./HealPreview.svelte";

describe("HealPreview", () => {
  it("shows every value in full, and calls back only on a press", async () => {
    const long = "A sentence that is a good deal longer than the forty-two characters of a short summary.";
    const added = { kind: "npc", def: { name: "Mira Chen", tags: ["berth", "cargo"] } };
    const onAccept = vi.fn();
    const onCancel = vi.fn();
    render(HealPreview, {
      files: [{ id: "a.pack", before: { note: "short" }, after: { note: long, "npc.mira": added } }],
      onAccept,
      onCancel,
    });
    const text = screen.getByTestId("heal-preview").textContent!;
    expect(text).toContain(long);
    expect(text).toContain(JSON.stringify(added));
    expect(onAccept).not.toHaveBeenCalled();
    await fireEvent.click(screen.getByTestId("heal-accept-btn"));
    expect(onAccept).toHaveBeenCalledTimes(1);
    expect(onCancel).not.toHaveBeenCalled();
  });
});
