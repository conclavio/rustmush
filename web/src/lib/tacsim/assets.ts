// What the assets and the unit grants show (doc 53 unit CL.54b), from `assets` of `port.finance` and `unit_grants` of
// `port.fleet`, as `docs/interface/08-panel-feeds.md` describes them. The server decides what a player may do. A field that
// is not there reads as "unknown", never as "no". The twin is `TacSimAssets.cs`, and both say the same words.

import { gateButton, type SectionView } from "../stores/portFeeds.svelte";
import {
  formatAssetAssignCommand,
  formatAssetUnassignCommand,
  formatUnitGrantCheckCommand,
  formatUnitGrantIssueCommand,
  formatUnitGrantRevokeCommand,
  formatVaultDepositCommand,
  UNIT_GRANT_CAPABILITIES,
} from "./economy";
import { deskAct, offDesk, party, when, type DeskAct, type DeskCard } from "./treasury";
import { choicesOf, idOf, ownerOf, type Choice, type Choices } from "./vaults";
import { asRow, listOf, said, UNKNOWN, type Row } from "./worldFeeds";

export const FLEET_FEED = "port.fleet";
export const NO_ASSETS = "You hold title to nothing, and nothing is lent to you.";
export const NO_GRANTS = "You gave no grant, and nobody gave you one.";
export const GRANTS_NOTE =
  "An organization can let you use its ship or rig without a grant, and a grant allows nothing any more when its unit has changed hands. Check Access asks the game.";

/** How long after its command a grant is in the list. */
export const GRANT_LANDS_MS = 2_000;

const FREE = { offered: true, disabled: false, reason: null };
/** A thing with its number. */
const named = (row: Row, what: string): string => `${said(row[`${what}_name`])} (${said(row[`${what}_id`])})`;

// ---- Assets -------------------------------------------------------------------------------------

/** What the player typed beside an asset: who is to have it on loan, and what for. */
export interface LoanDraft {
  who: string;
  purpose: string;
}

const KINDS: Readonly<Record<string, string>> = { ship: "a ship", rig: "a rig", core: "a governed core", facility: "a facility", other: "" };

/** One claim on an asset, for those whom the server tells of it. */
function claimLine(claim: Row): string {
  const [to, contract] = [party(claim["to"]), `contract #${said(claim["contract_id"])}`];
  switch (claim["kind"]) {
    case "lien":
      return `Claim: it stands for ${said(claim["amount_text"])} owed to ${to}.`;
    case "dispute":
      return `Claim: ${to} says that it is theirs, for the reason "${said(claim["reason"])}".`;
    case "lease":
      return `Claim: ${to} leases it out under ${contract}.`;
    case "collateral":
      return `Claim: it is pledged under ${contract}.`;
    default:
      return `Claim: what it is about is ${UNKNOWN}.`;
  }
}

/** The state of an asset. Nothing here calls it clear: a covert report is not told to everybody. */
function assetLines(row: Row, frame: Row): string[] {
  const { lifecycle, is_frozen: frozen, assignment, stolen, encumbrance_count: count } = row;
  const lines: string[] = [];
  if (lifecycle !== "active") {
    lines.push(lifecycle === "abandoned" ? "Its owner gave it up." : `Whether its owner gave it up is ${UNKNOWN}.`);
  }
  if (frozen !== false) lines.push(frozen === true ? "It is frozen: nothing can be done with its title." : `Whether it is frozen is ${UNKNOWN}.`);
  if (assignment === undefined) lines.push(`Whether somebody has it on loan is ${UNKNOWN}.`);
  else if (assignment !== null) {
    const { to, purpose, until_utc: until } = asRow(assignment);
    const ends = until === null ? "" : `is meant to end ${when({ clock: "utc", at: until }, frame)}, and `;
    lines.push(`${party(to)} has it on loan${purpose === "" || purpose === null ? "" : `, for "${said(purpose)}"`}. The loan ${ends}stays until the owner takes it back.`);
  }
  if (stolen === undefined) lines.push(`Whether it is reported stolen is ${UNKNOWN}.`);
  else if (stolen !== null) {
    const { visibility, reported_by: by, reason } = asRow(stolen);
    lines.push(`${party(by)} reported it stolen (${said(visibility)}): ${said(reason, "no reason given")}.`);
  }
  if (typeof count !== "number") lines.push(`How many claims stand on it is ${UNKNOWN}.`);
  else if (count > 0) {
    lines.push(`${count === 1 ? "1 claim stands" : `${count} claims stand`} on it. While one does, nobody can transfer it, give it up or write it off.`);
    const claims = listOf(row["encumbrances"]);
    lines.push(...(claims?.map(claimLine) ?? [row["encumbrances"] === null ? "What they are is told to those who act for its owner." : `What they are is ${UNKNOWN}.`]));
  }
  return lines;
}

