// The legs of a passage (doc 53 unit CL.53), from `hulls` of `port.fleet`: where each ends and when she gets there, for every
// ship on the player's list that is on her passage or has stopped on the way. A captain needs no seat on the bridge for it.
// The twins are Unity's `TacSimVoyageLegs` and `voyage_legs.rs` of the terminal, and `fixtures/voyage_legs_words.json` holds
// the three to the same words. The strip of the ship that the player is aboard is `voyageStrip.ts`.

import { type BayGroup, type BayLine, bayTitle, line } from "./bayDesk";
import { icRate } from "./icRate.svelte";
import { secondsTo } from "./travelFeeds";
import { arrivesIn } from "./voyageStrip";
import { asRow, listOf, said, type Row } from "./worldFeeds";

/** No hint says that something on the way holds her, so she is asked for again this long after the end of a leg was due. */
const MOVED_ON_SECS = 60;

/** A group for each ship with something to tell, `passed` seconds after the answer. None for one that lies at a berth. */
export function voyageLegs(hulls: unknown, frame: Row, passed: number): BayGroup[] {
  return (listOf(hulls) ?? []).flatMap((row) => {
    const lines = passage(asRow(row["voyage"]), frame, passed);
    return lines.length > 0 ? [{ title: `The passage of the ${bayTitle(row)}`, lines }] : [];
  });
}

function passage(voyage: Row, frame: Row, passed: number): BayLine[] {
  const why = voyage["stopped_text"];
  const stopped = typeof why === "string";
  const lines = stopped
    ? [line(`Her passage stopped: ${why}`, true), line("She goes no further until she is towed in or staff place her.")]
    : [];
  const legs = listOf(voyage["legs"]);
  if (legs === null) return [...lines, line("The legs of her passage are unknown.")];
  const ends = (leg: Row): string => {
    if (leg["is_done"] === true) return "passed";
    if (leg["is_done"] !== false) return "whether she has passed it is unknown";
    return stopped ? "not reached" : arrivesIn(secondsTo(leg["due_ic"], frame["now_ic"], icRate(), passed));
  };
  return [...lines, ...legs.map((leg, at) => line(`Leg ${at + 1} to ${said(leg["to_name"])}: ${ends(leg)}`))];
}

/** In how many seconds after the answer to ask again, or null when no leg has its end ahead. */
export function nextLegIn(hulls: unknown, frame: Row): number | null {
  const legs = (listOf(hulls) ?? []).flatMap((row) => listOf(asRow(row["voyage"])["legs"]) ?? []);
  const times = legs.flatMap((leg) => secondsTo(leg["due_ic"], frame["now_ic"], icRate(), 0) ?? []);
  const ahead = times.map(Math.floor).filter((left) => left > 0);
  return ahead.length > 0 ? Math.min(...ahead) + MOVED_ON_SECS : null;
}
