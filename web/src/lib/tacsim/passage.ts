// Choosing a passage (doc 53 unit CL.34), from `port.passage`, as `docs/interface/08-panel-feeds.md` describes it. The
// server works out the burn, the stores and the time for the player's own ship at the load that she has, and says
// whether she can leave. This file only puts it into words. Its twins are `TacSimPassage.cs` and the terminal's
// `passage.rs`, and `fixtures/passage.json` has the same words for all three.

import { PASSAGE_FEED, type PortFeedStore, type SectionView, type Shown, WHOLE } from "../stores/portFeeds.svelte";
import { type Arrival, arrivalsIn, fitsWords } from "./arrivals";
import { inOwnTime } from "./ownTime";
import { type PlaceAbout, placeAbout } from "./placeAbout";
import { icRate } from "./icRate.svelte";
import { formatRealTransitDuration } from "./trade";
import { asRow, listOf, numberIn, said, UNKNOWN } from "./worldFeeds";

/** A voyage that is asked about. */
export interface Voyage {
  /** The market's word, such as `ceres`. */
  to: string;
  via?: string | null;
  /** From 250 to 1000, and full when it is not given. */
  throttle?: number | null;
  /** When to be there, as `arrive=` takes it: `+8h`, or `07:10` in UTC. The soonest when it is not given. */
  arrive?: string | null;
  /** The most that she may burn, in tonnes. */
  fuel?: number | null;
}

/** A port that she can clear for from where she lies. */
export interface Destination {
  venue: string;
  name: string;
  isSite: boolean;
  about: PlaceAbout | null;
  via: { id: string; label: string }[];
}

export interface Passage {
  /** What the cards show first, such as `[FUEL SHORT]`. */
  tag: string;
  /** `Fuel 42/59 t (17 t short) · Provisions 146/10 d`, or "" without figures. */
  supplies: string;
  /** `4.0 IC days, ~4h 01m real`, or "". */
  time: string;
  /** Why she cannot leave, in the server's words. */
  reason: string;
  /** With what she can leave when something is short, or "": the arrival that fits, or a throttle for a mining site. */
  advice: string;
  throttleThatFits: number | null;
  /** Whether `+ship/undock` takes her now. Null is unknown. */
  canDepart: boolean | null;
  /** The figures, or null where the server gave none. What is needed has the leg home from a mining site in it. */
  tankT: number | null;
  tankNeededT: number | null;
  tankShortT: number | null;
  storesDays: number | null;
  storesNeededDays: number | null;
  storesShortDays: number | null;
  /** The leg itself, for its cost and its length. */
  burnT: number | null;
  /** The fuel that stays aboard for maneuvers, beside the burn. It is in `tankNeededT`. */
  maneuverT: number | null;
  crewDays: number | null;
  icSecs: number | null;
  /** What the player can choose. It does not depend on the arrival that was asked for. */
  arrivals: Arrival[];
  /** The second when she is there, for an hour of the clock that was asked for and can be kept. Null for any other passage. */
  arrivesUtc: number | null;
  dutyText: string;
  toName: string;
}

const NOTHING: Passage = {
  tag: "[UNKNOWN]",
  supplies: "",
  time: "",
  reason: "",
  advice: "",
  throttleThatFits: null,
  canDepart: null,
  tankT: null,
  tankNeededT: null,
  tankShortT: null,
  storesDays: null,
  storesNeededDays: null,
  storesShortDays: null,
  burnT: null,
  maneuverT: null,
  crewDays: null,
  icSecs: null,
  arrivals: [],
  arrivesUtc: null,
  dutyText: "",
  toName: "",
};

/** What a window shows to have the answer for `voyage`. Without one it is the list of ports alone. */
export function passageShown(voyage: Voyage | null = null): Shown {
  const params: Record<string, string | number> = {};
  if (voyage) params["to"] = voyage.to.trim().toLowerCase();
  if (voyage?.via) params["via"] = voyage.via;
  if (voyage?.throttle && voyage.throttle < 1000) params["throttle"] = voyage.throttle;
  if (voyage?.arrive) params["arrive"] = voyage.arrive;
  if (voyage?.fuel) params["fuel"] = voyage.fuel;
  return [PASSAGE_FEED, [WHOLE], params];
}

const viewOf = (feeds: PortFeedStore, voyage: Voyage | null): SectionView => {
  const [feed, [section], params] = passageShown(voyage);
  return feeds.view(feed, section!, params);
};

/** The voyage as the server has it. Whoever reads it also shows {@link passageShown}. */
export const passageFor = (feeds: PortFeedStore, voyage: Voyage | null): Passage =>
  voyage ? passageOfView(viewOf(feeds, voyage)) : NOTHING;

/** The ports that she can clear for, or null while nobody has said. */
export function destinationsOf(feeds: PortFeedStore): Destination[] | null {
  const view = viewOf(feeds, null);
  return view.state === "data" ? destinationsIn(view.frame) : null;
}

export function destinationsIn(frame: Record<string, unknown>): Destination[] | null {
  const rows = listOf(frame["destinations"]);
  return rows && rows.map((row) => ({
    venue: said(row["venue"]),
    name: said(row["port_name"], UNKNOWN),
    isSite: row["is_site"] === true,
    about: placeAbout(row["about"]),
    via: (listOf(row["via_options"]) ?? []).map((way) => ({ id: said(way["via"]), label: said(way["via_label"], UNKNOWN) })),
  }));
}

