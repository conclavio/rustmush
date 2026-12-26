// Live WoW-style Quest Store (`tacsim.quests` and `tacsim.marks` panel feeds).
// Tracks the marks over people (`!`, gold `?`, silver `?`, `$`, `#`), active quests & objective progress,
// available room offers with server-signed `+quest/accept` tokens, completed quest history,
// collapsible HUD tracker state, and NPC quest dialog state.

import type { RoomView } from "../proto";
import type { Passage } from "../tacsim/passage";

export const QUESTS_FEED = "tacsim.quests";
/** Who has something for the player where they stand. The server pushes it when it changes. */
export const MARKS_FEED = "tacsim.marks";

export type QuestMarkerKind =
  | "turn_in"
  | "available"
  | "in_progress"
  | "passenger"
  | "crew_hire";

export interface NpcQuestMarker {
  npcId: string;
  npcName: string;
  marker: QuestMarkerKind;
  symbol: "!" | "?" | "$" | "#";
  questKey: string;
  questTitle: string;
  category: string;
  questCount: number;
  /** What the mark leads to. The server made the mark from this command's own check. */
  command: string;
}

export interface QuestCheckpointView {
  id: string;
  title: string;
  instructions: string;
  roomEntry: string;
  roomName: string;
  checked: boolean;
  liveReady: boolean;
  detailText: string | null;
}

export interface ActiveQuestView {
  key: string;
  title: string;
  category: string;
  introduction: string;
  rewardSummary: string;
  giverId: string;
  giverName: string;
  turnInId: string;
  turnInName: string;
  turnInHere: boolean;
  allowRestart: boolean;
  readyToFinish: boolean;
  nextStep: string;
  nextInstructions: string;
  nextRoomEntry: string;
  nextRoomName: string;
  nextObjectiveReady: boolean;
  canCheckNow: boolean;
  canFinishNow: boolean;
  /** The rig that the last `tv.status` of each puts outside the bay, the lowest number of several. Null for none known. */
  rigOut?: number | null;
  checkCmd: string;
  finishCmd: string;
  abandonCmd: string;
  checkpoints: QuestCheckpointView[];
}

export interface AvailableQuestView {
  key: string;
  title: string;
  category: string;
  introduction: string;
  rewardSummary: string;
  giverId: string;
  giverName: string;
  turnInId: string;
  turnInName: string;
  allowRestart: boolean;
  acceptCmd: string;
  declineCmd: string;
  checkpoints: QuestCheckpointView[];
}

export interface CompletedQuestView {
  key: string;
  title: string;
  category: string;
  giverName: string;
  turnInName: string;
  completion: string;
  rewardSummary: string;
  completedAtUtc: number;
}

export interface QuestTradeNeed {
  questTitle: string;
  checkpointTitle: string;
  commoditySlug: string;
  targetQuantity: number;
  wantsBuy: boolean;
  wantsSell: boolean;
  roomEntry?: string;
  roomName?: string;
}

export interface QuestStowageReadiness {
  commoditySlug: string;
  label: string;
  currentQty: number;
  targetQty: number;
  unit: string;
  ready: boolean;
  gaugeKind: "propellant" | "provisions" | "cargo";
}

export interface QuestRefitHoldReadiness {
  cargoEmpty: boolean;
  cargoKg: number;
  provisionsCrewDays: number;
  propellantTonnes: number;
  ready: boolean;
}

export function evaluateRefitHoldReadiness(
  stowage:
    | {
        cargoKg: number;
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines?: ReadonlyArray<{ qty: number }>;
      }
    | null
    | undefined,
): QuestRefitHoldReadiness | null {
  if (!stowage) return null;
  const cargoKg = Math.max(0, stowage.cargoKg);
  const hasCargoLines = (stowage.cargoLines ?? []).some((l) => l.qty > 0);
  const cargoEmpty = cargoKg === 0 && !hasCargoLines;
  const provisionsCrewDays = Math.max(0, Math.floor(stowage.provisionsCrewDays));
  const propellantTonnes = Math.floor(Math.max(0, stowage.propellantKg) / 1000);
  return {
    cargoEmpty,
    cargoKg,
    provisionsCrewDays,
    propellantTonnes,
    ready: cargoEmpty,
  };
}

/** The command that brings a rig home (53a B-469). The quest itself speaks of rig 1. */
export const recoverRigCommand = (slot: number | null | undefined): string => `+tv/${slot ?? 1} recover go`;

export function extractSurfaceMiningPrepActions(
  mining: QuestSurfaceMiningStatus | null,
  rigSlot?: number,
): QuestSuggestedAction[] {
  if (!mining) return [];
  const recoverCmd = rigSlot ? recoverRigCommand(rigSlot) : mining.recoverCommand;
  if (!mining.scanDone) {
    return [
      { label: "License", command: "+license" },
      { label: "Lease Rig", command: "+tv/lease" },
      { label: "Ground Chart", command: "+chart/ground" },
    ];
  }
  if (!mining.mineDone) {
    return [
      { label: "Ground Chart", command: "+chart/ground" },
      { label: "Recover Rig", command: recoverCmd },
    ];
  }
  return mining.recoverRig ? [{ label: "Recover Rig", command: recoverCmd }] : [];
}

