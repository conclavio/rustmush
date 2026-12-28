// What the Squad window shows of the seats of an operation and of its muster (doc 53 unit CL.58), from `campaign`, as
// `docs/interface/08-panel-feeds.md` describes it. The operations of the trade window are in `operationsDesk.ts`. **Whose a taken seat is stays secret:** no line here says it. The
// objective and the task are the declarer's own words: they are shown, and nothing is read from them. The twins are
// `TacSimCampaignFeeds.cs` and the terminal's `squad_desk/seats.rs`.

import { fmtDuration } from "../render";
import { gateButton } from "../stores/portFeeds.svelte";
import { formatOpJoinCommand } from "./economy";
import { buildMusterLockCommand } from "./relayFoundryAndMuster";
import { type Act, actOf, givesUpSeat } from "./squadFeeds";
import { icRate } from "./icRate.svelte";
import { buildSeatAcceptCommand, buildSeatActivateCommand, buildSeatLeaveCommand } from "./travelSeatsOrders";
import { asRow, cutLine, listOf, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

export const CAMPAIGN_FEED = "campaign";
export const FLEET_FEED = "port.fleet";

// ---- Seats --------------------------------------------------------------------------------------

export interface SeatCard {
  title: string;
  /** How it stands for the player. */
  state: string;
  tone: "accent" | "warn" | "";
  lines: string[];
  /** Null for a seat that somebody else has. */
  act: Act | null;
  /** What the act gives up, for its second press, and "" when it gives up nothing. */
  names: string;
}

const SEAT_STATES: Record<string, Pick<SeatCard, "state" | "tone">> = {
  open: { state: "open", tone: "accent" },
  taken: { state: "taken", tone: "" },
  yours: { state: "yours, not active yet", tone: "warn" },
  driving: { state: "you drive it", tone: "warn" },
};

const seatAt = (row: Row): string => `${said(row["unit_name"], "a unit that is gone")} · ${said(row["station"])}`;

/** The real seconds from an answer until the offer of a seat runs out. */
function secondsLeft(row: Row, frame: Row): number | null {
  const [at, now] = [numberIn(row["expires_ic"]), numberIn(frame["now_ic"])];
  return at === null || now === null ? null : (at - now) / icRate();
}

/** The lock of a roster keeps a seat whose offer has run out. Then `act` is on. */
function runsOut(row: Row, frame: Row, act: Act | null): string {
  const left = secondsLeft(row, frame);
  if (left === null) return `The offer runs out at an ${UNKNOWN} time.`;
  if (left > 0) return `The offer runs out in ${fmtDuration(left)}.`;
  return act?.command
    ? "The offer has run out, but the locked roster keeps this seat open to you."
    : "The offer has run out.";
}

export function seatCards(seats: unknown, frame: Row): SeatCard[] {
  const rows = listOf(seats) ?? [];
  const driven = rows.find((row) => row["state"] === "driving");
  return rows.map((row) => {
    const [operation, seat] = [said(row["operation_id"]), said(row["seat_id"])];
    const state = said(row["state"], UNKNOWN);
    let act: Act | null = null;
    let names = "";
    if (state === "open") {
      act = actOf("Accept", gateButton(row, "can_accept"), buildSeatAcceptCommand(operation, seat));
    } else if (state === "yours") {
      act = actOf("Activate", gateButton(row, "can_activate"), buildSeatActivateCommand(operation, seat));
      // Nobody drives two seats, and one that is given up does not come back.
      names = driven ? givesUpSeat(seatAt(driven)) : "";
    } else if (state === "driving") {
      act = actOf("Leave Seat", gateButton(row, "can_leave"), buildSeatLeaveCommand());
      names = givesUpSeat(seatAt(row));
    }
    return {
      title: seatAt(row),
      ...(SEAT_STATES[state] ?? { state, tone: "" }),
      lines: [
        `Whoever has it directs ${said(row["npc_name"], "an NPC that is gone")}.`,
        `The task: ${said(row["mission_order"], "none")}`,
        `Seat ${seat} of operation #${operation}.`,
        // A driven seat stays when its offer runs out.
        ...(state === "open" || state === "yours" ? [runsOut(row, frame, act)] : []),
      ],
      act,
      names,
    };
  });
}

/** When each offer in an answer runs out, by the player's own clock. That of a driven seat ends nothing. */
export const seatTimes = (seats: unknown, frame: Row): { expiresUtc: number | null }[] =>
  (listOf(seats) ?? [])
    .filter((row) => row["state"] !== "driving")
    .map((row) => {
      const [left, now] = [secondsLeft(row, frame), numberIn(frame["now_utc"])];
      return { expiresUtc: left === null || now === null ? null : now + left };
    });

// ---- The muster ---------------------------------------------------------------------------------

export interface OperationCard {
  /** The parameter that asks for its muster, or null when the server did not say. */
  id: number | null;
  title: string;
  state: string;
  lines: string[];
  /** How many of its units are the player's, or null when the server did not say. */
  own: number | null;
  /** Only its declarer moves the roster, and only they and staff read the terms. */
  movesRoster: boolean;
  /** Puts the ship that the player commands into it. Null when that is not theirs to do, or she is in it. */
  commit: Act | null;
}

/** One that is over takes no unit, and nothing can be done with it. */
export const isOver = (row: Row): boolean => row["state"] === "resolved" || row["state"] === "aborted";

/** Whether the player may change it: only its declarer and staff read the terms. */
export const readsTerms = (row: Row): boolean => row["terms"] !== null;

const count = (value: unknown, one: string, more: string): string =>
  value === 1 ? `1 ${one}` : `${said(value)} ${more}`;

/**
 * How many units are in an operation, and the ship that the player commands and can commit to it. `hulls` is the list of
 * `port.fleet`. A captain commits their ship, and staff any unit: the header has no `max_live` for them. An organization's
 * ship in port with nothing filed has no captain, and is not named among the player's when she is in it.
 */
export function rosterOf(row: Row, hulls: unknown, frame: Row): Pick<OperationCard, "lines" | "own" | "commit"> {
  const ship = listOf(hulls)?.find((hull) => hull["is_commanded"] === true);
  const units = listOf(row["units"]);
  const own = units?.length ?? null;
  const isIn = units?.some((unit) => unit["id"] === ship?.["hull_id"]);
  const offered = readsTerms(row) && !isIn && !isOver(row) ? ship : undefined;
  const commits = offered?.["is_captain"] === true || frame["max_live"] === null ? offered : undefined;
  return {
    lines: [
      `${count(row["unit_count"], "unit", "units")} in it, ${own ?? UNKNOWN} of them yours.`,
      ...(commits ? [`The ${said(commits["hull_name"])}, which you command, is not in it.`] : []),
      ...(!commits && offered?.["is_captain"] === false
        ? [`The ${said(offered["hull_name"])} has no captain now. File a passage for her, and you can commit her until she docks.`]
        : []),
    ],
    own,
    commit: commits
      ? actOf("Commit Ship", gateButton(row, "can_join"), formatOpJoinCommand(said(row["id"]), said(commits["hull_id"])))
      : null,
  };
}

/** The operations whose muster the player may read: those of which they read the plan. One that is over needs none. */
export function operationCards(operations: unknown, hulls: unknown, frame: Row): OperationCard[] {
  return (listOf(operations) ?? [])
    .filter((row) => row["lens"] === "plan" && !isOver(row))
    .map((row) => ({
      id: numberIn(row["id"]),
      title: `Operation #${said(row["id"])}: ${said(row["objective"])}`,
      state: said(row["state"]),
      movesRoster: readsTerms(row),
      ...rosterOf(row, hulls, frame),
    }));
}

export interface MusterCard {
  roster: string;
  isLocked: boolean;
  vacancies: string;
  slots: { title: string; filledBy: string; isVacant: boolean }[];
  /** What stands for the stations when there are none, and how many the server left out. */
  slotsLine: string;
  /** Null once the roster is locked, and for whoever does not move it. */
  lock: Act | null;
  /** What the lock does, for its second press. */
  lockNames: string;
}

/** In the words of `+muster`. */
const FILLED_BY: Record<string, string> = {
  player: "a player character",
  human_directed_npc: "a human-directed NPC",
  ai_npc: "an AI-controlled NPC",
  automation: "automation",
  vacant: "vacant",
};

export function musterCard(muster: unknown, { own, movesRoster }: Pick<OperationCard, "own" | "movesRoster">): MusterCard {
  const row = asRow(muster);
  const operation = said(row["operation_id"]);
  const locked = row["is_locked"];
  const slots = listOf(row["slots"]);
  const none =
    own === 0
      ? "None of your units is in it."
      : "None of your units in it has a station yet. A ship has one once her captain gives it to somebody with +helm/station.";
  return {
    roster: locked === true ? "roster locked" : locked === false ? "roster open" : `roster: ${UNKNOWN}`,
    isLocked: locked === true,
    vacancies: count(row["vacancies"], "vacancy", "vacancies"),
    slots: (slots ?? []).map((slot) => {
      const word = said(slot["filled_by"], UNKNOWN);
      return {
        title: `${said(asRow(slot["unit"])["name"], "a unit that is gone")} · ${said(slot["station"])}`,
        filledBy: FILLED_BY[word] ?? word,
        isVacant: word === "vacant",
      };
    }),
    slotsLine:
      slots === null ? "What is in this list is unknown." : slots.length === 0 ? none : cutLine(row["slots"]),
    lock:
      locked === true || !movesRoster
        ? null
        : actOf("Lock Roster", gateButton(row, "can_lock"), buildMusterLockCommand(operation)),
    lockNames: `locks the roster of operation #${operation} for good`,
  };
}
