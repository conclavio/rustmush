<script lang="ts">
  // The passages of the player's ships, leg by leg, over the filed sailing plan (doc 53 unit CL.53). What the lines say is in
  // `voyageLegs.ts`, and here is when they count down and when they are asked for again.
  import type { GameApp } from "$lib/game.svelte";
  import type { SectionView } from "$lib/stores/portFeeds.svelte";
  import { FLEET_FEED } from "$lib/tacsim/sailingPlan";
  import { secondsSince } from "$lib/tacsim/travelFeeds";
  import { nextLegIn, voyageLegs } from "$lib/tacsim/voyageLegs";

  let {
    app,
    view,
  }: {
    app: GameApp;
    /** `hulls` of `port.fleet`. */
    view: SectionView;
  } = $props();

  let nowMs = $state(Date.now());
  /** One answer. The view of it changes too when it grows old, and then nothing is asked for again. */
  const frame = $derived(view.state === "data" ? view.frame : null);
  const again = $derived(view.state === "data" ? nextLegIn(view.data, view.frame) : null);
  const groups = $derived(view.state === "data" ? voyageLegs(view.data, view.frame, secondsSince(view.frame, nowMs)) : []);

  $effect(() => {
    if (again === null || frame === null) return;
    nowMs = Date.now();
    const ticks = setInterval(() => (nowMs = Date.now()), 1_000);
    // A timer takes no more than 24 days.
    const wait = Math.min(Math.max(0, again - secondsSince(frame, Date.now())) * 1_000, 2 ** 31 - 1);
    const asks = setTimeout(() => app.portFeeds.refresh(FLEET_FEED, ["hulls"]), wait);
    return () => {
      clearInterval(ticks);
      clearTimeout(asks);
    };
  });
</script>

{#each groups as { title, lines }, at (at)}
  <div class="passage" role="group" aria-label={title}>
    <strong>{title}</strong>
    {#each lines as { text, warn }, row (row)}<p class:warn>{text}</p>{/each}
  </div>
{/each}

<style>
  .passage {
    display: grid;
    gap: 4px;
    padding: 8px 10px;
    border: 1px solid rgba(90, 130, 160, 0.35);
    border-radius: 6px;
    background: rgba(12, 22, 34, 0.6);
  }
  p {
    margin: 0;
    font-size: 0.86rem;
    overflow-wrap: anywhere;
  }
  .warn {
    color: #ffdf9e;
  }
</style>
