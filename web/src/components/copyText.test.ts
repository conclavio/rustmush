// @vitest-environment jsdom
// B-319: the helper answers true only for a copy that was made, and shows the text for any other.
import { fireEvent, screen, waitFor } from "@testing-library/svelte";
import { afterEach, expect, it, vi } from "vitest";

import { copyText } from "./copyText";

// jsdom draws no `<dialog>`.
HTMLDialogElement.prototype.showModal ??= function (this: HTMLDialogElement) {
  this.open = true;
};
HTMLDialogElement.prototype.close ??= function (this: HTMLDialogElement) {
  this.open = false;
  this.dispatchEvent(new Event("close"));
};

const clipboard = (value: unknown): void => {
  Object.defineProperty(navigator, "clipboard", { value, configurable: true });
};
afterEach(() => clipboard(undefined));

it("answers true for text that reached the clipboard, and shows nothing", async () => {
  const writeText = vi.fn().mockResolvedValue(undefined);
  clipboard({ writeText });
  expect(await copyText("line one\nline two")).toBe(true);
  expect(writeText).toHaveBeenCalledWith("line one\nline two");
  expect(screen.queryByRole("dialog")).toBeNull();
});

it.each([
  ["is missing", undefined],
  ["refuses", { writeText: () => Promise.reject(new Error("denied")) }],
])("shows the text, selected, when the clipboard %s", async (_, value) => {
  clipboard(value);
  const below = vi.fn();
  window.addEventListener("keydown", below);
  expect(await copyText("line one\nline two")).toBe(false);
  const box = (await screen.findByLabelText("text to copy")) as HTMLTextAreaElement;
  await waitFor(() => expect(box.selectionEnd).toBe(box.value.length));
  expect([box.value, box.selectionStart]).toEqual(["line one\nline two", 0]);
  await fireEvent.keyDown(box, { key: "Escape" });
  expect(below).not.toHaveBeenCalled();
  window.removeEventListener("keydown", below);
  await fireEvent.click(screen.getByRole("button", { name: "Close" }));
  await waitFor(() => expect(screen.queryByRole("dialog")).toBeNull());
});
