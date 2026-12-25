// The Co-op's yard (doc 53 unit CL.35b): what it would do with the ship that the player commands, and why not, as `refit`
// in `hulls` of `port.fleet` says it. The twin is Unity's `TacSimRefitDesk`. Both make the same rows with the same words,
// and `fixtures/refit_desk_words.json` holds them to that. The rules are those of `bayDesk.ts`. In the terminal
// `+coop/refit` is typed.

import { gateButton } from "../stores/portFeeds.svelte";
import { act, type BayGroup, type BayLine, bayTitle, deed, line } from "./bayDesk";
import { listOf, said, type Row, UNKNOWN } from "./worldFeeds";

const TITLE = "The Co-op's yard";
/** The yard takes no money and no time, so the feed has no figure of either. */
const FREE = ". The yard takes no money and no time for it";

/** What she becomes, in the words with which the yard answers. */
const BECOMES: Readonly<Record<string, readonly [name: string, what: string]>> = {
  prospector: ["Dray-P", "a vehicle bay aft of the hold, which is smaller then"],
  standard: ["standard Dray", "her bay is sealed, and the hold has its full size again"],
};

/** The desk of the ship that the player commands. */
export function refitDesk(hulls: unknown, frame: Row): BayGroup[] {
  const alone = (text: string): BayGroup[] => [{ title: TITLE, lines: [line(text)] }];
  if (frame["commanded_hull_id"] === null) return alone(said(frame["no_ship_text"], "You command no ship."));
  const row = listOf(hulls)?.find((hull) => hull["is_commanded"] === true);
  if (!row) return alone("Which ship you command is unknown.");
  const kind = said(row["class"]);
  const lines = [line(kind === UNKNOWN ? "Her class is unknown." : `She is a ${kind}.`), ...choices(row)];
  return [{ title: `${TITLE} and the ${bayTitle(row)}`, lines }];
}

function choices(row: Row): BayLine[] {
  if (row["refit"] === null) return [line("What the yard would do with her is not told to you.")];
  const rows = listOf(row["refit"]);
  if (rows === null) return [line("What the yard would do with her is unknown.")];
  if (rows.length === 0) return [line("No yard refits a Dray on this world.")];
  return rows.map((choice) => {
    const to = said(choice["to"]);
    const [name, what] = BECOMES[to] ?? [to, null];
    const gate = gateButton(choice, "can_refit");
    const names = deed(`Refit the ${said(row["hull_name"])} as a ${name}`, FREE, gate);
    return line(what ? `A ${name}: ${what}.` : `A ${name}.`, false, act("Refit", names, `+coop/refit ${to}`, gate));
  });
}
