<script lang="ts">
  // The assets and the unit grants (doc 53 unit CL.54b), from `assets` of `port.finance` and `unit_grants` of `port.fleet`.
  import type { GameApp } from "$lib/game.svelte";
  import type { SectionView } from "$lib/stores/portFeeds.svelte";
  import { askWhenPassed } from "$lib/tacsim/askWhenPassed.svelte";
  import {
    assetCards,
    CHECK_USES,
    checkAccess,
    checkUnits,
    FLEET_FEED,
    GRANT_LANDS_MS,
    grantCards,
    GRANTS_NOTE,
    lendCard,
    lendChoices,
    lendUses,
    NO_ASSETS,
    NO_GRANTS,
    takesReturnOnly,
    type LendForm,
    type LoanDraft,
  } from "$lib/tacsim/assets";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { sentWords } from "$lib/tacsim/sentWords.svelte";
  import type { DeskCard } from "$lib/tacsim/treasury";
  import type { Choices } from "$lib/tacsim/vaults";
  import { FINANCE_FEED, listOf } from "$lib/tacsim/worldFeeds";
  import ChoiceBox from "./ChoiceBox.svelte";
  import PortSection from "./PortSection.svelte";
  import TacsimDeskCards from "./TacsimDeskCards.svelte";

  let {
    app,
    twice,
    onCmd,
    onRead,
  }: {
    app: GameApp;
    twice: SecondPress;
    onCmd: (command: string) => void;
    /** Sends a command whose answer is only read. */
    onRead: (command: string) => void;
  } = $props();

  // Where a thing can be put goes by the vaults and the contracts too.
  const GOES_BY = ["vaults", "contracts"] as const;
  $effect(() => app.portFeeds.show(FINANCE_FEED, ["assets", ...GOES_BY]));
  $effect(() => app.portFeeds.show(FLEET_FEED, ["unit_grants", "hulls"]));
  const assets = $derived(app.portFeeds.view(FINANCE_FEED, "assets"));
  const grants = $derived(app.portFeeds.view(FLEET_FEED, "unit_grants"));
  const hulls = $derived(app.portFeeds.view(FLEET_FEED, "hulls"));
  const askAssets = (): void => app.portFeeds.refresh(FINANCE_FEED, ["assets"]);
  const askGrants = (): void => app.portFeeds.refresh(FLEET_FEED, ["unit_grants"]);

  // No hint of `assets` says that the player came to another room, or that a vault or a contract changed.
  const placeId = $derived(app.roomView?.id);
  $effect(() => {
    void placeId;
    askAssets();
  });
  const isMoved = $derived(
    GOES_BY.some((section) => {
      const view: SectionView = app.portFeeds.view(FINANCE_FEED, section);
      return view.state === "data" && view.old;
    }),
  );
  $effect(() => {
    if (isMoved) askAssets();
  });
  askWhenPassed(() => grants, askGrants);

  const sent = { assets: sentWords(() => assets, () => []), grants: sentWords(() => grants, () => []) };
  function sendAsset(command: string): void {
    onCmd(command);
    app.portFeeds.refresh(FINANCE_FEED, ["assets", "vaults"]);
  }
  function sendGrant(command: string): void {
    onCmd(command);
    askGrants();
    // The grant lands a moment after its command, and nothing tells of it.
    setTimeout(askGrants, GRANT_LANDS_MS);
  }

  let drafts = $state<Record<string, LoanDraft>>({});
  const draftOf = (id: string): LoanDraft => drafts[id] ?? { who: "", purpose: "" };
  let lend = $state<LendForm>({ unit: "", use: "", who: "", delegate: false, returnOnly: false });
  let check = $state({ unit: "", use: "" });
  const units = $derived(checkUnits(assets, hulls, grants));
  /** What is chosen, while the list still has it. */
  const chosen = (choices: Choices, value: string): string => (choices.rows.some((row) => row.value === value) ? value : "");
  const checkCommand = $derived(checkAccess(chosen(units, check.unit), check.use));
</script>

<section class="standing-card treasury-desk" aria-label="assets">
  <div class="standing-head">
    <strong>Assets</strong>
    <button type="button" class="ghost sm" onclick={askAssets}>Refresh Assets</button>
  </div>
  <PortSection view={assets} onRefresh={askAssets}>
    {#snippet children(section, frame)}
      <TacsimDeskCards cards={assetCards(section, frame, drafts)} list={section} empty={NO_ASSETS} {twice} sent={sent.assets} send={sendAsset} more={loan} />
    {/snippet}
  </PortSection>
</section>

<section class="standing-card treasury-desk" aria-label="unit grants">
  <div class="standing-head">
    <strong>Unit Grants</strong>
    <button type="button" class="ghost sm" onclick={askGrants}>Refresh Grants</button>
  </div>
  <p class="muted">{GRANTS_NOTE}</p>
  <div class="act-row" role="group" aria-label="check access">
    <ChoiceBox label="unit to check" choices={units} value={chosen(units, check.unit)} choose={(unit) => (check.unit = unit)} />
    <ChoiceBox label="use to check" choices={CHECK_USES} value={check.use} choose={(use) => (check.use = use)} />
    <button type="button" class="ghost sm" disabled={checkCommand === null} onclick={() => checkCommand && onRead(checkCommand)}>Check Access</button>
  </div>
  <PortSection view={grants} onRefresh={askGrants}>
    {#snippet children(section, frame)}
      {@const offers = lendChoices(grants)}
      {@const unit = chosen(offers, lend.unit)}
      {@const uses = lendUses(grants, unit)}
      <div class="act-row" role="group" aria-label="what to lend">
        <ChoiceBox label="unit to lend" choices={offers} value={unit} choose={(value) => (lend.unit = value)} />
        <ChoiceBox label="use to lend it for" choices={uses} value={chosen(uses, lend.use)} choose={(use) => (lend.use = use)} />
        <input type="text" class="mini-input" aria-label="person who gets it" placeholder="Person #" bind:value={lend.who} />
        <label class="muted"><input type="checkbox" bind:checked={lend.delegate} /> May lend it on</label>
        {#if takesReturnOnly(section, unit)}
          <label class="muted"><input type="checkbox" bind:checked={lend.returnOnly} /> May bring it back after the end</label>
        {/if}
      </div>
      <TacsimDeskCards cards={[lendCard(section, frame, { ...lend, unit })]} {twice} sent={sent.grants} send={sendGrant} />
      <TacsimDeskCards cards={grantCards(section, frame)} list={section} empty={NO_GRANTS} {twice} sent={sent.grants} send={sendGrant} />
    {/snippet}
  </PortSection>
</section>

{#snippet loan(card: DeskCard)}
  {@const row = assets.state === "data" ? listOf(assets.data)?.find((row) => row["object_id"] === card.key) : undefined}
  {#if row?.["can_assign"] === true}
    {@const draft = draftOf(card.key)}
    <input
      type="text"
      class="mini-input"
      aria-label="who has it on loan"
      placeholder="Lend to: #, name or org:name"
      value={draft.who}
      oninput={(ev) => (drafts[card.key] = { ...draft, who: ev.currentTarget.value })}
    />
    <input
      type="text"
      class="mini-input"
      aria-label="what the loan is for"
      placeholder="What for"
      value={draft.purpose}
      oninput={(ev) => (drafts[card.key] = { ...draft, purpose: ev.currentTarget.value })}
    />
  {/if}
{/snippet}
