// The posture of a ship, the captives, the pilot's own condition and the claims of the Registry (doc 53 unit CL.38b): what
// `hulls`, `captives` and `crew_status` of `port.fleet` and `claims` of `port.operations` say, and what the player may do
// there, as `docs/interface/08-panel-feeds.md` describes it. The twin is Unity's `TacSimFieldDesk`. Both make the same rows
// with the same words, and `fixtures/field_desk_words.json` holds them to that. The rules are those of `bayDesk.ts`. In the
// terminal these commands are typed. The rigs, their cabs and their loans are in `squadFeeds.ts`.

import { gateButton, type FeedParams, type GateButton } from "../stores/portFeeds.svelte";
import { act, type BayAct, type BayGroup, type BayLine, bayTitle, deed, icTime, line, price, priced } from "./bayDesk";
import { icSpan, notesOf, until } from "./jobsDesk";
import { icRate } from "./icRate.svelte";
import { asRow, listOf, numberIn, said, type Row } from "./worldFeeds";

/** The claims of one site, by its name or its key. */
export const claimsAt = (site: string): FeedParams => ({ site });
/** The player's own claims and those of their organizations. */
export const OWN_CLAIMS: FeedParams = { own_claims_only: true };

const NOT_SAID_WHICH = "The server did not say which one it is.";
const NOT_SAID_WHERE = "The server did not say where it leaves them.";
const shut = (gate: GateButton, reason: string): GateButton => (gate.disabled ? gate : { offered: true, disabled: true, reason });

// ---- The pilot ----------------------------------------------------------------------------------

/** How long it is until `at`, as `+sortie/condition` tells it: whole hours, rounded up. */
function inAbout(at: unknown, now: unknown): string {
  const left = until(at, now);
  return left === null ? "in an unknown time" : `in about ${icTime(Math.ceil(Math.max(0, left) / 3_600), "hour")}`;
}

/** The player's own condition, and whether a recovery service may fetch them. */
export function conditionDesk(status: unknown, nowIc: unknown): BayGroup[] {
  const row = asRow(status);
  const lines: BayLine[] = [];
  if (row["record_unreadable"] === true) lines.push(line("Your record cannot be read, so nobody knows your condition.", true));
  else {
    const { condition } = row;
    const isFit = condition === "fit";
    lines.push(line(typeof condition === "string" ? `You are ${condition}.` : "Your condition is unknown.", !isFit));
    lines.push(place(row, nowIc));
    const bound = asRow(row["location"])["extract_from_ic"];
    if ((until(bound, nowIc) ?? 0) > 0) lines.push(line(`A recovery service may negotiate your release ${inAbout(bound, nowIc)}.`));
    if (row["extraction"] === undefined) lines.push(line("Whether somebody is on the way to you is unknown."));
    else if (row["extraction"] !== null) {
      const coming = asRow(row["extraction"]);
      const who = coming["forced"] === true ? "A pickup after your ejection" : "A recovery service";
      lines.push(line(`${who} takes you to ${said(coming["port_name"])} ${inAbout(coming["due_ic"], nowIc)}.`));
    }
    if (row["treatment"] === undefined) lines.push(line("Whether you are under treatment is unknown."));
    else if (row["treatment"] !== null) {
      const under = asRow(row["treatment"]);
      const room = under["medical"] === true ? ", in its medical room" : "";
      const waits = under["waiting_for_bed"] === true ? " Every bed of its medical room is taken, and it is sooner when one is free." : "";
      lines.push(line(`You are under treatment at ${said(under["port_name"])}${room}: fit again ${inAbout(under["due_ic"], nowIc)}, if you stay at the port.${waits}`));
    } else if (typeof condition === "string" && !isFit) lines.push(line("Treatment begins at the next port that you stand in."));
  }
  const { kind } = asRow(row["location"]);
  const does = kind === "captured" ? "Ask a recovery service to negotiate your release" : "Ask a recovery service to bring you to a port";
  const left = kind === "stranded" ? ": your unit, its cargo and its log stay where they are" : "";
  const gate = gateButton(row, "can_extract");
  lines.push(line("Somebody who is stranded or held can be fetched.", false, act("Request Extraction", deed(does, left, gate), "+sortie/extract", gate)));
  return [{ title: "Your condition", lines }];
}

