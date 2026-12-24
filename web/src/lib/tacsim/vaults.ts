// What the vaults and the cargo of a lost ship show (doc 53 unit CL.54a), from `vaults` and `lots` of `port.finance`, as
// `docs/interface/08-panel-feeds.md` describes them. The server decides what a player may do. A field that is not there
// reads as "unknown", never as "no". The twin is `TacSimVaults.cs`, and both say the same words.

import { gateButton, type SectionView } from "../stores/portFeeds.svelte";
import { formatInvSalvageRecoverCommand, formatVaultCloseCommand, formatVaultWithdrawCommand } from "./economy";
import { actOf, unreadLine } from "./squadFeeds";
import { deskAct, offDesk, whose, type DeskAct, type DeskCard } from "./treasury";
import { asRow, cutLine, listOf, said, UNKNOWN, type Row } from "./worldFeeds";

export const VAULT_LISTS = ["vaults", "lots"] as const;
export const NO_VAULTS = "You have no vault.";
export const NO_LOST_CARGO = "No lot of yours lies aboard a lost ship.";

/** The number of a thing or a vault as a command takes it, or null. */
const idOf = (value: unknown): string | number | null => (typeof value === "number" || typeof value === "string" ? value : null);

/** What a vault is, in words. Empty for one that is nothing special. */
function kindWords(row: Row): string {
  const hold = `the hold of the ${said(row["hull_name"])}`;
  switch (row["kind"]) {
    case "hold":
      return hold;
    case "lost_ship":
      return `${hold}, which is lost`;
    case "locker":
      return "a locker";
    case "scrap":
      return "what a workshop left there";
    case "order_escrow":
      return "the goods of an order";
    case "other":
      return "";
    default:
      return UNKNOWN;
  }
}

/** The rows of `vaults`. */
export function vaultCards(section: unknown): DeskCard[] | null {
  return (
    listOf(section)?.map((row) => {
      const [id, name] = [said(row["vault_id"]), said(row["vault_name"])];
      const [kind, goods, status] = [kindWords(row), row["has_goods"], row["status"]];
      const lines: string[] = [];
      if (status !== "active") {
        lines.push(status === "frozen" ? "Staff have frozen it: nothing goes in or out." : `Whether it is frozen is ${UNKNOWN}.`);
      }
      if (row["kind"] === "lost_ship") {
        const seen = row["last_seen"];
        lines.push(seen === null ? "You may not know where she was last seen." : `She was last seen at ${said(asRow(seen)["place_name"])}.`);
      }
      lines.push(
        goods === true
          ? "Goods lie in it."
          : goods === false
            ? "No goods lie in it."
            : `Whether goods lie in it ${goods === null ? "cannot be read" : `is ${UNKNOWN}`}.`,
      );
      if (row["kind"] === "lost_ship" && goods !== false) {
        lines.push("Only what lies there as a lot can be brought in. The lots are in the list below.");
      }
      const objects = listOf(row["objects"]);
      if (objects === null) lines.push(`Whether anything else lies in it ${row["objects"] === null ? "cannot be read" : `is ${UNKNOWN}`}.`);
      for (const thing of objects ?? []) lines.push(`It holds ${said(thing["object_name"])} (${said(thing["object_id"])}).`);
      const cut = cutLine(row["objects"]);
      if (cut) lines.push(cut);
      // A vault that stays has no button to close it, and says why.
      const close = gateButton(row, "can_close");
      const stays = row["can_close"] === false && close.reason !== null;
      if (stays) lines.push(close.reason!);
      const acts: DeskAct[] = (objects ?? []).map((thing) => ({
        ...actOf(
          `Withdraw ${said(thing["object_name"])} (${said(thing["object_id"])})`,
          gateButton(thing, "can_withdraw"),
          formatVaultWithdrawCommand(idOf(thing["object_id"]), idOf(row["vault_id"])),
        ),
        names: "",
      }));
      if (!stays) {
        acts.push(deskAct("Close", close, formatVaultCloseCommand(idOf(row["vault_id"])), `closes the vault ${name} (#${id}) for good`, true));
      }
      return {
        key: `vault ${id}`,
        title: `#${id} ${name}${whose(row, "", (of) => `, of ${of}`)}${kind && ` — ${kind}`}`,
        lines,
        acts: acts.filter((act) => act.offered),
      };
    }) ?? null
  );
}

