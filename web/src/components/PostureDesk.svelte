<script lang="ts">
  // The posture of the ship and the captives aboard, on the Works & Yard tab (doc 53 unit CL.38b). What the lines say is in
  // `fieldDesk.ts`, and here is what it asks for and what a press does.
  import type { GameApp } from "$lib/game.svelte";
  import { captivesDesk, postureDesk } from "$lib/tacsim/fieldDesk";
  import { FLEET_FEED } from "$lib/tacsim/jobsDesk";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import DeskGroups from "./DeskGroups.svelte";
  import PortSection from "./PortSection.svelte";

  let { app, onCmd, twice }: { app: GameApp; onCmd: (command: string) => void; twice: SecondPress } = $props();

  $effect(() => app.portFeeds.show(FLEET_FEED, ["hulls", "captives"]));
  const hulls = $derived(app.portFeeds.view(FLEET_FEED, "hulls"));
  const captives = $derived(app.portFeeds.view(FLEET_FEED, "captives"));
  export const refresh = (): void => app.portFeeds.refresh(FLEET_FEED, ["hulls", "captives"]);
  function send(command: string): void {
    onCmd(command);
    refresh();
  }

  // Whether the ship takes an order goes by where the player stands, and no hint tells that they came to another place.
  const place = $derived(app.roomView?.id);
  let wasAt: unknown = null;
  $effect(() => {
    if (wasAt !== null && wasAt !== place) refresh();
    wasAt = place ?? null;
  });
  // Where a captive is set down goes by where the ship lies. The hint for that is one of `hulls`.
  let seen: unknown = null;
  $effect(() => {
    const now = hulls.state === "data" ? hulls.frame : null;
    if (now === null) return;
    // One answer can have both.
    const isWithThem = captives.state === "data" && captives.frame === now;
    if (seen !== null && seen !== now && !isWithThem) app.portFeeds.refresh(FLEET_FEED, ["captives"]);
    seen = now;
  });
</script>

<PortSection view={hulls} onRefresh={refresh}>
  {#snippet children(section, frame)}
    <DeskGroups groups={postureDesk(section, frame)} {twice} view={hulls} {send} held={app.tacsim.batch.out} />
  {/snippet}
</PortSection>
<div role="group" aria-label="captives aboard">
  <PortSection view={captives} onRefresh={refresh}>
    {#snippet children(section, frame)}
      <DeskGroups groups={captivesDesk(section, frame["now_ic"])} {twice} view={captives} {send} held={app.tacsim.batch.out} />
    {/snippet}
  </PortSection>
</div>