function place(row: Row, nowIc: unknown): BayLine {
  if (row["location"] === null) return line("The field has nothing on you.");
  const at = asRow(row["location"]);
  const of = (name: string, id: string): string => `${said(at[name])} (${said(at[id])})`;
  switch (at["kind"]) {
    case "unit":
      return line(`You are aboard the ${of("unit_name", "unit_id")}.`);
    case "carrier":
      return line(`You are aboard the ${of("hull_name", "hull_id")}, which carries your unit.`);
    case "stranded":
      return line(`You are stranded on ${said(at["port_name"])} in the ${of("unit_name", "unit_id")}.`, true);
    case "port":
      return line(`You are at ${said(at["port_name"])}.`);
    case "captured":
      return line(`You are held aboard the ${of("carrier_name", "carrier_id")}, in the custody of ${said(at["captor_name"])}.`, true);
    case "processing": {
      const fee = at["charge_obligation_id"] === null ? "" : ` The release fee is charged: debt ${said(at["charge_obligation_id"])}.`;
      return line(`You are in processing at ${said(at["port_name"])}, and free ${inAbout(at["release_due_ic"], nowIc)}.${fee}`, true);
    }
    default:
      return line("Where you are is unknown.");
  }
}

/** When a captive may ask for extraction. No hint tells of it. */
export function conditionTimes(status: unknown, frame: Row): { expiresUtc: number | null }[] {
  const left = until(asRow(asRow(status)["location"])["extract_from_ic"], frame["now_ic"]);
  const nowUtc = numberIn(frame["now_utc"]);
  return left === null || nowUtc === null ? [] : [{ expiresUtc: nowUtc + left / icRate() }];
}

// ---- The ship and whom she holds ----------------------------------------------------------------

/** On what a mind flies the ship that the player commands. */
export function postureDesk(hulls: unknown, frame: Row): BayGroup[] {
  const alone = (text: string): BayGroup[] => [{ title: "Her posture", lines: [line(text)] }];
  if (frame["commanded_hull_id"] === null) return alone(said(frame["no_ship_text"], "You command no ship."));
  const row = listOf(hulls)?.find((hull) => hull["is_commanded"] === true);
  if (!row) return alone("Which ship you command is unknown.");
  const { posture } = row;
  const now =
    typeof posture === "string"
      ? `While her crew has no link, a mind flies her on ${posture.toUpperCase()}.`
      : posture === null
        ? "Her posture is not told to you."
        : "Her posture is unknown.";
  const gate = gateButton(row, "may_set_posture");
  const orders = (["return", "guard", "hold"] as const)
    .filter((word) => word !== posture)
    .map((word) => {
      const names = `Order the ${said(row["hull_name"])} to ${word.toUpperCase()}`;
      const label = word.charAt(0).toUpperCase() + word.slice(1);
      return line(`She can fly on ${word.toUpperCase()}.`, false, act(label, names, `+ship/posture ${word}`, gate, false));
    })
    .filter(({ act: order }) => order !== null);
  return [{ title: `The posture of the ${bayTitle(row)}`, lines: [line(now), ...orders] }];
}

const isId = (value: unknown): boolean => typeof value === "string" && /^#\d+$/.test(value);

