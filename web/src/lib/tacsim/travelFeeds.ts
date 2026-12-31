// What the Squad window shows of the player's journey, the checkpoints and what they hold (doc 53 unit CL.57a), from
// `atlas.travel`, as `docs/interface/08-panel-feeds.md` describes it. **An order to wait says nothing of the other:**
// whether they travel, how far they are, or why the order ended is in no line here. The twins are
// `TacSimTravelFeeds.cs` and the terminal's `squad_desk/travel.rs`.

import { fmtDuration } from "../render";
import { gateButton } from "../stores/portFeeds.svelte";
import { type Act, actOf, freeAct, offAct } from "./squadFeeds";
import { icRate } from "./icRate.svelte";
import {
  buildInterceptCommand,
  buildInterceptReleaseCommand,
  buildStakeoutEndCommand,
  buildStakeoutStartCommand,
  buildTravelCancelCommand,
} from "./travelSeatsOrders";
import { asRow, listOf, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

export const TRAVEL_FEED = "atlas.travel";

export interface TravelCard {
  title: string;
  lines: string[];
  /** Null for a card that is only read. */
  act: Act | null;
}

const cameAt = new WeakMap<Row, number>();

/** The seconds since an answer came. Its times are the server's, so the player's own clock counts only these. */
export function secondsSince(frame: Row, nowMs: number): number {
  const came = cameAt.get(frame) ?? nowMs;
  cameAt.set(frame, came);
  return Math.max(0, (nowMs - came) / 1_000);
}

/** The real seconds until `at`, both by one clock of the server, `passed` seconds after the answer. */
export function secondsTo(at: unknown, now: unknown, rate: number, passed: number): number | null {
  const [then, read] = [numberIn(at), numberIn(now)];
  return then === null || read === null ? null : (then - read) / rate - passed;
}

function inTime(left: number | null): string {
  if (left === null) return `at an ${UNKNOWN} time`;
  return left > 0 ? `in about ${fmtDuration(left)}` : "now";
}

/** `text`, or without a name for a road that has none. */
const onRoad = (way: unknown, text: (name: string) => string, unnamed: string): string =>
  way === null ? unnamed : text(said(way));

export function journeyCard(journey: unknown, frame: Row, passed: number): TravelCard {
  const row = asRow(journey);
  const vehicle = said(row["vehicle"], UNKNOWN);
  const act = cancelAct(row);
  switch (row["kind"]) {
    case "ship": {
      const more = "+travel/status says where she is bound and when she arrives.";
      return { title: `Aboard the ${vehicle}, under way`, lines: [more, "She may have docked since. Refresh looks again."], act };
    }
    case "stranded": {
      const at = row["at"] === null ? "Where on the road is not known any more." : `At ${said(row["at"])}.`;
      return {
        title: onRoad(row["way"], (way) => `Stopped on the ${way}`, "Stopped on the way"),
        lines: [at, "+travel lists the ends of the road that you can go to."],
        act,
      };
    }
    case "vehicle": {
      const on = onRoad(row["way"], (way) => `, on the ${way}`, "");
      return { title: `Aboard the ${vehicle}${on}`, lines: roadLines(row, frame, passed), act };
    }
    case "road": {
      const lines = roadLines(row, frame, passed);
      if (act?.command) {
        lines.push(
          row["turns_back"] === true
            ? "Turn Back takes you to the room you left."
            : "Stop Here leaves you on the road, where you are.",
        );
      }
      return { title: onRoad(row["way"], (way) => `On the ${way}`, "On the way"), lines, act };
    }
    default:
      return { title: `Your journey: ${UNKNOWN}`, lines: [], act };
  }
}

/** None for a passenger: the journey is the vehicle's, and the server's reason for that is that they do not travel. */
function cancelAct(row: Row): Act | null {
  if (row["can_cancel"] === false) return null;
  const label = row["turns_back"] === false ? "Stop Here" : "Turn Back";
  const gate = gateButton(row, "can_cancel");
  // Nobody stays on the road without having been told (Q-53-7).
  if (!gate.disabled && typeof row["turns_back"] !== "boolean") {
    return offAct(label, "The server did not say whether it takes you back or leaves you on the road.");
  }
  return actOf(label, gate, buildTravelCancelCommand());
}

function roadLines(row: Row, frame: Row, passed: number): string[] {
  const at = said(row["at"], UNKNOWN);
  const held = row["held"];
  const lines: string[] = [];
  if (held === null) lines.push(`Past ${at}.`);
  else if (held === undefined) lines.push(`Past ${at}. Whether somebody stopped it: ${UNKNOWN}`);
  else {
    const left = secondsTo(asRow(held)["since_ic"], frame["now_ic"], icRate(), passed);
    const ago = left === null ? `at an ${UNKNOWN} time` : `${fmtDuration(-left)} ago`;
    lines.push(`Stopped at ${at} by ${said(asRow(held)["by_name"], UNKNOWN)}, ${ago}.`);
  }
  // Nobody knows the hour of a journey that is held.
  const when = (moment: unknown): string => inTime(secondsTo(moment, frame["now_ic"], icRate(), passed));
  if (row["next"] === undefined) lines.push(`Next: ${UNKNOWN}`);
  else if (row["next"] !== null) {
    const next = asRow(row["next"]);
    lines.push(`Next is ${said(next["name"], UNKNOWN)}${held ? "" : `, ${when(next["due_ic"])}`}.`);
  }
  if (!held) lines.push(`Arrives ${when(row["arrival_ic"])}.`);
  if (row["destination"] === undefined) lines.push(`Where you go: ${UNKNOWN}`);
  else if (row["destination"] !== null) lines.push(`You go to ${said(row["destination"])}.`);
  return lines;
}

const waysLine = (ways: unknown): string =>
  Array.isArray(ways) ? `On the ${ways.map((way) => said(way)).join(", the ")}.` : `On: ${UNKNOWN}`;

/** The checkpoint that the player watches. */
export function watchingCard(watch: unknown): TravelCard {
  const watching = asRow(watch)["watching"];
  if (watching === null) return { title: "You watch no checkpoint", lines: [], act: null };
  if (watching === undefined) return { title: `What you watch: ${UNKNOWN}`, lines: [], act: null };
  const row = asRow(watching);
  return {
    title: `You watch ${said(row["checkpoint"], UNKNOWN)}`,
    lines: [waysLine(row["ways"]), "Whatever comes along stops in front of you."],
    act: freeAct("End Watch", buildStakeoutEndCommand()),
  };
}

/** The checkpoints that `+stakeout` lists from here. */
export const lookoutCards = (watch: unknown): TravelCard[] =>
  (listOf(asRow(watch)["checkpoints"]) ?? []).map((row) => ({
    title: said(row["name"], UNKNOWN),
    lines: [waysLine(row["ways"])],
    act: actOf(
      "Watch Checkpoint",
      gateButton(row, "can_watch"),
      typeof row["name"] === "string" ? buildStakeoutStartCommand(row["name"]) : null,
    ),
  }));

/** The number of somebody or something for a command. */
const numberOf = (who: Row): string => (/^#\d+$/.test(said(who["id"])) ? said(who["id"]) : "");

/** The vehicle that stands here, whom the player waits for, and what they hold. */
export function stopCards(watch: unknown, frame: Row, passed: number): TravelCard[] {
  const row = asRow(watch);
  const cards: TravelCard[] = [];
  const vehicle = row["vehicle_here"];
  if (vehicle === null) cards.push({ title: "No vehicle stands here", lines: ["Refresh looks again."], act: null });
  else if (vehicle === undefined) cards.push({ title: `A vehicle here: ${UNKNOWN}`, lines: [], act: null });
  else {
    const here = asRow(vehicle);
    cards.push({
      title: `${said(here["name"], UNKNOWN)} stands here`,
      lines: ["Board it and it will take you.", "It may have left since. Refresh looks again."],
      act: actOf("Hold Vehicle", gateButton(here, "can_hold"), buildInterceptCommand(numberOf(here))),
    });
  }
  const waiting = row["waiting_for"];
  if (waiting === null) cards.push({ title: "You wait for nobody", lines: [], act: null });
  else if (waiting === undefined) cards.push({ title: `Whom you wait for: ${UNKNOWN}`, lines: [], act: null });
  else {
    const other = asRow(waiting);
    cards.push({
      title: `You wait for ${said(other["name"], UNKNOWN)}`,
      lines: ["If they come to where you are, you stop them."],
      act: freeAct("Stop Waiting", buildInterceptReleaseCommand(numberOf(other))),
    });
  }
  for (const held of listOf(row["holding"]) ?? []) {
    cards.push({
      title: `You hold ${said(held["name"], UNKNOWN)} at ${said(held["at"], UNKNOWN)}`,
      lines: [holdEnds(held, frame, passed)],
      act: freeAct("Let Go", buildInterceptReleaseCommand(numberOf(held))),
    });
  }
  return cards;
}

function holdEnds(held: Row, frame: Row, passed: number): string {
  if (held["by"] === "stakeout") return "It lasts as long as somebody stays at the checkpoint.";
  const left = held["by"] === "intercept" ? secondsTo(held["ends_utc"], frame["now_utc"], 1, passed) : null;
  return `It ends by itself ${inTime(left)}.`;
}

/** Whether the tab has something that goes on: a journey, a watch, an order to wait or a hold. */
export function isBusy(journey: unknown, watch: unknown): boolean {
  const { watching, waiting_for: waiting, holding } = asRow(watch);
  return Boolean(journey) || Boolean(watching) || Boolean(waiting) || (listOf(holding) ?? []).length > 0;
}

/** What a typed name got: the one the player waits for, or a vehicle that they hold. `+intercept` takes a part of its name. */
export function interceptedBy(typed: string, watch: unknown): string[] {
  const { waiting_for: waiting, holding } = asRow(watch);
  const named = typed.toLowerCase();
  return [asRow(waiting), ...(listOf(holding) ?? [])]
    .filter((who) => who["id"] === typed || (typeof who["name"] === "string" && who["name"].toLowerCase().includes(named)))
    .map((who) => said(who["id"]));
}
