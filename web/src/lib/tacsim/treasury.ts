// What the Co-op's desk, the license, the treasury and the lots show (doc 53 unit CL.39), from `port.finance` and from
// `license` of `port.operations`, as `docs/interface/08-panel-feeds.md` describes them. The server decides what a player
// may do. A field that is not there reads as "unknown", never as zero or "no". The twins are `TacSimTreasury.cs` and the
// terminal's `treasury_desk.rs`, and all three say the same words.

import { fmtDuration } from "../render";
import { gateButton, type GateButton } from "../stores/portFeeds.svelte";
import type { LicenseStanding, ParsedCoopStatement } from "./economy";
import { type Act, actOf, offAct } from "./squadFeeds";
import { soonest } from "./tradeFeeds";
import { icRate } from "./icRate.svelte";
import { asRow, listOf, numberIn, said, UNKNOWN, type Row } from "./worldFeeds";

/** The lists of the treasury, in the order in which they show. */
export const TREASURY = ["accounts", "approvals", "holds", "obligations", "contracts"] as const;
export type TreasuryList = (typeof TREASURY)[number];

/** The title of each list, and what it says when it has no row. */
export const TREASURY_WORDS: Record<TreasuryList, readonly [title: string, empty: string]> = {
  accounts: ["Accounts", "You have no account."],
  approvals: ["Approvals", "No payment waits for your signature."],
  holds: ["Money Set Aside", "No money is set aside."],
  obligations: ["Debts", "Nobody owes anything here."],
  contracts: ["Contracts", "You have no contract."],
};
export const NO_LOTS = "No lot lies in your vaults.";

/** An act without `names` takes one press, and another a second one, which says what it does. */
export interface DeskAct extends Act {
  readonly names: string;
}

export const offDesk = (label: string, reason: string): DeskAct => ({ ...offAct(label, reason), names: "" });

/** `complete` says that the player reads every figure that they agree to (Q-53-7). */
export function deskAct(label: string, gate: GateButton, command: string | null, names: string, complete: boolean): DeskAct {
  if (!gate.disabled && command !== null && !complete) return offDesk(label, "The server did not say all of its terms.");
  return { ...actOf(label, gate, command), names };
}

/** A row of a desk. */
export interface DeskCard {
  key: string;
  title: string;
  lines: string[];
  acts: DeskAct[];
}

const DAY = 86_400;
const text = (value: unknown): boolean => typeof value === "string";
/** The number of a row as a command takes it, or null. */
const idIn = (row: Row): number | null => (Number.isInteger(row["id"]) ? (row["id"] as number) : null);

/** The reader or the organization that they act for. `mine` and `of` are the two ways to say it. */
export function whose(row: Row, mine: string, of: (name: string) => string = (name) => name): string {
  if (row["is_personal"] === true) return mine;
  if (row["is_personal"] !== false) return of(UNKNOWN);
  return of(said(row["organization_name"], "an organization that is hidden from you"));
}

/** Someone or something that a row names. */
export function party(who: unknown): string {
  const { kind, id, name } = asRow(who);
  if (kind === "account") {
    if (text(name)) return `${said(name)} (account #${said(id)})`;
    return id === null ? "an account that you may not look at" : `account #${said(id)}`;
  }
  if (kind === "contract") return id === null ? "a contract that you may not read" : `contract #${said(id)} "${said(name)}"`;
  return said(name, "somebody who is not named to you");
}

/** When a moment of the row comes, on its own clock. */
export function when(deadline: unknown, frame: Row): string {
  const { clock, at } = asRow(deadline);
  if (clock === "manual") return "when the one who is owed says so";
  const now = clock === "ic" ? frame["now_ic"] : clock === "utc" ? frame["now_utc"] : null;
  if (typeof at !== "number" || typeof now !== "number") return `at an ${UNKNOWN} time`;
  if (at <= now) return "now";
  return `in ${fmtDuration(at - now)}${clock === "ic" ? " (IC)" : ""}`;
}

