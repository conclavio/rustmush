// @vitest-environment jsdom
// Doc 53 unit CL.15: a panel whose code is fetched when it is first asked for.

import { fireEvent, render, screen, waitFor } from "@testing-library/svelte";
import type { Component } from "svelte";
import { afterEach, describe, expect, it, vi } from "vitest";

import ContextActionBar from "./ContextActionBar.svelte";
import LazyPanel from "./LazyPanel.svelte";
import RichLine from "./RichLine.svelte";

// `render` does not infer a component's own props type.
const Desk = RichLine as unknown as Component<Record<string, unknown>>;
const line = [{ text: "the desk", cls: "", css: "", cmd: null }];
const props = { line, onCmd: () => {} };
const desk = () => screen.queryByText("the desk");
const NOT_FETCHED = new TypeError("Failed to fetch dynamically imported module");
const DROPS = "A reload drops what you typed and did not send or save.";

/** The page's own script, and the page that the server sends now. */
function serve(own: string, now: string): void {
  const script = document.createElement("script");
  script.type = "module";
  script.setAttribute("src", own);
  // As text, because jsdom runs a script element that is put in.
  document.head.innerHTML = script.outerHTML;
  vi.stubGlobal("fetch", async () => new Response(`<script type="module" src="${now}"></script>`));
}

afterEach(() => {
  document.head.innerHTML = "";
  vi.unstubAllGlobals();
});

describe("a panel in its place on the screen", () => {
  it("says that it loads, and then draws the panel", async () => {
    let arrive = (): void => {};
    const load = () =>
      new Promise<{ default: typeof Desk }>((resolve) => {
        arrive = () => resolve({ default: Desk });
      });
    render(LazyPanel, { props: { name: "the desk panel", load, props } });
    expect(screen.getByRole("status").textContent).toBe("Loading the desk panel…");
    arrive();
    await waitFor(() => expect(desk()).not.toBeNull());
    expect(screen.queryByRole("status")).toBeNull();
  });

  it("offers a second try when the file cannot be fetched, and fetches the lost styles too", async () => {
    serve("/assets/index-A.js", "/assets/index-A.js");
    const lost = document.createElement("link");
    lost.rel = "stylesheet";
    lost.href = "/assets/Panel-A.css";
    document.head.append(lost);
    lost.dispatchEvent(new Event("error"));
    const load = vi.fn(async () => ({ default: Desk }));
    load.mockRejectedValueOnce(NOT_FETCHED);
    render(LazyPanel, { props: { name: "the desk panel", load, props } });

    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain("could not fetch the desk panel");
    expect(alert.textContent).toContain(DROPS);
    await fireEvent.click(screen.getByRole("button", { name: "Try again" }));

    const again = document.querySelector<HTMLLinkElement>('link[href="/assets/Panel-A.css"]')!;
    expect(again, "Vite does not ask for it a second time").not.toBe(lost);
    expect(desk(), "not before its styles are here").toBeNull();
    again.dispatchEvent(new Event("error"));
    await fireEvent.click(await screen.findByRole("button", { name: "Try again" }));
    document.querySelector('link[href="/assets/Panel-A.css"]')!.dispatchEvent(new Event("load"));
    await waitFor(() => expect(desk()).not.toBeNull());
    expect(load).toHaveBeenCalledTimes(2);
  });

  it("says that the page must be reloaded when a deploy replaced the file", async () => {
    serve("/assets/index-A.js", "/assets/index-B.js");
    const load = () => Promise.reject(NOT_FETCHED);
    render(LazyPanel, { props: { name: "the desk panel", load, props } });
    const alert = await screen.findByRole("alert");
    expect(alert.textContent).toContain("Reload the page to open the desk panel.");
    expect(alert.textContent).toContain(DROPS);
    expect(screen.queryByRole("button", { name: "Try again" }), "it cannot help").toBeNull();
    expect(screen.getByRole("button", { name: "Reload the page" })).toBeTruthy();
  });

  it("offers a second try when the server does not answer at all", async () => {
    serve("/assets/index-A.js", "");
    vi.stubGlobal("fetch", () => Promise.reject(new TypeError("offline")));
    render(LazyPanel, { props: { name: "the desk panel", load: () => Promise.reject(NOT_FETCHED), props } });
    expect(await screen.findByRole("button", { name: "Try again" })).toBeTruthy();
  });
});

describe("a window over the screen", () => {
  it("is fetched when it first opens, and stays when it closes", async () => {
    const load = vi.fn(async () => ({ default: Desk }));
    const { rerender } = render(LazyPanel, {
      props: { name: "this window", load, props, open: false, onClose: () => {} },
    });
    await Promise.resolve();
    expect(load).not.toHaveBeenCalled();
    await rerender({ open: true });
    await waitFor(() => expect(desk()).not.toBeNull());
    await rerender({ open: false });
    expect(desk(), "what was typed in it is kept").not.toBeNull();
    expect(load).toHaveBeenCalledTimes(1);
  });

  it("closes on Escape or Close while it loads, and leaves Escape to the window after that", async () => {
    let arrive = (): void => {};
    const load = () =>
      new Promise<{ default: typeof Desk }>((resolve) => {
        arrive = () => resolve({ default: Desk });
      });
    const onClose = vi.fn();
    render(LazyPanel, { props: { name: "this window", load, props, open: true, onClose } });
    expect(screen.getByRole("dialog", { name: "this window" }).textContent).toContain("Loading this window…");
    await fireEvent.keyDown(window, { key: "Escape" });
    await fireEvent.click(screen.getByRole("button", { name: "Close" }));
    expect(onClose).toHaveBeenCalledTimes(2);
    arrive();
    await waitFor(() => expect(desk()).not.toBeNull());
    await fireEvent.keyDown(window, { key: "Escape" });
    expect(onClose).toHaveBeenCalledTimes(2);
  });

  it("keeps the number keys from the action bar behind it, while it loads and after it failed", async () => {
    const undock = vi.fn();
    render(ContextActionBar, { props: { context: "Ship Deck", slots: [{ id: "depart", label: "Depart", onTrigger: undock }] } });
    let fail = (): void => {};
    const load = () =>
      new Promise<{ default: typeof Desk }>((_, reject) => {
        fail = () => reject(NOT_FETCHED);
      });
    const { rerender } = render(LazyPanel, {
      props: { name: "this window", load, props, open: true, onClose: () => {} },
    });
    expect(screen.getByRole("status").textContent).toBe("Loading this window…");
    await fireEvent.keyDown(window, { key: "1" });
    fail();
    await screen.findByRole("alert");
    await fireEvent.keyDown(window, { key: "1" });
    expect(undock).not.toHaveBeenCalled();

    await rerender({ open: false });
    await fireEvent.keyDown(window, { key: "1" });
    expect(undock, "the bar has its keys back").toHaveBeenCalledTimes(1);

    // The mind workshop and a question from the server are native dialogs, once they are drawn.
    const native = document.createElement("dialog");
    document.body.append(native);
    native.open = true;
    await fireEvent.keyDown(window, { key: "1" });
    expect(undock).toHaveBeenCalledTimes(1);
    native.open = false;
    await fireEvent.keyDown(window, { key: "1" });
    expect(undock, "a closed dialog holds no keys").toHaveBeenCalledTimes(2);
    native.remove();
  });
});
