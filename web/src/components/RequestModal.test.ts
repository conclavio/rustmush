// @vitest-environment jsdom
// The questions of the game: Esc never answers, and a question takes no key from a player who types.
import { cleanup, fireEvent, render, screen } from "@testing-library/svelte";
import { tick } from "svelte";
import { afterEach, beforeEach, expect, it, vi } from "vitest";

import type { GameApp } from "$lib/game.svelte";
import type { RespondChoice } from "$lib/proto";
import { RequestStore } from "$lib/stores/requests.svelte";
import RequestModal from "./RequestModal.svelte";

// jsdom draws no `<dialog>`.
HTMLDialogElement.prototype.showModal = function (this: HTMLDialogElement) {
  this.open = true;
};
HTMLDialogElement.prototype.close = function (this: HTMLDialogElement) {
  this.open = false;
};

let now: number;
let sent: [number, RespondChoice][];
let requests: RequestStore;
let field: HTMLInputElement;

beforeEach(() => {
  vi.useFakeTimers();
  now = 0;
  sent = [];
  requests = new RequestStore(() => now);
  field = document.body.appendChild(document.createElement("input"));
  const respond = (id: number, choice: RespondChoice): boolean => {
    sent.push([id, choice]);
    requests.answered(id, choice);
    return true;
  };
  render(RequestModal, { props: { app: { requests, respond } as unknown as GameApp } });
});
afterEach(() => {
  cleanup();
  field.remove();
  vi.useRealTimers();
});

const ask = async (id: number, kind = "confirm", deadline_ms: number | null = null): Promise<void> => {
  requests.push({ id, epoch: "run", kind, prompt: [{ text: `Question ${id}?` }], options: [], deadline_ms });
  await tick();
};
const dialog = () => document.querySelector("dialog")!;
const card = () => screen.queryByRole("region", { name: "questions from the game" })?.textContent?.replace(/\s+/g, " ").trim() ?? null;
/** The player has read what is on the screen. */
const read = () => vi.advanceTimersByTime(500);
const press = async (name: string) => {
  read();
  return fireEvent.click(screen.getByRole("button", { name }));
};

it("sends nothing on Esc, on Later and on a click beside, and opens again from its card", async () => {
  await ask(1);
  const ways = [
    () => fireEvent(dialog(), new Event("cancel", { cancelable: true })),
    () => press("Later (Esc)"),
    // jsdom lays nothing out, so any point but 0, 0 is beside it.
    () => {
      read();
      return fireEvent.click(dialog(), { clientX: 40, clientY: 40 });
    },
    async () => {
      dialog().close();
      await fireEvent(dialog(), new Event("close"));
    },
  ];
  for (const way of ways) {
    expect(dialog().open).toBe(true);
    expect(card()).toBeNull();
    await way();
    expect(dialog().open).toBe(false);
    expect(card()).toBe("1 question waits Question 1? Answer");
    await press("Answer");
  }
  await fireEvent.click(dialog(), { clientX: 0, clientY: 0 });
  expect(dialog().open).toBe(true);
  expect(sent).toEqual([]);
});

it("sends a cancel only by the button that says so, and then opens the next one", async () => {
  await ask(1);
  await ask(2);
  expect(dialog().textContent).toContain("1 more");
  await press("Do not answer");
  expect(sent).toEqual([[1, { t: "cancel" }]]);
  expect(dialog().textContent).toContain("Question 2?");
  await press("Do not answer");
  expect(dialog().open).toBe(false);
  expect(card()).toBeNull();
});

it("waits on the card while the player types, and leaves the focus in the field", async () => {
  field.focus();
  await ask(1, "text");
  expect(dialog().open).toBe(false);
  expect(card()).toContain("1 question waits");
  expect(document.activeElement).toBe(field);
  // It stays on the card when the player leaves the field.
  field.blur();
  await tick();
  expect(dialog().open).toBe(false);
  // The press on the card leaves the focus there, so it is given back.
  field.focus();
  expect(await fireEvent.mouseDown(screen.getByRole("button", { name: "Answer" }))).toBe(false);
  await press("Answer");
  expect(document.activeElement).toBe(screen.getByLabelText("Your answer"));
  await press("Later (Esc)");
  expect(document.activeElement).toBe(field);
});

