import { expect, it } from "vitest";

import words from "../fixtures/quest_progress_words.json";
import { progressWords, readProgress, stepWords } from "./questProgress";

const step = (kind: string, progress: unknown, recipe = "") => ({
  checked: false,
  liveReady: false,
  objective: { kind, mode: "", commodity: "", quantity: 0, market: "ceres", recipe },
  progress: readProgress(progress),
});

it.each(words.steps)("says how far a step has come: $name", ({ kind, progress, counts, now }) => {
  expect([progressWords(step(kind, progress)), stepWords(step(kind, progress))]).toEqual([counts, now]);
  // What the server has recorded or met needs no count.
  for (const over of [{ checked: true }, { liveReady: true }]) expect(progressWords({ ...step(kind, progress), ...over })).toBeNull();
});

it.each(words.works)("says what an order at the works needs: $name", (it) => {
  const orders = "orders" in it ? it.orders : null;
  const { answered_ic: answeredIc, now_ic: nowIc } = it as { answered_ic?: number; now_ic?: number };
  const facts = orders && { orders, answeredIc, nowIc: nowIc ?? null };
  expect(stepWords(step("works_order", it.progress, it.recipe), facts)).toBe(it.now);
});