/** The server looks for what has run out every half minute, so the answer is new one minute after. */
const PASSED_SECS = 60;

/** The real seconds until the next time in these rows has passed that no hint tells of, or null. */
export function nextDeskTime(section: unknown, frame: Row): number | null {
  const [utc, ic] = [numberIn(frame["now_utc"]), numberIn(frame["now_ic"])];
  const left = (at: unknown, now: number | null, rate: number): number[] =>
    typeof at === "number" && now !== null && at > now ? [(at - now) / rate + PASSED_SECS] : [];
  const rows = listOf(section) ?? [asRow(section)];
  return soonest(
    rows.flatMap((row) => [
      ...left(row["expires_utc"], utc, 1),
      ...left(row["until_utc"], utc, 1),
      ...left(row["expires_ic"], ic, icRate()),
      ...left(row["lapses_ic"], ic, icRate()),
      ...left(row["opens_ic"], ic, icRate()),
      ...left(row["closes_ic"], ic, icRate()),
      ...[row["due"], row["expires"], row["deadline"]].flatMap((deadline) => {
        const { clock, at } = asRow(deadline);
        return clock === "ic" ? left(at, ic, icRate()) : clock === "utc" ? left(at, utc, 1) : [];
      }),
    ]),
  );
}

// ---- The Co-op ----------------------------------------------------------------------------------

export const NO_CHARTER = "You hold no charter.";
export const NO_OFFER = "The Co-op has no program here.";

/** The charter, which is `coop`. */
export function charterCard(coop: unknown): DeskCard {
  const row = asRow(coop);
  if (row["record_unreadable"] === true) {
    return { key: "charter", title: "Your charter cannot be read.", lines: [], acts: [] };
  }
  const ship = said(row["hull_name"]);
  const { reaction_mass_t: mass, crew_days: days } = asRow(row["release_forfeits"]);
  const amount = (value: unknown): string => said(value, "an amount that cannot be read");
  const stores = `${amount(mass)} t of reaction mass and ${amount(days)} crew-days of stores`;
  const lines = [
    `The Co-op takes ${said(row["share_words"])} of the trading margin. The buyout is ${said(row["buyout_text"])}.`,
    `Sales: ${said(row["sales"])}, with a margin of ${said(row["margin_text"])}. The Co-op has had ${said(row["shares_text"])} of it.`,
  ];
  const gap = row["buyout_gap_minor"];
  if (gap === 0) lines.push("You have enough for the buyout.");
  else if (gap !== null) lines.push(`You still have to save ${said(row["buyout_gap_text"])}.`);
  else if (row["in_force"] === true) lines.push("What you still have to save cannot be read.");
  if (row["release_forfeits"] !== null) lines.push(`Handing her back leaves aboard: ${stores}.`);
  return {
    key: "charter",
    title: `${ship} (${said(row["mark"])}) — ${charterWords(row)}`,
    lines,
    acts: [
      deskAct(
        "Buy Her Out",
        gateButton(row, "can_buy_out"),
        "+coop/buyout",
        `pays ${said(row["buyout_text"])} and takes the ship's title`,
        text(row["buyout_text"]),
      ),
      deskAct(
        "Hand Her Back",
        gateButton(row, "can_release"),
        "+coop/release",
        `gives up the ${ship}, with ${stores}`,
        text(row["hull_name"]) && typeof mass === "number" && typeof days === "number",
      ),
    ],
  };
}

/** What the player has saved for the buyout, as a share of its price. Null when there is nothing to save for, or it is unknown. */
export function savedShare(coop: unknown): number | null {
  const { buyout_gap_minor: gap, buyout_minor: price } = asRow(coop);
  return typeof gap === "number" && typeof price === "number" && price > 0 ? Math.max(0, price - gap) / price : null;
}