/** The buttons that put an asset into a vault, one for each vault that takes it now. */
function depositActs(row: Row): DeskAct[] {
  const [gate, thing] = [gateButton(row, "can_deposit"), named(row, "object")];
  const into = listOf(row["deposit_into"]) ?? [];
  if (gate.disabled) return [deskAct("Deposit", gate, null, "", true)];
  if (into.length === 0) return [offDesk("Deposit", "The server did not say where it can go.")];
  return into.map((vault) => {
    const command = formatVaultDepositCommand(idOf(row["object_id"]), idOf(vault["vault_id"]));
    const contract = `contract #${said(vault["contract_id"])}`;
    // The other party's vault has no name for the player, and they cannot take the thing out of it.
    if (vault["vault_name"] === null) {
      const to = `the vault of ${contract} (#${said(vault["vault_id"])})`;
      return deskAct(`Hand over into ${to}`, gate, command, `hands ${thing} over into ${to}, which is not yours`, true);
    }
    const asked = typeof vault["contract_id"] === "number" ? `, for ${contract}` : "";
    return deskAct(`Put into ${said(vault["vault_name"])} (#${said(vault["vault_id"])})${asked}`, gate, command, "", true);
  });
}

/** The rows of `assets`. `drafts` has what the player typed, by the number of the thing. */
export function assetCards(section: unknown, frame: Row, drafts: Readonly<Record<string, LoanDraft>> = {}): DeskCard[] | null {
  return (
    listOf(section)?.map((row) => {
      const [id, thing] = [said(row["object_id"]), named(row, "object")];
      const kind = KINDS[said(row["kind"])] ?? UNKNOWN;
      const { who = "", purpose = "" } = drafts[id] ?? {};
      const holder = asRow(row["assignment"])["to"];
      const assign = gateButton(row, "can_assign");
      const command = formatAssetAssignCommand(idOf(row["object_id"]), who, purpose);
      const acts = [
        !assign.disabled && command === null
          ? offDesk("Assign", "Give the one who is to have it, as #number, a name without spaces, or org:name.")
          : deskAct("Assign", assign, command, row["assignment"] === null ? "" : `takes ${thing} from ${party(holder)} and lends it to ${who.trim()}`, true),
        deskAct("Unassign", gateButton(row, "can_unassign"), formatAssetUnassignCommand(idOf(row["object_id"])), `takes ${thing} back from ${party(holder)}`, true),
        ...depositActs(row),
      ];
      return {
        key: id,
        title: `${thing}${ownerOf(row)}${kind && ` — ${kind}`}`,
        lines: assetLines(row, frame),
        acts: acts.filter((act) => act.offered),
      };
    }) ?? null
  );
}

// ---- Unit grants --------------------------------------------------------------------------------

/** What a grant lets somebody do. */
const useWords = (capability: unknown): string =>
  UNIT_GRANT_CAPABILITIES.find((use) => `unit.${use.id}` === capability)?.label ?? said(capability).replace(/^unit\./, "").replaceAll("_", " ");

const listed = (units: unknown): string => (listOf(units) ?? []).map((unit) => named(unit, "unit")).join(", ");

/** The units of a grant. One can be for whatever an organization controls. */
function unitsOf(grant: Row): string {
  if (grant["units"] === null && grant["every_unit_of"] !== undefined && grant["every_unit_of"] !== null) {
    const but = listed(grant["except_units"]);
    return `every unit of ${party(grant["every_unit_of"])}${but && ` but ${but}`}`;
  }
  return listed(grant["units"]) || UNKNOWN;
}

function givenTo(grant: Row): string {
  const to = asRow(grant["given_to"]);
  return to["kind"] === "mission_leader" ? `whoever leads mission #${said(to["id"])}` : party(to);
}

/** The rows of `unit_grants`. */
export function grantCards(section: unknown, frame: Row): DeskCard[] | null {
  return (
    listOf(section)?.map((row) => {
      const [id, use, units, to] = [said(row["grant_id"]), useWords(row["capability"]), unitsOf(row), givenTo(row)];
      const { until_utc: until, is_expired: expired } = row;
      const lines = [`${party(row["given_by"])} gave it to ${to}.`];
      if (expired === true) lines.push("It has ended, and allows nothing any more.");
      else lines.push(until === null ? "It has no end of its own." : `It ends ${when({ clock: "utc", at: until }, frame)}.`);
      if (row["is_delegable"] === true) lines.push("Whoever has it may lend it on.");
      if (row["is_return_only"] === true) lines.push("The unit may be brought back after it has ended.");
      const revoke = gateButton(row, "can_revoke");
      const command = formatUnitGrantRevokeCommand(idOf(row["grant_id"]));
      return {
        key: `grant ${id}`,
        title: `Grant #${id}: ${use} — ${units}`,
        lines,
        acts: [deskAct("Revoke", revoke, command, `takes back from ${to}: ${use}, on ${units}`, true)].filter((act) => act.offered),
      };
    }) ?? null
  );
}

/** What the player chose and typed to lend a unit. */
export interface LendForm {
  /** The row of `can_lend`, as {@link lendChoices} names it. */
  unit: string;
  use: string;
  who: string;
  delegate: boolean;
  returnOnly: boolean;
}

