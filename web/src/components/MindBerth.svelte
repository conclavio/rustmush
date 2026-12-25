<script lang="ts">
  // The berth for a mind on the Works & Yard tab (doc 53 unit CL.36b). What its lines say is in `mindBerth.ts`, and here is
  // what it asks for and what a press does.
  import type { GameApp } from "$lib/game.svelte";
  import { FLEET_FEED } from "$lib/tacsim/jobsDesk";
  import { mindBerth } from "$lib/tacsim/mindBerth";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import DeskGroups from "./DeskGroups.svelte";
  import PortSection from "./PortSection.svelte";

  let { app, onCmd, twice }: { app: GameApp; onCmd: (command: string) => void; twice: SecondPress } = $props();

  $effect(() => app.portFeeds.show(FLEET_FEED, ["hulls"]));
  const hulls = $derived(app.portFeeds.view(FLEET_FEED, "hulls"));
  // Whether she can take a mind goes by her core, and no hint tells of that.
  const refresh = (): void => app.portFeeds.refresh(FLEET_FEED, ["hulls"]);
  function send(command: string): void {
    onCmd(command);
    refresh();
  }

  let license = $state("");
  let organization = $state("");
</script>

<div class="line">
  <h3>Mind Aboard</h3>
  <button type="button" onclick={refresh}>Refresh Mind</button>
</div>
<PortSection view={hulls} onRefresh={refresh}>
  {#snippet children(section, frame)}
    <DeskGroups groups={mindBerth(section, frame, license, organization)} {twice} view={hulls} {send} held={app.tacsim.batch.out} />
    <div class="line" role="group" aria-label="mind to seal">
      <input type="text" aria-label="mind license number" placeholder="License #" bind:value={license} />
      <input type="text" aria-label="mind license organization" placeholder="Organization (opt)" bind:value={organization} />
    </div>
  {/snippet}
</PortSection>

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