function charterWords(row: Row): string {
  const { status, in_force: stands, title_is_own: own } = row;
  switch (status) {
    case "active":
      return stands === true ? "in force" : stands === false ? "not in force" : UNKNOWN;
    case "buyout_pending":
      return "the buyout is being entered";
    case "graduated":
      return own === true
        ? "bought out, and the ship is yours"
        : own === false
          ? "bought out, and the ship is not yours any more"
          : "bought out";
    case "revoked":
      return "ended";
    default:
      return UNKNOWN;
  }
}

/** What the Co-op offers to one who signs now, which is `coop_offer`. `ship` is the name for the new ship. */
export function offerCard(offer: unknown, ship: string): DeskCard {
  const row = asRow(offer);
  const [stake, share, buyout] = [said(row["stake_text"]), said(row["share_words"]), said(row["buyout_text"])];
  const pays = row["pays_stake"];
  const hold = typeof row["cargo_limit_kg"] === "number" ? `${row["cargo_limit_kg"] / 1_000} t` : UNKNOWN;
  const next = row["ship_class"] === null ? "" : ` The next one is a ${said(row["ship_class"])} with a hold of ${hold}.`;
  const idle = typeof row["dormancy_utc_secs"] === "number" ? fmtDuration(row["dormancy_utc_secs"]) : UNKNOWN;
  const gate = gateButton(row, "can_enroll");
  const name = ship.trim();
  return {
    key: "offer",
    title: "What the Co-op offers",
    lines: [
      pays === true
        ? `It pays you a stake of ${stake}.`
        : pays === false
          ? `It pays an account its stake of ${stake} once, and yours has had it.`
          : `Its stake is ${stake}. Whether it pays it to you ${pays === null ? "cannot be read" : `is ${UNKNOWN}`}.`,
      `It takes ${share} of the trading margin until you buy the ship out for ${buyout}.`,
      `Free ships: ${said(row["free_ship_count"])} of ${said(row["ship_count"])}.${next}`,
      `A charter ends after ${idle} without a departure, and the Co-op takes the ship back.`,
      `One signs at the ${said(row["office_name"])} in ${said(row["port_name"])}.`,
    ],
    acts: [
      !gate.disabled && name === ""
        ? offDesk("Sign On", "Give the ship a name first.")
        : deskAct(
            "Sign On",
            gate,
            `+coop/enroll ${name}`,
            `signs on with the ${name}: the Co-op takes ${share} of the trading margin, the buyout is ${buyout}, ` +
              `and it takes the ship back after ${idle} without a departure`,
            text(row["share_words"]) && text(row["buyout_text"]) && idle !== UNKNOWN,
          ),
    ],
  };
}

/** The charter for the planners of the trade window. `credit` is the account that pays the buyout. */
export function coopStatement(coop: unknown, credit: unknown): ParsedCoopStatement {
  const row = asRow(coop);
  const account = asRow(credit);
  const { status, in_force: stands } = row;
  const buyoutMinor = numberIn(row["buyout_minor"]) ?? 0;
  const pays = account["id"] === row["credit_account_id"] ? numberIn(account["available_minor"]) : null;
  const charterStatus =
    status === "graduated"
      ? "bought_out"
      : status === "revoked"
        ? "ended"
        : status === "buyout_pending"
          ? "buyout_pending"
          : status === "active" && stands === true
            ? "in_force"
            : "none";
  return {
    hasStatement: status !== undefined,
    noCharter: coop === null,
    hullName: text(row["hull_name"]) ? said(row["hull_name"]) : null,
    mark: text(row["mark"]) ? said(row["mark"]) : null,
    sharePermille: numberIn(row["share_permille"]) ?? 0,
    buyoutMinor,
    cashAvailableMinor: pays ?? 0,
    hasCashAccount: pays !== null,
    charterStatus,
    charterStatusLabel: capital(charterWords(row)),
    canBuyout: row["can_buy_out"] === true,
    shortfallMinor: numberIn(row["buyout_gap_minor"]) ?? 0,
  };
}

