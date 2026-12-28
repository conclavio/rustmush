// What a player is told before the second press of a departure (Q-53-7, the owner's ruling of 2026-12-26): where she
// goes, how long it takes, when she is there, and what it takes from the tank and the locker. The figures are those of
// `port.passage`, and they are only shown: the second press matches the command. The question never waits for them. The
// twins are Unity's `TacSimPassage.LeavingWords` and the terminal's `Passage::leaving_words`, and `fixtures/passage.json`
// has the same words for all three.

import type { SectionView } from "../stores/portFeeds.svelte";
import type { Passage, Voyage } from "./passage";
import { sailingPlan } from "./sailingPlan";
import { icRate } from "./icRate.svelte";

const DAY_SECS = 86_400;

/** A voyage that a line begins. */
export interface Departing extends Voyage {
  /** It leaves at an hour of its own, so nobody can say when she arrives. */
  hasHour: boolean;
  /** It goes on the sailing plan, and does not take her out now. */
  filed: boolean;
}

/** The voyage of `+ship/undock`, `+ship/lift` or `+ship/order depart`, or null for any other line. */
export function voyageOf(line: string): Departing | null {
  const [verb = "", ...rest] = line.trim().toLowerCase().split(/\s+/);
  const filed = verb === "+ship/order" && rest.shift() === "depart";
  const to = rest.find((word) => !word.includes("="));
  if (!to || !(filed || verb === "+ship/undock" || verb === "+ship/lift")) return null;
  const after = (key: string): string | null => rest.find((word) => word.startsWith(key))?.slice(key.length) || null;
  return { to, via: after("via="), throttle: Number(after("throttle=")) || null, hasHour: after("at=") !== null, filed };
}

/**
 * Whether a new departure on the plan of `hulls` would leave this berth at once. False when the plan stands still or has
 * another order first. Null when it would begin at another berth, or when nobody can say: a view that is old may lack a
 * departure that was filed since.
 */
export function leavesAtOnce(hulls: SectionView): boolean | null {
  const plan = sailingPlan(hulls);
  const old = hulls.state === "data" && hulls.old;
  if (old || plan.free === null || plan.steps.some((step) => step.what["kind"] === "depart")) return null;
  return plan.steps.length === 0 && ["", "running"].includes(plan.state);
}

/**
 * One line of figures, or "" while the port or the time is unknown. When she does not leave `atOnce`, nobody can say when
 * she arrives, and the orders before it can change her load.
 */
export function leavingWords(it: Passage, nowUtc: number, hasHour: boolean, atOnce = true): string {
  if (!it.toName || it.icSecs === null || !it.time) return "";
  const there = Math.floor(nowUtc + it.icSecs / icRate());
  const days = Math.floor(there / DAY_SECS) - Math.floor(nowUtc / DAY_SECS);
  const day = days <= 0 ? "today" : days === 1 ? "tomorrow" : `in ${days} days`;
  const hour = new Date(there * 1_000).toISOString().slice(11, 16);
  const takes = [
    ...(it.burnT === null || it.tankT === null ? [] : [`${it.burnT} of ${it.tankT} t of fuel`]),
    ...(it.crewDays === null || it.storesDays === null ? [] : [`${it.crewDays} of ${it.storesDays} d of provisions`]),
  ];
  return [
    `${atOnce ? "" : "At her load now: "}${it.toName}: ${it.time}${hasHour || !atOnce ? "" : `, there about ${hour} UTC ${day}`}.`,
    ...(takes.length > 0 ? [`Takes ${takes.join(" and ")}.`] : []),
    ...(it.dutyText ? [`Duty about ${it.dutyText}.`] : []),
  ].join(" ");
}

/** The second of now, for {@link leavingWords}. */
export const utcNow = (): number => Math.floor(Date.now() / 1_000);
