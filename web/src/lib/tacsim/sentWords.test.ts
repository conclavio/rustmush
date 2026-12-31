// Words that went out from a box, and when the box may send again (doc 53).

import { expect, it, vi } from "vitest";

import type { SectionView } from "../stores/portFeeds.svelte";
import { RecordedServer } from "../fixtures/recordedServer";
import { ANSWER_MS, GATHER_MS } from "../stores/portFeeds.svelte";
import { SentWords } from "./sentWords.svelte";

it("frees the button when the section is no longer there for the player", () => {
  let view: SectionView = { state: "loading" };
  const sent = new SentWords(() => view, () => []);
  const taken = vi.fn();
  sent.send("a note", taken);
  sent.settle();
  expect(sent.out).toBe(true);
  view = { state: "not_here" };
  sent.settle();
  expect(sent.out).toBe(false);
  expect(taken).not.toHaveBeenCalled();
});

it("frees the button also when two answers in a row leave the section out", () => {
  vi.useFakeTimers();
  try {
    const server = new RecordedServer();
    const { portFeeds } = server.app;
    delete server.frames["port.fleet"]!["hulls"];
    portFeeds.show("port.fleet", ["hulls"]);
    vi.advanceTimersByTime(GATHER_MS + ANSWER_MS);
    const sent = new SentWords(() => portFeeds.view("port.fleet", "hulls"), () => []);
    expect(portFeeds.view("port.fleet", "hulls")).toEqual({ state: "no_answer" });
    sent.send("a note", () => {});
    portFeeds.refresh("port.fleet", ["hulls"]);
    sent.settle();
    expect(sent.out).toBe(true);
    vi.advanceTimersByTime(GATHER_MS + ANSWER_MS);
    sent.settle();
    expect(sent.out).toBe(false);
  } finally {
    vi.useRealTimers();
  }
});