const capital = (words: string): string => words.charAt(0).toUpperCase() + words.slice(1);

// ---- The prospecting license --------------------------------------------------------------------

export const LICENSE_BUY = "+license/buy go";

export interface LicenseCard extends DeskCard {
  /** `none`, `in force, 24 IC days left`. */
  words: string;
  tone: "ok" | "warn" | "bad" | "info";
}

/** The reader's license, which is `license` of `port.operations`. */
export function licenseCard(license: unknown): LicenseCard {
  const row = asRow(license);
  const { status } = row;
  const left = numberIn(row["remaining_ic_secs"]);
  const days = `${left === null ? UNKNOWN : Math.floor(left / DAY)} IC days left`;
  const [words, tone]: [string, LicenseCard["tone"]] =
    row["record_unreadable"] === true
      ? ["cannot be read", "info"]
      : status === "in_force"
        ? [`in force, ${days}`, "ok"]
        : status === "grace"
          ? [`it has ended, and its grace has ${days}`, "warn"]
          : status === "unlicensed"
            ? ["none", "bad"]
            : status === "lapsed" || status === "suspended"
              ? [status, "bad"]
              : status === "other_character"
                ? ["held by another character of your account", "bad"]
                : [UNKNOWN, "info"];
  const label = status === "in_force" || status === "grace" ? "Extend License" : "Buy License";
  const [fee, term] = [said(row["fee_text"]), said(row["term_ic_days"])];
  return {
    key: "license",
    title: `Prospecting license: ${words}`,
    words,
    tone,
    lines: [`It costs ${fee} for ${term} IC days, and has a grace of ${said(row["grace_ic_days"])} IC days after them.`],
    acts: [
      deskAct(
        label,
        gateButton(row, "can_buy"),
        LICENSE_BUY,
        `pays ${fee} for ${term} IC days of the prospecting license`,
        text(row["fee_text"]) && typeof row["term_ic_days"] === "number",
      ),
    ],
  };
}

/** Whether the reader may prospect, for the advisors. Null when it is unknown. */
export function licenseStands(license: unknown): LicenseStanding {
  const { authorized } = asRow(license);
  return {
    valid: typeof authorized === "boolean" ? authorized : null,
    label: license === undefined ? "Unverified" : capital(licenseCard(license).words),
  };
}

// ---- The treasury -------------------------------------------------------------------------------

/** The rows of a list of the treasury, or null when the server did not say what is in it. */
export function treasuryCards(list: TreasuryList, section: unknown, frame: Row, accounts: unknown): DeskCard[] | null {
  const card: Record<TreasuryList, (row: Row) => DeskCard> = {
    accounts: accountCard,
    approvals: (row) => approvalCard(row, frame),
    holds: (row) => holdCard(row, frame, listOf(accounts) ?? []),
    obligations: (row) => debtCard(row, frame),
    contracts: (row) => contractCard(row, frame),
  };
  return listOf(section)?.map(card[list]) ?? null;
}

function accountCard(row: Row): DeskCard {
  const id = said(row["id"]);
  const spends = row["may_spend"];
  const lines = [
    `${said(row["available_text"])} to spend, ${said(row["held_text"])} set aside, ${said(row["posted_text"])} in all.`,
  ];
  if (spends !== true) lines.push(spends === false ? "You may not pay from it." : `Whether you may pay from it is ${UNKNOWN}.`);
  return {
    key: `account ${id}`,
    title: `#${id} ${said(row["name"])}${whose(row, "", (name) => `, of ${name}`)} — ${said(row["status"])}`,
    lines,
    acts: [],
  };
}

