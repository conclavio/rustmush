<script lang="ts">
  // The Co-op's desk (doc 53 unit CL.39): the player's charter and what the Co-op offers, from `port.finance`, and the
  // prospecting license from `port.operations`.
  import type { Snippet } from "svelte";
  import type { GameApp } from "$lib/game.svelte";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { sentWords } from "$lib/tacsim/sentWords.svelte";
  import { charterCard, licenseCard, nextDeskTime, NO_CHARTER, NO_OFFER, offerCard, savedShare } from "$lib/tacsim/treasury";
  import { FINANCE_FEED, OPERATIONS_FEED } from "$lib/tacsim/worldFeeds";
  import PortSection from "./PortSection.svelte";
  import TacsimDeskCards from "./TacsimDeskCards.svelte";

  let {
    app,
    twice,
    onCmd,
    shipName = $bindable(""),
    onRoll,
    forecast,
  }: {
    app: GameApp;
    twice: SecondPress;
    onCmd: (command: string) => void;
    /** The name for a ship that the player signs on with. */
    shipName: string;
    onRoll: () => void;
    /** What the window reckons from the charter. */
    forecast: Snippet;
  } = $props();

  $effect(() => app.portFeeds.show(FINANCE_FEED, ["coop", "coop_offer"]));
  $effect(() => app.portFeeds.show(OPERATIONS_FEED, ["license"]));
  const charter = $derived(app.portFeeds.view(FINANCE_FEED, "coop"));
  const offer = $derived(app.portFeeds.view(FINANCE_FEED, "coop_offer"));
  const license = $derived(app.portFeeds.view(OPERATIONS_FEED, "license"));
  const askCoop = (): void => app.portFeeds.refresh(FINANCE_FEED, ["coop", "coop_offer", "credit"]);
  const askLicense = (): void => app.portFeeds.refresh(OPERATIONS_FEED, ["license"]);
  const coopSent = sentWords(() => offer, () => []);
  const licenseSent = sentWords(() => license, () => []);
  $effect(() => {
    if (license.state !== "data" || license.old) return undefined;
    const next = nextDeskTime(license.data, license.frame);
    if (next === null || next > 86_400) return undefined;
    const timer = setTimeout(askLicense, next * 1_000);
    return () => clearTimeout(timer);
  });
  function sendCoop(command: string): void {
    onCmd(command);
    askCoop();
  }
  function buyLicense(command: string): void {
    onCmd(command);
    askLicense();
  }
</script>

<section class="standing-card" aria-label="your charter">
  <div class="standing-head">
    <strong>Your Charter</strong>
    <button type="button" class="ghost sm" onclick={askCoop}>Refresh Charter</button>
  </div>
  {#if charter.state === "not_here"}
    <p class="muted">{NO_CHARTER}</p>
  {:else}
    <PortSection view={charter} onRefresh={askCoop}>
      {#snippet children(section)}
        {@const saved = savedShare(section)}
        {#if saved !== null}<progress aria-label="saved for the buyout" value={saved} max="1"></progress>{/if}
        <TacsimDeskCards cards={[charterCard(section)]} {twice} sent={coopSent} send={sendCoop} />
      {/snippet}
    </PortSection>
  {/if}
  {@render forecast()}
</section>

<section class="standing-card" aria-label="what the co-op offers">
  {#if offer.state === "not_here"}
    <p class="muted">{NO_OFFER}</p>
  {:else}
    <PortSection view={offer} onRefresh={askCoop}>
      {#snippet children(section)}
        <div class="form-row">
          <input type="text" aria-label="charter hull name" bind:value={shipName} placeholder="A name for the ship" />
          <button type="button" class="ghost" aria-label="roll suggested hull name" onclick={onRoll}>Roll Name</button>
        </div>
        <TacsimDeskCards cards={[offerCard(section, shipName)]} {twice} sent={coopSent} send={sendCoop} />
      {/snippet}
    </PortSection>
  {/if}
</section>

<section class="standing-card" aria-label="prospecting license">
  <PortSection view={license} onRefresh={askLicense}>
    {#snippet children(section)}
      <TacsimDeskCards cards={[licenseCard(section)]} {twice} sent={licenseSent} send={buyLicense} />
    {/snippet}
  </PortSection>
</section>
