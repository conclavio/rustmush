// What the trade window shows of the declared operations (doc 53 unit CL.55a), from `operations` of `campaign`, as
// `docs/interface/08-panel-feeds.md` describes them. The server decides what a player may do. A field that is not there
// reads as "unknown", never as "no". The objective, the targets and the names of the sides are the declarer's own words:
// they are shown, and nothing is read from them. The twin is `TacSimOperationsDesk.cs`, and both say the same words, but
// for one sentence that stands there alone so far: that an account with a signature is only asked for it.

import { gateButton, type SectionView } from "../stores/portFeeds.svelte";
import { isOver, readsTerms, rosterOf } from "./campaignFeeds";
import {
  formatOpActivateCommand,
  formatOpConcedeFailureCommand,
  formatOpDeclareCommand,
  formatOpDropCommand,
  formatOpJoinCommand,
  formatOpTermsCommand,
  formatOpWithdrawCommand,
  type OperationTermField,
} from "./economy";
import { deskAct, offDesk, when, type DeskAct, type DeskCard } from "./treasury";
import { choicesOf, type Choices } from "./vaults";
import { asRow, listOf, said, UNKNOWN, type Row } from "./worldFeeds";

export const NO_OPERATIONS = "You know of no declared operation.";

// ---- The terms ----------------------------------------------------------------------------------

type Term = "objective" | "kind" | "targets" | "stakes" | "bond" | "sides" | "defenders" | "readers" | "notice" | "window";

const TERM_TITLES: Record<Term, string> = {
  objective: "Objective",
  kind: "Decided by",
  targets: "Legal targets",
  stakes: "Stakes",
  bond: "Bond",
  sides: "Sides",
  defenders: "Who may defend",
  readers: "Who reads the notice",
  notice: "Notice",
  window: "Window",
};

/** What `@op/terms` sets: the term that it changes, its words in the list, and what it takes. A field that only clears takes nothing. */
const FIELDS: readonly (readonly [field: OperationTermField, term: Term, label: string, takes: string | null])[] = [
  ["objective", "objective", "Objective", "what the operation is for, in words"],
  ["objective.kind", "kind", "What decides it", "window, muster:<units>, canon:<kind>:<source> or probe:<name>:<declarer or defenders>"],
  ["target", "targets", "Add a legal target", "one kind of target"],
  ["targets", "targets", "Clear the legal targets", null],
  ["stake.front", "stakes", "Add a front to the stakes", "<region number>:<control>"],
  ["stake.outcome", "stakes", "Add a contract to the stakes", "<contract number>:<outcome>"],
  ["stakes", "stakes", "Clear the stakes", null],
  ["bond", "bond", "Bond", "<your account number>:<amount in the smallest unit>, or none"],
  ["bond.forfeit", "bond", "Who gets the bond", "#<number>:<account number>, org:<number>:<account number>, or none"],
  ["side", "sides", "Add a side", "<name>:#<number> or <name>:org:<number>"],
  ["sides", "sides", "Clear the sides", null],
  ["defender", "defenders", "Add a defender", "#<number> or org:<number>"],
  ["defenders", "defenders", "Clear the defenders", null],
  ["visibility", "readers", "Who reads the notice", "public, parties, covert, audience or announce"],
  ["notice", "notice", "Notice", "a number of IC hours"],
  ["window", "window", "Window", "a number of IC hours"],
];

const READERS: Readonly<Record<string, string>> = {
  public: "everybody, with the declarer's name",
  parties: "the defenders, without the declarer's name",
  audience: "the defenders, without the declarer's name",
  announce: "the defenders, with the declarer's name",
  covert: "nobody",
};

/** Whom a term names, with the number that `@op/terms` takes. A name that the player could not learn otherwise is not sent. */
function named(who: unknown): string {
  const { kind, id, name } = asRow(who);
  if (kind === "system") return said(name);
  const number = kind === "organization" ? `org:${said(id)}` : said(id);
  return typeof name === "string" ? `${name} (${number})` : number;
}

const listed = (list: unknown, words: (row: Row) => string): string => {
  const rows = listOf(list);
  return rows === null ? UNKNOWN : rows.map(words).join(", ") || "none";
};

