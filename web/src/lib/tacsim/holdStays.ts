// What "Sell All" leaves aboard, and why. Each of these lots keeps a Sell button of its own. Unity's twins are
// `TacSimHoldStays` and `TacSimQuestJournal.CargoOfTheQuests`, with the same words.

import type { ActiveQuestView } from "../stores/quests.svelte";
import { isForQuest, shortName, type TradeParty } from "./fullHold";
import { goodRef, type RecipeRef, RECIPES } from "./reference";
import type { CargoLine } from "./spatial";
import { canonicalCargoGoodSlug, isPartGood, type PortTradeSnapshot, resolveCanonicalVenuePortId, shipDockedHere } from "./trade";

/** What a quest wants of a good in the hold: sold at another port, put into the works, or sold here. The first one counts of two quests. */
const NOTES = ["sell_there", "works", "sells_here"] as const;
export type HoldNote = (typeof NOTES)[number];

/** The goods that the quests want, by their code, with the port of the sale or of the works. */
export type HoldWants = ReadonlyMap<string, { readonly note: HoldNote; readonly port: string }>;

/** The port where the hold is sold now, or nothing while the ship is elsewhere, cleared to leave or on her way. */
export const portOfTheHold = (trade: Pick<PortTradeSnapshot, "hullDocked" | "hullPort" | "venueId" | "voyage">): string =>
  shipDockedHere(trade) && !trade.voyage ? resolveCanonicalVenuePortId(trade.hullPort) : "";

function wantsOf({ objective, progress }: ActiveQuestView["checkpoints"][number], here: string): [good: string, note: HoldNote, port: string][] {
  if (!objective) return [];
  const left = progress ? Math.max(0, progress.need - progress.have - progress.pending) : null;
  switch (objective.kind) {
    case "trade":
    case "market_sale": {
      const isBuying = objective.kind === "trade" && progress?.stage === "buy";
      // Nothing more is wanted when all of it is sold. Of a run that still buys, the count is that of the purchase.
      if (left === 0 && !isBuying) return [];
      // What was aboard before the quest does not count, at whatever port it is sold: the quest wants nothing of it.
      if (isBuying && progress!.have + progress!.pending === 0) return [];
      const port = resolveCanonicalVenuePortId(objective.kind === "trade" ? objective.destination : objective.market);
      return port ? [[objective.commodity, port === here ? "sells_here" : "sell_there", port]] : [];
    }
    case "works_order": {
      // An order that is booked can still lack goods. With all runs ordered and supplied the works needs nothing more.
      if (left === 0 && progress?.stage !== "supply") return [];
      const recipe = (RECIPES as Readonly<Record<string, RecipeRef>>)[objective.recipe];
      return (recipe?.inputs ?? []).map(({ good }) => [good, "works", resolveCanonicalVenuePortId(objective.market)]);
    }
    default:
      return [];
  }
}

/** What the open steps of all quests want of the hold, by the typed fields of each step alone. `portHere` is {@link portOfTheHold}. */
export function cargoOfTheQuests(active: readonly ActiveQuestView[], portHere: string): HoldWants {
  const wants = new Map<string, { note: HoldNote; port: string }>();
  for (const step of active.flatMap((quest) => quest.checkpoints)) {
    if (step.checked || step.liveReady) continue;
    for (const [good, note, port] of wantsOf(step, portHere)) {
      const code = canonicalCargoGoodSlug(good);
      const other = wants.get(code);
      if (code && (!other || NOTES.indexOf(note) < NOTES.indexOf(other.note))) wants.set(code, { note, port });
    }
  }
  return wants;
}

/** Whether a quest keeps a good aboard. A sale to a person counts for no quest, so what it sells here stays too when `buyer` is one. */
export function isKeptForQuest(good: string, buyer: { party?: TradeParty } | null | undefined, wants: HoldWants): boolean {
  const want = wants.get(canonicalCargoGoodSlug(good));
  return want !== undefined && (want.note !== "sells_here" || (buyer != null && !isForQuest(buyer)));
}

/** What to say of a sale of these goods here that a quest does not count, or null. The player can make it all the same. */
export function notCounted(good: string, buyer: { party?: TradeParty } | null | undefined, wants: HoldWants): string | null {
  const isForSale = ["sells_here", "sell_there"].includes(wants.get(canonicalCargoGoodSlug(good))?.note ?? "");
  return isForSale && buyer != null && !isForQuest(buyer) ? "the buyer here is a person, and that does not count" : null;
}

export interface HoldStay {
  readonly line: CargoLine;
  readonly why: string;
}

function whyOf(line: CargoLine, wants: HoldWants): string | null {
  const good = canonicalCargoGoodSlug(line.good);
  if (isKeptForQuest(line.good, line.bidHere, wants)) {
    const but = notCounted(line.good, line.bidHere, wants);
    return but ? `for the quest, but ${but}` : "for the quest";
  }
  const ref = goodRef(good);
  if (ref?.is_find) return "a find is sold by itself";
  if (isPartGood(line.good) || line.category === "part") return "sold one at a time";
  if (ref?.class === "kit" || line.category === "kit") return "a kit is sold by itself";
  // What is counted by the round, the box or the canister is for the guns and the launchers of a unit.
  return ["round", "box", "canister"].includes(line.unit || (ref?.unit ?? "")) ? "munitions are sold by themselves" : null;
}

/** The lots that stay aboard, in the order of the hold, each with the words why. */
export const holdStays = (lines: readonly CargoLine[], wants: HoldWants): HoldStay[] =>
  lines.flatMap((line) => {
    const why = line.isSupply || line.qty <= 0 ? null : whyOf(line, wants);
    return why === null ? [] : [{ line, why }];
  });

/** `metal concentrate: for the quest; core sample, ice core: a find is sold by itself`. */
export function staysWords(stays: readonly HoldStay[]): string {
  const byWhy = new Map<string, string[]>();
  for (const { line, why } of stays) byWhy.set(why, [...(byWhy.get(why) ?? []), shortName(line.label)]);
  return [...byWhy].map(([why, names]) => `${names.join(", ")}: ${why}`).join("; ");
}
