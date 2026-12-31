// The berth for a mind (doc 53 unit CL.36b): which mind is sealed aboard the ship that the player commands, as `mind` in
// `hulls` of `port.fleet` says it, and the acts that seal and unseal one. The twin is Unity's `TacSimMindBerth`. Both make
// the same rows with the same words, and `fixtures/mind_berth_words.json` holds them to that. The rules are those of
// `bayDesk.ts`. In the terminal `+ship/mind` is typed.

import { gateButton, type GateButton } from "../stores/portFeeds.svelte";
import { act, type BayAct, type BayGroup, type BayLine, bayTitle, line } from "./bayDesk";
import { asRow, listOf, said, type Row } from "./worldFeeds";

const HELD = "She is held as she is while the claim stands, so no yard changes her fit.";
const NO_LICENSE = "Type the number of a license.";
const NO_ORGANIZATION = "Write the organization in one word, or its number.";

/** The desk of the ship that the player commands. `license` and `organization` are what they typed. */
export function mindBerth(hulls: unknown, frame: Row, license: string, organization: string): BayGroup[] {
  const alone = (text: string): BayGroup[] => [{ title: "Mind aboard", lines: [line(text)] }];
  if (frame["commanded_hull_id"] === null) return alone(said(frame["no_ship_text"], "You command no ship."));
  const row = listOf(hulls)?.find((hull) => hull["is_commanded"] === true);
  if (!row) return alone("Which ship you command is unknown.");
  const text = "The number of a license names the mind to seal.";
  const lines = [...told(row), line("Unsealing closes the claim.", false, unseal(row)), line(text, false, seal(row, license, organization))];
  return [{ title: `Mind aboard the ${bayTitle(row)}`, lines }];
}

/** What `+ship/mind` tells of her, in its words. */
function told(row: Row): BayLine[] {
  const ship = said(row["hull_name"]);
  if (row["mind"] === undefined) return [line(`Whether a mind is aboard the ${ship} is unknown.`)];
  if (row["mind"] === null) return [line(`Whether a mind is aboard the ${ship} is not told to you.`)];
  const mind = asRow(row["mind"]);
  if (mind["record_unreadable"] === true) return [line(`The record of the mind aboard the ${ship} cannot be read.`, true)];
  const [name, license] = [said(mind["name"]), said(mind["license_id"])];
  const none = line(`No mind is sealed aboard the ${ship}. If you lose your link, the house default takes her home.`);
  const words: Record<string, BayLine[]> = {
    none: [none],
    refused: [line(`The Registry did not admit the last mind you asked to seal aboard the ${ship}.`, true), none],
    admitting: [line(`The Registry is admitting license ${license}'s claim on the ${ship}.`)],
    aboard: [
      line(`${name} is sealed aboard the ${ship} under license ${license}. It has her helm and sensors while her crew has no link, until she next docks at a port.`),
    ],
    unfit: [line(`${name} was sealed aboard the ${ship}. It no longer fits her; its claim is being closed.`, true)],
    closing: [line(`The claim on the mind last sealed aboard the ${ship} is closing.`)],
  };
  const lines = words[said(mind["state"])] ?? [line(`The mind aboard the ${ship}: ${said(mind["state"])}.`)];
  return mind["holds_hull"] === true ? [...lines, line(HELD, true)] : lines;
}

function unseal(row: Row): BayAct {
  const names = `Unseal the mind aboard the ${said(row["hull_name"])}: its claim closes and the license's seat is free`;
  return act("Unseal", names, "+ship/mind off go", gateButton(row, "can_unseal"));
}

function seal(row: Row, license: string, organization: string): BayAct {
  const id = /^#?0*([1-9]\d{0,14})$/.exec(license.trim())?.[1];
  const org = organization.trim();
  const gate = gateButton(row, "can_seal");
  const missing = !id ? NO_LICENSE : org !== "" && !/^#?[A-Za-z0-9][A-Za-z0-9_.-]{0,47}$/.test(org) ? NO_ORGANIZATION : null;
  const open: GateButton = gate.disabled || missing === null ? gate : { offered: true, disabled: true, reason: missing };
  const does = `Seal license ${id ?? "(none)"} aboard the ${said(row["hull_name"])}${org ? ` for ${org}` : ""}`;
  const names = `${does}: its mind takes her helm and sensors while her crew has no link, and holds a seat of the license until she next docks at a port`;
  return act("Seal", open.disabled ? does : names, `+ship/mind filed:${id ?? ""}${org ? ` org=${org}` : ""} go`, open);
}
