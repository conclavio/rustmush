// @vitest-environment jsdom
import { fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { describe, expect, it, vi } from "vitest";
import MindReadout from "./MindReadout.svelte";
import type { GameApp } from "$lib/game.svelte";

function ensureDialogPolyfill(): void {
  if (typeof HTMLDialogElement !== "undefined") {
    if (!HTMLDialogElement.prototype.showModal) {
      HTMLDialogElement.prototype.showModal = function showModal(this: HTMLDialogElement) {
        this.setAttribute("open", "");
      };
    }
    if (!HTMLDialogElement.prototype.close) {
      HTMLDialogElement.prototype.close = function close(this: HTMLDialogElement) {
        this.removeAttribute("open");
      };
    }
  }
}

function makeApp(overrides: {
  wreck?: boolean;
  off?: boolean;
  mindClass?: string;
  nextSwitchMs?: number | null;
} = {}) {
  const focusComposer = vi.fn();
  const refreshMindTrace = vi.fn();
  const app = {
    mindReadoutOpen: true,
    mindTrace: null,
    focusComposer,
    refreshMindTrace,
    cockpit: {
      frame: {
        wreck: overrides.wreck ?? false,
        armed: true,
        weapons: [{ id: "cannon" }],
        mind: {
          name: "Sentinel",
          class: overrides.mindClass ?? "B",
          core: "M2",
          off: overrides.off ?? false,
          active: 0,
          profiles: ["assault", "screen"],
          sealedRules: ["LOCK nearest"],
          channels: ["helm", "sensors", "fire"],
          next_switch_ms: overrides.nextSwitchMs ?? null,
          card: null,
        },
      },
    },
  } as unknown as GameApp;
  return { app, focusComposer, refreshMindTrace };
}

describe("MindReadout profile switch guards", () => {
  it("Wave LL: disables profile switch buttons on wreck, ROM/off mind, and cooldown without printing next_switch_ms, while allowing healthy switches", async () => {
    ensureDialogPolyfill();

    // 1. Healthy online mind: active profile disabled, inactive profile enabled and prefills MIND PROFILE
    const healthy = makeApp();
    const m1 = render(MindReadout, { props: { app: healthy.app } });
    await tick();
    const activeBtn = screen.getByRole("button", { name: "assault (active)" }) as HTMLButtonElement;
    const screenBtn = screen.getByRole("button", { name: "screen" }) as HTMLButtonElement;
    expect(activeBtn.disabled).toBe(true);
    expect(screenBtn.disabled).toBe(false);
    await fireEvent.click(screenBtn);
    expect(healthy.focusComposer).toHaveBeenCalledWith("MIND PROFILE screen");
    m1.unmount();

    // 2. Wrecked hull disables inactive profile switch with destroyed tooltip
    const wrecked = makeApp({ wreck: true });
    const m2 = render(MindReadout, { props: { app: wrecked.app } });
    await tick();
    const wBtn = screen.getByRole("button", { name: "screen" }) as HTMLButtonElement;
    expect(wBtn.disabled).toBe(true);
    expect(wBtn.title).toBe("Vehicle destroyed");
    await fireEvent.click(wBtn);
    expect(wrecked.focusComposer).not.toHaveBeenCalled();
    m2.unmount();

    // 3. Mind on ROM (off: true or class: "0") disables profile switch
    const rom = makeApp({ off: true, mindClass: "0" });
    const m3 = render(MindReadout, { props: { app: rom.app } });
    await tick();
    const romBtn = screen.getByRole("button", { name: "screen" }) as HTMLButtonElement;
    expect(romBtn.disabled).toBe(true);
    expect(romBtn.title).toBe("Mind is on ROM — profile switch unavailable");
    m3.unmount();

    // 4. Switch cooldown (next_switch_ms > 0) disables profile switch and never prints the numeric timestamp
    const cooling = makeApp({ nextSwitchMs: 42_500 });
    const m4 = render(MindReadout, { props: { app: cooling.app } });
    await tick();
    const cdBtn = screen.getByRole("button", { name: "screen" }) as HTMLButtonElement;
    expect(cdBtn.disabled).toBe(true);
    expect(cdBtn.title).toBe("Mind profile switch cooling down");
    expect(document.body.textContent).not.toContain("42500");
    expect(document.body.textContent).not.toContain("42.5");
    m4.unmount();
  });
});
