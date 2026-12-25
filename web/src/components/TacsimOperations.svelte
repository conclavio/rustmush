<script lang="ts">
  // The declared operations (doc 53 unit CL.55a), from `operations` of `campaign`.
  import type { GameApp } from "$lib/game.svelte";
  import { askWhenDeskTimePast } from "$lib/tacsim/askWhenPast.svelte";
  import { CAMPAIGN_FEED, FLEET_FEED } from "$lib/tacsim/campaignFeeds";
  import {
    changeable,
    changeCard,
    declareCard,
    declaredAs,
    NO_OPERATIONS,
    operationRows,
    takesWords,
    TERM_CHOICES,
    type ChangeForm,
  } from "$lib/tacsim/operationsDesk";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { deskSent, sentWords } from "$lib/tacsim/sentWords.svelte";
  import { FINANCE_FEED } from "$lib/tacsim/worldFeeds";
  import ChoiceBox from "./ChoiceBox.svelte";
  import PortSection from "./PortSection.svelte";
  import TacsimDeskCards from "./TacsimDeskCards.svelte";

  let {
    app,
    twice,
    onCmd,
    onHide,
  }: {
    app: GameApp;
    twice: SecondPress;
    onCmd: (command: string) => void;
    onHide: () => void;
  } = $props();

  // No hint of `operations` says that the money for a bond has come, or that a ship has a captain again.
  $effect(() => app.portFeeds.show(CAMPAIGN_FEED, ["operations"]));
  $effect(() => app.portFeeds.show(FLEET_FEED, ["hulls"]));
  $effect(() => app.portFeeds.show(FINANCE_FEED, ["accounts"]));
  const operations = $derived(app.portFeeds.view(CAMPAIGN_FEED, "operations"));
  const hulls = $derived(app.portFeeds.view(FLEET_FEED, "hulls"));
  const accounts = $derived(app.portFeeds.view(FINANCE_FEED, "accounts"));
  const ask = (): void => app.portFeeds.refresh(CAMPAIGN_FEED, ["operations"]);
  const isMoved = $derived([hulls, accounts].some((view) => view.state === "data" && view.old));
  $effect(() => {
    if (isMoved) ask();
  });
  askWhenDeskTimePast(() => app.portFeeds, CAMPAIGN_FEED, "operations");

  let objective = $state("");
  let form = $state<ChangeForm>({ operation: "", field: "", value: "", unit: "" });
  const mine = $derived(changeable(operations));
  /** What is chosen, while the list still has it. */
  const operation = $derived(mine.rows.some((row) => row.value === form.operation) ? form.operation : "");

  const declaring = sentWords(() => operations, declaredAs);
  const sent = deskSent(() => app, CAMPAIGN_FEED, "operations");
  function send(command: string): void {
    onCmd(command);
    ask();
  }
</script>

<section class="card-section bay-panel" aria-label="declared operations">
  <div class="card-section-head">
    <h3>Declared Operations</h3>
    <div class="act-row">
      <button type="button" class="ghost sm" onclick={ask}>Refresh Operations</button>
      <button type="button" class="ghost sm" onclick={onHide}>Hide</button>
    </div>
  </div>
  <PortSection view={operations} onRefresh={ask}>
    {#snippet children(section, frame)}
      <input type="text" class="mini-input" aria-label="what the operation is for" placeholder="What it is for" bind:value={objective} />
      <TacsimDeskCards cards={[declareCard(frame, objective)]} {twice} sent={declaring} {send} taken={() => (objective = "")} />
      <div class="act-row" role="group" aria-label="what to change">
        <ChoiceBox label="operation to change" choices={mine} value={operation} choose={(value) => (form.operation = value)} />
        <ChoiceBox label="term to set" choices={TERM_CHOICES} value={form.field} choose={(field) => (form = { ...form, field, value: "" })} />
        {#if takesWords(form.field)}
          <input type="text" class="mini-input" aria-label="what the term is to be" placeholder="What it is to be" bind:value={form.value} />
        {/if}
        <input type="text" class="mini-input" aria-label="number of a unit" placeholder="Unit #" bind:value={form.unit} />
      </div>
      <TacsimDeskCards cards={[changeCard(section, { ...form, operation })]} {twice} {sent} {send} />
      <TacsimDeskCards cards={operationRows(section, frame, hulls.state === "data" ? hulls.data : null)} list={section} empty={NO_OPERATIONS} {twice} {sent} {send} />
    {/snippet}
  </PortSection>
</section>

<style>
  .card-section-head,
  .act-row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 6px;
  }
</style>