function targets(row: Row): string {
  const list = row["legal_targets"];
  return Array.isArray(list) ? list.map((target) => said(target)).join(", ") || "none" : UNKNOWN;
}

function stakeWords(stake: Row): string {
  if (stake["kind"] === "front") return `${said(stake["control"])} at region ${said(stake["region_id"])}`;
  if (stake["kind"] === "outcome") return `${said(stake["outcome"])} of contract #${said(stake["contract_id"])}`;
  return UNKNOWN;
}

/** Whether the money is held. `bond_state` stays "reserved" when the money has gone. */
function bondState(row: Row): string {
  switch (row["bond_state"]) {
    case "none":
      return "none";
    case "not_placed":
      return "not reserved yet";
    case "reserved": {
      const bond = asRow(asRow(row["terms"])["bond"]);
      return isOver(row) || bond["hold_id"] === null ? "not held any more" : "reserved";
    }
    default:
      return UNKNOWN;
  }
}

interface BondWords {
  amount: string;
  account: string;
  /** Who has it when the operation fails. */
  goes: string;
  /** Nobody agrees to what they were not told (Q-53-7). */
  isWhole: boolean;
}

/** The bond in the terms, or null when they have none. */
function bondOf(row: Row): BondWords | null {
  const bond = asRow(row["terms"])["bond"];
  if (bond === null) return null;
  const { amount_text: amount, account_id: account, forfeit_to: to, forfeit_account_id: into } = asRow(bond);
  return {
    amount: said(amount),
    account: `account #${said(account)}`,
    goes: to === null ? "it comes back also when the operation fails" : `it goes to ${named(to)}, account #${said(into)}, if the operation fails`,
    isWhole:
      typeof amount === "string" &&
      typeof account === "number" &&
      (to === null || (typeof into === "number" && ["string", "number"].includes(typeof asRow(to)["id"]))),
  };
}

/** How each term stands, for whoever may set them. */
function standing(row: Row): Record<Term, string> {
  const terms = asRow(row["terms"]);
  const bond = bondOf(row);
  const readers = said(terms["visibility"]);
  const others = listOf(terms["other_readers"]) ?? [];
  return {
    objective: said(row["objective"]),
    kind: said(terms["objective_kind"]),
    targets: targets(row),
    stakes: listed(terms["stakes"], stakeWords),
    bond: bond === null ? "none" : `${bond.amount} on ${bond.account}, ${bondState(row)}; ${bond.goes}`,
    sides: listed(terms["sides"], (side) => `${said(side["name"])}: ${named(side["principal"])}`),
    defenders: listed(terms["defenders"], named),
    readers: `${readers}${READERS[readers] ? `, which is ${READERS[readers]}` : ""}${others.length > 0 ? `; and ${others.map(named).join(", ")}` : ""}`,
    notice: `${said(terms["notice_ic_hours"])} IC hours`,
    window: `${said(terms["window_ic_hours"])} IC hours`,
  };
}

// ---- The operations -----------------------------------------------------------------------------

const STATES: Readonly<Record<string, string>> = {
  declared: "declared, and not activated yet",
  activated: "activated: the notice runs",
  running: "running: its window is open",
  resolving: "being settled",
  resolved: "over",
  aborted: "called off",
};

const span = (seconds: unknown): string => when({ clock: "ic", at: seconds }, { now_ic: 0 }).replace(/^in /, "");
const between = (from: unknown, to: unknown): unknown => (typeof from === "number" && typeof to === "number" ? to - from : undefined);

/** When the window opens and closes. It does not say that the operation runs, because a notice does not tell. */
function windowLine(row: Row, frame: Row): string {
  const { notice_ic: notice, opens_ic: opens, closes_ic: closes } = row;
  // The notice of one that is only declared counts from its activation, and the window goes with it.
  if (row["state"] === "declared") {
    return `Once it is activated, its window opens after ${span(between(notice, opens))} and stays open for ${span(between(opens, closes))}.`;
  }
  const at = (time: unknown): string => when({ clock: "ic", at: time }, frame);
  if (at(closes) === "now") return "Its window was set to close before now.";
  if (at(opens) === "now") return `Its window was set to open before now, and is set to close ${at(closes)}.`;
  return `Its window is set to open ${at(opens)} and to close ${at(closes)}.`;
}

