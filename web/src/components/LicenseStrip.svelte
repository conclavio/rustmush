<script lang="ts">
  // The prospecting license beside another desk (doc 53 unit CL.39): whether the player has one, and the button that buys
  // one. The words, the figures and the reason are those of the Co-op's desk.
  import type { GameApp } from "$lib/game.svelte";
  import { askWhenDeskTimePast } from "$lib/tacsim/askWhenPast.svelte";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { deskSent, SENT } from "$lib/tacsim/sentWords.svelte";
  import { licenseCard } from "$lib/tacsim/treasury";
  import { OPERATIONS_FEED } from "$lib/tacsim/worldFeeds";

  let {
    app,
    twice,
    onCmd,
    look = "ghost",
    always = false,
  }: {
    app: GameApp;
    twice: SecondPress;
    onCmd: (command: string) => void;
    look?: string;
    /** Offers one more term also while the license is in force. */
    always?: boolean;
  } = $props();

  $effect(() => app.portFeeds?.show(OPERATIONS_FEED, ["license"]));
  const view = $derived(app.portFeeds?.view(OPERATIONS_FEED, "license") ?? ({ state: "loading" } as const));
  const ask = (): void => app.portFeeds.refresh(OPERATIONS_FEED, ["license"]);
  askWhenDeskTimePast(() => app.portFeeds, OPERATIONS_FEED, "license");
  const card = $derived(view.state === "data" ? licenseCard(view.data) : null);
  const act = $derived(card?.acts[0]);
  const armed = $derived(Boolean(act?.command) && twice.armed(act!.command, act!.names));
  const sent = deskSent(() => app, OPERATIONS_FEED, "license");
  const words = $derived(
    card?.words ?? (view.state === "loading" ? "not read yet" : view.state === "refused" ? view.text : "no answer from the game"),
  );
  function buy(): void {
    if (!act?.command || act.disabled || sent.out || !twice.press(act.command, act.names)) return;
    onCmd(act.command);
    ask();
    sent.send(act.command, () => {});
  }
</script>

<span class="lic {card?.tone ?? 'info'}" role="status" aria-label="prospecting license readiness">License: {words}</span>
{#if view.state === "no_answer" || view.state === "refused"}
  <button type="button" class={look} onclick={ask}>Ask again</button>
{/if}
{#if act?.offered && (always || card?.tone !== "ok")}
  <button type="button" class={look} class:armed disabled={act.disabled || sent.out} title={act.reason ?? act.names} onclick={buy}>
    {sent.out ? SENT : armed ? `Confirm ${act.label}` : act.label}
  </button>
  {#if armed}<span class="lic warn">Press again to send: {act.names}</span>{/if}
  {#if act.disabled && act.reason}<span class="lic">{act.label}: {act.reason}</span>{/if}
{/if}

<style>
  .lic {
    padding: 0.05rem 0.4rem;
    border-radius: 4px;
    font-size: 0.74rem;
  }
  .ok {
    background: rgb(16 74 52 / 78%);
    color: #a7f3d0;
  }
  .warn {
    background: rgb(120 53 15 / 82%);
    color: #fef3c7;
  }
  .bad {
    background: rgb(127 29 29 / 84%);
    color: #fecaca;
  }
  .info {
    background: rgb(15 41 66 / 84%);
    color: #bae6fd;
  }
</style>