export function evaluateQuestStowageReadiness(
  need: QuestTradeNeed | null,
  stowage:
    | {
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null
    | undefined,
): QuestStowageReadiness | null {
  if (!need || !stowage) return null;
  const targetQty = Math.max(1, need.targetQuantity);
  const label = need.commoditySlug.replaceAll("_", " ").toUpperCase();
  if (need.commoditySlug === "propellant") {
    const currentQty = Math.floor(Math.max(0, stowage.propellantKg) / 1000);
    return {
      commoditySlug: need.commoditySlug,
      label,
      currentQty,
      targetQty,
      unit: "t",
      ready: currentQty >= targetQty,
      gaugeKind: "propellant",
    };
  }
  if (need.commoditySlug === "provisions") {
    const currentQty = Math.floor(Math.max(0, stowage.provisionsCrewDays));
    return {
      commoditySlug: need.commoditySlug,
      label,
      currentQty,
      targetQty,
      unit: "d",
      ready: currentQty >= targetQty,
      gaugeKind: "provisions",
    };
  }
  let currentQty = 0;
  for (const line of stowage.cargoLines) {
    if (
      normalizeGoodSlug(line.good) === need.commoditySlug ||
      normalizeGoodSlug(line.label) === need.commoditySlug
    ) {
      currentQty += Math.max(0, line.qty);
    }
  }
  return {
    commoditySlug: need.commoditySlug,
    label,
    currentQty,
    targetQty,
    unit: "u",
    ready: currentQty >= targetQty,
    gaugeKind: "cargo",
  };
}

export interface QuestHoldReadinessSummary {
  kind: "refit" | "trade";
  tag: string;
  text: string;
  ready: boolean;
  refit?: QuestRefitHoldReadiness;
  primary?: QuestStowageReadiness;
  secondary?: QuestStowageReadiness[];
}

export interface QuestCheckpointLiveBadge {
  kind: "ready" | "progress" | "blocked";
  label: string;
}

/**
 * Evaluate a live per-checkpoint stowage/refit badge for an unchecked checkpoint row in
 * Quest Dialog, Quest Log, and HUD Quest Tracker (Steps 2, 3, 4, 5, 6, 7) before the
 * server checkpoint flips `checked`/`liveReady`.
 */
export function evaluateCheckpointLiveBadge(
  cp: QuestCheckpointView,
  stowage:
    | {
        cargoKg: number;
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines?: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null
    | undefined,
): QuestCheckpointLiveBadge | null {
  if (!stowage || cp.checked || cp.liveReady) return null;
  const idLow = cp.id.toLowerCase();
  const titleLow = cp.title.toLowerCase();
  const instrLow = cp.instructions.toLowerCase();
  const textLow = `${idLow} ${titleLow} ${instrLow}`;

  if (idLow.includes("refit_dray") || textLow.includes("+coop/refit")) {
    const refit = evaluateRefitHoldReadiness(stowage);
    if (!refit) return null;
    return refit.ready
      ? { kind: "ready", label: "[HOLD CLEAR]" }
      : { kind: "blocked", label: "[CLEAR HOLD]" };
  }

  if (idLow.startsWith("mine_") || titleLow.startsWith("mine ")) {
    let oreSlug = "carbon_ore";
    if (textLow.includes("rare_earths") || textLow.includes("rare earths")) oreSlug = "rare_earths";
    else if (textLow.includes("metals")) oreSlug = "metals";
    else if (textLow.includes("volatiles") || textLow.includes("water_ice")) oreSlug = "volatiles";
    let have = 0;
    for (const line of stowage.cargoLines ?? []) {
      if (normalizeGoodSlug(line.good) === oreSlug || normalizeGoodSlug(line.label) === oreSlug) {
        have += Math.max(0, Math.floor(line.qty));
      }
    }
    const target = Math.max(
      1,
      extractLeadingPositiveInt(cp.title) || extractLeadingPositiveInt(cp.instructions) || 1,
    );
    return have >= target ? { kind: "ready", label: "[STOWED]" } : null;
  }

  const singleQuest: ActiveQuestView = {
    key: "",
    title: "",
    category: "",
    introduction: "",
    rewardSummary: "",
    giverId: "",
    giverName: "",
    turnInId: "",
    turnInName: "",
    turnInHere: false,
    allowRestart: true,
    readyToFinish: false,
    canFinishNow: false,
    canCheckNow: false,
    nextStep: "",
    nextInstructions: "",
    nextObjectiveReady: false,
    nextRoomEntry: "",
    nextRoomName: "",
    checkCmd: "",
    finishCmd: "",
    abandonCmd: "",
    checkpoints: [cp],
  };
  const need = extractActiveTradeNeeds([singleQuest], null)[0] ?? null;
  if (!need) return null;
  const readiness = evaluateQuestStowageReadiness(need, {
    propellantKg: stowage.propellantKg,
    provisionsCrewDays: stowage.provisionsCrewDays,
    cargoLines: stowage.cargoLines ?? [],
  });
  if (!readiness) return null;
  if (readiness.ready) {
    return need.wantsBuy && need.wantsSell
      ? { kind: "ready", label: "[LOADED -> SAIL]" }
      : { kind: "ready", label: "[STOWED]" };
  }
  if (readiness.currentQty > 0) {
    return {
      kind: "progress",
      label: `[${readiness.currentQty}/${readiness.targetQty}${readiness.unit}]`,
    };
  }
  return null;
}

export function formatQuestHoldReadinessSummary(
  quest: ActiveQuestView | null,
  stowage:
    | {
        cargoKg: number;
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null
    | undefined,
): QuestHoldReadinessSummary | null {
  if (!quest || !stowage) return null;
  const suggested = extractQuestSuggestedAction(quest);
  if (suggested?.command.startsWith("+coop/refit")) {
    const refit = evaluateRefitHoldReadiness(stowage);
    if (!refit) return null;
    const cargoText = refit.cargoEmpty
      ? "✓ Cargo empty"
      : `✗ Cargo ${(refit.cargoKg / 1000).toFixed(1)}t`;
    const storesText = `Stores ${refit.provisionsCrewDays}d OK`;
    return {
      kind: "refit",
      tag: refit.ready ? "[READY]" : "[REFIT CHECK]",
      text: `${cargoText} · ${storesText} · Tank ${refit.propellantTonnes}t OK`,
      ready: refit.ready,
      refit,
    };
  }

  const needs = extractActiveTradeNeeds([quest], quest.key);
  if (needs.length === 0) {
    const mining = extractActiveSurfaceMiningStatus([quest], quest.key);
    if (!mining) return null;
    const want = normalizeGoodSlug(mining.targetOreSlug);
    let currentQty = 0;
    for (const line of stowage.cargoLines) {
      if (normalizeGoodSlug(line.good) === want || normalizeGoodSlug(line.label) === want) {
        currentQty += Math.max(0, Math.floor(line.qty));
      }
    }
    const targetQty = 1;
    const ready = currentQty >= targetQty;
    const recover = mining.recoverRig;
    const label = mining.targetOreSlug.replaceAll("_", " ").toUpperCase();
    const primary: QuestStowageReadiness = {
      commoditySlug: mining.targetOreSlug,
      label,
      currentQty,
      targetQty,
      unit: "t",
      ready,
      gaugeKind: "cargo",
    };
    return {
      kind: "trade",
      tag: ready ? "[ORE HOLD READY]" : recover ? "[RECOVER RIG FIRST]" : "[ORE HOLD]",
      text: ready
        ? `✓ ${label}: ${currentQty}/${targetQty} t`
        : recover
          ? `○ ${label}: ${currentQty}/${targetQty} t · recover rig (${mining.recoverCommand})`
          : `○ ${label}: ${currentQty}/${targetQty} t`,
      ready,
      primary,
      secondary: [],
    };
  }
  const items: QuestStowageReadiness[] = [];
  for (const need of needs) {
    const item = evaluateQuestStowageReadiness(need, stowage);
    if (item) items.push(item);
  }
  if (items.length === 0) return null;

  const primary = items.find((r) => !r.ready) ?? items[0]!;
  // The metals to buy and the metals to deliver are the same load.
  const secondary = items.filter((r) => r !== primary && r.commoditySlug !== primary.commoditySlug);
  const ready = items.every((r) => r.ready);
  const primaryText = `${primary.ready ? "✓" : "○"} ${primary.label}: ${primary.currentQty}/${primary.targetQty} ${primary.unit}`;
  const secondaryText = secondary
    .map((s) => `${s.label} ${s.currentQty}/${s.targetQty}${s.unit}${s.ready ? " OK" : ""}`)
    .join(" · ");

  return {
    kind: "trade",
    tag: ready ? "[HOLD READY]" : "[HOLD]",
    text: secondaryText ? `${primaryText} | ${secondaryText}` : primaryText,
    ready,
    primary,
    secondary,
  };
}

/**
 * Returns all non-tracked active quests that can be turned in right here in the
 * current room (`canFinishNow && finishCmd`), filtering out any post-mine quest
 * still awaiting surface rig recovery (`[RECOVER RIG FIRST]`).
 */
export function findAllSecondaryReadyTurnIns(
  active: readonly ActiveQuestView[],
  trackedKey: string | null | undefined,
  stowage?:
    | {
        cargoKg: number;
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null,
): ActiveQuestView[] {
  const ordered = orderedActiveQuests(active, trackedKey ?? null);
  const tracked = ordered[0] ?? null;
  if (!tracked) return [];
  return ordered.filter(
    (item) =>
      item.key !== tracked.key &&
      item.canFinishNow &&
      Boolean(item.finishCmd) &&
      formatQuestHoldReadinessSummary(item, stowage)?.tag !== "[RECOVER RIG FIRST]",
  );
}

/**
 * Returns the highest-priority non-tracked active quest ready to turn in right here.
 */
export function findSecondaryReadyTurnIn(
  active: readonly ActiveQuestView[],
  trackedKey: string | null | undefined,
  stowage?:
    | {
        cargoKg: number;
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null,
): ActiveQuestView | null {
  return findAllSecondaryReadyTurnIns(active, trackedKey, stowage)[0] ?? null;
}

/** What a card says of a departure: the server's answer for the ship (unit CL.34), and the cargo that the quest wants. */
export interface DepartureCheck {
  /** `[CARGO MISSING]`, or the tag of the passage. */
  tag: string;
  /** `Fuel 42/59 t (17 t short) · Provisions 146/10 d`, or what is aboard while the passage is not known. */
  supplies: string;
  passage: Passage;
  propellantTonnes: number;
  propellantOk: boolean;
  provisionsDays: number;
  provisionsOk: boolean;
  cargoRequired: boolean;
  cargoNeedsBuy: boolean;
  cargoLabel: string;
  cargoQty: number;
  cargoTarget: number;
  cargoOk: boolean;
  /** Nothing is known to be missing. Whether she can leave is `passage.canDepart`. */
  stocked: boolean;
}

export function departureCheck(
  dest: QuestDestinationHint | null,
  need: QuestTradeNeed | null,
  stowage:
    | {
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null
    | undefined,
  passage: Passage,
): DepartureCheck | null {
  if (!dest || !stowage) return null;
  const propellantTonnes = passage.tankT ?? Math.floor(Math.max(0, stowage.propellantKg) / 1000);
  const propellantOk = passage.tankShortT === null ? stowage.propellantKg > 0 : passage.tankShortT === 0;
  const provisionsDays = passage.storesDays ?? Math.floor(Math.max(0, stowage.provisionsCrewDays));
  const provisionsOk = passage.storesShortDays === null ? stowage.provisionsCrewDays > 0 : passage.storesShortDays === 0;

  let cargoRequired = false;
  let cargoNeedsBuy = false;
  let cargoLabel = "";
  let cargoQty = 0;
  let cargoTarget = 0;
  let cargoOk = true;
  if (need && need.commoditySlug !== "propellant" && need.commoditySlug !== "provisions") {
    cargoRequired = true;
    cargoNeedsBuy = need.wantsBuy;
    cargoLabel = need.commoditySlug.replaceAll("_", " ");
    cargoTarget = Math.max(1, need.targetQuantity);
    for (const line of stowage.cargoLines) {
      if (
        normalizeGoodSlug(line.good) === need.commoditySlug ||
        normalizeGoodSlug(line.label) === need.commoditySlug
      ) {
        cargoQty += Math.max(0, line.qty);
      }
    }
    cargoOk = cargoQty >= cargoTarget;
  }

  return {
    tag: cargoOk ? passage.tag : "[CARGO MISSING]",
    supplies: passage.supplies || `Fuel ${propellantTonnes} t · Provisions ${provisionsDays} d`,
    passage,
    propellantTonnes,
    propellantOk,
    provisionsDays,
    provisionsOk,
    cargoRequired,
    cargoNeedsBuy,
    cargoLabel,
    cargoQty,
    cargoTarget,
    cargoOk,
    stocked: propellantOk && provisionsOk && cargoOk,
  };
}

/**
 * Resolve the effective departure destination for pre-flight readiness pills across
 * Quest Tracker, Quest Dialog / Log, Character Sheet, and Command Palette:
 * - Returns the active cross-port destination (Steps 6 & 7 or post-mine Step 3 return).
 * - For pre-mine Step 3 (`!mineDone`) when at a station port (`ceres`/`stickney`, never
 *   while settled on a surface pad), returns a Ceres landing site destination so pilots
 *   coming straight out of Step 2's empty-stores refit see live `[CHECK BEFORE UNDOCK]`
 *   fuel/provisions status and restock desk guidance everywhere.
 */
export function resolveQuestPreflightDestination(
  quest: ActiveQuestView | null | undefined,
  currentPort?: string | null,
  settledPad = false,
): QuestDestinationHint | null {
  if (!quest) return null;
  const dest = extractActiveDestinationPort([quest], quest.key);
  if (dest) {
    const portNorm = normalizeOriginRestockPort(currentPort);
    const isSurfaceMining = extractActiveSurfaceMiningStatus([quest], quest.key) !== null;
    const sellNeed = extractActiveTradeNeed([quest], quest.key);
    if (
      !settledPad &&
      !isSurfaceMining &&
      sellNeed?.wantsSell &&
      portNorm !== null &&
      portNorm === dest.portId
    ) {
      return null;
    }
    return dest;
  }
  if (settledPad || quest.readyToFinish || quest.canFinishNow) return null;
  const mining = extractActiveSurfaceMiningStatus([quest], quest.key);
  if (!mining || mining.mineDone) return null;
  if (!normalizeOriginRestockPort(currentPort)) return null;
  return {
    questTitle: quest.title,
    portId: "commons",
    portLabel: "Ceres Landing Site",
  };
}

/**
 * True when the tracked quest is a cross-port trade run (e.g. Step 6 metals
 * or Step 7 industrial_parts) whose required cargo is not yet loaded in the ship's hold,
 * so station wayfinding should direct the player to the local Exchange before Berth Gallery.
 */
export function needsOriginPortProcurement(
  active: readonly ActiveQuestView[],
  trackedKey: string | null,
  stowage:
    | {
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null
    | undefined,
): boolean {
  if (!stowage) return false;
  const tracked = orderedActiveQuests(active, trackedKey)[0] ?? null;
  if (!tracked || tracked.readyToFinish || tracked.canFinishNow) return false;
  const need = extractActiveTradeNeed([tracked], tracked.key);
  if (!need || !need.wantsBuy) return false;
  if (need.commoditySlug === "propellant" || need.commoditySlug === "provisions") return false;
  const readiness = evaluateQuestStowageReadiness(need, stowage);
  return readiness !== null && !readiness.ready;
}

/**
 * When the tracked active quest is Step 2 (`+coop/refit prospector`) and live stowage still
 * carries cargo, return `room.c07_exchange` so station wayfinding guides the pilot to sell off
 * cargo before refitting (provisions and propellant may stay aboard).
 */
export function resolveRefitHoldClearRoom(
  active: readonly ActiveQuestView[],
  trackedKey: string | null,
  stowage:
    | {
        cargoKg: number;
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines?: ReadonlyArray<{ qty: number }>;
      }
    | null
    | undefined,
): string | null {
  if (!stowage) return null;
  const tracked = orderedActiveQuests(active, trackedKey)[0] ?? null;
  if (!tracked || tracked.readyToFinish || tracked.canFinishNow) return null;
  const sug = extractQuestSuggestedAction(tracked);
  if (!sug || !sug.command.startsWith("+coop/refit")) return null;
  const refit = evaluateRefitHoldReadiness(stowage);
  if (!refit || refit.ready) return null;
  if (!refit.cargoEmpty) return "room.c07_exchange";
  return null;
}

const ORIGIN_PORT_RESTOCK_DESKS: Readonly<
  Record<
    string,
    {
      provisions: { roomEntry: string; roomName: string };
      propellant: { roomEntry: string; roomName: string };
    }
  >
> = {
  ceres: {
    provisions: { roomEntry: "room.c08_chandlery", roomName: "Co-op Chandlery" },
    propellant: { roomEntry: "room.c07_exchange", roomName: "Exchange Hall" },
  },
  stickney: {
    provisions: { roomEntry: "room.p09_commissary", roomName: "Yard Commissary" },
    propellant: { roomEntry: "room.p08_exchange", roomName: "Materials Exchange" },
  },
};

function normalizeOriginRestockPort(raw: string | null | undefined): string | null {
  const low = (raw ?? "").trim().toLowerCase();
  if (
    !low ||
    low.includes("commons") ||
    low.includes("ahuna") ||
    low.includes("occator") ||
    low.includes("kerwan") ||
    low.includes("juling") ||
    low.includes("urvara") ||
    low.includes("rheasilvia") ||
    low.includes("flank") ||
    low.includes("rim")
  ) {
    return null;
  }
  if (low.includes("stickney") || low === "phobos") return "stickney";
  if (low.includes("ceres")) return "ceres";
  return ORIGIN_PORT_RESTOCK_DESKS[low] ? low : null;
}

/**
 * When the tracked quest requires an interplanetary crossing away from the pilot's current origin
 * port (Steps 6/7 once delivery cargo is stowed), returns the missing consumable restock need (`provisions` first,
 * then `propellant`) with the canonical local station desk. Returns `null` once docked at the
 * destination port so selling cargo is never interrupted on arrival.
 */
export function resolveNextGuidedOfferRestockNeed(
  nextOffer: GuidedTourRoadmapStep | null | undefined,
  stowage:
    | {
        propellantKg: number;
        provisionsCrewDays: number;
      }
    | null
    | undefined,
  currentPort: string | null | undefined,
  passage: Passage | null = null,
): QuestTradeNeed | null {
  if (!nextOffer || !stowage) return null;
  const portSlug = normalizeOriginRestockPort(currentPort);
  if (!portSlug) return null;
  const desks = ORIGIN_PORT_RESTOCK_DESKS[portSlug];
  if (!desks) return null;
  const dest = resolveNextGuidedOfferDestination(nextOffer, portSlug);
  if (!dest) return null;

  if (stowage.provisionsCrewDays <= 0 || (passage?.storesShortDays ?? 0) > 0) {
    return {
      questTitle: dest.questTitle,
      checkpointTitle: "Stock provisions before undocking",
      commoditySlug: "provisions",
      targetQuantity: Math.max(10, passage?.storesNeededDays ?? 0),
      wantsBuy: true,
      wantsSell: false,
      roomEntry: desks.provisions.roomEntry,
      roomName: desks.provisions.roomName,
    };
  }
  if (stowage.propellantKg <= 0 || (passage?.tankShortT ?? 0) > 0) {
    return {
      questTitle: dest.questTitle,
      checkpointTitle: "Stock propellant before undocking",
      commoditySlug: "propellant",
      targetQuantity: Math.max(5, passage?.tankNeededT ?? 0),
      wantsBuy: true,
      wantsSell: false,
      roomEntry: desks.propellant.roomEntry,
      roomName: desks.propellant.roomName,
    };
  }
  return null;
}

export function resolveOriginPortRestockNeed(
  active: readonly ActiveQuestView[],
  trackedKey: string | null,
  stowage:
    | {
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines?: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null
    | undefined,
  currentPort: string | null | undefined,
  nextGuidedOffer: GuidedTourRoadmapStep | null = null,
  /** The voyage that she is about to make: what it is short of is bought first. */
  passage: Passage | null = null,
): QuestTradeNeed | null {
  if (!stowage) return null;
  if (active.length === 0 && nextGuidedOffer) {
    return resolveNextGuidedOfferRestockNeed(nextGuidedOffer, stowage, currentPort, passage);
  }
  const portSlug = normalizeOriginRestockPort(currentPort);
  if (!portSlug) return null;
  const desks = ORIGIN_PORT_RESTOCK_DESKS[portSlug];
  if (!desks) return null;

  const tracked = orderedActiveQuests(active, trackedKey)[0] ?? null;
  if (!tracked || tracked.readyToFinish || tracked.canFinishNow) return null;
  const mining = extractActiveSurfaceMiningStatus([tracked], tracked.key);
  if (mining) {
    // Post-mine surface expeditions never interrupt return/turn-in at Ceres.
    if (mining.mineDone) return null;
  } else {
    const dest = extractActiveDestinationPort([tracked], tracked.key);
    if (!dest || dest.portId === portSlug) return null;
  }

  const normalizedStowage = {
    propellantKg: stowage.propellantKg,
    provisionsCrewDays: stowage.provisionsCrewDays,
    cargoLines: stowage.cargoLines ?? [],
  };
  if (needsOriginPortProcurement([tracked], tracked.key, normalizedStowage)) return null;

  const tradeNeed = extractActiveTradeNeed([tracked], tracked.key);
  if (
    tradeNeed &&
    tradeNeed.commoditySlug !== "provisions" &&
    tradeNeed.commoditySlug !== "propellant"
  ) {
    const cargoReady = evaluateQuestStowageReadiness(tradeNeed, normalizedStowage);
    if (cargoReady && !cargoReady.ready) return null;
  }

  if (stowage.provisionsCrewDays <= 0 || (passage?.storesShortDays ?? 0) > 0) {
    return {
      questTitle: tracked.title,
      checkpointTitle: "Stock provisions before undocking",
      commoditySlug: "provisions",
      targetQuantity: Math.max(10, passage?.storesNeededDays ?? 0),
      wantsBuy: true,
      wantsSell: false,
      roomEntry: desks.provisions.roomEntry,
      roomName: desks.provisions.roomName,
    };
  }
  if (stowage.propellantKg <= 0 || (passage?.tankShortT ?? 0) > 0) {
    return {
      questTitle: tracked.title,
      checkpointTitle: "Stock propellant before undocking",
      commoditySlug: "propellant",
      targetQuantity: Math.max(5, passage?.tankNeededT ?? 0),
      wantsBuy: true,
      wantsSell: false,
      roomEntry: desks.propellant.roomEntry,
      roomName: desks.propellant.roomName,
    };
  }
  return null;
}

/**
 * Live-stowage-aware station room resolver for multi-desk quests:
 * - Step 2 (`+coop/refit`): routes through Exchange Hall (cargo) and Co-op Chandlery (provisions)
 *   before returning to Co-op Registry once empty.
 * - Step 5 / multi-item buy quests: advances past buy-only checkpoints already satisfied in live
 *   ship stowage (e.g. Chandlery -> Exchange Hall once 10d provisions are stocked, then -> Co-op
 *   Registry once both provisions and 5t propellant are stowed).
 * - Cross-port departures (Steps 6 & 7): when docked at the origin port with cargo loaded but
 *   empty provisions or propellant, routes to the local restock desk before Berth Gallery.
 */
export function resolveStowageObjectiveRoom(
  active: readonly ActiveQuestView[],
  trackedKey: string | null,
  stowage:
    | {
        cargoKg: number;
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines?: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null
    | undefined,
  currentPort?: string | null,
  nextGuidedOffer: GuidedTourRoadmapStep | null = null,
): string | null {
  if (!stowage) return null;
  if (active.length === 0 && nextGuidedOffer && currentPort) {
    return resolveNextGuidedOfferRestockNeed(nextGuidedOffer, stowage, currentPort)?.roomEntry ?? null;
  }
  const refitRoom = resolveRefitHoldClearRoom(active, trackedKey, stowage);
  if (refitRoom) return refitRoom;

  const tracked = orderedActiveQuests(active, trackedKey)[0] ?? null;
  if (!tracked || tracked.readyToFinish || tracked.canFinishNow) return null;

  const needs = extractActiveTradeNeeds([tracked], null);
  if (needs.length > 0 && needs.every((n) => n.wantsBuy && !n.wantsSell)) {
    const normalizedStowage = {
      propellantKg: stowage.propellantKg,
      provisionsCrewDays: stowage.provisionsCrewDays,
      cargoLines: stowage.cargoLines ?? [],
    };
    const firstUnsatisfied =
      needs.find((n) => evaluateQuestStowageReadiness(n, normalizedStowage)?.ready !== true) ?? null;
    if (firstUnsatisfied) {
      if (firstUnsatisfied.roomEntry) return firstUnsatisfied.roomEntry;
      if (firstUnsatisfied.commoditySlug === "provisions") return "room.c08_chandlery";
      if (firstUnsatisfied.commoditySlug === "propellant") return "room.c07_exchange";
      return null;
    }
    if (tracked.key === STORES_STEP_KEY) {
      return "room.c05_registry";
    }
    return null;
  }

  if (currentPort) {
    const restock = resolveOriginPortRestockNeed(active, trackedKey, stowage, currentPort);
    if (restock?.roomEntry) return restock.roomEntry;
  }
  return null;
}

export interface QuestDestinationHint {
  questTitle: string;
  portId: string;
  portLabel: string;
}

export interface QuestSurfaceMiningStatus {
  questTitle: string;
  targetOreSlug: string;
  recommendedFamily: string;
  hasScanStep: boolean;
  scanDone: boolean;
  hasSoundStep: boolean;
  soundDone: boolean;
  hasMineStep: boolean;
  mineDone: boolean;
  /**
   * The ore is mined and a rig is known to be out. Not where the quest can be finished, or its last
   * steps verified beside the person who takes it in. A step verified elsewhere does not lift this.
   */
  recoverRig: boolean;
  /** Brings that rig home. */
  recoverCommand: string;
  nextStepText: string;
}

export interface QuestMilestone {
  kind: "accepted" | "checkpoint" | "recover_rig" | "ready" | "completed" | "abandoned";
  key: string;
  title: string;
  step?: number;
  detail?: string;
  tourAllDone?: boolean;
  restartable?: boolean;
  nextStepHint?: string;
  turnInHint?: string;
  restartHint?: string;
}

export interface GuidedTourProgress {
  completed: number;
  total: number;
  currentStep: number | null;
  currentTitle: string;
  allDone: boolean;
}

export type GuidedTourStepStatus = "completed" | "active" | "available" | "upcoming";

export interface GuidedTourRoadmapStep {
  step: number;
  key: string;
  shortLabel: string;
  giverLabel: string;
  giverRoomEntry: string;
  giverRoomName: string;
  locationLabel: string;
  status: GuidedTourStepStatus;
  readyToTurnIn: boolean;
}

export interface QuestSuggestedAction {
  label: string;
  command: string;
}

export const GUIDED_TOUR_ROADMAP_META: ReadonlyArray<{
  readonly key: string;
  readonly shortLabel: string;
  readonly giverLabel: string;
  readonly giverRoomEntry: string;
  readonly giverRoomName: string;
  readonly locationLabel: string;
}> = [
  {
    key: "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll",
    shortLabel: "Co-op Charter",
    giverLabel: "Maren Halvorsen",
    giverRoomEntry: "room.c03_arrivals",
    giverRoomName: "Port Watch Arrivals",
    locationLabel: "Ceres Arrivals -> Registry",
  },
  {
    key: "tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector",
    shortLabel: "Dray-P Refit",
    giverLabel: "Ilse Oduya-Brandt",
    giverRoomEntry: "room.c05_registry",
    giverRoomName: "Registry & Co-op Desk",
    locationLabel: "Ceres Registry -> Exchange",
  },
  {
    key: "tacsim.quests.guided_onboarding/quest.guide_06_surface_mining",
    shortLabel: "Surface Mining",
    giverLabel: "Rosalind Qureshi-Mbeki",
    giverRoomEntry: "room.c07_exchange",
    giverRoomName: "Exchange Hall",
    locationLabel: "Ceres Surface Landing Site",
  },
  {
    key: "tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore",
    shortLabel: "Sell Mined Ore",
    giverLabel: "Rosalind Qureshi-Mbeki",
    giverRoomEntry: "room.c07_exchange",
    giverRoomName: "Exchange Hall",
    locationLabel: "Ceres Exchange -> Registry",
  },
  {
    key: "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel",
    shortLabel: "Locker & Tanks",
    giverLabel: "Ilse Oduya-Brandt",
    giverRoomEntry: "room.c05_registry",
    giverRoomName: "Registry & Co-op Desk",
    locationLabel: "Ceres Chandlery & Exchange",
  },
  {
    key: "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery",
    shortLabel: "Metals Haul",
    giverLabel: "Ilse Oduya-Brandt",
    giverRoomEntry: "room.c05_registry",
    giverRoomName: "Registry & Co-op Desk",
    locationLabel: "Ceres -> Stickney Receiving",
  },
  {
    key: "tacsim.quests.guided_onboarding/quest.guide_04_return_haul",
    shortLabel: "Return Load",
    giverLabel: "Jonas Achterberg-Nkemelu",
    giverRoomEntry: "room.p07_receiving",
    giverRoomName: "Receiving Counter",
    locationLabel: "Stickney -> Ceres Chandlery",
  },
];

/** The step that stocks the locker and the tank. */
const STORES_STEP_KEY = "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel";

export const GUIDED_TOUR_KEYS: readonly string[] = GUIDED_TOUR_ROADMAP_META.map((m) => m.key);

export function buildGuidedTourRoadmap(
  active: readonly ActiveQuestView[],
  available: readonly AvailableQuestView[],
  completed: readonly CompletedQuestView[],
  stowage?: {
    cargoKg: number;
    propellantKg: number;
    provisionsCrewDays: number;
    cargoLines?: ReadonlyArray<{ good: string; label: string; qty: number }>;
  } | null,
): GuidedTourRoadmapStep[] {
  const doneSet = new Set(completed.map((c) => c.key));
  const activeByKey = new Map(active.map((a) => [a.key, a]));
  const availSet = new Set(available.map((av) => av.key));

  const normalizedStowage = stowage
    ? { ...stowage, cargoLines: stowage.cargoLines ?? [] }
    : null;

  return GUIDED_TOUR_ROADMAP_META.map((meta, idx) => {
    const activeMatch = activeByKey.get(meta.key);
    let status: GuidedTourStepStatus;
    if (doneSet.has(meta.key)) {
      status = "completed";
    } else if (activeMatch) {
      status = "active";
    } else if (availSet.has(meta.key)) {
      status = "available";
    } else {
      status = "upcoming";
    }
    const needsRecovery = Boolean(
      activeMatch &&
        normalizedStowage &&
        formatQuestHoldReadinessSummary(activeMatch, normalizedStowage)?.tag === "[RECOVER RIG FIRST]",
    );
    return {
      step: idx + 1,
      key: meta.key,
      shortLabel: meta.shortLabel,
      giverLabel: meta.giverLabel,
      giverRoomEntry: meta.giverRoomEntry,
      giverRoomName: meta.giverRoomName,
      locationLabel: meta.locationLabel,
      status,
      readyToTurnIn: Boolean(
        activeMatch && !needsRecovery && (activeMatch.canFinishNow || activeMatch.readyToFinish),
      ),
    };
  });
}

/**
 * Between-steps guided tour locator: when the player has completed at least one guided step
 * (and has not yet completed all 7) but currently has no active quest and no offer in the
 * current room, returns the next upcoming guided step so tracker, Quest Log, and station/ship
 * wayfinding guide them straight to the next NPC giver.
 */
export function findNextGuidedOffer(
  active: readonly ActiveQuestView[],
  available: readonly AvailableQuestView[],
  completed: readonly CompletedQuestView[],
): GuidedTourRoadmapStep | null {
  if (active.length > 0 || available.length > 0) return null;
  const roadmap = buildGuidedTourRoadmap(active, available, completed);
  const completedCount = roadmap.filter((s) => s.status === "completed").length;
  if (completedCount === 0 || completedCount >= roadmap.length) return null;
  return roadmap.find((s) => s.status === "upcoming") ?? null;
}

/**
 * Resolves a corridor destination hint for a between-steps Next Guided Offer when the pilot
 * is currently at a different port/body than the next guided NPC giver (returns null if already there).
 */
export function resolveNextGuidedOfferDestination(
  nextOffer: GuidedTourRoadmapStep | null,
  currentPortOrBody?: string | null,
): QuestDestinationHint | null {
  if (!nextOffer) return null;
  const targetPort = inferStationPortFromRoomEntry(nextOffer.giverRoomEntry);
  if (!targetPort) return null;
  const found = KNOWN_DESTINATIONS.find(([id]) => id === targetPort);
  if (!found) return null;
  const cur = (currentPortOrBody ?? "").trim().toLowerCase();
  if (
    cur &&
    (cur === found[0] ||
      cur.includes(found[0]) ||
      found[1].toLowerCase().includes(cur))
  ) {
    return null;
  }
  return {
    questTitle: `Next Guided (${nextOffer.step}/7): ${nextOffer.shortLabel} — ${nextOffer.giverLabel}`,
    portId: found[0],
    portLabel: found[1],
  };
}

export function guidedStepNumber(key: string): number | null {
  const idx = GUIDED_TOUR_KEYS.indexOf(key);
  return idx >= 0 ? idx + 1 : null;
}

/**
 * Returns true when any active quest currently requires Step 3 surface rig recovery
 * (`mine_done` with `0t` target ore stowed in live ship stowage).
 */
export function hasStep6RigRecovery(
  active: readonly ActiveQuestView[],
  stowage?: {
    cargoKg: number;
    propellantKg: number;
    provisionsCrewDays: number;
    cargoLines?: ReadonlyArray<{ good: string; label: string; qty: number }>;
  } | null,
): boolean {
  if (!stowage || active.length === 0) return false;
  const normalized = { ...stowage, cargoLines: stowage.cargoLines ?? [] };
  return active.some(
    (q) => formatQuestHoldReadinessSummary(q, normalized)?.tag === "[RECOVER RIG FIRST]",
  );
}

/** Whether a quest can be turned in to someone in the current room. */
export function hasActionableTurnInHere(
  active: readonly ActiveQuestView[],
  roomMarkers: readonly NpcQuestMarker[],
): boolean {
  return active.some((q) => q.canFinishNow) || roomMarkers.some((m) => m.marker === "turn_in");
}

export function computeGuidedTourProgress(
  active: readonly ActiveQuestView[],
  available: readonly AvailableQuestView[],
  completed: readonly CompletedQuestView[],
): GuidedTourProgress | null {
  const doneSet = new Set(completed.map((c) => c.key).filter((k) => GUIDED_TOUR_KEYS.includes(k)));
  const activeGuided = active.find((q) => guidedStepNumber(q.key) !== null) ?? null;
  const availGuided = available.find((q) => guidedStepNumber(q.key) !== null) ?? null;
  if (doneSet.size === 0 && !activeGuided && !availGuided) {
    return null;
  }
  const current = activeGuided ?? availGuided;
  const currentStep = current ? guidedStepNumber(current.key) : null;
  return {
    completed: doneSet.size,
    total: GUIDED_TOUR_KEYS.length,
    currentStep,
    currentTitle: current?.title ?? "",
    allDone: doneSet.size >= GUIDED_TOUR_KEYS.length,
  };
}

export function extractQuestSuggestedAction(
  quest: ActiveQuestView | null,
  stowage?: {
    cargoKg: number;
    propellantKg: number;
    provisionsCrewDays: number;
    cargoLines?: ReadonlyArray<{ good: string; label: string; qty: number }>;
  } | null,
  currentPort?: string | null,
): QuestSuggestedAction | null {
  if (!quest) {
    return null;
  }
  if (stowage) {
    const miningGuard = extractActiveSurfaceMiningStatus([quest], quest.key);
    if (miningGuard?.recoverRig) {
      const wantOre = normalizeGoodSlug(miningGuard.targetOreSlug);
      const haveOre = (stowage.cargoLines ?? []).reduce(
        (sum, l) =>
          normalizeGoodSlug(l.good) === wantOre || normalizeGoodSlug(l.label) === wantOre
            ? sum + Math.max(0, l.qty)
            : sum,
        0,
      );
      if (haveOre < 1) {
        return { label: "Recover Rig", command: miningGuard.recoverCommand };
      }
    }
  }
  if (quest.canFinishNow || quest.canCheckNow || quest.readyToFinish) {
    return null;
  }
  const pending = quest.checkpoints.find((cp) => !cp.checked && !cp.liveReady) ?? null;
  const idLow = (pending?.id ?? "").toLowerCase();
  const textLow = `${idLow} ${pending?.title ?? ""} ${pending?.instructions ?? ""} ${quest.nextStep}`.toLowerCase();

  if (textLow.includes("+coop/refit") || idLow.includes("refit_dray")) {
    if (stowage) {
      const refit = evaluateRefitHoldReadiness(stowage);
      if (refit && !refit.ready) {
        return { label: "Clear Hold (+market/list)", command: "+market/list" };
      }
    }
    return { label: "Refit Dray-P", command: "+coop/refit prospector" };
  }
  if (textLow.includes("+coop/enroll") || idLow.includes("enroll_coop")) {
    return { label: "Enroll Co-op", command: "+coop/enroll " };
  }
  const preMining = extractActiveSurfaceMiningStatus([quest], quest.key);
  if (preMining && !preMining.mineDone && stowage && currentPort) {
    const restock = resolveOriginPortRestockNeed([quest], quest.key, stowage, currentPort);
    if (restock) {
      return {
        label:
          restock.commoditySlug === "provisions"
            ? "Stock Provisions (+market/list)"
            : "Stock Propellant (+market/list)",
        command: "+market/list",
      };
    }
  }
  if (idLow.includes("scan") || textLow.includes("scan go")) {
    return { label: "Scan Site", command: "+tv/1 scan go" };
  }
  if (idLow.includes("sound") || textLow.includes("sound go")) {
    return { label: "Sound Pocket", command: "+tv/1 sound go" };
  }
  if (idLow.startsWith("mine_") || textLow.includes("mine go")) {
    return { label: "Mine Ore", command: "+tv/1 mine go" };
  }
  const mining = extractActiveSurfaceMiningStatus([quest], quest.key);
  if (mining?.mineDone) {
    const want = normalizeGoodSlug(mining.targetOreSlug);
    let haveOre = 0;
    for (const line of stowage?.cargoLines ?? []) {
      if (normalizeGoodSlug(line.good) === want || normalizeGoodSlug(line.label) === want) {
        haveOre += Math.max(0, Math.floor(line.qty));
      }
    }
    if (haveOre >= 1 || !mining.recoverRig) {
      const retDest = extractActiveDestinationPort([quest], quest.key);
      const portId =
        retDest?.portId ?? inferStationPortFromRoomEntry(quest.nextRoomEntry) ?? "ceres";
      const portLabel =
        retDest?.portLabel ?? (portId === "stickney" ? "Stickney Yards" : "Ceres Freeport");
      return { label: `Plan ${portLabel}`, command: `+ship/plan ${portId}` };
    }
    return { label: "Recover Rig", command: mining.recoverCommand };
  }
  if (
    stowage &&
    needsOriginPortProcurement([quest], quest.key, {
      propellantKg: stowage.propellantKg,
      provisionsCrewDays: stowage.provisionsCrewDays,
      cargoLines: stowage.cargoLines ?? [],
    })
  ) {
    return { label: "Buy Cargo (+market/list)", command: "+market/list" };
  }
  const dest = extractActiveDestinationPort([quest], quest.key);
  if (stowage && dest) {
    const sellOnlyNeed = extractActiveTradeNeed([quest], quest.key);
    if (
      sellOnlyNeed &&
      sellOnlyNeed.wantsSell &&
      !sellOnlyNeed.wantsBuy &&
      sellOnlyNeed.commoditySlug === "carbon_ore"
    ) {
      const portNorm = normalizeOriginRestockPort(currentPort);
      const alreadyAtDest = portNorm !== null && portNorm === dest.portId;
      const holdCheck = evaluateQuestStowageReadiness(sellOnlyNeed, {
        propellantKg: stowage.propellantKg,
        provisionsCrewDays: stowage.provisionsCrewDays,
        cargoLines: stowage.cargoLines ?? [],
      });
      if (!alreadyAtDest && holdCheck && !holdCheck.ready) {
        return {
          label: `Recover Rig / Load Ore (${recoverRigCommand(quest.rigOut)})`,
          command: recoverRigCommand(quest.rigOut),
        };
      }
    }
  }
  if (stowage && currentPort) {
    const restock = resolveOriginPortRestockNeed([quest], quest.key, stowage, currentPort);
    if (restock) {
      return {
        label:
          restock.commoditySlug === "provisions"
            ? "Stock Provisions (+market/list)"
            : "Stock Propellant (+market/list)",
        command: "+market/list",
      };
    }
  }
  if (dest) {
    const portNorm = normalizeOriginRestockPort(currentPort);
    if (portNorm !== null && portNorm === dest.portId) {
      const sellNeed = extractActiveTradeNeed([quest], quest.key);
      if (sellNeed?.wantsSell) {
        return { label: "Sell Cargo (+market/list)", command: "+market/list" };
      }
      return { label: "Check Progress (+quest)", command: "+quest" };
    }
    return { label: `Plan ${dest.portLabel}`, command: `+ship/plan ${dest.portId}` };
  }
  if (textLow.includes("+market/")) {
    return { label: "Market Board", command: "+market/list" };
  }
  return null;
}

const KNOWN_TRADE_COMMODITIES: ReadonlyArray<readonly [string, readonly string[]]> = [
  ["industrial_parts", ["industrial_parts", "industrial parts"]],
  ["carbon_ore", ["carbon_ore", "carbon ore"]],
  ["structural_alloys", ["structural_alloys", "structural alloys"]],
  ["rare_earths", ["rare_earths", "rare earths"]],
  ["water_ice", ["water_ice", "water ice"]],
  ["provisions", ["provisions"]],
  ["propellant", ["propellant"]],
  ["volatiles", ["volatiles"]],
  ["silicates", ["silicates"]],
  ["metals", ["metals"]],
];

const KNOWN_DESTINATIONS: ReadonlyArray<readonly [string, string, readonly string[]]> = [
  ["stickney", "Stickney Yards", ["+ship/plan stickney", "+ship/order depart stickney", "stickney yards", "stickney"]],
  ["ceres", "Ceres Freeport", ["+ship/plan ceres", "+ship/order depart ceres", "ceres freeport", "back to ceres", "return to ceres"]],
  ["luna", "Aitken Highport", ["+ship/plan luna", "+ship/order depart luna", "aitken highport"]],
  ["deimos", "Voltaire Anchorage", ["+ship/plan deimos", "+ship/order depart deimos", "voltaire anchorage"]],
  ["titan", "Ligeia Terminal", ["+ship/plan titan", "+ship/order depart titan", "ligeia terminal"]],
  ["isidis", "Isidis Concession", ["+ship/plan isidis", "+ship/order depart isidis", "isidis concession"]],
  ["commons", "Freeport Commons", ["+ship/plan commons", "freeport commons"]],
  ["ahuna", "Ahuna Flank", ["+ship/plan ahuna", "ahuna flank"]],
  ["occator", "Occator Rim", ["+ship/plan occator", "occator rim"]],
  ["kerwan", "Kerwan Floor", ["+ship/plan kerwan", "kerwan floor"]],
  ["juling", "Juling Shadow", ["+ship/plan juling", "juling shadow"]],
  ["urvara", "Urvara Reach", ["+ship/plan urvara", "urvara reach"]],
  ["rheasilvia", "Rheasilvia Commons", ["+ship/plan rheasilvia", "rheasilvia commons"]],
];

export function normalizeGoodSlug(raw: string): string {
  let s = raw.trim().toLowerCase();
  const colon = s.lastIndexOf(":");
  if (colon >= 0 && colon < s.length - 1) s = s.slice(colon + 1);
  return s.replace(/[-\s]+/g, "_").replace(/_+/g, "_");
}

export function matchesQuestTradeRow(
  need: QuestTradeNeed | null,
  row: { goodId?: string; itemName?: string },
  isBid: boolean,
): boolean {
  if (!need) return false;
  if (isBid ? !need.wantsSell : !need.wantsBuy) return false;
  // Real `PortListingRow`s carry `goodId` (lib/tacsim/trade.ts); `itemName` is the server's
  // display label ("reaction mass" for propellant) and only a fallback.
  const code = row.goodId ? normalizeGoodSlug(row.goodId) : "";
  if (code && code === need.commoditySlug) return true;
  const item = row.itemName ? normalizeGoodSlug(row.itemName) : "";
  return Boolean(item && item === need.commoditySlug);
}

function extractLeadingPositiveInt(text: string): number {
  const m = /\b(\d{1,4})(?:t\b|\b)/i.exec(text);
  if (!m) return 0;
  const n = Number.parseInt(m[1]!, 10);
  return Number.isFinite(n) && n > 0 ? n : 0;
}

function orderedActiveQuests(
  active: readonly ActiveQuestView[],
  trackedKey: string | null,
): ActiveQuestView[] {
  if (active.length === 0) return [];
  const tracked = trackedKey ? active.find((q) => q.key === trackedKey) : undefined;
  return tracked ? [tracked, ...active.filter((q) => q !== tracked)] : [...active];
}

export function extractActiveTradeNeeds(
  active: readonly ActiveQuestView[],
  trackedKey: string | null,
): QuestTradeNeed[] {
  for (const q of orderedActiveQuests(active, trackedKey)) {
    const out: QuestTradeNeed[] = [];
    const seen = new Set<string>();
    for (const cp of q.checkpoints) {
      if (cp.checked || cp.liveReady) continue;
      const idLow = cp.id.toLowerCase();
      const titleLow = cp.title.toLowerCase();
      const instrLow = cp.instructions.toLowerCase();
      if (
        idLow.startsWith("mine_") ||
        idLow.startsWith("scan_") ||
        idLow.startsWith("sound_") ||
        titleLow.startsWith("mine ")
      ) {
        continue;
      }
      const primaryText = `${idLow} ${titleLow}`;
      let slug: string | null = null;
      for (const [candidate, pats] of KNOWN_TRADE_COMMODITIES) {
        if (pats.some((p) => primaryText.includes(p))) {
          slug = candidate;
          break;
        }
      }
      if (!slug) {
        for (const [candidate, pats] of KNOWN_TRADE_COMMODITIES) {
          if (pats.some((p) => instrLow.includes(p))) {
            slug = candidate;
            break;
          }
        }
      }
      if (!slug) continue;

      const wantsBuy =
        idLow.startsWith("buy_") ||
        idLow.startsWith("deliver_") ||
        idLow.startsWith("return_") ||
        titleLow.includes("buy ") ||
        titleLow.includes("haul ") ||
        instrLow.includes("buy ");
      const wantsSell =
        idLow.startsWith("sell_") ||
        idLow.startsWith("deliver_") ||
        idLow.startsWith("return_") ||
        titleLow.includes("sell ") ||
        titleLow.includes("deliver ") ||
        titleLow.includes("haul ") ||
        instrLow.includes("+market/sell");
      if (!wantsBuy && !wantsSell) continue;

      const dedupKey = `${slug}|${wantsBuy ? 1 : 0}|${wantsSell ? 1 : 0}`;
      if (seen.has(dedupKey)) continue;
      seen.add(dedupKey);

      const qty =
        extractLeadingPositiveInt(cp.title) || extractLeadingPositiveInt(cp.instructions) || 1;
      out.push({
        questTitle: q.title,
        checkpointTitle: cp.title,
        commoditySlug: slug,
        targetQuantity: qty,
        wantsBuy,
        wantsSell,
        roomEntry: cp.roomEntry || undefined,
        roomName: cp.roomName || undefined,
      });
    }
    if (out.length > 0) return out;
  }
  return [];
}

export function extractActiveTradeNeed(
  active: readonly ActiveQuestView[],
  trackedKey: string | null,
): QuestTradeNeed | null {
  return extractActiveTradeNeeds(active, trackedKey)[0] ?? null;
}

const CANONICAL_TRADE_ROOM_LABELS: Record<string, string> = {
  "room.c08_chandlery": "Co-op Chandlery",
  "room.c06_chandlery": "Co-op Chandlery",
  "room.c07_exchange": "Exchange Hall",
  "room.c05_registry": "Registry & Co-op Desk",
  "room.p07_receiving": "Receiving Counter",
  "room.p08_exchange": "Materials Exchange",
  "room.p09_commissary": "Yard Commissary",
  "room.p11_service": "Service Counter",
};

/**
 * Resolve a human-readable station desk label for a trade need when no matching listing
 * appears on the currently opened Port Exchange board (e.g. Step 5 at Chandlery needing
 * Propellant from Exchange Hall, or vice versa).
 */
export function formatTradeNeedVenueHint(
  need: QuestTradeNeed | null | undefined,
): string | null {
  if (!need) return null;
  if (need.roomName && need.roomName.trim().length > 0) {
    return need.roomName.trim();
  }
  const entryKey = (need.roomEntry ?? "").trim().toLowerCase();
  if (entryKey && CANONICAL_TRADE_ROOM_LABELS[entryKey]) {
    return CANONICAL_TRADE_ROOM_LABELS[entryKey];
  }
  if (need.commoditySlug === "provisions") return "Co-op Chandlery";
  if (need.commoditySlug === "propellant") return "Exchange Hall";
  return null;
}

/**
 * Resolves the most relevant Exchange trade need for the pilot's current stowage and venue book:
 * - For multi-item buy quests (e.g. Step 5: 10 provisions + 5 propellant), advances past items
 *   already satisfied in live stowage and prefers an unsatisfied item present on the current book.
 * - For dual buy+sell delivery runs (Steps 6 & 7), narrows to SELL-only once the required cargo
 *   quantity is already loaded in the ship's hold so only Standing Bids are highlighted.
 */
export function resolveContextualTradeNeed(
  needs: readonly QuestTradeNeed[],
  stowage:
    | {
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null
    | undefined,
  asks: ReadonlyArray<{ goodId?: string; itemName?: string }> = [],
  bids: ReadonlyArray<{ goodId?: string; itemName?: string }> = [],
): QuestTradeNeed | null {
  if (needs.length === 0) return null;

  const isBuyAlreadySatisfied = (n: QuestTradeNeed): boolean => {
    if (!n.wantsBuy || n.wantsSell || !stowage) return false;
    return evaluateQuestStowageReadiness(n, stowage)?.ready === true;
  };

  const unsatisfied = needs.filter((n) => !isBuyAlreadySatisfied(n));
  const pool = unsatisfied.length > 0 ? unsatisfied : needs;

  const matchesBook = (n: QuestTradeNeed): boolean =>
    asks.some((row) => matchesQuestTradeRow(n, row, false)) ||
    bids.some((row) => matchesQuestTradeRow(n, row, true));

  const picked =
    (asks.length > 0 || bids.length > 0 ? pool.find((n) => matchesBook(n)) : undefined) ?? pool[0]!;

  if (picked.wantsBuy && picked.wantsSell && stowage) {
    const r = evaluateQuestStowageReadiness(picked, stowage);
    if (r?.ready) {
      return { ...picked, wantsBuy: false, wantsSell: true };
    }
  }
  return picked;
}

export function extractActiveDestinationPort(
  active: readonly ActiveQuestView[],
  trackedKey: string | null,
): QuestDestinationHint | null {
  for (const q of orderedActiveQuests(active, trackedKey)) {
    let hasPendingCheckpoint = false;
    for (const cp of q.checkpoints) {
      if (cp.checked || cp.liveReady) continue;
      hasPendingCheckpoint = true;
      const text = `${cp.instructions} ${cp.title} ${q.nextInstructions} ${q.introduction}`.toLowerCase();
      // Prioritize explicit `+ship/plan <port>` or `+ship/order depart <port>` commands first
      const cmdMatch = /\+ship\/(?:plan|order\s+depart|undock)\s+([a-z0-9_]+)/i.exec(text);
      if (cmdMatch) {
        const slug = cmdMatch[1]!.toLowerCase();
        const found = KNOWN_DESTINATIONS.find(([id]) => id === slug);
        if (found) {
          return { questTitle: q.title, portId: found[0], portLabel: found[1] };
        }
      }
      for (const [id, label, pats] of KNOWN_DESTINATIONS) {
        if (pats.some((p) => text.includes(p))) {
          return { questTitle: q.title, portId: id, portLabel: label };
        }
      }
    }
    if (
      !q.canFinishNow &&
      !q.turnInHere &&
      (q.readyToFinish || (!hasPendingCheckpoint && q.checkpoints.length > 0))
    ) {
      const turnInRoom =
        q.nextRoomEntry || q.checkpoints[q.checkpoints.length - 1]?.roomEntry || null;
      const turnInPort = inferStationPortFromRoomEntry(turnInRoom);
      if (turnInPort) {
        const found = KNOWN_DESTINATIONS.find(([id]) => id === turnInPort);
        if (found) {
          return { questTitle: q.title, portId: found[0], portLabel: found[1] };
        }
      }
    }
  }
  return null;
}

export function inferStationPortFromRoomEntry(
  roomEntry: string | null | undefined,
): string | null {
  if (!roomEntry) return null;
  const low = roomEntry.trim().toLowerCase();
  if (/^room\.c\d/.test(low)) return "ceres";
  if (/^room\.p\d/.test(low)) return "stickney";
  if (/^room\.l\d/.test(low)) return "luna";
  if (/^room\.d\d/.test(low)) return "deimos";
  if (/^room\.t\d/.test(low)) return "titan";
  return null;
}

/**
 * True when the tracked quest requires an active surface mining expedition
 * (`scan` / `sound` / `mine` not yet complete) so a player standing ashore in a station
 * should head to Berth Gallery and board their Dray-P rather than staying at the turn-in desk.
 */
export function needsSurfaceExpeditionBoarding(
  active: readonly ActiveQuestView[],
  trackedKey: string | null,
  stowage?:
    | {
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines?: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null,
  currentPort?: string | null,
): boolean {
  const tracked = orderedActiveQuests(active, trackedKey)[0] ?? null;
  if (!tracked || tracked.readyToFinish || tracked.canFinishNow) return false;
  const mining = extractActiveSurfaceMiningStatus([tracked], tracked.key);
  if (mining === null || mining.mineDone) return false;
  if (stowage && currentPort && resolveOriginPortRestockNeed([tracked], tracked.key, stowage, currentPort)) {
    return false;
  }
  return true;
}

const CORRIDOR_STATION_PORTS = ["ceres", "stickney", "luna", "deimos", "titan"] as const;

function inferOriginPortFromTradeQuest(
  quest: ActiveQuestView,
  excludeDestPort: string | null,
): string | null {
  const cp = quest.checkpoints.find((c) => !c.checked && !c.liveReady) ?? quest.checkpoints[0];
  const textLow = `${quest.title} ${cp?.title ?? ""} ${cp?.instructions ?? ""} ${quest.nextStep}`.toLowerCase();
  for (const port of CORRIDOR_STATION_PORTS) {
    if (excludeDestPort && port === excludeDestPort) continue;
    if (
      textLow.includes(`at ${port}`) ||
      textLow.includes(`from ${port}`) ||
      textLow.includes(`${port}'s`) ||
      textLow.includes(`${port} exchange`) ||
      textLow.includes(`${port} co-op`)
    ) {
      return port;
    }
  }
  return null;
}

export function resolveQuestShipTargetCompartment(
  active: readonly ActiveQuestView[],
  trackedKey: string | null,
  dockedPortId: string | null = null,
  settledPad = false,
  nextGuidedOffer: GuidedTourRoadmapStep | null = null,
  stowage:
    | {
        propellantKg: number;
        provisionsCrewDays: number;
        cargoLines: ReadonlyArray<{ good: string; label: string; qty: number }>;
      }
    | null
    | undefined = null,
): "airlock" | "bay" | "bridge" | null {
  const tracked = orderedActiveQuests(active, trackedKey)[0] ?? null;
  const trackedOnly = tracked ? [tracked] : [];
  const mining = tracked ? extractActiveSurfaceMiningStatus(trackedOnly, tracked.key) : null;
  const dockedNorm = dockedPortId?.trim().toLowerCase() ?? "";
  if (dockedNorm && !settledPad && tracked) {
    if (!mining || mining.mineDone || tracked.readyToFinish || tracked.canFinishNow) {
      const targetEntry =
        tracked.nextRoomEntry ||
        tracked.checkpoints.find((c) => !c.checked && !c.liveReady && c.roomEntry)?.roomEntry ||
        null;
      const targetPort = inferStationPortFromRoomEntry(targetEntry);
      if (targetPort && targetPort === dockedNorm) {
        return "airlock";
      }
      if (stowage && needsOriginPortProcurement(trackedOnly, tracked.key, stowage)) {
        const originPort = inferOriginPortFromTradeQuest(tracked, targetPort);
        if (originPort ? originPort === dockedNorm : targetPort !== dockedNorm) {
          return "airlock";
        }
      }
      if (stowage && resolveOriginPortRestockNeed(trackedOnly, tracked.key, stowage, dockedNorm)) {
        return "airlock";
      }
    }
  }
  if (mining) {
    if (!mining.mineDone) {
      // Docked at a station with empty provisions or propellant after Step 2 refit ->
      // cycle ashore first to restock before undocking for a Ceres landing site.
      if (
        tracked &&
        dockedNorm &&
        !settledPad &&
        stowage &&
        resolveOriginPortRestockNeed(trackedOnly, tracked.key, stowage, dockedNorm)
      ) {
        return "airlock";
      }
      // Docked inside an orbital station berth -> head to Bridge to undock and land at a surface site;
      // once settled on a surface landing pad (or when station-docked is unset) -> head to Vehicle Bay.
      return dockedNorm && !settledPad ? "bridge" : "bay";
    }
    // Post-mine on surface pad: if live stowage is loaded and mined ore has not yet been recovered
    // from the rig hopper into the ship hold, direct the pilot to Vehicle Bay.
    if (stowage && mining.recoverRig) {
      const targetSlug = normalizeGoodSlug(mining.targetOreSlug);
      const oreQty = (stowage.cargoLines ?? []).reduce(
        (sum, c) =>
          normalizeGoodSlug(c.good) === targetSlug || normalizeGoodSlug(c.label) === targetSlug
            ? sum + Math.max(0, c.qty)
            : sum,
        0,
      );
      if (oreQty < 1) {
        return "bay";
      }
    }
    // Mining done & ore stowed (or stowage unknown), not yet docked at turn-in station -> Bridge.
    return "bridge";
  }
  const dest = tracked ? extractActiveDestinationPort(trackedOnly, tracked.key) : null;
  if (dest) {
    return "bridge";
  }
  if (active.length === 0 && nextGuidedOffer) {
    const targetPort = inferStationPortFromRoomEntry(nextGuidedOffer.giverRoomEntry);
    if (dockedNorm && !settledPad && targetPort && targetPort === dockedNorm) {
      return "airlock";
    }
    if (
      dockedNorm &&
      !settledPad &&
      stowage &&
      resolveNextGuidedOfferRestockNeed(nextGuidedOffer, stowage, dockedNorm)
    ) {
      return "airlock";
    }
    return "bridge";
  }
  return null;
}

export function extractActiveSurfaceMiningStatus(
  active: readonly ActiveQuestView[],
  trackedKey: string | null,
): QuestSurfaceMiningStatus | null {
  for (const q of orderedActiveQuests(active, trackedKey)) {
    let hasScan = false;
    let scanDone = false;
    let hasSound = false;
    let soundDone = false;
    let hasMine = false;
    let mineDone = false;
    let oreSlug = "";

    for (const cp of q.checkpoints) {
      const idLow = cp.id.toLowerCase();
      const textLow = `${idLow} ${cp.title.toLowerCase()} ${cp.instructions.toLowerCase()}`;
      const done = cp.checked || cp.liveReady;

      if (idLow.includes("scan") || textLow.includes("surface scan") || textLow.includes("scan go")) {
        hasScan = true;
        scanDone = done;
      } else if (
        idLow.includes("sound") ||
        textLow.includes("sound a detected") ||
        textLow.includes("sound go")
      ) {
        hasSound = true;
        soundDone = done;
      } else if (
        idLow.startsWith("mine_") ||
        textLow.includes("mine at least") ||
        textLow.includes("mine go")
      ) {
        hasMine = true;
        mineDone = done;
        if (textLow.includes("carbon_ore") || textLow.includes("carbon ore")) {
          oreSlug = "carbon_ore";
        } else if (textLow.includes("rare_earths") || textLow.includes("rare earths")) {
          oreSlug = "rare_earths";
        } else if (textLow.includes("volatiles") || textLow.includes("water_ice")) {
          oreSlug = "volatiles";
        } else if (textLow.includes("metals")) {
          oreSlug = "metals";
        }
      }
    }

    if (hasScan || hasSound || hasMine) {
      const targetOreSlug = oreSlug || "carbon_ore";
      const recommendedFamily =
        targetOreSlug === "carbon_ore"
          ? "carbon"
          : targetOreSlug === "rare_earths"
            ? "strategic"
            : targetOreSlug === "metals"
              ? "metals"
              : "volatiles";
      return {
        questTitle: q.title,
        targetOreSlug,
        recommendedFamily,
        hasScanStep: hasScan,
        scanDone,
        hasSoundStep: hasSound,
        soundDone,
        hasMineStep: hasMine,
        mineDone,
        recoverRig: mineDone && !q.canFinishNow && !(q.canCheckNow && q.turnInHere) && Boolean(q.rigOut),
        recoverCommand: recoverRigCommand(q.rigOut),
        nextStepText: q.nextStep,
      };
    }
  }
  return null;
}

function asObj(v: unknown): Record<string, unknown> | null {
  return typeof v === "object" && v !== null && !Array.isArray(v)
    ? (v as Record<string, unknown>)
    : null;
}

function asStr(v: unknown, fallback = ""): string {
  return typeof v === "string" ? v : fallback;
}

function asBool(v: unknown, fallback = false): boolean {
  return typeof v === "boolean" ? v : fallback;
}

function asNum(v: unknown, fallback = 0): number {
  return typeof v === "number" && Number.isFinite(v) ? v : fallback;
}

/** Whether a mark is a quest's. A passenger or a person for hire is marked too, and is no quest. */
export function isQuestMark(mark: NpcQuestMarker): boolean {
  return mark.marker !== "passenger" && mark.marker !== "crew_hire";
}

export function parseQuestMarkers(raw: unknown): NpcQuestMarker[] {
  if (!Array.isArray(raw)) return [];
  const out: NpcQuestMarker[] = [];
  for (const item of raw) {
    const o = asObj(item);
    if (!o) continue;
    const npcId = asStr(o["npc_id"]);
    const npcName = asStr(o["npc_name"]);
    const markerRaw = asStr(o["marker"]);
    if (!npcId || !npcName) continue;
    if (
      markerRaw !== "turn_in" &&
      markerRaw !== "available" &&
      markerRaw !== "in_progress" &&
      markerRaw !== "passenger" &&
      markerRaw !== "crew_hire"
    ) {
      continue;
    }
    const symbol: "!" | "?" | "$" | "#" =
      markerRaw === "available"
        ? "!"
        : markerRaw === "passenger"
          ? "$"
          : markerRaw === "crew_hire"
            ? "#"
            : "?";
    out.push({
      npcId,
      npcName,
      marker: markerRaw,
      symbol,
      questKey: asStr(o["quest_key"]),
      questTitle: asStr(o["title"]),
      category: asStr(o["category"], "service"),
      questCount: Math.max(1, asNum(o["count"], 1)),
      command: asStr(o["command"]),
    });
  }
  return out;
}

const MARKER_PRIORITY: Record<QuestMarkerKind, number> = {
  turn_in: 0,
  available: 1,
  in_progress: 2,
  passenger: 3,
  crew_hire: 4,
};

function isGuidedMarker(m: NpcQuestMarker): boolean {
  return m.category === "guided" || guidedStepNumber(m.questKey) !== null;
}

function compareQuestMarkers(a: NpcQuestMarker, b: NpcQuestMarker): number {
  const prioDiff = MARKER_PRIORITY[a.marker] - MARKER_PRIORITY[b.marker];
  if (prioDiff !== 0) return prioDiff;
  const aGuided = isGuidedMarker(a) ? 0 : 1;
  const bGuided = isGuidedMarker(b) ? 0 : 1;
  if (aGuided !== bGuided) return aGuided - bGuided;
  const aStep = guidedStepNumber(a.questKey) ?? 999;
  const bStep = guidedStepNumber(b.questKey) ?? 999;
  return aStep - bStep;
}

/**
 * Orders and coalesces NPC quest markers in the current room by action urgency:
 * gold turn-in (`?`) -> gold available offer (`!`) -> silver in-progress (`?`),
 * tie-breaking guided tour steps ahead of optional side markers at equal urgency.
 * Duplicate entries for the same NPC are merged into one highest-priority marker
 * with an aggregated `questCount`.
 */
export function sortRoomQuestMarkers(
  markers: readonly NpcQuestMarker[],
): NpcQuestMarker[] {
  if (markers.length === 0) return [];
  const byNpc = new Map<
    string,
    { best: NpcQuestMarker; questKeys: Set<string>; maxCount: number }
  >();
  for (const m of markers) {
    const npcKey = m.npcId || m.npcName.trim().toLowerCase();
    const qKey = m.questKey || `${m.marker}:${m.questTitle}`;
    const existing = byNpc.get(npcKey);
    if (!existing) {
      byNpc.set(npcKey, {
        best: m,
        questKeys: new Set([qKey]),
        maxCount: Math.max(1, m.questCount),
      });
    } else {
      existing.questKeys.add(qKey);
      existing.maxCount = Math.max(existing.maxCount, m.questCount);
      if (compareQuestMarkers(m, existing.best) < 0) {
        existing.best = m;
      }
    }
  }
  return [...byNpc.values()]
    .map(({ best, questKeys, maxCount }) => {
      const count = Math.max(maxCount, questKeys.size);
      return count === best.questCount ? best : { ...best, questCount: count };
    })
    .sort(compareQuestMarkers);
}

function parseCheckpoints(raw: unknown): QuestCheckpointView[] {
  if (!Array.isArray(raw)) return [];
  const out: QuestCheckpointView[] = [];
  for (const item of raw) {
    const o = asObj(item);
    if (!o) continue;
    out.push({
      id: asStr(o["id"]),
      title: asStr(o["title"]),
      instructions: asStr(o["instructions"]),
      roomEntry: asStr(o["room_entry"]),
      roomName: asStr(o["room_name"]),
      checked: asBool(o["checked"]),
      liveReady: asBool(o["live_ready"]),
      detailText: typeof o["detail_text"] === "string" ? o["detail_text"] : null,
    });
  }
  return out;
}

function parseActive(raw: unknown): ActiveQuestView[] {
  if (!Array.isArray(raw)) return [];
  const out: ActiveQuestView[] = [];
  for (const item of raw) {
    const o = asObj(item);
    if (!o) continue;
    const key = asStr(o["key"]);
    if (!key) continue;
    out.push({
      key,
      title: asStr(o["title"], key),
      category: asStr(o["category"], "optional"),
      introduction: asStr(o["introduction"]),
      rewardSummary: asStr(o["reward_summary"]),
      giverId: asStr(o["giver_id"]),
      giverName: asStr(o["giver_name"]),
      turnInId: asStr(o["turn_in_id"]),
      turnInName: asStr(o["turn_in_name"]),
      turnInHere: asBool(o["turn_in_here"]),
      allowRestart: asBool(o["allow_restart"]),
      readyToFinish: asBool(o["ready_to_finish"]),
      nextStep: asStr(o["next_step"]),
      nextInstructions: asStr(o["next_instructions"]),
      nextRoomEntry: asStr(o["next_room_entry"]),
      nextRoomName: asStr(o["next_room_name"]),
      nextObjectiveReady: asBool(o["next_objective_ready"]),
      canCheckNow: asBool(o["can_check_now"]),
      canFinishNow: asBool(o["can_finish_now"]),
      checkCmd: asStr(o["check_cmd"]),
      finishCmd: asStr(o["finish_cmd"]),
      abandonCmd: asStr(o["abandon_cmd"]),
      checkpoints: parseCheckpoints(o["checkpoints"]),
    });
  }
  return out;
}

function parseAvailable(raw: unknown): AvailableQuestView[] {
  if (!Array.isArray(raw)) return [];
  const out: AvailableQuestView[] = [];
  for (const item of raw) {
    const o = asObj(item);
    if (!o) continue;
    const key = asStr(o["key"]);
    if (!key) continue;
    out.push({
      key,
      title: asStr(o["title"], key),
      category: asStr(o["category"], "optional"),
      introduction: asStr(o["introduction"]),
      rewardSummary: asStr(o["reward_summary"]),
      giverId: asStr(o["giver_id"]),
      giverName: asStr(o["giver_name"]),
      turnInId: asStr(o["turn_in_id"]),
      turnInName: asStr(o["turn_in_name"]),
      allowRestart: asBool(o["allow_restart"]),
      acceptCmd: asStr(o["accept_cmd"]),
      declineCmd: asStr(o["decline_cmd"]),
      checkpoints: parseCheckpoints(o["checkpoints"]),
    });
  }
  return out;
}

function parseCompleted(raw: unknown): CompletedQuestView[] {
  if (!Array.isArray(raw)) return [];
  const out: CompletedQuestView[] = [];
  for (const item of raw) {
    const o = asObj(item);
    if (!o) continue;
    const key = asStr(o["key"]);
    if (!key) continue;
    out.push({
      key,
      title: asStr(o["title"], key),
      category: asStr(o["category"], "optional"),
      giverName: asStr(o["giver_name"]),
      turnInName: asStr(o["turn_in_name"]),
      completion: asStr(o["completion"]),
      rewardSummary: asStr(o["reward_summary"]),
      completedAtUtc: asNum(o["completed_at_utc"]),
    });
  }
  return out;
}

function pickDefaultTrackedKey(active: readonly ActiveQuestView[]): string | null {
  if (active.length === 0) return null;
  const guided = active.find((q) => GUIDED_TOUR_KEYS.includes(q.key) || q.category === "guided");
  return (guided ?? active[0])?.key ?? null;
}

export class QuestsStore {
  loaded = $state(false);
  roomId = $state("");
  roomName = $state("");
  active = $state<ActiveQuestView[]>([]);
  available = $state<AvailableQuestView[]>([]);
  completed = $state<CompletedQuestView[]>([]);

  trackedKey = $state<string | null>(null);
  trackerCollapsed = $state(false);
  logOpen = $state(false);
  logTab = $state<"active" | "available" | "completed">("active");
  dialogOpen = $state(false);
  dialogNpcId = $state<string | null>(null);
  dialogQuestKey = $state<string | null>(null);
  pendingAutoFinishKey = $state<string | null>(null);
  pendingAutoChainCommand = $state<string | null>(null);

  /** The room on screen, or null before the first view. */
  #shownRoomId = $state<string | null>(null);
  /** The last `tacsim.marks` frame. The server does not send it again after a look at another room. */
  #marks = $state<{ roomId: string; marks: NpcQuestMarker[] }>({ roomId: "", marks: [] });
  #pendingAutoFinishSteps = 0;
  #pendingChainNpcId: string | null = null;
  #pendingChainCompletedKey: string | null = null;
  #hydrated = false;
  #seenActive = new Set<string>();
  #seenActiveMeta = new Map<string, { title: string; allowRestart: boolean; giverName: string }>();
  #seenCheckpoints = new Set<string>();
  #seenRecoverRig = new Set<string>();
  #seenReady = new Set<string>();
  #seenCompleted = new Set<string>();
  #seenTourAllDone = false;

  get trackedQuest(): ActiveQuestView | null {
    if (this.active.length === 0) return null;
    if (this.trackedKey !== null) {
      const found = this.active.find((q) => q.key === this.trackedKey);
      if (found) return found;
    }
    const defKey = pickDefaultTrackedKey(this.active);
    return (defKey ? this.active.find((q) => q.key === defKey) : null) ?? this.active[0] ?? null;
  }

  get badgeCount(): number {
    return this.active.length + this.available.length;
  }

  /** The marks over the people in the room on screen. */
  get roomMarkers(): NpcQuestMarker[] {
    return this.#shownRoomId === null || this.#shownRoomId === this.#marks.roomId ? this.#marks.marks : [];
  }

  get prioritizedRoomMarkers(): NpcQuestMarker[] {
    return sortRoomQuestMarkers(this.roomMarkers);
  }

  get hasTurnInHere(): boolean {
    return (
      this.active.some((q) => q.canFinishNow) ||
      this.roomMarkers.some((m) => m.marker === "turn_in")
    );
  }

  get hasAvailableHere(): boolean {
    return (
      this.available.length > 0 ||
      this.roomMarkers.some((m) => m.marker === "available")
    );
  }

  get hasOpenOverlay(): boolean {
    return this.dialogOpen || this.logOpen;
  }

  get activeTradeNeed(): QuestTradeNeed | null {
    return extractActiveTradeNeed(this.active, this.trackedKey);
  }

  get activeTradeNeeds(): QuestTradeNeed[] {
    return extractActiveTradeNeeds(this.active, this.trackedKey);
  }

  get activeDestinationPort(): QuestDestinationHint | null {
    return extractActiveDestinationPort(this.active, this.trackedKey);
  }

  get surfaceMiningStatus(): QuestSurfaceMiningStatus | null {
    return extractActiveSurfaceMiningStatus(this.active, this.trackedKey);
  }

  get guidedTourProgress(): GuidedTourProgress | null {
    return computeGuidedTourProgress(this.active, this.available, this.completed);
  }

  get guidedTourRoadmap(): GuidedTourRoadmapStep[] {
    return buildGuidedTourRoadmap(this.active, this.available, this.completed);
  }

  get nextGuidedOffer(): GuidedTourRoadmapStep | null {
    return findNextGuidedOffer(this.active, this.available, this.completed);
  }

  get suggestedAction(): QuestSuggestedAction | null {
    return extractQuestSuggestedAction(this.trackedQuest);
  }

  /** Each rig outside the bay, with its state. */
  #rigsOut = new Map<number, string>();
  #rigOut = $state<number | null>(null);

  /** The command that brings home a rig that is out. One that is parked cannot drive home, so it comes
   * after each that is out. */
  get recoverRigCommand(): string {
    return recoverRigCommand(this.#rigOut);
  }

  /** Reads where a rig is from a `tv.status` frame. The server sends one only when a rig changes, so
   * until then no rig is asked for. */
  observeRigStatus(data: unknown): void {
    const rig = asObj(asObj(data)?.["rig"]);
    const slot = rig?.["slot"];
    if (typeof slot !== "number") return;
    const state = rig?.["state"];
    if (typeof state === "string" && state !== "bay") this.#rigsOut.set(slot, state);
    else this.#rigsOut.delete(slot);
    const all = [...this.#rigsOut.keys()].sort((a, b) => a - b);
    this.#rigOut = all.find((n) => this.#rigsOut.get(n) === "out") ?? all[0] ?? null;
    for (const a of this.active) a.rigOut = this.#rigOut;
  }

  applyFrame(
    data: unknown,
    stowage?: {
      cargoKg: number;
      propellantKg: number;
      provisionsCrewDays: number;
      cargoLines?: ReadonlyArray<{ good: string; label: string; qty: number }>;
    } | null,
  ): QuestMilestone[] {
    const o = asObj(data);
    if (!o) return [];
    const nextActive = parseActive(o["active"]);
    for (const a of nextActive) a.rigOut = this.#rigOut;
    const nextAvailable = parseAvailable(o["available"]);
    const nextCompleted = parseCompleted(o["completed"]);

    const nextActiveKeys = new Set(nextActive.map((a) => a.key).filter(Boolean));
    const nextCompletedKeys = new Set(nextCompleted.map((c) => c.key).filter(Boolean));
    const nextTourAllDone = GUIDED_TOUR_KEYS.every((k) => nextCompletedKeys.has(k));
    const normalizedStowage = stowage
      ? { ...stowage, cargoLines: stowage.cargoLines ?? [] }
      : null;
    const needsRecoveryFor = (a: ActiveQuestView): boolean =>
      Boolean(
        normalizedStowage &&
          formatQuestHoldReadinessSummary(a, normalizedStowage)?.tag === "[RECOVER RIG FIRST]",
      );

    const milestones: QuestMilestone[] = [];
    if (this.#hydrated) {
      const newlyCompletedTour = nextTourAllDone && !this.#seenTourAllDone;
      for (const c of nextCompleted) {
        if (c.key && !this.#seenCompleted.has(c.key)) {
          const isMasteryCompletion = newlyCompletedTour && GUIDED_TOUR_KEYS.includes(c.key);
          const completedIdx = GUIDED_TOUR_KEYS.indexOf(c.key);
          let nextStepHint: string | undefined;
          if (
            !isMasteryCompletion &&
            completedIdx >= 0 &&
            completedIdx + 1 < GUIDED_TOUR_ROADMAP_META.length
          ) {
            const nextMeta = GUIDED_TOUR_ROADMAP_META[completedIdx + 1]!;
            if (!nextCompletedKeys.has(nextMeta.key) && !nextActiveKeys.has(nextMeta.key)) {
              const offeredHere = nextAvailable.some((av) => av.key === nextMeta.key);
              const nextStepNo = completedIdx + 2;
              nextStepHint = offeredHere
                ? `Next (${nextStepNo}/${GUIDED_TOUR_KEYS.length}): Speak with ${nextMeta.giverLabel} here`
                : `Next (${nextStepNo}/${GUIDED_TOUR_KEYS.length}): ${nextMeta.giverLabel} in ${nextMeta.giverRoomName}`;
            }
          }
          milestones.push({
            kind: "completed",
            key: c.key,
            title: c.title,
            ...(completedIdx >= 0 ? { step: completedIdx + 1 } : {}),
            ...(isMasteryCompletion ? { tourAllDone: true } : {}),
            ...(nextStepHint ? { nextStepHint } : {}),
          });
        }
      }
      for (const [prevKey, prevMeta] of this.#seenActiveMeta) {
        if (!nextActiveKeys.has(prevKey) && !nextCompletedKeys.has(prevKey)) {
          const guidedMeta = GUIDED_TOUR_ROADMAP_META.find((m) => m.key === prevKey);
          const abandonedIdx = GUIDED_TOUR_KEYS.indexOf(prevKey);
          const restartHint =
            prevMeta.allowRestart || Boolean(guidedMeta)
              ? guidedMeta
                ? `${guidedMeta.giverLabel} in ${guidedMeta.giverRoomName}`
                : prevMeta.giverName || undefined
              : undefined;
          milestones.push({
            kind: "abandoned",
            key: prevKey,
            title: prevMeta.title,
            ...(abandonedIdx >= 0 ? { step: abandonedIdx + 1 } : {}),
            restartable: prevMeta.allowRestart || Boolean(guidedMeta),
            ...(restartHint ? { restartHint } : {}),
          });
        }
      }
      for (const a of nextActive) {
        if (!a.key) continue;
        const activeIdx = GUIDED_TOUR_KEYS.indexOf(a.key);
        const stepField = activeIdx >= 0 ? { step: activeIdx + 1 } : {};
        const needsRecovery = needsRecoveryFor(a);
        const isReady = (a.readyToFinish || a.canFinishNow) && !needsRecovery;
        if (!this.#seenActive.has(a.key)) {
          milestones.push({ kind: "accepted", key: a.key, title: a.title, ...stepField });
        } else if (needsRecovery && !this.#seenRecoverRig.has(a.key)) {
          milestones.push({
            kind: "recover_rig",
            key: a.key,
            title: a.title,
            ...stepField,
            detail: recoverRigCommand(a.rigOut),
          });
        } else if (isReady && !this.#seenReady.has(a.key)) {
          const turnInHint = a.turnInName
            ? a.nextRoomName
              ? `${a.turnInName} (${a.nextRoomName})`
              : a.turnInName
            : undefined;
          milestones.push({
            kind: "ready",
            key: a.key,
            title: a.title,
            ...stepField,
            ...(turnInHint ? { turnInHint } : {}),
          });
        } else {
          for (const cp of a.checkpoints) {
            if (!cp.id || (!cp.checked && !cp.liveReady)) continue;
            const cpKey = `${a.key}::${cp.id}`;
            if (!this.#seenCheckpoints.has(cpKey)) {
              milestones.push({
                kind: "checkpoint",
                key: a.key,
                title: a.title,
                ...stepField,
                detail: cp.title,
              });
            }
          }
        }
      }
    }

    this.#hydrated = true;
    this.#seenActive = nextActiveKeys;
    this.#seenActiveMeta = new Map(
      nextActive
        .filter((a) => Boolean(a.key))
        .map((a) => [
          a.key,
          { title: a.title, allowRestart: a.allowRestart, giverName: a.giverName },
        ]),
    );
    const nextCheckpoints = new Set<string>();
    for (const a of nextActive) {
      if (!a.key) continue;
      for (const cp of a.checkpoints) {
        if (cp.id && (cp.checked || cp.liveReady)) {
          nextCheckpoints.add(`${a.key}::${cp.id}`);
        }
      }
    }
    this.#seenCheckpoints = nextCheckpoints;
    this.#seenRecoverRig = new Set(
      nextActive.filter((a) => needsRecoveryFor(a)).map((a) => a.key).filter(Boolean),
    );
    this.#seenReady = new Set(
      nextActive
        .filter((a) => (a.readyToFinish || a.canFinishNow) && !needsRecoveryFor(a))
        .map((a) => a.key)
        .filter(Boolean),
    );
    for (const c of nextCompleted) {
      if (c.key) this.#seenCompleted.add(c.key);
    }
    this.#seenTourAllDone = nextTourAllDone;

    this.loaded = true;
    this.roomId = asStr(o["room_id"]);
    this.roomName = asStr(o["room_name"]);
    this.active = nextActive;
    this.available = nextAvailable;
    this.completed = nextCompleted;

    if (this.trackedKey !== null && !this.active.some((q) => q.key === this.trackedKey)) {
      this.trackedKey = pickDefaultTrackedKey(this.active);
    } else if (this.trackedKey === null && this.active.length > 0) {
      this.trackedKey = pickDefaultTrackedKey(this.active);
    }

    // Wave 162: 1-click "Verify & Turn In" auto-chain (+quest/check -> +quest/finish)
    if (this.pendingAutoFinishKey) {
      const chained = this.active.find((a) => a.key === this.pendingAutoFinishKey) ?? null;
      if (!chained || needsRecoveryFor(chained) || this.#pendingAutoFinishSteps <= 0) {
        this.pendingAutoFinishKey = null;
        this.#pendingAutoFinishSteps = 0;
      } else if (chained.canFinishNow && chained.finishCmd) {
        this.#pendingAutoFinishSteps -= 1;
        this.pendingAutoFinishKey = null;
        this.#pendingChainCompletedKey = chained.key;
        if (!this.#pendingChainNpcId) {
          this.#pendingChainNpcId = chained.turnInId || null;
        }
        this.dialogOpen = false;
        this.pendingAutoChainCommand = chained.finishCmd;
      } else if (chained.canCheckNow && chained.checkCmd) {
        this.#pendingAutoFinishSteps -= 1;
        this.pendingAutoChainCommand = chained.checkCmd;
      } else {
        this.pendingAutoFinishKey = null;
        this.#pendingAutoFinishSteps = 0;
      }
    }

    // Wave 162: Same-NPC Next-Step handoff — if turning in a quest immediately unlocked a new
    // offer from the same NPC in this room, reopen the Quest Dialog directly onto that offer!
    if (
      !this.pendingAutoChainCommand &&
      this.#pendingChainNpcId &&
      this.#pendingChainCompletedKey &&
      nextCompletedKeys.has(this.#pendingChainCompletedKey) &&
      !nextActiveKeys.has(this.#pendingChainCompletedKey)
    ) {
      const chainNpc = this.#pendingChainNpcId;
      this.#pendingChainNpcId = null;
      this.#pendingChainCompletedKey = null;
      if (!this.logOpen) {
        const npcOffers = this.available.filter((av) => av.giverId === chainNpc);
        const followUp =
          npcOffers.find(
            (av) => av.category === "guided" || guidedStepNumber(av.key) !== null,
          ) ??
          npcOffers[0] ??
          null;
        if (followUp) {
          this.dialogNpcId = chainNpc;
          this.dialogQuestKey = followUp.key;
          this.dialogOpen = true;
        }
      }
    }

    return milestones;
  }

  /**
   * Re-evaluates Step 3 rig-recovery readiness when live ship stowage updates (e.g. after
   * `+tv/<n> recover go` moves `carbon_ore` into the ship's hold), firing the deferred
   * `"ready"` milestone once mined ore is stowed.
   */
  observeStowage(
    stowage?: {
      cargoKg: number;
      propellantKg: number;
      provisionsCrewDays: number;
      cargoLines?: ReadonlyArray<{ good: string; label: string; qty: number }>;
    } | null,
  ): QuestMilestone[] {
    if (!this.#hydrated || !stowage || this.active.length === 0) return [];
    const normalizedStowage = { ...stowage, cargoLines: stowage.cargoLines ?? [] };
    const milestones: QuestMilestone[] = [];
    for (const a of this.active) {
      if (!a.key) continue;
      const activeIdx = GUIDED_TOUR_KEYS.indexOf(a.key);
      const stepField = activeIdx >= 0 ? { step: activeIdx + 1 } : {};
      const needsRecovery =
        formatQuestHoldReadinessSummary(a, normalizedStowage)?.tag === "[RECOVER RIG FIRST]";
      if (needsRecovery) {
        this.#seenRecoverRig.add(a.key);
      } else {
        this.#seenRecoverRig.delete(a.key);
        if ((a.readyToFinish || a.canFinishNow) && !this.#seenReady.has(a.key)) {
          this.#seenReady.add(a.key);
          const turnInHint = a.turnInName
            ? a.nextRoomName
              ? `${a.turnInName} (${a.nextRoomName})`
              : a.turnInName
            : undefined;
          milestones.push({
            kind: "ready",
            key: a.key,
            title: a.title,
            ...stepField,
            ...(turnInHint ? { turnInHint } : {}),
          });
        }
      }
    }
    return milestones;
  }

  observeRoom(view: RoomView): void {
    this.roomId = view.id;
    this.roomName = view.name;
    this.#shownRoomId = view.id;
  }

  /** A `tacsim.marks` keyframe: everybody who has something for the player in one room. */
  applyMarks(data: unknown): void {
    const o = asObj(data);
    if (!o) return;
    this.#marks = { roomId: asStr(o["room_id"]), marks: parseQuestMarkers(o["marks"]) };
  }

  track(key: string): void {
    this.trackedKey = key;
    this.trackerCollapsed = false;
  }

  cycleTracked(): string | null {
    if (this.active.length === 0) return null;
    if (this.active.length === 1) {
      this.trackedKey = this.active[0]!.key;
      return this.trackedKey;
    }
    const curIdx = this.active.findIndex((q) => q.key === this.trackedKey);
    const nextIdx = curIdx >= 0 ? (curIdx + 1) % this.active.length : 1;
    const next = this.active[nextIdx]!;
    this.trackedKey = next.key;
    this.trackerCollapsed = false;
    return next.key;
  }

  openNpcDialog(npcId: string): void {
    this.logOpen = false;
    this.dialogNpcId = npcId;
    const marker = this.roomMarkers.find((m) => m.npcId === npcId);
    this.dialogQuestKey = marker?.questKey || null;
    this.dialogOpen = true;
  }

  openQuestDialog(questKey: string): void {
    this.logOpen = false;
    this.dialogNpcId = null;
    this.dialogQuestKey = questKey;
    this.dialogOpen = true;
  }

  openLog(tab?: "active" | "available" | "completed"): void {
    this.dialogOpen = false;
    if (tab) {
      this.logTab = tab;
    } else if (this.active.length > 0) {
      this.logTab = "active";
    } else if (this.available.length > 0) {
      this.logTab = "available";
    } else {
      this.logTab = "completed";
    }
    this.logOpen = true;
  }

  armVerifyAndFinish(questKey: string, npcId?: string | null): void {
    this.pendingAutoFinishKey = questKey || null;
    this.#pendingAutoFinishSteps = questKey ? 4 : 0;
    this.#pendingChainNpcId = npcId ?? this.dialogNpcId ?? null;
    this.#pendingChainCompletedKey = null;
    this.pendingAutoChainCommand = null;
  }

  armNextStepChain(completedQuestKey: string, npcId?: string | null): void {
    this.pendingAutoFinishKey = null;
    this.#pendingAutoFinishSteps = 0;
    this.#pendingChainNpcId = npcId ?? this.dialogNpcId ?? null;
    this.#pendingChainCompletedKey = completedQuestKey || null;
  }

  takePendingAutoChainCommand(): string | null {
    const cmd = this.pendingAutoChainCommand;
    this.pendingAutoChainCommand = null;
    return cmd;
  }

  closeModals(preserveChain = false): void {
    this.dialogOpen = false;
    this.logOpen = false;
    if (!preserveChain) {
      this.pendingAutoFinishKey = null;
      this.pendingAutoChainCommand = null;
      this.#pendingAutoFinishSteps = 0;
      this.#pendingChainNpcId = null;
      this.#pendingChainCompletedKey = null;
    }
  }

  reset(): void {
    this.loaded = false;
    this.roomId = "";
    this.roomName = "";
    this.#shownRoomId = null;
    this.#marks = { roomId: "", marks: [] };
    this.active = [];
    this.#rigsOut.clear();
    this.#rigOut = null;
    this.available = [];
    this.completed = [];
    this.trackedKey = null;
    this.dialogOpen = false;
    this.dialogNpcId = null;
    this.dialogQuestKey = null;
    this.logOpen = false;
    this.pendingAutoFinishKey = null;
    this.pendingAutoChainCommand = null;
    this.#pendingAutoFinishSteps = 0;
    this.#pendingChainNpcId = null;
    this.#pendingChainCompletedKey = null;
    this.#hydrated = false;
    this.#seenActive.clear();
    this.#seenActiveMeta.clear();
    this.#seenCheckpoints.clear();
    this.#seenRecoverRig.clear();
    this.#seenReady.clear();
    this.#seenCompleted.clear();
    this.#seenTourAllDone = false;
  }
}