function approvalCard(row: Row, frame: Row): DeskCard {
  const [id, number] = [said(row["id"]), idIn(row)];
  const accounts = listOf(row["accounts"]);
  const payees = listOf(row["payees"]);
  const names = (payees ?? []).map(party).join(", ");
  const kept = "an amount that was not kept";
  const lines = (accounts ?? []).map(
    (account) =>
      `Account #${said(account["id"])} is to pay ${said(account["amount_text"], kept)}: ` +
      `${said(account["approved_count"])} of ${said(account["needed_count"])} signatures.`,
  );
  if (accounts === null) lines.push(`Who is to pay: ${UNKNOWN}`);
  lines.push(payees === null ? `Who is paid: ${UNKNOWN}` : `Who is paid: ${names || "it was not kept"}`);
  if (row["requested_by_you"] === true) lines.push("You asked for it, so your own signature does not count.");
  if (row["approved_by_you"] === true) lines.push("You have signed it.");
  lines.push(`It lapses ${when({ clock: "utc", at: row["expires_utc"] }, frame)}.`);
  const paid = (accounts ?? []).map((account) => `${said(account["amount_text"], kept)} from account #${said(account["id"])}`);
  const what = `${paid.join(" and ") || UNKNOWN} to ${names || UNKNOWN}`;
  const complete =
    accounts !== null && accounts.length > 0 && accounts.every((account) => text(account["amount_text"])) && names !== "";
  return {
    key: `request ${id}`,
    title: `Request #${id} from ${party(row["requested_by"])}${whose(row, "", (name) => `, for ${name}`)}`,
    lines,
    acts: [
      deskAct("Approve", gateButton(row, "can_approve"), number === null ? null : `@econ/approve #${number}`, `signs for ${what}`, complete),
      deskAct("Deny", gateButton(row, "can_deny"), number === null ? null : `@econ/deny #${number}`, `ends the request for ${what}`, true),
    ],
  };
}

function holdCard(row: Row, frame: Row, accounts: readonly Row[]): DeskCard {
  const [id, number, amount] = [said(row["id"]), idIn(row), said(row["amount_text"])];
  const { role, purpose } = row;
  const on = row["account_id"] === null ? "an account that you may not look at" : `account #${said(row["account_id"])}`;
  const sides: Record<string, string> = {
    payer: `It lies on ${whose(row, "your account", (name) => `an account of ${name}`)}.`,
    payee: `It is for ${whose(row, "you")}.`,
    placer: whose(row, "You set it aside.", (name) => `${name} set it aside.`),
  };
  const lines = [sides[said(role)] ?? `Your side of it is ${UNKNOWN}.`];
  if (purpose === "contract") {
    lines.push(`It is the escrow of contract #${said(row["contract_id"])}, which alone pays it out or gives it back.`);
  } else if (purpose === null) {
    lines.push("It is the escrow of a contract that you may not read.");
  } else {
    lines.push(`What it is for: ${said(row["reason"])}`);
    if (row["beneficiary"] !== null) lines.push(`Who is to have it: ${party(row["beneficiary"])}`);
  }
  if (row["expires"] !== null) lines.push(`It is given back by itself ${when(row["expires"], frame)}.`);
  const acts: DeskAct[] = [];
  // An escrow has no button at all: its contract moves it.
  if (purpose !== "contract" && purpose !== null) {
    const known = text(row["amount_text"]);
    const release = number === null ? null : `@hold/release #${number}`;
    acts.push(deskAct("Release", gateButton(row, "can_release"), release, `gives ${amount} back to ${on}`, known));
    const capture = gateButton(row, "can_capture");
    if (role === "payee" || !capture.disabled) {
      // Into an account of the one whom it is for.
      const into = accounts.filter(
        (account) =>
          account["is_personal"] === row["is_personal"] &&
          account["organization_id"] === row["organization_id"] &&
          account["id"] !== row["account_id"] &&
          idIn(account) !== null,
      );
      const minor = numberIn(row["amount_minor"]);
      if (into.length === 0 && !capture.disabled) acts.push(offDesk("Take It", "No account to take it into is known."));
      else if (into.length === 0) acts.push(deskAct("Take It", capture, null, "", known));
      for (const account of into) {
        const to = idIn(account);
        const command = number === null || minor === null ? null : `@hold/capture #${number}=#${to} ${minor}`;
        acts.push(deskAct(`Take It into #${to}`, capture, command, `takes ${amount} into account #${to}`, known));
      }
    }
  }
  return { key: `hold ${id}`, title: `Hold #${id}: ${amount} on ${on}`, lines, acts };
}

