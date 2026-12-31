<script lang="ts">
  // The Co-op's yard on the Works & Yard tab (doc 53 unit CL.35b). What its lines say is in `refitDesk.ts`, and here is
  // what it asks for and what a press does.
  import type { GameApp } from "$lib/game.svelte";
  import { INDUSTRY_FEED } from "$lib/tacsim/bayDesk";
  import { FLEET_FEED } from "$lib/tacsim/jobsDesk";
  import { refitDesk } from "$lib/tacsim/refitDesk";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { OPERATIONS_FEED } from "$lib/tacsim/worldFeeds";
  import DeskGroups from "./DeskGroups.svelte";
  import PortSection from "./PortSection.svelte";

  let { app, onCmd, twice }: { app: GameApp; onCmd: (command: string) => void; twice: SecondPress } = $props();

  $effect(() => app.portFeeds.show(FLEET_FEED, ["hulls"]));
  $effect(() => app.portFeeds.show(OPERATIONS_FEED, ["rigs"]));
  const hulls = $derived(app.portFeeds.view(FLEET_FEED, "hulls"));
  const refresh = (): void => app.portFeeds.refresh(FLEET_FEED, ["hulls"]);
  function send(command: string): void {
    onCmd(command);
    refresh();
  }

  // Whether the yard takes her goes by her hold, her rigs, her repairs and where the player is. No hint of `hulls` tells of
  // those, so a new answer about one of them asks for her again. The window asks for the hold after each act and each walk.
  const GOES_BY = [["port.trade", "ship"], [INDUSTRY_FEED, "bay"], [OPERATIONS_FEED, "rigs"]] as const;
  let seen: readonly unknown[] = [];
  $effect(() => {
    const now = GOES_BY.map(([feed, section]) => {
      const view = app.portFeeds.view(feed, section);
      return view.state === "data" ? view.data : null;
    });
    const isNew = now.some((data, at) => data !== null && seen[at] != null && data !== seen[at]);
    seen = now.map((data, at) => data ?? seen[at]);
    if (isNew) refresh();
  });
</script>

<div class="line">
  <h3>Co-op Yard</h3>
  <button type="button" onclick={refresh}>Refresh Yard</button>
</div>
<PortSection view={hulls} onRefresh={refresh}>
  {#snippet children(section, frame)}
    <DeskGroups groups={refitDesk(section, frame)} {twice} view={hulls} {send} held={app.tacsim.batch.out} />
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
  button {
    font: inherit;
    color: var(--fg);
    background: var(--bg-raised);
    border: 1px solid var(--border);
    border-radius: 4px;
    padding: 0.15rem 0.5rem;
    cursor: pointer;
  }
</style>