/** Whom the player holds. */
export function captivesDesk(captives: unknown, nowIc: unknown): BayGroup[] {
  const notes = notesOf(captives, "You hold nobody aboard.");
  const groups = (listOf(captives) ?? []).map((row): BayGroup => {
    const name = said(row["person_name"]);
    const to = asRow(row["released_to"]);
    const leaves =
      to["kind"] === "port"
        ? `they are set down in the arrivals of ${said(to["port_name"])}`
        : to["kind"] === "carrier"
          ? `they stay aboard the ${said(to["hull_name"])} as a passenger`
          : null;
    const known = isId(row["person_id"]);
    const told = gateButton(row, "can_release");
    // Nobody ends what they were not told of (Q-53-7).
    const gate = !known ? shut(told, NOT_SAID_WHICH) : leaves === null ? shut(told, NOT_SAID_WHERE) : told;
    const release = act("Release", deed(`Release ${name}`, `: ${leaves}`, gate), `+ship/release ${said(row["person_id"])}`, gate);
    const held = `Held aboard the ${said(row["carrier_name"])}, ${said(row["condition"])}, for ${icSpan(until(nowIc, row["since_ic"]))}.`;
    return { title: `${name} (${said(row["person_id"])})`, lines: [line(held, false, release)] };
  });
  return notes.length > 0 ? [{ title: "Captives", lines: notes }, ...groups] : groups;
}

// ---- Claims -------------------------------------------------------------------------------------

const blockAt = (row: Row): string => `block ${said(row["block"])} at ${said(row["port_name"])}`;
const words = (value: unknown): string => said(value).replaceAll("_", " ");

/** What the Registry tells of a claim of a player. */
function claimWords(claim: Row, nowIc: unknown): BayLine[] {
  const lines = [
    claim["lapsing"] === true
      ? line("Its term has ended, and it lapses.", true)
      : line(`Its term runs ${icSpan(until(claim["term_end_ic"], nowIc))} more.`),
  ];
  const [worked, floor] = [numberIn(claim["worked_t"]), numberIn(claim["floor_t"])];
  if (claim["record_unreadable"] === true) lines.push(line("What was worked on it cannot be read.", true));
  else if (worked !== null && floor !== null) lines.push(line(`Worked ${worked} of ${floor} t this term.`));
  else if (claim["worked_t"] === undefined || claim["floor_t"] === undefined) lines.push(line("What was worked on it is unknown."));
  if (typeof claim["declared_ore"] === "string") lines.push(line(`Declared for ${words(claim["declared_ore"])}.`));
  if (typeof claim["contest_until_ic"] === "number") {
    lines.push(line(`It can be contested for ${icSpan(until(claim["contest_until_ic"], nowIc))} more.`));
  }
  return lines;
}

const paperWords = (paper: Row): string => `a paper of ${words(paper["issuer"])}, which is ${said(paper["state"])}`;

/** An act on a claim that costs a fee, or nothing. Without the block and the site no command can name it. */
function claimAct(row: Row, verb: "renew" | "release" | "contest", label: string, does: string, cost: string | null, command: string): BayAct {
  const told = gateButton(row, `can_${verb}`);
  const known = /^[A-P]$/.test(said(row["block"])) && /^[a-z0-9_.]+$/.test(said(row["site"]));
  const gate = known ? (cost === null ? told : priced(told, cost)) : shut(told, NOT_SAID_WHICH);
  return act(label, deed(does, cost === null ? "" : `, for ${cost}`, gate), command, gate);
}

const renewOf = (list: Row, row: Row): BayAct =>
  claimAct(row, "renew", "Renew", `Renew ${blockAt(row)} for one more term`, price(list, "renew_fee", false), `+claim/renew ${said(row["site"])} ${said(row["block"])} go`);

const contestOf = (list: Row, row: Row): BayAct =>
  claimAct(row, "contest", "Contest", `Contest ${blockAt(row)}: the claim is yours for one term`, price(list, "stake_fee", false), `+claim/contest ${said(row["block"])} go`);

const isOwn = (row: Row): boolean => row["record_unreadable"] === true || asRow(row["claim"])["is_own"] === true;

/** The player's claims, what the Registry asks for, and the blocks that their rigs stand in. */
export function claimsDesk(claims: unknown, nowIc: unknown): BayGroup[] {
  const list = asRow(claims);
  const own = listOf(claims)?.filter(isOwn);
  const held = numberIn(list["claims_held"]);
  const [stake, renew] = [price(list, "stake_fee", false), price(list, "renew_fee", false)];
  const lines = [
    line(held === null ? "How many claims you hold is unknown." : `You hold ${held} of at most ${said(list["max_claims"])} claims.`),
    line(`A stake with its first term costs ${stake}, and so does a contest. One more term costs ${renew}.`),
    ...notesOf(own ? { ...list, rows: own } : claims, "The Registry has no claim of yours."),
  ];
  return [{ title: "Your claims", lines }, ...(own ?? []).map((row) => ownClaim(list, row, nowIc)), ...stakes(list, stake)];
}