function debtCard(row: Row, frame: Row): DeskCard {
  const [id, number, amount] = [said(row["id"]), idIn(row), said(row["amount_text"])];
  const other = row["counterparty"] === null ? "somebody who is not named to you" : party(row["counterparty"]);
  const owes = row["role"] === "debtor";
  const isOwed = row["role"] === "creditor";
  const direction = owes
    ? whose(row, `You owe it to ${other}.`, (name) => `${name} owes it to ${other}.`)
    : isOwed
      ? `${capital(other)} owes it to ${whose(row, "you")}.`
      : `Who owes it is ${UNKNOWN}.`;
  const every = numberIn(row["repeat_ic_secs"]) ?? numberIn(row["repeat_utc_secs"]);
  const again =
    row["repeats"] === false
      ? ""
      : row["repeats"] !== true || every === null
        ? ", again and again"
        : ` every ${fmtDuration(every)}${row["repeat_ic_secs"] === null ? "" : " (IC)"}`;
  const act = (label: string, gate: `can_${string}`, verb: string, names: string): DeskAct =>
    deskAct(label, gateButton(row, gate), number === null ? null : `@obligation/${verb} #${number}`, names, text(row["amount_text"]));
  return {
    key: `debt ${id}`,
    title: `Debt #${id}: ${amount}${again} — ${said(row["status"])}`,
    lines: [
      direction,
      `What it is for: ${said(row["cause"]).replaceAll("_", " ")}. Missed payments: ${said(row["missed_total"])}.`,
      row["due"] === null ? "No payment is due to be taken." : `The next payment is due ${when(row["due"], frame)}.`,
    ],
    // The three are for the one who is owed, and the server says no to the one who owes.
    acts: owes
      ? []
      : [
          act("Advance", "can_advance", "advance", `makes one payment of ${amount} fall due`),
          act("Reinstate", "can_reinstate", "reinstate", `takes payments of ${amount} again, without those that were missed`),
          act("Forgive", "can_cancel", "cancel", `forgives the debt of ${amount}`),
        ],
  };
}