/** The market where the ship lies, or null while nobody has said, and at sea. */
export function leavesFrom(feeds: PortFeedStore): string | null {
  const view = viewOf(feeds, null);
  const venue = view.state === "data" ? asRow(view.frame["from"])["venue"] : null;
  return typeof venue === "string" ? venue : null;
}

/** `wanted` when she can clear for it, else the first port that she can clear for. */
export const nextPort = (ports: readonly Destination[] | null, wanted: string | null | undefined): string | null =>
  (ports?.find((port) => port.venue === wanted?.trim().toLowerCase()) ?? ports?.[0])?.venue ?? null;

export function passageOfView(view: SectionView): Passage {
  switch (view.state) {
    case "loading":
      return { ...NOTHING, reason: "The server was asked for the passage." };
    case "no_answer":
      return { ...NOTHING, reason: "The server did not answer." };
    case "refused":
      return { ...NOTHING, reason: view.text };
    case "not_here":
      return { ...NOTHING, reason: "There is no passage to ask for here." };
  }
  const { frame } = view;
  if (frame["passage"] === undefined) return { ...NOTHING, reason: UNKNOWN };
  const now = numberIn(frame["now_utc"]) ?? 0;
  if (frame["passage"] === null) return { ...NOTHING, tag: "[NO PASSAGE]", reason: inOwnTime(said(frame["refused_text"]), now) };
  const row = asRow(frame["passage"]);
  const tankT = numberIn(row["tank_t"]);
  const tankNeededT = numberIn(row["tank_needed_t"]);
  const tankShortT = numberIn(row["tank_short_t"]);
  const storesDays = numberIn(row["stores_crew_days"]);
  const storesNeededDays = numberIn(row["stores_needed_crew_days"]);
  const storesShortDays = numberIn(row["stores_short_crew_days"]);
  const canDepart = typeof row["can_depart"] === "boolean" ? row["can_depart"] : null;
  const icSecs = numberIn(row["total_ic_secs"]);
  const blocked = canDepart ? "" : inOwnTime(said(row["plan_blocked_text"] ?? row["depart_blocked_text"] ?? ""), now);
  const fits = asRow(row["throttle_that_fits"]);
  const throttleThatFits = numberIn(fits["throttle_permille"]);
  const arrivals = arrivalsIn(row);
  const thatFits = (tankShortT ?? 0) > 0 || (storesShortDays ?? 0) > 0 ? arrivals.find((it) => it.fits) : undefined;
  const byTheClock = /^\d/.test(said(asRow(frame["params"])["arrive"])) && icSecs !== null;
  return {
    tag: tagOf(canDepart, tankShortT, storesShortDays),
    supplies:
      tankNeededT === null && storesNeededDays === null
        ? ""
        : `Fuel ${supply(tankT, tankNeededT, tankShortT, "t")} · Provisions ${supply(storesDays, storesNeededDays, storesShortDays, "d")}`,
    time: icSecs === null ? "" : `${(icSecs / 86_400).toFixed(1)} IC days, ${formatRealTransitDuration(icSecs)}`,
    reason: blocked,
    // The line with which `+ship/undock` refuses for want of fuel says what fits too.
    advice: /^(Arrival|Throttle):/m.test(blocked)
      ? ""
      : throttleThatFits !== null
        ? `At throttle ${throttleThatFits} what is aboard is enough: ${said(fits["burn_t"])} t of fuel and ${said(fits["crew_days"])} d of provisions.`
        : thatFits
          ? fitsWords(thatFits, now)
          : "",
    throttleThatFits,
    canDepart,
    tankT,
    tankNeededT,
    tankShortT,
    storesDays,
    storesNeededDays,
    storesShortDays,
    burnT: numberIn(row["burn_t"]),
    maneuverT: numberIn(row["maneuver_t"]),
    crewDays: numberIn(row["crew_days"]),
    icSecs,
    arrivals,
    arrivesUtc: byTheClock ? Math.floor(now + icSecs / icRate()) : null,
    dutyText: said(row["duty_estimate_text"] ?? ""),
    toName: said(asRow(row["to"])["port_name"]),
  };
}

function tagOf(canDepart: boolean | null, tankShortT: number | null, storesShortDays: number | null): string {
  if (canDepart) return "[READY TO LEAVE]";
  const short = [...((tankShortT ?? 0) > 0 ? ["FUEL"] : []), ...((storesShortDays ?? 0) > 0 ? ["PROVISIONS"] : [])];
  if (short.length > 0) return `[${short.join(" AND ")} SHORT]`;
  return canDepart === null ? "[UNKNOWN]" : "[NOT READY]";
}

const supply = (have: number | null, need: number | null, short: number | null, unit: string): string =>
  `${have ?? "?"}/${need ?? "?"} ${unit}${(short ?? 0) > 0 ? ` (${short} ${unit} short)` : ""}`;

/** Asks for the voyages to these ports, until it is told to stop. */
export function showPassages(feeds: PortFeedStore, ports: readonly (string | null | undefined)[]): () => void {
  const wanted = [...new Set(ports.flatMap((port) => (port ? [port.trim().toLowerCase()] : [])))];
  if (wanted.length === 0) return () => {};
  return feeds.showAll(wanted.map((to) => passageShown({ to })));
}
