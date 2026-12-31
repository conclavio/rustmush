// The strip that says where the ship is that the player is aboard, from `port.trade` `ship` (doc 53
// unit CL.32). Its twins are `TacSimVoyageStrip.cs` and the terminal's `voyage_strip.rs`, and
// `fixtures/voyage_strip.json` has the same words for all three.

import { formatVoyageRealCountdown, type PortTradeSnapshot, type PortVoyageSnapshot } from "./trade";

export type VoyageShip = Pick<PortTradeSnapshot, "berthState" | "hullPortName" | "voyage">;

/** How long ago the answer with the voyage came. The server's times count from there. */
const elapsedSecs = (voyage: PortVoyageSnapshot, nowMs: number): number =>
  Math.max(0, Math.floor((nowMs - (voyage.capturedAtMs ?? nowMs)) / 1_000));

/** The real seconds until she arrives, or null when the server did not say. */
export function secondsToArrival(voyage: PortVoyageSnapshot, nowMs: number): number | null {
  const left = voyage.etaRealSeconds ?? null;
  return left === null ? null : Math.max(0, left - elapsedSecs(voyage, nowMs));
}

/** How much of the passage is behind her now, from 0 to 1. The answer may be hours old. */
export function voyageProgress01(voyage: PortVoyageSnapshot | null, nowMs: number): number {
  const told = Math.max(0, Math.min(1, (voyage?.progressPermille ?? 0) / 1_000));
  const left = voyage?.etaRealSeconds ?? 0;
  if (!voyage || left <= 0) return told;
  return 1 - (1 - told) * ((secondsToArrival(voyage, nowMs) ?? 0) / left);
}

/** The passage that she is cleared for or on. Off the lanes the feed still names the one that she left. */
export const passageOf = (ship: VoyageShip): PortVoyageSnapshot | null =>
  ship.berthState === "free_flight" ? null : (ship.voyage ?? null);

/** Whether she is on her passage. */
export const isOnPassage = (ship: VoyageShip): boolean =>
  ship.berthState === "under_way" && passageOf(ship) !== null;

/** Whether the strip tells of more than the berth where she lies. */
export const isAwayOrCleared = (ship: VoyageShip & Pick<PortTradeSnapshot, "hullDocked">): boolean =>
  passageOf(ship) !== null || (Boolean(ship.berthState) && !ship.hullDocked);

/** `left` real seconds in words, or that nobody knows. A time that has passed is never one that is ahead. */
export function arrivesIn(left: number | null): string {
  if (left === null) return "arrival time unknown";
  return Math.floor(left) > 0 ? `arrives in ${formatVoyageRealCountdown(left)}` : "due now";
}

function arrives(voyage: PortVoyageSnapshot, nowMs: number): string {
  const left = secondsToArrival(voyage, nowMs);
  return left === null && voyage.etaIcDays ? `arrives in ${voyage.etaIcDays} IC days` : arrivesIn(left);
}

/** The strip. It never takes a ship that has stopped for one that arrived, and says so when the place is unknown. */
export function voyageLine(ship: VoyageShip, nowMs: number): string {
  const { voyage } = ship;
  const bound = voyage?.destination ? ` for ${voyage.destination}` : "";
  const at = (words: string): string => (ship.hullPortName ? `${words} at ${ship.hullPortName}` : words);
  switch (ship.berthState) {
    case "docked":
    case "settled": {
      const lies = at(ship.berthState === "docked" ? "Docked" : "Settled on the pad");
      if (voyage?.status !== "departing") return lies;
      return voyage.isHeld === true ? `${at("Held")}, cleared${bound}` : `Cleared${bound}`;
    }
    case "under_way": {
      if (!voyage) return "Under way";
      const leg = voyage.leg > 0 && voyage.legs > 0 ? ` · leg ${voyage.leg} of ${voyage.legs}` : "";
      return `Under way${bound}${leg} · ${arrives(voyage, nowMs)}`;
    }
    case "free_flight":
      return "In free flight";
    case "elsewhere":
      return "Stopped, at no port and on no passage";
    default:
      return "Where she is: unknown";
  }
}