function contractCard(row: Row, frame: Row): DeskCard {
  const [id, number, state] = [said(row["id"]), idIn(row), said(row["state"])];
  const parties = listOf(row["parties"]);
  const outcomes = listOf(row["outcomes"]);
  const conditions = listOf(row["conditions"]);
  const pays = said(row["you_pay_text"]);
  const lines: string[] = [];
  lines.push(
    parties === null
      ? `Who is in it: ${UNKNOWN}`
      : `Who is in it: ${parties
          .map((who) => {
            const accepted = who["has_accepted"];
            const has = accepted === true ? "has accepted" : accepted === false ? "has not accepted" : UNKNOWN;
            return `${party(who)}${who["is_yours"] === true ? " (your side)" : ""} — ${has}`;
          })
          .join("; ")}`,
    `${whose(row, "You put", (name) => `${name} puts`)} in ${pays}.`,
  );
  if (outcomes === null) lines.push(`What it pays: ${UNKNOWN}`);
  for (const end of outcomes ?? []) {
    const how = end["name"] === null ? "When it ends well" : capital(said(end["name"]).replaceAll("_", " "));
    lines.push(`${how}: ${whose(row, "you get", (name) => `${name} gets`)} ${said(end["you_get_text"])}.`);
  }
  if (conditions === null) lines.push(`Its conditions: ${UNKNOWN}`);
  for (const condition of conditions ?? []) {
    const met = condition["is_met"];
    lines.push(`Condition ${said(condition["number"])}: ${said(condition["text"])} — ${met === true ? "met" : met === false ? "not met" : UNKNOWN}`);
  }
  if (row["deadline"] !== null) lines.push(`It closes ${when(row["deadline"], frame)}.`);

  const command = (verb: string, tail = ""): string | null => (number === null ? null : `@contract/${verb} #${number}${tail}`);
  const acts: DeskAct[] = [];
  /** An act of another state than this one has no button, unless the server allows it. */
  const add = (states: readonly string[], gate: `can_${string}`, ...rest: [label: string, command: string | null, names: string, complete?: boolean][]): void => {
    if (row[gate] === false && !states.includes(state) && state !== UNKNOWN) return;
    for (const [label, line, names, complete = true] of rest) acts.push(deskAct(label, gateButton(row, gate), line, names, complete));
  };
  const priced = text(row["you_pay_text"]) && outcomes !== null && outcomes.every((end) => text(end["you_get_text"]));
  // Whoever speaks for more than one party accepts for the one of this row, and reads which that is.
  const named = row["is_personal"] === true || (row["is_personal"] === false && text(row["organization_name"]));
  add(["offered"], "can_accept", [
    "Accept",
    command("accept", ` as=${said(row["accept_as"])}`),
    `accepts contract #${id} for ${whose(row, "yourself")} and puts in ${pays}`,
    priced && named && text(row["accept_as"]),
  ]);
  for (const condition of conditions ?? []) {
    const n = condition["number"];
    if (condition["is_met"] === true || typeof n !== "number") continue;
    const names = `says that condition ${n} of contract #${id} is true: ${said(condition["text"])}`;
    acts.push(deskAct(`Attest ${n}`, gateButton(condition, "can_attest"), command("attest", `=${n}`), names, text(condition["text"])));
  }
  add(["active", "ready_to_settle"], "can_dispute", ["Dispute", command("dispute"), `freezes contract #${id} until everybody in it agrees how it ends`]);
  add(
    ["disputed"],
    "can_agree",
    ["Agree to Settle", command("agree", "=settle"), `agrees that contract #${id} pays out by its terms`],
    ["Agree to Refund", command("agree", "=refund"), `agrees that contract #${id} gives back what was put in`],
  );
  add(["draft", "offered"], "can_cancel", ["Cancel", command("cancel"), `cancels contract #${id}`]);
  return {
    key: `contract ${id}`,
    title: `Contract #${id} "${said(row["name"])}"${whose(row, "", (name) => `, of ${name}`)} — ${state.replaceAll("_", " ")}`,
    lines,
    acts: acts.filter((act) => act.offered),
  };
}

