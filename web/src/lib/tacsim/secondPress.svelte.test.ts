// @vitest-environment jsdom
import { readdirSync, readFileSync } from "node:fs";
import { join, resolve } from "node:path";
import { flushSync } from "svelte";
import { afterEach, describe, expect, it, vi } from "vitest";

import { SECOND_PRESS_MS, SecondPress, secondPress } from "./secondPress.svelte";

afterEach(() => vi.useRealTimers());

describe("the second press for an act that spends or ends something (Q-53-7)", () => {
  it("sends only the command that waited, with the words it was shown with", () => {
    const twice = new SecondPress();
    expect(twice.press("@econ/pay 1/12=5", "pays 5cr")).toBe(false);
    expect(twice.waiting).toEqual({ sends: "@econ/pay 1/12=5", names: "pays 5cr" });
    expect(twice.armed("@econ/pay 1/12=5", "pays 5cr")).toBe(true);

    // Another destination, and then another price, are each a new act.
    expect(twice.armed("@econ/pay 1/13=5", "pays 5cr")).toBe(false);
    expect(twice.press("@econ/pay 1/13=5", "pays 5cr")).toBe(false);
    expect(twice.press("@econ/pay 1/13=5", "pays 6cr")).toBe(false);
    expect(twice.press("@econ/pay 1/13=5", "pays 6cr")).toBe(true);
    expect(twice.waiting).toBeNull();

    // A run of commands is one act, line for line.
    expect(twice.press(["a", "b"])).toBe(false);
    expect(twice.press(["a", "c"])).toBe(false);
    expect(twice.press(["a", "c"])).toBe(true);
    expect(twice.press(null)).toBe(false);
    expect(twice.waiting).toBeNull();
  });

  it("forgets the act after a few seconds", () => {
    vi.useFakeTimers();
    const twice = new SecondPress();
    twice.press("+coop/release");
    vi.advanceTimersByTime(SECOND_PRESS_MS - 1);
    expect(twice.armed("+coop/release")).toBe(true);
    vi.advanceTimersByTime(1);
    expect(twice.press("+coop/release")).toBe(false);
  });

  it("forgets the act when the dialog closes, on another character and with its desk", () => {
    const app = $state({
      session: { character: { id: "#7" } },
      tacsim: { activeModal: "coop" as string | null },
    });
    let twice!: SecondPress;
    const close = $effect.root(() => {
      twice = secondPress(() => app);
    });
    flushSync();
    twice.press("+coop/release");
    app.tacsim.activeModal = null;
    flushSync();
    expect(twice.waiting).toBeNull();

    twice.press("+coop/release");
    app.session.character = { id: "#8" };
    flushSync();
    expect(twice.waiting).toBeNull();

    twice.press("+coop/release");
    close();
    expect(twice.waiting).toBeNull();
  });
});

describe("every desk uses the one second press", () => {
  // Fire control's standing rules are armed in the game itself, so these mirror the server's frame.
  const FIRE_RULES = new Set(["autoTargetArmed", "fireRuleArmed", "autoLockArmed"]);
  // The Content Studio's desks belong to their own change; the pull request drawer is part of it.
  const STUDIO = /Studio\w*\.svelte$|^WorkspacePrDrawer\.svelte$/;
  const OWN_FLAG = /\blet\s+(\w*[aA]rmed\w*|confirm[A-Z]\w*)\b[^=\n]*=/g;

  it("keeps no armed flag of its own", () => {
    const own: string[] = [];
    const root = resolve(process.cwd(), "src/components");
    for (const file of readdirSync(root)) {
      if (!file.endsWith(".svelte") || STUDIO.test(file)) continue;
      for (const flag of readFileSync(join(root, file), "utf8").matchAll(OWN_FLAG)) {
        if (!FIRE_RULES.has(flag[1]!)) own.push(`${file}: ${flag[1]}`);
      }
    }
    expect(own).toEqual([]);
  });
});
