// What a player is told before the second press of a departure (Q-53-7, the owner's ruling of 2026-12-26): where she
// goes, how long it takes, when she is there, and what it takes from the tank and the locker. The figures are those of
// `port.passage`, and they are only shown: the second press matches the command. The question never waits for them. The
// twins are Unity's `TacSimPassage.LeavingWords` and the terminal's `Passage::leaving_words`, and `fixtures/passage.json`
// has the same words for all three.

import type { SectionView } from "../stores/portFeeds.svelte";
import type { Passage, Voyage } from "./passage";
import { sailingPlan } from "./sailingPlan";
import { icRate } from "./icRate.svelte";
import { ownClock, ownDay } from "./ownTime";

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
  const [at, arrive, fuel] = [after("at="), after("arrive="), Number(after("fuel=")) || null];
  return {
    to,
    via: after("via="),
    throttle: Number(after("throttle=")) || null,
    ...(arrive ? { arrive: arriveAfter(at, arrive) } : {}),
    ...(fuel ? { fuel } : {}),
    hasHour: at !== null,
    filed,
  };
}

/**
 * When she is to be there, as the server is asked for it. It counts from now, so for a departure at `at` an hour of the
 * clock is the time between the two. Any other `at` leaves the hour as it is, and {@link leavingWords} says nothing.
 */
function arriveAfter(at: string | null, arrive: string): string {
  const minutes = (hour: string | null): number | null => {
    const [, hh, mm] = /^(\d\d):(\d\d)$/.exec(hour ?? "") ?? [];
    return hh === undefined ? null : Number(hh) * 60 + Number(mm);
  };
  const [from, to] = [minutes(at), minutes(arrive)];
  return from === null || to === null ? arrive : `+${(to - from + 1_440) % 1_440 || 1_440}m`;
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
 * she arrives, and the orders before it can change her load. For an hour of the clock the figures are those of a ship that
 * leaves now, so there are none for one that leaves later.
 */
export function leavingWords(it: Passage, nowUtc: number, hasHour: boolean, atOnce = true): string {
  if (!it.toName || it.icSecs === null || !it.time) return "";
  if (it.arrivesUtc !== null && (hasHour || !atOnce)) return "";
  const there = it.arrivesUtc ?? Math.floor(nowUtc + it.icSecs / icRate());
  const takes = [
    ...(it.burnT === null || it.tankT === null ? [] : [`${it.burnT} of ${it.tankT} t of fuel`]),
    ...(it.crewDays === null || it.storesDays === null ? [] : [`${it.crewDays} of ${it.storesDays} d of provisions`]),
  ];
  return [
    `${atOnce ? "" : "At her load now: "}${it.toName}: ${it.time}${hasHour || !atOnce ? "" : `, there about ${ownClock(there)} ${ownDay(there, nowUtc)}`}.`,
    ...(takes.length > 0 ? [`Takes ${takes.join(" and ")}.`] : []),
    ...(it.burnT !== null && it.tankT !== null && it.maneuverT ? [`${it.maneuverT} t of fuel stays aboard for maneuvers.`] : []),
    ...(it.dutyText ? [`Duty about ${it.dutyText}.`] : []),
  ].join(" ");
}
