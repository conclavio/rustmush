<script lang="ts">
  // The fitting shop's counter and the end-user register on the Works & Yard tab (doc 53 unit CL.36). What its lines say
  // is in `coreDesk.ts`, and here is what it asks for, what a press does, and the form for a private offer.
  import type { GameApp } from "$lib/game.svelte";
  import { INDUSTRY_FEED } from "$lib/tacsim/bayDesk";
  import { coreDesk, offerAct, registerDesk } from "$lib/tacsim/coreDesk";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { OPERATIONS_FEED } from "$lib/tacsim/worldFeeds";
  import DeskGroups from "./DeskGroups.svelte";
  import PortSection from "./PortSection.svelte";

  let { app, onCmd, twice }: { app: GameApp; onCmd: (command: string) => void; twice: SecondPress } = $props();

  $effect(() => app.portFeeds.show(INDUSTRY_FEED, ["core_shop"]));
  $effect(() => app.portFeeds.show(OPERATIONS_FEED, ["end_user"]));
  const shop = $derived(app.portFeeds.view(INDUSTRY_FEED, "core_shop"));
  const register = $derived(app.portFeeds.view(OPERATIONS_FEED, "end_user"));
  // Nobody tells of a change in the register, and whether a Class III core can be ordered hangs on it.
  function refresh(): void {
    app.portFeeds.refresh(INDUSTRY_FEED, ["core_shop"]);
    app.portFeeds.refresh(OPERATIONS_FEED, ["end_user"]);
  }
  function send(command: string): void {
    onCmd(command);
    refresh();
  }

  let object = $state("");
  let buyer = $state("");
  let credits = $state("");
</script>

<section aria-label="governed core shop">
  <div class="line">
    <h3>Governed Core Shop</h3>
    <button type="button" onclick={refresh}>Refresh Shop</button>
  </div>
  <PortSection view={register} onRefresh={refresh}>
    {#snippet children(section)}
      <DeskGroups groups={[registerDesk(section)]} {twice} view={register} {send} held={app.tacsim.batch.out} />
    {/snippet}
  </PortSection>
  <PortSection view={shop} onRefresh={refresh}>
    {#snippet children(section, frame)}
      {@const offer = offerAct(section, object, buyer, String(credits ?? ""))}
      <DeskGroups groups={coreDesk(section, frame["now_ic"])} {twice} view={shop} {send} held={app.tacsim.batch.out} />
      <div class="line" role="group" aria-label="private core offer">
        <input type="text" aria-label="core offer target" placeholder="#core, or #ship with hers" bind:value={object} />
        <input type="text" aria-label="core offer buyer" placeholder="Buyer" bind:value={buyer} />
        <input type="text" inputmode="decimal" aria-label="core offer price credits" placeholder="Price (cr)" bind:value={credits} />
      </div>
      <DeskGroups groups={[{ title: "Offer a core to one player", lines: [offer] }]} {twice} view={shop} {send} held={app.tacsim.batch.out} />
    {/snippet}
  </PortSection>
</section>

<style>
  .line {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
  }
  h3 {
    margin: 0;
  }
  input,
  button {
    font: inherit;
    color: var(--fg);
    background: var(--bg-raised);
    border: 1px solid var(--border);
    border-radius: 4px;
    padding: 0.15rem 0.5rem;
  }
  button {
    cursor: pointer;
  }
</style>