function planLines(row: Row, frame: Row, hulls: unknown): string[] {
  const { paused_text: paused, pending_count: pending } = row;
  const lines = [`Declared by ${named(row["declarer"])}.`, windowLine(row, frame)];
  if (paused !== null) lines.push(paused === undefined ? `Whether it has stopped is ${UNKNOWN}.` : `It has stopped, and staff know of it: ${said(paused)}.`);
  if (row["state"] === "resolving") lines.push(`Parts of it that are still to be settled: ${said(pending)}.`);
  lines.push(...rosterOf(row, hulls, frame).lines);
  if (row["terms"] === null || row["terms"] === undefined) {
    lines.push(`Legal targets: ${targets(row)}.`, `Stakes: ${said(row["stake_count"])}.`, `Bond: ${bondState(row)}.`);
    if (row["terms"] === undefined) lines.push(`Its other terms are ${UNKNOWN}.`);
  } else {
    const { objective: _, ...terms } = standing(row);
    lines.push(...Object.entries(terms).map(([term, words]) => `${TERM_TITLES[term as Term]}: ${words}.`));
  }
  return lines;
}

/** Those who read the terms move it from state to state. Each act says what it does with the bond. */
function stateActs(row: Row): DeskAct[] {
  if (!readsTerms(row) || isOver(row)) return [];
  const [id, state, bond] = [said(row["id"]), row["state"], bondOf(row)];
  const which = `operation #${id} "${said(row["objective"])}"`;
  const activate = deskAct(
    "Activate",
    gateButton(row, "can_activate"),
    formatOpActivateCommand(id),
    `activates ${which} and freezes its terms; ${bond === null ? "it has no bond, so nothing is reserved" : `${bond.amount} on ${bond.account} is reserved as its bond, and ${bond.goes}`}`,
    bond === null || bond.isWhole,
  );
  const concede = deskAct(
    "Concede",
    gateButton(row, "can_concede"),
    formatOpConcedeFailureCommand(id),
    `concedes ${which} as failed; ${bond === null ? "it has no bond" : `its bond is ${bond.amount} on ${bond.account}, and ${bond.goes}`}`,
    bond === null || bond.isWhole,
  );
  const money = bondState(row);
  const drop = deskAct(
    "Drop",
    gateButton(row, "can_drop"),
    formatOpDropCommand(id),
    `drops ${which} for good${money === "reserved" ? "; its bond comes back" : money === "not held any more" ? "; its bond is not held any more" : ""}`,
    true,
  );
  if (state === "declared") return [activate, drop];
  const known = typeof state === "string" && state in STATES;
  return [
    ...(known ? [] : [activate]),
    ...(state === "resolving" ? [] : [concede]),
    // After the activation only staff call one off.
    ...(!known || row["can_drop"] === true ? [drop] : []),
  ];
}

const unitName = (unit: Row): string => `${said(unit["name"], "a unit that is gone")} (${said(unit["id"])})`;

function takeOut(row: Row, label: string, unit: string, which: string): DeskAct {
  const id = said(row["id"]);
  return deskAct(label, gateButton(row, "can_withdraw"), formatOpWithdrawCommand(id, unit), `takes ${which} out of operation #${id}`, true);
}

/** The rows of `operations`. `hulls` is the list of `port.fleet`, for the ship that the player commands. */
export function operationRows(section: unknown, frame: Row, hulls: unknown): DeskCard[] | null {
  return (
    listOf(section)?.map((row) => {
      const id = said(row["id"]);
      const card = { key: id, title: `Operation #${id}` };
      if (row["lens"] !== "plan") {
        const lines = [
          row["declarer"] === null ? "Who declared it is not disclosed." : `Declared by ${named(row["declarer"])}.`,
          windowLine(row, frame),
          "You read its notice alone, which does not say whether it has begun, was called off or is over.",
        ];
        return { ...card, title: `${card.title} — ${row["lens"] === "notice" ? "a notice" : UNKNOWN}`, lines, acts: [] };
      }
      const state = said(row["state"]);
      const commit = rosterOf(row, hulls, frame).commit;
      const acts = [
        ...stateActs(row),
        ...(commit ? [{ ...commit, names: "" }] : []),
        ...(isOver(row) ? [] : (listOf(row["units"]) ?? [])).map((unit) => takeOut(row, `Take Out ${unitName(unit)}`, said(unit["id"]), unitName(unit))),
      ];
      return {
        ...card,
        title: `${card.title}: ${said(row["objective"])} — ${STATES[state] ?? state}`,
        lines: planLines(row, frame, hulls),
        acts: acts.filter((act) => act.offered),
      };
    }) ?? null
  );
}

