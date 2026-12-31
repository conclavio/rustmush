// Where the goods of a run are bought. A run is of one hold: it counts only what went into the hold of a ship and is sold
// out of that same hold. What goes into the port locker stays the player's, and the run stays at `buy`. A purchase that is a
// step of its own counts there too. Unity's rule is `QuestTradeNeed.IsBoughtElsewhere`.

import type { ActiveQuestView, QuestCheckpointView, QuestTradeNeed } from "../stores/quests.svelte";
import { amount, shortName } from "./fullHold";
import { goodRef, portRef } from "./reference";
import { canonicalCargoGoodSlug, type PortTradeSnapshot, resolveCanonicalVenuePortId, shipDockedHere } from "./trade";

/** What says where the ship is, and where goods that are bought here go. */
export type ShipPlace = Partial<Pick<PortTradeSnapshot, "venueId" | "hullDocked" | "hullPort" | "voyage" | "berthState" | "locker">>;

const isOpen = (step: QuestCheckpointView): boolean => !step.checked && !step.liveReady;
const leftOf = ({ progress }: QuestCheckpointView): number | null => progress ? Math.max(0, progress.need - progress.have - progress.pending) : null;
/** Whether the server says of a run that its goods are not all bought. */
const stillBuys = (step: QuestCheckpointView): boolean => step.objective?.kind === "trade" && step.progress?.stage === "buy" && leftOf(step)! > 0;

/**
 * What a step of `quest` says of where its goods are bought. A purchase waits for the ship too while a run of the same quest still
 * wants these goods from the same port, or the player would have to buy them twice.
 */
export function purchasePlace(quest: Pick<ActiveQuestView, "checkpoints">, step: QuestCheckpointView): Pick<QuestTradeNeed, "buyPort" | "intoHold" | "leftToBuy"> {
  const { objective } = step;
  if (objective?.kind === "trade") return stillBuys(step) ? { intoHold: true, leftToBuy: leftOf(step)!, ...(objective.origin ? { buyPort: objective.origin } : {}) } : {};
  if (objective?.kind !== "market_purchase") return {};
  const left = leftOf(step);
  const isForRun = left !== 0 && quest.checkpoints.some(
    (run) => stillBuys(run) && run.objective!.origin === objective.market && run.objective!.commodity === objective.commodity,
  );
  return { ...(objective.market ? { buyPort: objective.market } : {}), ...(isForRun ? { intoHold: true } : {}), ...(left !== null ? { leftToBuy: left } : {}) };
}

/** Whether what is bought at the market here does not come aboard: the ship is known to be elsewhere, or the open locker takes it. */
export const goesToLocker = (at: ShipPlace): boolean =>
  Boolean(at.venueId) && !shipDockedHere(at) &&
  Boolean((at.hullDocked && at.hullPort) || at.voyage || (at.berthState && at.berthState !== "docked") || at.locker?.open);

/** Whether goods that are bought here have no place to go to: no hold of the player's lies here, and the server says that no locker is open. */
export const hasNoPlace = (at: ShipPlace): boolean => Boolean(at.venueId) && !shipDockedHere(at) && at.locker?.open === false;

/**
 * Where the rest of the goods is bought, when that is not here and now: `at Stickney Yards`, or `here once your ship is here`.
 * Null where a purchase counts, and while nobody has said where the player or the ship is.
 */
export function boughtElsewhere(need: QuestTradeNeed | null | undefined, at: ShipPlace | null | undefined): string | null {
  if (!need?.wantsBuy || !at) return null;
  const here = resolveCanonicalVenuePortId(at.venueId);
  const port = resolveCanonicalVenuePortId(need.buyPort);
  if (here && port && here !== port) return `at ${portRef(port)?.name ?? port}`;
  if (!here) return null;
  if (need.intoHold && goesToLocker(at)) return "here once your ship is here";
  // Nothing goes into a hold that is cleared to leave, for a purchase that is a step of its own neither.
  const isShort = need.intoHold || (need.leftToBuy ?? 0) > 0;
  return isShort && shipDockedHere(at) && at.voyage ? "here, but your ship is cleared to leave" : null;
}

/** `60 t of metal concentrate, bought here once your ship is here`, or null. */
export function waitWords(need: QuestTradeNeed | null | undefined, at: ShipPlace | null | undefined): string | null {
  const where = boughtElsewhere(need, at);
  if (!need || where === null) return null;
  const good = goodRef(need.commoditySlug);
  const name = good ? shortName(good.label) : need.commoditySlug.replaceAll("_", " ");
  return `${amount(need.leftToBuy ?? need.targetQuantity, good?.unit ?? "t")} of ${name}, bought ${where}`;
}

/** What is in the words of a purchase by hand that goes into the open locker, when an open run wants the good. Else nothing. */
export function lockerNote(active: readonly ActiveQuestView[], goods: readonly string[], at: ShipPlace): string {
  if (!at.locker?.open || !goesToLocker(at)) return "";
  const codes = new Set(goods.map(canonicalCargoGoodSlug));
  const run = active.find((quest) => quest.checkpoints.some((step) =>
    isOpen(step) && step.objective?.kind === "trade" && (!step.progress || stillBuys(step)) && codes.has(canonicalCargoGoodSlug(step.objective.commodity))));
  return run ? `. The goods go into your locker here and do not count for "${run.title}", which wants them bought into the hold of your ship` : "";
}
