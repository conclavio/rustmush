<script lang="ts">
  // The job board, the player's own jobs, the crew and the passengers on the Jobs & Crew tab (doc 53 unit CL.37). What its
  // lines say is in `jobsDesk.ts`, and here is what it asks for and what a press does.
  import type { GameApp } from "$lib/game.svelte";
  import { boardDesk, boardOf, crewDesk, FLEET_FEED, forHireDesk, isPageTo, JOBS_FEED, passengersDesk, voyagesOf, workDesk } from "$lib/tacsim/jobsDesk";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { asRow, listOf } from "$lib/tacsim/worldFeeds";
  import DeskGroups from "./DeskGroups.svelte";
  import PortSection from "./PortSection.svelte";

  let {
    app,
    onCmd,
    onPage,
    onPlan,
    twice,
    kinds,
    venues,
    wanted,
    kind = $bindable(),
  }: {
    app: GameApp;
    onCmd: (command: string) => void;
    /** Writes the first words of a page in the input line. */
    onPage: (command: string) => void;
    /** Opens the sailing plan for a voyage to this port. */
    onPlan: (venue: string) => void;
    twice: SecondPress;
    /** The kinds of job, "all" for every kind. */
    kinds: readonly { id: string; label: string }[];
    /** The ports whose boards can be read, "" for the one where the player stands. */
    venues: readonly { id: string; label: string }[];
    /** The kind that a quest points to, or null. */
    wanted: string | null;
    kind: string;
  } = $props();

  let venue = $state("");
  let takeable = $state(false);
  const asks = $derived(boardOf(venue, kind === "all" ? "" : kind));
  $effect(() => app.portFeeds.show(JOBS_FEED, ["board"], asks));
  $effect(() => app.portFeeds.show(JOBS_FEED, ["work", "crew_for_hire", "crew"]));
  $effect(() => app.portFeeds.show(FLEET_FEED, ["passengers"]));
  const board = $derived(app.portFeeds.view(JOBS_FEED, "board", asks));
  const work = $derived(app.portFeeds.view(JOBS_FEED, "work"));
  const hands = $derived(app.portFeeds.view(JOBS_FEED, "crew_for_hire"));
  const crew = $derived(app.portFeeds.view(JOBS_FEED, "crew"));
  const passengers = $derived(app.portFeeds.view(FLEET_FEED, "passengers"));

  // The board and the people for hire change without a hint, and a gate can hang on any act.
  function refresh(): void {
    app.portFeeds.refresh(JOBS_FEED, ["board", "work", "crew_for_hire", "crew"]);
    app.portFeeds.refresh(FLEET_FEED, ["passengers"]);
  }
  function send(command: string): void {
    if (isPageTo(command)) return onPage(command);
    onCmd(command);
    refresh();
  }
  const canTake = (section: unknown) => (listOf(section) ?? []).filter((row) => row["can_take"] !== false);
</script>

<section class="jobs" aria-label="jobs and crew">
  <div class="head">
    <h3>Jobs &amp; Crew</h3>
    <button type="button" onclick={refresh}>Refresh Jobs</button>
  </div>
  <div class="row" role="group" aria-label="job board filter">
    {#each kinds as { id, label } (id)}
      <button type="button" class:on={kind === id} aria-pressed={kind === id} onclick={() => (kind = id)}>{wanted === id ? `[Q] ${label}` : label}</button>
    {/each}
    <select aria-label="job board venue" bind:value={venue}>
      {#each venues as { id, label } (id)}
        <option value={id}>Board: {label}</option>
      {/each}
    </select>
    <button type="button" class:on={takeable} aria-pressed={takeable} onclick={() => (takeable = !takeable)}>Takeable Only</button>
  </div>
  <div role="group" aria-label="job board">
    <PortSection view={board} onRefresh={refresh}>
      {#snippet children(section, frame)}
        {@const rows = canTake(section)}
        {#if takeable && rows.length === 0 && (listOf(section) ?? []).length > 0}
          <p>You can take none of these jobs now.</p>
        {:else}
          <DeskGroups
            groups={boardDesk(takeable && listOf(section) ? { ...asRow(section), rows } : section, frame["now_ic"], app.tacsim.selectedDestination)}
            {twice}
            view={board}
            {send}
            held={app.tacsim.batch.out}
          />
        {/if}
      {/snippet}
    </PortSection>
  </div>
  <div role="group" aria-label="your work">
    <h3>Your Work</h3>
    <PortSection view={work} onRefresh={refresh}>
      {#snippet children(section, frame)}
        <DeskGroups groups={workDesk(section, frame["now_ic"])} {twice} view={work} {send} held={app.tacsim.batch.out} />
        <div class="row">
          {#each voyagesOf(section) as voyage (voyage.venue)}
            <button type="button" onclick={() => onPlan(voyage.venue)}>Plan the Voyage to {voyage.name}</button>
          {/each}
        </div>
      {/snippet}
    </PortSection>
  </div>
  <div role="group" aria-label="crew for hire">
    <PortSection view={hands} onRefresh={refresh}>
      {#snippet children(section)}
        <DeskGroups groups={[forHireDesk(section)]} {twice} view={hands} {send} held={app.tacsim.batch.out} />
      {/snippet}
    </PortSection>
  </div>
  <div role="group" aria-label="your crew">
    <h3>Your Crew</h3>
    <PortSection view={crew} onRefresh={refresh}>
      {#snippet children(section)}
        <DeskGroups groups={crewDesk(section)} {twice} view={crew} {send} held={app.tacsim.batch.out} />
      {/snippet}
    </PortSection>
  </div>
  <div role="group" aria-label="your passengers">
    <h3>Your Passengers</h3>
    <PortSection view={passengers} onRefresh={refresh}>
      {#snippet children(section)}
        <DeskGroups groups={passengersDesk(section)} {twice} view={passengers} {send} held={app.tacsim.batch.out} />
      {/snippet}
    </PortSection>
  </div>
</section>

<style>
  .jobs {
    display: grid;
    gap: 0.4rem;
  }
  .head,
  .row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
  }
  .head {
    justify-content: space-between;
  }
  h3 {
    margin: 0;
  }
  select,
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
  .on {
    border-color: var(--accent);
    font-weight: 600;
  }
</style>