/** The lots that lie aboard a lost ship, each with the vaults that it can be brought into. `vaults` has the ships' names. */
export function lostCargoCards(lots: unknown, vaults: unknown): DeskCard[] | null {
  const aboard = listOf(lots)?.filter((row) => typeof row["lost_ship_id"] === "string");
  return (
    aboard?.map((row) => {
      const ship = row["lost_ship_id"] as string;
      const hold = listOf(vaults)?.find((vault) => vault["hull_id"] === ship);
      const what = `${said(row["quantity"])} × ${said(row["good_label"])}, grade ${said(row["grade"])}`;
      const gate = gateButton(row, "can_recover");
      const into = listOf(row["recover_into"]) ?? [];
      const acts = gate.disabled
        ? [deskAct("Bring In", gate, null, "", true)]
        : into.length === 0
          ? [offDesk("Bring In", "The server did not say where it can go.")]
          : into.map((vault) => {
              const to = `${said(vault["vault_name"])} (#${said(vault["vault_id"])})`;
              const command = formatInvSalvageRecoverCommand(ship, idOf(row["vault_id"]), said(row["lot"]), idOf(vault["vault_id"]));
              return deskAct(`Bring into ${to}`, gate, command, `brings ${what}, into ${to}`, true);
            });
      return {
        key: said(row["lot"]),
        title: what,
        lines: [
          `${said(row["lot"])}, aboard ${hold ? `the ${said(hold["hull_name"])}` : `a lost ship (${ship})`}${whose(row, "", (of) => `, of ${of}`)}.`,
        ],
        acts: acts.filter((act) => act.offered),
      };
    }) ?? null
  );
}

// ---- Lists to choose from -----------------------------------------------------------------------

export interface Choice {
  /** The word that the command takes. */
  value: string;
  label: string;
  /** The organization that sells it, as `as=` takes it. Empty for the player's own, and for what is not for sale. */
  seller?: string;
}

export interface Choices {
  /** What stands there before the player chooses, or why there is nothing to choose. */
  hint: string;
  rows: Choice[];
  /** What stands under the rows: that there are more. */
  more: string;
}

function choicesOf(views: readonly SectionView[], rows: Choice[], prompt: string, none: string): Choices {
  const lists = views.map((view) => (view.state === "data" ? view.data : undefined));
  const waits = views.some((view) => view.state === "loading");
  const unread = views.some((view, i) => view.state !== "not_here" && listOf(lists[i]) === null);
  const more = [...new Set(lists.flatMap((list) => [unreadLine(list), cutLine(list)]).filter(Boolean))].join(" ");
  return { hint: rows.length > 0 ? prompt : waits ? "Not read yet" : unread || more ? "It could not be read" : none, rows, more };
}

/** The vaults that a thing can be put into. Nothing goes into a frozen one. */
export function vaultChoices(view: SectionView): Choices {
  const vaults = view.state === "data" ? (listOf(view.data) ?? []) : [];
  const rows = vaults
    .filter((row) => typeof row["vault_id"] === "number" && row["status"] !== "frozen")
    .map((row) => ({ value: said(row["vault_id"]), label: `${said(row["vault_name"])} (#${said(row["vault_id"])})${whose(row, "", (of) => `, of ${of}`)}` }));
  return choicesOf([view], rows, "Choose a vault", "You have no vault");
}

/** Who sells what belongs to `organization`: the player themself, an organization by its number (a person has none), or null. */
const sellerOf = (row: Row, organization: unknown): string | null =>
  row["is_personal"] === true ? "" : typeof organization === "number" ? `#${organization}` : null;

/**
 * Who sells a ship or a facility, or null. The list of `assets` has what is only lent to the player too. The server names
 * the claims on a thing to those alone who act for its owner.
 */
function assetSeller(row: Row): string | null {
  return sellerOf(row, listOf(row["encumbrances"]) !== null ? asRow(row["owner"])["id"] : null);
}

/**
 * What the player can offer for sale, each with who sells it: the lots that no listing holds, and from `assets` the ships
 * and the facilities of the player and of an organization that they act for.
 */
export function saleChoices(lots: SectionView, assets: SectionView): Choices {
  const rowsIn = (view: SectionView): Row[] => (view.state === "data" ? (listOf(view.data) ?? []) : []);
  const of = (row: Row): string => whose(row, "", (name) => `, of ${name}`);
  const rows = [
    ...rowsIn(lots)
      .filter((row) => row["is_listed"] !== true && typeof row["lot"] === "string" && sellerOf(row, row["organization_id"]) !== null)
      .map((row) => ({
        value: said(row["lot"]),
        seller: sellerOf(row, row["organization_id"])!,
        label: `${said(row["quantity"])} × ${said(row["good_label"])}, grade ${said(row["grade"])}, in ${said(row["vault_name"])}${of(row)}`,
      })),
    ...rowsIn(assets)
      .filter((row) => (row["kind"] === "ship" || row["kind"] === "facility") && typeof row["object_id"] === "string")
      .filter((row) => row["lifecycle"] === "active" && row["is_frozen"] !== true && assetSeller(row) !== null)
      .map((row) => ({ value: said(row["object_id"]), seller: assetSeller(row)!, label: `${said(row["object_name"])} (${said(row["object_id"])})${ownerOf(row)}` })),
  ];
  return choicesOf([lots, assets], rows, "Choose what to sell", "You have nothing to sell");
}

const ownerOf = (row: Row): string =>
  row["is_personal"] === true ? "" : `, of ${said(asRow(row["owner"])["name"], "an owner who is hidden from you")}`;
