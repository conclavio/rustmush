<script lang="ts">
  // What a card says of a departure (doc 53 unit CL.34): the server's verdict for the ship as she is, what the voyage takes
  // with what is short, and why she cannot leave. `$lib/tacsim/passage` has the words.
  import type { DepartureCheck, QuestTradeNeed } from "$lib/stores/quests.svelte";

  let {
    check,
    dest,
    payoutMinor = null,
    restock = null,
    aboard = false,
  }: {
    check: DepartureCheck;
    /** Where to, as the card calls it. */
    dest: string;
    /** What the cargo aboard brings there. */
    payoutMinor?: number | null;
    /** What to buy first, and at which desk. */
    restock?: QuestTradeNeed | null;
    /** The player is aboard, so the desk is ashore. */
    aboard?: boolean;
  } = $props();

  // What is missing comes first, right behind the tag that says so.
  const cargo = $derived(
    check.cargoRequired ? [`${check.cargoOk ? "✓" : "✗"} ${check.cargoLabel} ${check.cargoQty}/${check.cargoTarget}`] : [],
  );
  const line = $derived(
    [
      `${(check.cargoOk ? [check.supplies, ...cargo] : [...cargo, check.supplies]).join(" · ")} → ${dest}`,
      ...(check.passage.time ? [check.passage.time] : []),
      ...(payoutMinor === null ? [] : [`Cargo ~${Math.floor(payoutMinor / 100)}cr`]),
      ...(restock === null
        ? []
        : [aboard ? `Step ashore (+ship/leave) → ${restock.roomName}` : `Restock ${restock.commoditySlug} at ${restock.roomName}`]),
    ].join(" · "),
  );
  const why = $derived([check.passage.reason, check.passage.advice].filter(Boolean).join(" "));
</script>

<strong>{check.tag}</strong>{" "}<span>{line}</span>{#if why}{" "}<span class="why">{why}</span>{/if}{#if check.noRig}{" "}<strong>{check.noRig}</strong>{/if}

<style>
  .why {
    white-space: pre-line;
    opacity: 0.85;
  }
</style>
