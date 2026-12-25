// @vitest-environment jsdom
import { render } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, expect, it, vi } from "vitest";

import { ScrollbackStore } from "$lib/stores/scrollback.svelte";

import Scrollback from "./Scrollback.svelte";

afterEach(() => vi.unstubAllGlobals());

it("stays at the last line when something above it takes room, and where the reader is when they read up", async () => {
  let resized = (): void => {};
  vi.stubGlobal("ResizeObserver", class {
    constructor(call: () => void) {
      resized = call;
    }
    observe(): void {}
    disconnect(): void {}
  });
  const sb = new ScrollbackStore();
  const { container } = render(Scrollback, { props: { sb, onCmd: () => {} } });
  await tick();
  await tick();
  const view = container.querySelector(".viewport") as HTMLElement;
  const shrinkTo = async (height: number): Promise<void> => {
    Object.defineProperty(view, "clientHeight", { value: height, configurable: true });
    resized();
    await tick();
    await tick();
  };
  Object.defineProperty(view, "scrollHeight", { value: 900 });
  view.scrollTop = 500;
  await shrinkTo(300);
  expect(view.scrollTop).toBe(900);

  sb.setPinned(false);
  view.scrollTop = 200;
  await shrinkTo(250);
  expect(view.scrollTop).toBe(200);
});
