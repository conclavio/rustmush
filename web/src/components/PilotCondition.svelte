<script lang="ts">
  // The player's own condition in the window of the Co-op (doc 53 unit CL.38b). What the lines say is in `fieldDesk.ts`, and
  // here is what it asks for and what a press does.
  import type { GameApp } from "$lib/game.svelte";
  import { askWhenPast } from "$lib/tacsim/askWhenPast.svelte";
  import { conditionDesk, conditionTimes } from "$lib/tacsim/fieldDesk";
  import { FLEET_FEED } from "$lib/tacsim/jobsDesk";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { nextExpiry } from "$lib/tacsim/tradeFeeds";
  import DeskGroups from "./DeskGroups.svelte";
  import PortSection from "./PortSection.svelte";

  let { app, onCmd, twice }: { app: GameApp; onCmd: (command: string) => void; twice: SecondPress } = $props();

  const SECTION = "crew_status";
  $effect(() => app.portFeeds.show(FLEET_FEED, [SECTION]));
  const status = $derived(app.portFeeds.view(FLEET_FEED, SECTION));
  const refresh = (): void => app.portFeeds.refresh(FLEET_FEED, [SECTION]);
  function send(command: string): void {
    onCmd(command);
    refresh();
  }
  // A captive may ask for extraction after some days, and no hint tells of it.
  askWhenPast(
    () => app.portFeeds,
    FLEET_FEED,
    [SECTION],
    () => true,
    (now, answer) => nextExpiry(conditionTimes(answer![SECTION], answer!), now),
  );
</script>

<button type="button" onclick={refresh}>Refresh Condition</button>
<PortSection view={status} onRefresh={refresh}>
  {#snippet children(section, frame)}
    <DeskGroups groups={conditionDesk(section, frame["now_ic"])} {twice} view={status} {send} held={app.tacsim.batch.out} />
  {/snippet}
</PortSection>

<style>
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