function ownClaim(list: Row, row: Row, nowIc: unknown): BayGroup {
  const title = `Block ${said(row["block"])} at ${said(row["port_name"])}`;
  if (row["record_unreadable"] === true) return { title, lines: [line("Its record cannot be read, so it may be yours.", true)] };
  const claim = asRow(row["claim"]);
  const lines =
    claim["player_held"] === false ? [line(`${said(asRow(claim["holder"])["name"])} holds it, an organization of yours.`)] : claimWords(claim, nowIc);
  if (row["paper"]) lines.push(line(`It is under ${paperWords(asRow(row["paper"]))}.`, true));
  const release = `Release ${blockAt(row)}: the claim ends now, and the Registry takes no stake on it from you for some days`;
  const acts = [
    line("The Registry can add a term.", false, renewOf(list, row)),
    line("You can give it up.", false, claimAct(row, "release", "Release", release, null, `+claim/release ${said(row["site"])} ${said(row["block"])} go`)),
  ];
  return { title, lines: [...lines, ...acts.filter(({ act: it }) => it !== null)] };
}

function stakes(list: Row, cost: string): BayGroup[] {
  const title = "The blocks that your rigs stand in";
  const rows = listOf(list["stakes"]);
  if (rows === null) return [{ title, lines: [line("Whether a rig of yours stands in a block is unknown.")] }];
  if (rows.length === 0) return [];
  const lines = rows.map((row) => {
    const rig = `Rig ${said(row["slot"])}`;
    const at = row["block"] === null ? "in no block" : `in ${blockAt(row)}`;
    const told = gateButton(row, "can_stake");
    const gate = numberIn(row["slot"]) === null ? shut(told, NOT_SAID_WHICH) : priced(told, cost);
    const names = deed(row["block"] === null ? "Stake a block" : `Stake ${blockAt(row)}`, `, for ${cost}`, gate);
    return line(`${rig} stands ${at}.`, false, act("Stake", names, `+claim/stake ${said(row["slot"])} go`, gate));
  });
  return [{ title, lines }];
}

/** Who holds what at each site of the answer, as `+registry` prints it. */
export function registryDesk(claims: unknown, nowIc: unknown): BayGroup[] {
  const list = asRow(claims);
  const rows = listOf(claims);
  const sites = listOf(list["sites"]);
  if (rows === null || sites === null) return [{ title: "The Registry", lines: [line("What the Registry has is unknown.")] }];
  return sites.map((site) => {
    const held = rows.filter((row) => row["site"] === site["site"]);
    const open = numberIn(site["open_block_count"]);
    const commons = numberIn(site["commons_block_count"]);
    const free = open === null || commons === null ? "How many blocks nobody claims is unknown." : `Nobody claims ${blocks(open, "open")} and ${blocks(commons, "common")}.`;
    const lines = [...held.map((row) => registryLine(list, row, nowIc)), ...notesOf({ ...list, rows: held }, "No block is under claim."), line(free)];
    return { title: `The Registry at ${said(site["port_name"])}`, lines };
  });
}

const blocks = (count: number, kind: string): string => `${count} ${kind} block${count === 1 ? "" : "s"}`;

function registryLine(list: Row, row: Row, nowIc: unknown): BayLine {
  const block = `Block ${said(row["block"])}`;
  if (row["record_unreadable"] === true) return line(`${block}: its record cannot be read.`, true);
  const paper = row["paper"] ? paperWords(asRow(row["paper"])) : "";
  if (row["claim"] === null) return line(`${block}: nobody holds it. It is under ${paper || "no paper"}.`);
  const claim = asRow(row["claim"]);
  const holder = `held by ${said(asRow(claim["holder"])["name"])}${claim["is_own"] === true ? " (yours)" : ""}`;
  const told = claim["player_held"] === false ? [] : claimWords(claim, nowIc).map(({ text }) => text);
  const sentences = [`${block}: ${holder}.`, ...told, ...(paper ? [`It is under ${paper}.`] : [])];
  return line(sentences.join(" "), false, contestOf(list, row));
}

