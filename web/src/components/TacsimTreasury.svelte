<script lang="ts">
  // The treasury (doc 53 unit CL.39): the accounts, approvals, holds, debts and contracts of `port.finance`, and the two
  // forms that pay and set money aside.
  import type { GameApp } from "$lib/game.svelte";
  import { creditsToMinorInt, formatEconPayCommand, formatHoldPlaceCommand } from "$lib/tacsim/economy";
  import { off, workAct } from "$lib/tacsim/isidisOperation";
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";
  import { sentWords } from "$lib/tacsim/sentWords.svelte";
  import { formatMinorCredits } from "$lib/tacsim/trade";
  import { historyOf, nextDeskTime, payFrom, TREASURY, TREASURY_WORDS, treasuryCards, type DeskCard } from "$lib/tacsim/treasury";
  import { asRow, FINANCE_FEED, listOf } from "$lib/tacsim/worldFeeds";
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

  let from = $state("");
  let to = $state("");
  let credits = $state<number>(100);
  let note = $state("");

  $effect(() => app.portFeeds.show(FINANCE_FEED, TREASURY));
  const viewOf = (list: (typeof TREASURY)[number]) => app.portFeeds.view(FINANCE_FEED, list);
  const accounts = $derived.by(() => {
    const view = viewOf("accounts");
    return view.state === "data" ? view.data : null;
  });
  const refresh = (): void => app.portFeeds.refresh(FINANCE_FEED, TREASURY);
  const sent = {
    accounts: sentWords(() => viewOf("accounts"), () => []),
    approvals: sentWords(() => viewOf("approvals"), () => []),
    holds: sentWords(() => viewOf("holds"), () => []),
    obligations: sentWords(() => viewOf("obligations"), () => []),
    contracts: sentWords(() => viewOf("contracts"), () => []),
  };
  /** An act changes more than its own list: a hold that is released is money on an account. */
  function send(command: string): void {
    onCmd(command);
    refresh();
  }
  // A time on the screen that no hint tells of asks once when it has passed.
  $effect(() => {
    const left = TREASURY.flatMap((list) => {
      const view = viewOf(list);
      return view.state === "data" && !view.old ? (nextDeskTime(view.data, view.frame) ?? []) : [];
    });
    const next = Math.min(...left);
    if (next > 86_400) return undefined;
    const timer = setTimeout(refresh, next * 1_000);
    return () => clearTimeout(timer);
  });

  const amount = $derived(formatMinorCredits(creditsToMinorInt(credits)));
  const noteIsAsset = $derived(/^\s*#?\d+\s*$/.test(note));
  const number = (typed: string): string => `#${typed.trim().replace(/^#/, "")}`;
  /** The two forms, as a row of the desk: each is off until it has what it takes. */
  const composer = $derived.by((): DeskCard => {
    const pay = formatEconPayCommand(from, to, credits, noteIsAsset ? note : null);
    const place = formatHoldPlaceCommand(from, credits, null, null, noteIsAsset ? null : note);
    const gate = payFrom(accounts, from);
    const asset = noteIsAsset ? ` with asset ${number(note)}` : "";
    const why = note.trim() && !noteIsAsset ? ` for "${note.trim()}"` : "";
    return {
      key: "pay",
      title: "Pay, or set money aside",
      lines: [],
      acts: [
        pay === null
          ? off("Pay", "Give an account to pay from, one to pay into, and an amount.")
          : workAct("Pay", gate, pay, `pays ${amount}${asset} from account ${number(from)} into account ${number(to)}`, true),
        place === null
          ? off("Set Aside", "Give an account and an amount.")
          : workAct("Set Aside", gate, place, `sets ${amount} aside on account ${number(from)}${why}`, true),
      ],
    };
  });
</script>

<section class="standing-card treasury-desk" aria-label="treasury">
  <div class="standing-head">
    <strong>Treasury</strong>
    <button type="button" class="ghost sm" onclick={refresh}>Refresh Treasury</button>
  </div>
  <div class="act-row" role="group" aria-label="what to pay">
    <input type="text" class="mini-input" aria-label="account to pay from" bind:value={from} placeholder="From account #" />
    <input type="text" class="mini-input" aria-label="account to pay into" bind:value={to} placeholder="Into account #" />
    <input type="number" class="mini-input num" aria-label="credits to pay" bind:value={credits} min="0.01" step="1" />
    <input type="text" class="mini-input" aria-label="asset number, or what it is set aside for" bind:value={note} placeholder="Asset #, or what for" />
  </div>
  <TacsimDeskCards cards={[composer]} {twice} sent={sent.accounts} {send} />
  {#each TREASURY as list (list)}
    <h4>{TREASURY_WORDS[list][0]}</h4>
    <PortSection view={viewOf(list)} onRefresh={refresh}>
      {#snippet children(section, frame)}
        <TacsimDeskCards
          cards={treasuryCards(list, section, frame, accounts)}
          list={section}
          empty={TREASURY_WORDS[list][1]}
          {twice}
          sent={sent[list]}
          {send}
          more={list === "accounts" ? accountTools : undefined}
        />
      {/snippet}
    </PortSection>
  {/each}
</section>

{#snippet accountTools(card: DeskCard)}
  {@const row = (listOf(accounts) ?? []).find((row) => card.key === `account ${asRow(row)["id"]}`)}
  {@const history = row ? historyOf(row) : null}
  {#if history}
    <button type="button" class="ghost sm" onclick={() => (from = `#${row!["id"]}`)}>Pay From</button>
    <button type="button" class="ghost sm" onclick={() => (to = `#${row!["id"]}`)}>Pay Into</button>
    <button type="button" class="ghost sm" onclick={() => onRead(history)}>History</button>
  {/if}
{/snippet}
