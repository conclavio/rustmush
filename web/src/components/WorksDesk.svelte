<script lang="ts">
  // The works and the yard on the Works & Yard tab (doc 53 unit CL.36). What its lines say is in `worksDesk.ts`, and here
  // is what it asks for and what a press does.
  import type { GameApp } from "$lib/game.svelte";
  import { INDUSTRY_FEED } from "$lib/tacsim/bayDesk";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { asRow, listOf, said } from "$lib/tacsim/worldFeeds";
  import { EVERY_ORDER, FINISHED, frontsDesk, ofRecipe, ordersDesk, quoteDesk, quotedRow } from "$lib/tacsim/worksDesk";
  import DeskGroups from "./DeskGroups.svelte";
  import PortSection from "./PortSection.svelte";

  let {
    app,
    onCmd,
    onBatch,
    twice,
    quoted,
    organization,
  }: {
    app: GameApp;
    onCmd: (command: string) => void;
    /** Sends several commands one by one. */
    onBatch: (commands: string[]) => void;
    twice: SecondPress;
    /** The recipe that the player asks about, and how many runs of it. */
    quoted: { recipe: string; quantity: number } | null;
    /** Whom an order is for, "" for the player. */
    organization: string;
  } = $props();

  const asks = $derived(quoted === null ? null : ofRecipe(quoted.recipe, quoted.quantity));
  $effect(() => app.portFeeds.show(INDUSTRY_FEED, ["facilities"]));
  $effect(() => app.portFeeds.show(INDUSTRY_FEED, ["orders"], EVERY_ORDER));
  $effect(() => (asks === null ? undefined : app.portFeeds.show(INDUSTRY_FEED, ["recipes"], asks)));
  const facilities = $derived(app.portFeeds.view(INDUSTRY_FEED, "facilities"));
  const orders = $derived(app.portFeeds.view(INDUSTRY_FEED, "orders", EVERY_ORDER));
  const recipe = $derived(asks === null ? null : app.portFeeds.view(INDUSTRY_FEED, "recipes", asks));

  // The fronts, and what an order takes, change without a hint.
  const refresh = (): void => app.portFeeds.refresh(INDUSTRY_FEED, ["facilities", "orders", "recipes"]);
  function send(command: string): void {
    onCmd(command);
    refresh();
  }
  /** The commands that collect every order whose gate is open. */
  function collects(section: unknown): string[] {
    const ready = (listOf(section) ?? []).filter((order) => order["can_collect"] === true && order["at_current_port"] !== false);
    return ready.map((order) => `+${said(order["front"])}/collect ${said(order["id"])}`);
  }
  let finished = $state(false);
</script>

<section class="works" aria-label="works and yard">
  <div class="head">
    <h3>Works &amp; Yard</h3>
    <button type="button" onclick={refresh}>Refresh Works</button>
  </div>
  <PortSection view={facilities} onRefresh={refresh}>
    {#snippet children(section, frame)}
      <DeskGroups groups={[frontsDesk(section, frame)]} {twice} view={facilities} {send} held={app.tacsim.batch.out} />
    {/snippet}
  </PortSection>
  {#if recipe !== null}
    <PortSection view={recipe} onRefresh={refresh}>
      {#snippet children(section)}
        {@const { row, front } = quotedRow(section)}
        {@const fronts = facilities.state === "data" ? asRow(facilities.data) : {}}
        <DeskGroups groups={[quoteDesk(row, front, fronts[front], organization)]} {twice} view={orders} {send} held={app.tacsim.batch.out} />
      {/snippet}
    </PortSection>
  {/if}
  <PortSection view={orders} onRefresh={refresh}>
    {#snippet children(section)}
      {@const groups = ordersDesk(section)}
      {@const ready = collects(section)}
      {#if ready.length > 1}
        <button type="button" disabled={app.tacsim.batch.out} onclick={() => { onBatch(ready); refresh(); }}>Collect All Ready ({ready.length})</button>
      {/if}
      <DeskGroups groups={groups.filter(({ title }) => finished || title !== FINISHED)} {twice} view={orders} {send} held={app.tacsim.batch.out} />
      {#if groups.some(({ title }) => title === FINISHED)}
        <button type="button" onclick={() => (finished = !finished)}>{finished ? "Hide" : "Show"} {FINISHED}</button>
      {/if}
    {/snippet}
  </PortSection>
</section>

<style>
  .works {
    display: grid;
    gap: 0.4rem;
  }
  .head {
    display: flex;
    justify-content: space-between;
    align-items: center;
  }
  h3 {
    margin: 0;
  }
  button {
    font: inherit;
    justify-self: start;
    color: var(--fg);
    background: var(--bg-raised);
    border: 1px solid var(--border);
    border-radius: 4px;
    padding: 0.15rem 0.5rem;
    cursor: pointer;
  }
</style>