const offerKey = (offer: Row): string => `${said(offer["unit_id"])} ${said(offer["parent_id"])}`.trim();
const offersIn = (section: unknown): Row[] => listOf(asRow(section)["can_lend"]) ?? [];
const usesOf = (offer: Row | undefined): string[] => (Array.isArray(offer?.["capabilities"]) ? offer["capabilities"].map((use) => said(use)) : []);

/** What the player can lend now. A unit has a row for each grant that the loan can rest on. */
export function lendChoices(grants: SectionView): Choices {
  const offers = grants.state === "data" ? offersIn(grants.data) : [];
  const rows = offers.map((offer) => ({
    value: offerKey(offer),
    label: `${named(offer, "unit")}${offer["parent_id"] === null ? "" : `, by grant #${said(offer["parent_id"])}`}: ${usesOf(offer).map(useWords).join(", ")}`,
  }));
  const view: SectionView = grants.state === "data" ? { ...grants, data: asRow(grants.data)["can_lend"] } : grants;
  return choicesOf([view], rows, "Choose what to lend", "You have nothing to lend now");
}

/** The uses of the unit that is chosen. */
export function lendUses(grants: SectionView, unit: string): Choices {
  const offer = grants.state === "data" ? offersIn(grants.data).find((row) => offerKey(row) === unit) : undefined;
  return { hint: "Choose what for", rows: usesOf(offer).map((use) => ({ value: use, label: useWords(use) })), more: "" };
}

/** Whether a loan of the chosen unit can say that it may be brought back afterwards. A grant passes on only what it says itself. */
export function takesReturnOnly(section: unknown, unit: string): boolean {
  const offer = offersIn(section).find((row) => offerKey(row) === unit);
  if (offer === undefined || offer["parent_id"] === null) return offer !== undefined;
  return parentOf(section, offer)?.["is_return_only"] === true;
}

const parentOf = (section: unknown, offer: Row): Row | undefined => listOf(section)?.find((row) => row["grant_id"] === offer["parent_id"]);

/** The form that lends a unit, as a row of the desk. */
export function lendCard(section: unknown, frame: Row, form: LendForm): DeskCard {
  const offer = offersIn(section).find((row) => offerKey(row) === form.unit);
  const card = (act: DeskAct): DeskCard => ({ key: "lend", title: "Lend a ship or a rig", lines: [], acts: [act] });
  if (offer === undefined) return card(offDesk("Lend", "Choose what to lend."));
  if (!usesOf(offer).includes(form.use)) return card(offDesk("Lend", "Choose what for."));
  const parent = offer["parent_id"];
  const returnOnly = form.returnOnly && takesReturnOnly(section, form.unit);
  const command = formatUnitGrantIssueCommand(idOf(offer["unit_id"]), form.who, form.use, {
    delegate: form.delegate,
    parentGrantId: parent === null ? null : said(parent),
    returnOnly,
  });
  if (command === null) return card(offDesk("Lend", "Give the number of the person who gets it."));
  const until = parentOf(section, offer)?.["until_utc"];
  const ends =
    parent === null
      ? "until you revoke it"
      : `until you revoke it or grant #${said(parent)} ends${typeof until === "number" ? ` ${when({ clock: "utc", at: until }, frame)}` : ""}`;
  const names = `lends ${named(offer, "unit")} to #${form.who.trim().replace(/^#/, "")} for ${useWords(form.use)}, ${ends}${form.delegate ? ", and they may lend it on" : ""}`;
  // Without the parent the command is refused, and nobody can tell why.
  return card(deskAct("Lend", FREE, command, names, parent !== undefined));
}

// ---- Check Access -------------------------------------------------------------------------------

/** The ships and rigs that the player can ask about: what they own or have, what they crew, and what a grant names. */
export function checkUnits(assets: SectionView, hulls: SectionView, grants: SectionView): Choices {
  const rowsIn = (view: SectionView): Row[] => (view.state === "data" ? (listOf(view.data) ?? []) : []);
  const units = new Map<string, Choice>();
  const add = (row: Row, what: string): void => {
    const id = row[`${what}_id`];
    if (typeof id === "string" && !units.has(id)) units.set(id, { value: id, label: named(row, what) });
  };
  for (const row of rowsIn(assets)) if (row["kind"] === "ship" || row["kind"] === "rig") add(row, "object");
  for (const row of rowsIn(hulls)) add(row, "hull");
  for (const grant of rowsIn(grants)) for (const unit of listOf(grant["units"]) ?? []) add(unit, "unit");
  return choicesOf([assets, hulls, grants], [...units.values()], "Choose a ship or a rig", "You have no ship and no rig");
}

export const CHECK_USES: Choices = {
  hint: "Choose what for",
  rows: UNIT_GRANT_CAPABILITIES.map(({ id, label }) => ({ value: `unit.${id}`, label })),
  more: "",
};

/** The command that asks about it, or null before both are chosen. Its answer is only read. */
export const checkAccess = (unit: string, use: string): string | null => formatUnitGrantCheckCommand(unit, use);