/** Whether the player may pay from the account that they typed. One that is not in the list is the server's to answer. */
export function payFrom(accounts: unknown, account: string): GateButton {
  const id = Number(account.trim().replace(/^#/, ""));
  const row = (listOf(accounts) ?? []).find((row) => row["id"] === id);
  if (row?.["may_spend"] !== false) return { offered: true, disabled: false, reason: null };
  return { offered: true, disabled: true, reason: `You may not pay from account #${id}.` };
}

/** What `@econ/history` prints of an account. It is only read. */
export const historyOf = (row: Row): string | null => (idIn(row) === null ? null : `@econ/history #${idIn(row)}`);

/** What the advisor counts, each from the money of its own row. Null when one of them is unknown. */
export interface TreasurySums {
  accountCount: number;
  postedMinor: number | null;
  heldMinor: number | null;
  availableMinor: number | null;
  /** What the player may spend of accounts that are not their own. */
  spendableForOthersMinor: number;
}

export function treasurySums(accounts: unknown): TreasurySums {
  const rows = listOf(accounts) ?? [];
  const sum = (key: string): number | null =>
    rows.reduce<number | null>((all, row) => (all === null || typeof row[key] !== "number" ? null : all + (row[key] as number)), 0);
  return {
    accountCount: rows.length,
    postedMinor: sum("posted_minor"),
    heldMinor: sum("held_minor"),
    availableMinor: sum("available_minor"),
    spendableForOthersMinor: rows
      .filter((row) => row["is_personal"] === false && row["may_spend"] === true)
      .reduce((all, row) => all + (numberIn(row["available_minor"]) ?? 0), 0),
  };
}

// ---- The lots in the vaults ---------------------------------------------------------------------

/** The most lots that one merge takes. */
const MERGE_MOST = 16;

export interface LotCard extends DeskCard {
  /** The word that the commands take. */
  lot: string;
  good: string;
  goodLabel: string;
  quantity: number | null;
  grade: string;
  isPersonal: boolean;
  /** The line under the split box: how many can go into the new lot. Null when it cannot be split. */
  splitMost: number | null;
}

/** The rows of `lots`. `parts` says how many to split off, by lot. */
export function lotCards(section: unknown, parts: Readonly<Record<string, number>> = {}): LotCard[] | null {
  const rows = listOf(section);
  if (rows === null) return null;
  const lotIn = (row: Row): string | null => (/^lot#[0-9a-f]{16}$/.test(said(row["lot"])) ? said(row["lot"]) : null);
  return rows.map((row) => {
    const lot = lotIn(row);
    const quantity = numberIn(row["quantity"]);
    const what = `${said(row["quantity"])} × ${said(row["good_label"])}, grade ${said(row["grade"])}`;
    const lines = [`${said(row["lot"])}, in ${said(row["vault_name"])}${whose(row, "", (name) => `, of ${name}`)}.`];
    const listed = row["is_listed"];
    if (listed === true) lines.push("A listing that sells it holds it.");
    else if (listed !== false) lines.push(`Whether a listing holds it ${listed === null ? "cannot be read" : `is ${UNKNOWN}`}.`);
    if (row["lost_ship_id"] !== null) lines.push(row["lost_ship_id"] === undefined ? `Whether it is aboard a lost ship is ${UNKNOWN}.` : "It is aboard a lost ship.");
    const split = gateButton(row, "can_split");
    const splitMost = !split.disabled && quantity !== null && quantity > 1 ? quantity - 1 : null;
    const part = splitMost === null ? null : Math.min(splitMost, Math.max(1, Math.trunc(parts[said(row["lot"])] ?? Math.floor(quantity! / 2))));
    const alike = rows.filter(
      (other) =>
        other["can_merge"] === true &&
        lotIn(other) !== null &&
        ["vault_id", "good", "grade"].every((key) => row[key] !== undefined && other[key] === row[key]),
    );
    const others = alike.filter((other) => other !== row).slice(0, MERGE_MOST - 1);
    const merge = gateButton(row, "can_merge");
    const acts = [
      deskAct("Split", split, lot && part !== null ? `@inv/split ${lot}=${part}` : null, "", true),
      !merge.disabled && others.length === 0
        ? offDesk("Merge", "The lot to merge it with is not in the list.")
        : deskAct(
            others.length > 0 && !merge.disabled ? `Merge with ${others.length} Alike` : "Merge",
            merge,
            lot && `@inv/merge ${[lot, ...others.map(lotIn)].join(",")}`,
            "",
            true,
          ),
      deskAct("Dissolve", gateButton(row, "can_dissolve"), lot && `@inv/dissolve ${lot}`, `turns ${what} into a mere quantity`, true),
    ];
    return {
      key: said(row["lot"]),
      title: what,
      lines,
      acts: acts.filter((act) => act.offered),
      lot: said(row["lot"]),
      good: said(row["good"]),
      goodLabel: said(row["good_label"]),
      quantity,
      grade: said(row["grade"]),
      isPersonal: row["is_personal"] === true,
      splitMost,
    };
  });
}
