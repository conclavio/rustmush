/**
 * The commands of the lunar relay foundry (`+relaypair`) and of the relief cruiser (`+relayfleet`), which `foundryFeeds.ts`
 * shows, and the one that locks the roster of an operation, whose muster `campaignFeeds.ts` shows.
 */

import { normalizeOperationId } from "./travelSeatsOrders";

export function normalizeWorkOrderHex(raw: string | null | undefined): string | null {
  const m = (raw ?? "").trim().match(/([0-9a-fA-F]{16})/);
  return m && m[1] ? m[1].toLowerCase() : null;
}

function normalizeNumericId(raw: string | null | undefined): string | null {
  const m = (raw ?? "").trim().match(/(\d+)/);
  return m && m[1] ? m[1] : null;
}

export function buildRelayPairStockCommand(): string {
  return "+relaypair/stock";
}

export function buildRelayPairCollectCommand(workOrderHex: string): string | null {
  const hex = normalizeWorkOrderHex(workOrderHex);
  return hex ? `+relaypair/collect wo#${hex}` : null;
}

export function buildRelayPairCargoCommand(load: boolean, halfId: string): string | null {
  const id = normalizeNumericId(halfId);
  if (!id) return null;
  return load ? `+relaypair/load #${id}` : `+relaypair/unload #${id}`;
}

export function buildRelayPairDiscoverCommand(halfId: string): string | null {
  const id = normalizeNumericId(halfId);
  return id ? `+relaypair/discover #${id}` : null;
}

export function buildRelayFleetFundCommand(): string {
  return "+relayfleet/fund";
}

export function buildRelayFleetConsentCommand(): string {
  return "+relayfleet/consent yes";
}

export function buildRelayFleetRemoveCommand(): string {
  return "+relayfleet/remove";
}

export function buildRelayFleetRefitCommand(workOrderHex: string): string | null {
  const hex = normalizeWorkOrderHex(workOrderHex);
  return hex ? `+relayfleet/refit wo#${hex}` : null;
}

export function buildMusterLockCommand(opId: string): string | null {
  const op = normalizeOperationId(opId);
  return op ? `+muster/lock ${op}` : null;
}