/** What the planner cards read of a claim that the player holds. */
export interface ClaimFacts {
  site: string;
  /** The word that the `+ship` commands take for the site. */
  venue: string;
  block: string;
  workedT: number;
  floorT: number;
  workedPct: number;
  renew: BayAct;
}

export interface ClaimsFacts {
  /** Those of which the tonnes are known. */
  claims: ClaimFacts[];
  /** How many more the player holds. */
  unread: number;
  /** The blocks whose record cannot be read. Nobody knows whose they are. */
  dark: number;
  /** The most that the player may hold, or null when it is unknown. */
  cap: number | null;
  held: number | null;
  renewFeeMinor: number | null;
  /** The contests that are open to the player now. */
  contests: BayAct[];
}

export const canRenew = (claim: Pick<ClaimFacts, "renew">): boolean => !claim.renew.gate.disabled;

/** Null while nothing is known of them. */
export function claimFacts(claims: unknown): ClaimsFacts | null {
  const list = asRow(claims);
  const rows = listOf(claims);
  if (rows === null) return null;
  const dark = rows.filter((row) => row["record_unreadable"] === true);
  const own = rows.filter((row) => !dark.includes(row) && isOwn(row) && asRow(row["claim"])["player_held"] !== false);
  const facts = own.flatMap((row): ClaimFacts[] => {
    const [workedT, floorT] = [numberIn(asRow(row["claim"])["worked_t"]), numberIn(asRow(row["claim"])["floor_t"])];
    if (workedT === null || floorT === null) return [];
    const workedPct = floorT > 0 ? Math.min(100, Math.round((workedT * 100) / floorT)) : 100;
    return [{ site: said(row["port_name"]), venue: said(row["venue"]), block: said(row["block"]), workedT, floorT, workedPct, renew: renewOf(list, row) }];
  });
  return {
    claims: facts,
    unread: own.length - facts.length,
    dark: dark.length,
    cap: numberIn(list["max_claims"]),
    held: numberIn(list["claims_held"]),
    renewFeeMinor: numberIn(list["renew_fee_minor"]),
    contests: rows.filter((row) => row["can_contest"] === true).map((row) => contestOf(list, row)).filter(({ gate }) => !gate.disabled),
  };
}

/** The sites of the player's claims, to sail to. */
export function claimSites(claims: unknown): { venue: string; name: string }[] {
  const own = (listOf(claims) ?? []).filter((row) => asRow(row["claim"])["is_own"] === true && typeof row["venue"] === "string");
  return [...new Map(own.map((row) => [said(row["venue"]), said(row["port_name"])]))].map(([venue, name]) => ({ venue, name }));
}

/** What the planner cards read of the player's rigs. */
export interface RigFacts {
  count: number;
  /** The loans of Occator that are in force. */
  loans: number;
  /** A rig waits for the player to sign for its loans. */
  toSign: boolean;
}

export function rigFacts(rigs: unknown): RigFacts | null {
  const rows = listOf(rigs)?.filter((row) => row["is_reached_by_tv"] !== null);
  if (!rows) return null;
  const loans = rows.flatMap((row) => listOf(row["loans"]) ?? []).filter((loan) => loan["is_allowed"] === true);
  return { count: rows.length, loans: loans.length, toSign: rows.some((row) => row["can_sign_loans"] === true) };
}

/** Where each of the player's rigs is, by its mark: `bay`, `ground` or `away`. The map of a site does not say which are away. */
export function rigPlaces(rigs: unknown): ReadonlyMap<string, string> {
  return new Map((listOf(rigs) ?? []).map((row) => [said(row["mark"]), said(asRow(row["where"])["kind"])]));
}