it("puts no answer under the keys of a question that opened by itself", async () => {
  await ask(1);
  expect(document.activeElement).toBe(dialog());
  await press("Later (Esc)");
  await press("Answer");
  expect(document.activeElement).toBe(dialog());
});

it("keeps the words that the player wrote", async () => {
  await ask(1, "text");
  await fireEvent.input(screen.getByLabelText("Your answer"), { target: { value: "PHOE" } });
  await press("Later (Esc)");
  await press("Answer");
  expect(screen.getByLabelText<HTMLInputElement>("Your answer").value).toBe("PHOE");
  await press("Send");
  expect(sent).toEqual([[1, { t: "text", d: "PHOE" }]]);
});

it("keeps an answer that is too long for the server, which would drop it without a word", async () => {
  await ask(1, "text");
  // The server counts bytes, and an é has two.
  const longest = "é".repeat(1_024);
  const write = (value: string) => fireEvent.input(screen.getByLabelText("Your answer"), { target: { value } });
  await write(`${longest}a`);
  await press("Send");
  expect([sent, requests.pending.length]).toEqual([[], 1]);
  expect(screen.getByRole("status").textContent).toBe("That is too long for the game. Shorten it.");
  expect(screen.getByLabelText<HTMLInputElement>("Your answer").value).toBe(`${longest}a`);
  await write(longest);
  await press("Send");
  expect(sent).toEqual([[1, { t: "text", d: longest }]]);
});

it.each(["Yes", "Do not answer"])("answers one question with a double click on %s, and not the next one too", async (name) => {
  await ask(1);
  await ask(2);
  read();
  const button = screen.getByRole("button", { name });
  await fireEvent.click(button);
  expect(dialog().textContent).toContain("Question 2?");
  expect(screen.getByRole("button", { name })).toBe(button);
  await fireEvent.click(button);
  expect(sent.map(([id]) => id)).toEqual([1]);
  await press(name);
  expect(sent.map(([id]) => id)).toEqual([1, 2]);
});

it("takes no click that was on its way when the question came", async () => {
  await ask(1);
  await fireEvent.click(screen.getByRole("button", { name: "No" }));
  expect(sent).toEqual([]);
  // The second click of a double click on Answer falls beside the dialog.
  await press("Later (Esc)");
  await press("Answer");
  await fireEvent.click(dialog(), { clientX: 40, clientY: 40 });
  expect(dialog().open).toBe(true);
});

it("stands inside a modal dialog that is open, for all outside of it can be neither seen nor pressed", async () => {
  const modal = document.body.appendChild(document.createElement("dialog"));
  const within = modal.appendChild(document.createElement("input"));
  modal.showModal();
  within.focus();
  const where = () => screen.getByRole("region", { name: "questions from the game" }).closest("dialog");
  await ask(1);
  expect(where()).toBe(modal);
  await press("Answer");
  expect(dialog().open).toBe(true);
  await press("Later (Esc)");
  expect([where(), document.activeElement]).toEqual([modal, within]);
  modal.close();
  await tick();
  expect(where()).toBeNull();
  // One that opens later, and one that goes from the page while it is open.
  modal.showModal();
  await tick();
  expect(where()).toBe(modal);
  modal.remove();
  await tick();
  expect(where()).toBeNull();
  expect(card()).toContain("1 question waits");
});

it("has the nearest deadline first on the card, with the time that is left, and takes away what is over", async () => {
  field.focus();
  await ask(1, "confirm", 30 * 60_000);
  await ask(2, "confirm", 5 * 60_000);
  await ask(3);
  expect(card()).toBe("3 questions wait 5 min left Question 2? Answer");
  now = 5 * 60_000;
  vi.advanceTimersByTime(1_000);
  await tick();
  expect(card()).toBe("2 questions wait 25 min left Question 1? Answer");
  expect(sent).toEqual([]);
});

it("gives no key of the question to the windows under it", async () => {
  const under = vi.fn();
  window.addEventListener("keydown", under);
  await ask(1);
  await fireEvent.keyDown(dialog(), { key: "Escape" });
  await fireEvent.keyDown(screen.getByRole("button", { name: "Yes" }), { key: "y" });
  window.removeEventListener("keydown", under);
  expect(under).not.toHaveBeenCalled();
  expect(sent).toEqual([]);
});
