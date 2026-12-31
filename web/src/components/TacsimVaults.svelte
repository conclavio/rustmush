<script lang="ts">
  // The vaults, and the cargo of a lost ship (doc 53 unit CL.54a), from `port.finance`.
  import type { GameApp } from "$lib/game.svelte";
  import { formatInvReservationsCommand, formatInvShowCommand } from "$lib/tacsim/economy";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { deskSent } from "$lib/tacsim/sentWords.svelte";
  import type { DeskCard } from "$lib/tacsim/treasury";
  import { lostCargoCards, NO_LOST_CARGO, NO_VAULTS, VAULT_LISTS, vaultCards } from "$lib/tacsim/vaults";
  import { FINANCE_FEED, listOf } from "$lib/tacsim/worldFeeds";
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

  $effect(() => app.portFeeds.show(FINANCE_FEED, VAULT_LISTS));
  const vaultsView = $derived(app.portFeeds.view(FINANCE_FEED, "vaults"));
  const lotsView = $derived(app.portFeeds.view(FINANCE_FEED, "lots"));
  const vaults = $derived(vaultsView.state === "data" ? vaultsView.data : null);
  const refresh = (): void => app.portFeeds.refresh(FINANCE_FEED, VAULT_LISTS);
  // Where cargo can be brought to, and what stands in the way, goes by where the player stands. No hint says that they
  // came to another room.
  const placeId = $derived(app.roomView?.id);
  $effect(() => {
    void placeId;
    refresh();
  });
  const sent = { vaults: deskSent(() => app, FINANCE_FEED, "vaults"), lots: deskSent(() => app, FINANCE_FEED, "lots") };
  function send(command: string): void {
    onCmd(command);
    refresh();
  }
</script>

<section class="standing-card treasury-desk" aria-label="vaults">
  <div class="standing-head">
    <strong>Vaults</strong>
    <button type="button" class="ghost sm" onclick={refresh}>Refresh Vaults</button>
  </div>
  <PortSection view={vaultsView} onRefresh={refresh}>
    {#snippet children(section)}
      <TacsimDeskCards cards={vaultCards(section)} list={section} empty={NO_VAULTS} {twice} sent={sent.vaults} {send} more={ledger} />
    {/snippet}
  </PortSection>
  <h4>Cargo of a Lost Ship</h4>
  <PortSection view={lotsView} onRefresh={refresh}>
    {#snippet children(section)}
      <TacsimDeskCards cards={lostCargoCards(section, vaults)} list={section} empty={NO_LOST_CARGO} {twice} sent={sent.lots} {send} />
    {/snippet}
  </PortSection>
</section>

{#snippet ledger(card: DeskCard)}
  {@const id = (listOf(vaults) ?? []).find((row) => card.key === `vault ${row["vault_id"]}`)?.["vault_id"]}
  {@const [pool, held] = typeof id === "number" ? [formatInvShowCommand(id), formatInvReservationsCommand(id)] : [null, null]}
  {#if pool && held}
    <button type="button" class="ghost sm" onclick={() => onRead(pool)}>Pool Ledger</button>
    <button type="button" class="ghost sm" onclick={() => onRead(held)}>Reservations</button>
  {/if}
{/snippet}
