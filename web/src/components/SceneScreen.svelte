<script lang="ts">
  // The scene screen (interface plan I4): the room band, the scrollback,
  // and the vitals strip (or the textual prompt while no frame exists). The
  // composer and its palette are the shell's, under every screen but the
  // channel screen (16b cut B.1; `Game.svelte`), so this column ends at the
  // vitals strip or the prompt line.
  import type { GameApp } from "$lib/game.svelte";
  import { plainText } from "$lib/render";
  import { PORT_TRADE_FEED } from "$lib/tacsim/trade";

  import RoomBand from "./RoomBand.svelte";
  import QuestTrackerPanel from "./QuestTrackerPanel.svelte";
  import TacsimSceneDeck from "./TacsimSceneDeck.svelte";
  import MapCanvas from "./MapCanvas.svelte";
  import Scrollback from "./Scrollback.svelte";
  import VitalsStrip from "./VitalsStrip.svelte";

  let { app, onCmd }: { app: GameApp; onCmd: (cmd: string) => void } = $props();

  const promptText = $derived(
    app.session.prompt?.text ? plainText(app.session.prompt.text) : "",
  );

  // The room of a port shows its berths, or the pods of the simulator.
  $effect(() => app.portFeeds.show(PORT_TRADE_FEED, app.tacsim.roomSections));
  // The rows that the offers point at.
  $effect(() => app.portFeeds.showAll(app.offers.shown));
</script>

<div class="scene">
  <div class="column">
  <RoomBand {app} {onCmd} />
  <QuestTrackerPanel {app} {onCmd} />
  <TacsimSceneDeck {app} {onCmd} />
  <Scrollback sb={app.scrollback} {onCmd} onLoadOlder={() => app.loadOlderNarrative()} />
  {#if app.offers.buttons.length > 0}
    <div class="chat-offer-bar" role="region" aria-label="actionable chat offers">
      <span class="chat-offer-tag">Offer</span>
      {#each app.offers.buttons as offer (offer.id)}
        {@const { label, names, command, gate } = offer}
        <button
          type="button"
          class="chat-offer-btn"
          disabled={gate.disabled}
          title={gate.reason ?? `${names} (${command})`}
          onclick={() => app.takeOffer(offer)}
        >
          {label}
        </button>
        {#if gate.reason}<span class="chat-offer-reason">{gate.reason}</span>{/if}
      {/each}
      <button
        type="button"
        class="chat-offer-dismiss"
        aria-label="Dismiss chat offers"
        onclick={() => app.offers.dismiss()}
      >
        ×
      </button>
    </div>
  {/if}
  {#if app.map.loaded}
    <MapCanvas {app} />
  {/if}
  </div>
  {#if app.vitals.loaded}
    <VitalsStrip {app} />
  {:else if promptText}
    <div class="prompt">{promptText}</div>
  {/if}
</div>

<style>
  .scene {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
  }

  /* The bridge has more than fits: the column scrolls, and no part of it is pressed flat. */
  .column {
    flex: 1;
    min-height: 0;
    display: flex;
    flex-direction: column;
    overflow-y: auto;
  }

  .column > :global(*) {
    flex-shrink: 0;
  }

  .prompt {
    padding: 0.15rem 0.75rem;
    font-family: var(--font-mono);
    font-size: 0.82rem;
    color: var(--accent);
    border-top: 1px solid var(--border);
    background: var(--bg-panel);
  }

  .chat-offer-bar {
    display: flex;
    flex-wrap: wrap;
    align-items: center;
    gap: 0.4rem;
    padding: 0.3rem 0.75rem;
    border-top: 1px solid var(--border);
    background: color-mix(in srgb, var(--bg-panel) 88%, #10b981 12%);
  }

  .chat-offer-tag {
    font-size: 0.72rem;
    font-weight: 700;
    letter-spacing: 0.05em;
    text-transform: uppercase;
    color: #34d399;
  }

  .chat-offer-btn {
    padding: 0.22rem 0.6rem;
    border: 1px solid color-mix(in srgb, #10b981 65%, transparent);
    border-radius: 4px;
    background: color-mix(in srgb, #065f46 80%, var(--bg-panel));
    color: #ecfdf5;
    font-size: 0.78rem;
    font-weight: 600;
    cursor: pointer;
  }

  .chat-offer-btn:hover {
    filter: brightness(1.12);
  }

  .chat-offer-btn:disabled {
    cursor: default;
    opacity: 0.6;
  }

  .chat-offer-reason {
    font-size: 0.78rem;
    color: var(--fg-muted, var(--fg));
  }

  .chat-offer-dismiss {
    margin-left: auto;
    padding: 0.12rem 0.42rem;
    border: 1px solid var(--border);
    border-radius: 4px;
    background: transparent;
    color: var(--fg-muted, var(--fg));
    font-size: 0.8rem;
    cursor: pointer;
  }
</style>