// ---- To declare one, and to change it -----------------------------------------------------------

/** The form that declares an operation. The header of the frame says whether the player may. */
export function declareCard(frame: Row, objective: string): DeskCard {
  const { live_count: live, max_live: most } = frame;
  const gate = gateButton(frame, "can_declare");
  const command = formatOpDeclareCommand(objective);
  return {
    key: "declare",
    title: "Declare an operation",
    lines: [`Yours that are not over: ${said(live)}${most === null ? "" : ` of ${said(most)} at most`}.`],
    acts: [
      !gate.disabled && command === null
        ? offDesk("Declare", "Say what the operation is for, without the sign =.")
        : deskAct("Declare", gate, command, "", true),
    ],
  };
}

/** The operations that went out from the box: those with these words that the player can change. */
export const declaredAs = (command: string, section: unknown): string[] =>
  (listOf(section) ?? []).filter((row) => readsTerms(row) && formatOpDeclareCommand(said(row["objective"])) === command).map((row) => said(row["id"]));

/** What the player chose and typed to change an operation. */
export interface ChangeForm {
  operation: string;
  field: string;
  value: string;
  unit: string;
}

/** The operations that the player can change. */
export function changeable(view: SectionView): Choices {
  const rows = (view.state === "data" ? (listOf(view.data) ?? []) : []).filter((row) => row["lens"] === "plan" && readsTerms(row) && !isOver(row));
  return choicesOf(
    [view],
    rows.map((row) => ({ value: said(row["id"]), label: `Operation #${said(row["id"])}: ${said(row["objective"])}` })),
    "Choose an operation",
    "You have no operation to change",
  );
}

export const TERM_CHOICES: Choices = { hint: "Choose a term", rows: FIELDS.map(([field, , label]) => ({ value: field, label })), more: "" };

/** Whether the term that is chosen takes words. */
export const takesWords = (field: string): boolean => FIELDS.some(([name, , , takes]) => name === field && takes !== null);

/** The form that sets a term and moves a unit by its number, as a row of the desk. */
export function changeCard(section: unknown, form: ChangeForm): DeskCard {
  const card = { key: "change", title: "Change an operation" };
  const row = listOf(section)?.find((one) => said(one["id"]) === form.operation);
  if (form.operation === "" || row === undefined) {
    return { ...card, lines: [], acts: ["Set Term", "Commit Unit", "Take Out Unit"].map((label) => offDesk(label, "Choose an operation.")) };
  }
  const chosen = FIELDS.find(([field]) => field === form.field);
  const lines: string[] = [];
  let set = offDesk("Set Term", "Choose a term.");
  if (chosen) {
    const [field, term, , takes] = chosen;
    const command = formatOpTermsCommand(form.operation, field, takes === null ? "none" : form.value);
    lines.push(`${TERM_TITLES[term]} now: ${row["terms"] === undefined ? UNKNOWN : standing(row)[term]}.`);
    if (takes !== null) lines.push(`It takes: ${takes}.`);
    const amend = gateButton(row, "can_amend");
    set = !amend.disabled && command === null ? offDesk("Set Term", "Say what it is to be.") : deskAct("Set Term", amend, command, "", true);
  }
  const join = gateButton(row, "can_join");
  const commit = formatOpJoinCommand(form.operation, form.unit);
  const units =
    commit === null
      ? ["Commit Unit", "Take Out Unit"].map((label) => offDesk(label, "Give the number of a unit."))
      : [deskAct("Commit Unit", join, commit, "", true), takeOut(row, "Take Out Unit", form.unit, `unit #${form.unit.trim().replace(/^#/, "")}`)];
  return { ...card, lines, acts: [set, ...units].filter((act) => act.offered) };
}
