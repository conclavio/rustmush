<script lang="ts">
  // The salvage claims and the restored hulls for sale on the Jobs & Crew tab (doc 53 unit CL.37). What its lines say is in
  // `jobsDesk.ts`. A contest on a ground of the player's choice, the black box and the hand-over of evidence have no gate,
  // so the server says what they do.
  import type { GameApp } from "$lib/game.svelte";
  import { formatSalvageContestCommand, formatSalvageInspectCommand, formatSalvageReportCommand, type SalvageContestGround } from "$lib/tacsim/economy";
  import { salvageDesk, usedHullsDesk } from "$lib/tacsim/jobsDesk";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { asRow, listOf, OPERATIONS_FEED, said } from "$lib/tacsim/worldFeeds";
  import DeskGroups from "./DeskGroups.svelte";
  import PortSection from "./PortSection.svelte";

  let { app, onCmd, twice }: { app: GameApp; onCmd: (command: string) => void; twice: SecondPress } = $props();

  $effect(() => app.portFeeds.show(OPERATIONS_FEED, ["salvage", "used_hulls"]));
  const salvage = $derived(app.portFeeds.view(OPERATIONS_FEED, "salvage"));
  const hulls = $derived(app.portFeeds.view(OPERATIONS_FEED, "used_hulls"));
  const refresh = (): void => app.portFeeds.refresh(OPERATIONS_FEED, ["salvage", "used_hulls"]);
  function send(command: string): void {
    onCmd(command);
    refresh();
  }

  let chosen = $state("");
  let ground = $state<SalvageContestGround>("recovery");
  let recipient = $state("");
  const claims = $derived(salvage.state === "data" ? (listOf(asRow(salvage.data)["custody"]) ?? []) : []);
  const ids = $derived(claims.map((row) => said(row["hull_id"])));
  const hull = $derived(ids.includes(chosen) ? chosen : (ids[0] ?? ""));
  const contest = $derived(formatSalvageContestCommand(hull, ground, true));
  const report = $derived(formatSalvageReportCommand(hull, recipient, true));
  function press(command: string): void {
    if (twice.press(command)) send(command);
  }
</script>

<section class="salvage" aria-label="salvage claims and restored hulls">
  <div class="row">
    <h3>Salvage Claims &amp; Restored Hulls</h3>
    <button type="button" onclick={refresh}>Refresh Claims</button>
  </div>
  <PortSection view={salvage} onRefresh={refresh}>
    {#snippet children(section, frame)}
      <DeskGroups groups={salvageDesk(section, frame["now_utc"])} {twice} view={salvage} {send} held={app.tacsim.batch.out} />
      {#if hull}
        <div class="row" role="group" aria-label="salvage evidence and contest">
          <select aria-label="salvage claim" bind:value={() => hull, (id) => (chosen = id)}>
            {#each claims as row (said(row["hull_id"]))}
              <option value={said(row["hull_id"])}>{said(row["hull_name"])} ({said(row["hull_id"])})</option>
            {/each}
          </select>
          <button type="button" onclick={() => send(formatSalvageInspectCommand(hull))}>Read Black Box</button>
          <select aria-label="salvage contest ground" bind:value={ground}>
            <option value="recovery">Unlawful Recovery</option>
            <option value="procedure">Defective Procedure</option>
            <option value="right">Prior Right</option>
          </select>
          <button type="button" onclick={() => press(contest)}>{twice.armed(contest) ? "Confirm Contest" : "Contest on This Ground"}</button>
          <input type="text" aria-label="evidence recipient" placeholder="Player" bind:value={recipient} />
          <button type="button" disabled={!report} onclick={() => press(report)}>{twice.armed(report) ? "Confirm Hand-Over" : "Hand Over Evidence"}</button>
        </div>
      {/if}
    {/snippet}
  </PortSection>
  <PortSection view={hulls} onRefresh={refresh}>
    {#snippet children(section)}
      <DeskGroups groups={[usedHullsDesk(section)]} {twice} view={hulls} {send} held={app.tacsim.batch.out} />
    {/snippet}
  </PortSection>
</section>

<style>
  .salvage {
    display: grid;
    gap: 0.4rem;
  }
  .row {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
  }
  h3 {
    margin: 0;
  }
  select,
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
