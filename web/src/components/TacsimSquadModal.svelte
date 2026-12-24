<script lang="ts">
  // The Squad window. The relay board, the orders and reports and the receipts of private sales come from
  // `port.network`, and the notes from `port.operations` (doc 53 unit CL.40). The other desks still read
  // printed text. A hull's black box (+hull/box) and the relay
  // receipts are only read, so the server's words show below the window.

  import { untrack } from "svelte";
  import PortSection from "./PortSection.svelte";
  import SecondPressLine from "./SecondPressLine.svelte";
  import type { GameApp } from "$lib/game.svelte";
  import type { Shown } from "$lib/stores/portFeeds.svelte";
  import { secondPress } from "$lib/tacsim/secondPress.svelte";
  import { sentWords, wordsOf } from "$lib/tacsim/sentWords.svelte";
  import {
    buildBlackBoxCommand,
    buildLawReportCommand,
    buildNoteDeleteCommand,
    buildNoteWriteCommand,
    buildPartyAcceptCommand,
    buildPartyCreateCommand,
    buildPartyDeclineCommand,
    buildPartyDisbandCommand,
    buildPartyInviteCommand,
    buildPartyKickCommand,
    buildPartyLeaveCommand,
    buildPartyRoleCommand,
    buildPartyUninviteCommand,
  } from "$lib/tacsim/squadAndLog";
  import {
    buildGuestAddCommand,
    buildGuestRemoveCommand,
    buildHomeLeaveCommand,
    buildReleaseFocusCommand,
    buildStationCommand,
  } from "$lib/tacsim/quartersAndRelay";
  import {
    buildInterceptCommand,
    buildInterceptReleaseCommand,
    buildOrderAckCommand,
    buildOrderIssueCommand,
    buildSeatAcceptCommand,
    buildSeatActivateCommand,
    buildSeatDeclineCommand,
    buildSeatLeaveCommand,
    buildStakeoutEndCommand,
    buildStakeoutStartCommand,
    buildTravelCancelCommand,
    buildTravelDepartCommand,
  } from "$lib/tacsim/travelSeatsOrders";
  import {
    buildMusterCommand,
    buildRelayFleetConsentCommand,
    buildRelayFleetFundCommand,
    buildRelayFleetRefitCommand,
    buildRelayFleetRemoveCommand,
    buildRelayPairCargoCommand,
    buildRelayPairCollectCommand,
    buildRelayPairDiscoverCommand,
    buildRelayPairStockCommand,
  } from "$lib/tacsim/relayFoundryAndMuster";
  import {
    buildFieldFireContactCommand,
    buildFieldMarkContactCommand,
    buildFieldMarkPartyCommand,
    buildFieldVoidCommand,
    buildTvBayCommand,
    buildTvBoardCommand,
    buildTvLeaseCommand,
    buildTvPlanClearCommand,
    buildTvPostureCommand,
    buildTvQuietCommand,
    buildTvReturnCommand,
  } from "$lib/tacsim/fieldAndRigs";
  import {
    cutLine,
    emptyLine,
    envelopeCards,
    EVERY_ENVELOPE,
    NETWORK_FEED,
    noteCards,
    OPERATIONS_FEED,
    relayCards,
    relayPairs,
    saleCards,
    savedNote,
    sentOrders,
    speaksForLine,
    tariffLine,
    type NoteCard,
    type SaleCard,
  } from "$lib/tacsim/worldFeeds";

  let {
    app,
    onCmd,
    onClose,
  }: {
    app: GameApp;
    onCmd: (cmd: string) => void;
    onClose: () => void;
  } = $props();

  type SquadTab =
    | "party"
    | "quarters"
    | "billets"
    | "relay"
    | "travel"
    | "command"
    | "field"
    | "blackbox"
    | "law"
    | "notes";
  // An open void offer lasts seconds, so the desk opens on the tab that takes it.
  let activeTab = $state<SquadTab>(untrack(() => app.tacsim.fieldAndRigs.friendlyFireVoidPending) ? "field" : "party");

  const FIELD_BEARINGS = ["n", "ne", "e", "se", "s", "sw", "w", "nw"] as const;
  const FIELD_BANDS = ["", "close", "near", "far", "distant"] as const;
  const FIELD_PARTY_LETTERS = ["A", "B", "C", "D", "E", "F"] as const;

  let fieldBearing = $state<string>("n");
  let fieldBand = $state<string>("");
  let fieldPartyLetter = $state<string>("B");

  let newPartyName = $state("");
  let inviteDraft = $state("");
  let roleMemberDraft = $state("");
  let roleLabelDraft = $state("");
  let noteCatDraft = $state("");
  let noteBodyDraft = $state("");
  let guestDraft = $state("");
  let interceptDraft = $state("");
  let orderRecipientDraft = $state("");
  let orderBodyDraft = $state("");
  let relayCargoDraft = $state("");
  let relayRefitWoDraft = $state("");
  let musterOpDraft = $state("");
  const twice = secondPress(() => app);
  let actionHint = $state("");

  const squad = $derived(app.tacsim.squadAndLog);
  const qr = $derived(app.tacsim.quartersAndRelay);
  const tso = $derived(app.tacsim.travelSeatsOrders);
  const rfm = $derived(app.tacsim.relayFoundryAndMuster);
  const fr = $derived(app.tacsim.fieldAndRigs);

  /** What a tab reads from the feeds. Its other desks still ask with a command. */
  const TAB_SECTIONS: Partial<Record<SquadTab, readonly Shown[]>> = {
    relay: [[NETWORK_FEED, ["relays"]]],
    command: [[NETWORK_FEED, ["envelopes"], EVERY_ENVELOPE]],
    law: [[NETWORK_FEED, ["law_receipts"]]],
    notes: [[OPERATIONS_FEED, ["notes"]]],
  };
  $effect(() => app.portFeeds.showAll(TAB_SECTIONS[activeTab] ?? []));
  const refreshFeeds = (): void => app.portFeeds.refreshAll(TAB_SECTIONS[activeTab] ?? []);
  const relayView = $derived(app.portFeeds.view(NETWORK_FEED, "relays"));
  const relayCount = $derived(relayView.state === "data" ? relayCards(relayView.data).length : 0);
  const envelopeView = $derived(app.portFeeds.view(NETWORK_FEED, "envelopes", EVERY_ENVELOPE));
  const envelopes = $derived(
    envelopeView.state === "data" ? envelopeCards(envelopeView.data, envelopeView.frame) : [],
  );
  const pendingAckCount = $derived(envelopes.filter((e) => e.acknowledge?.disabled === false).length);
  const standingCount = $derived(envelopes.filter((e) => e.standing).length);
  const salesView = $derived(app.portFeeds.view(NETWORK_FEED, "law_receipts"));
  const sales = $derived(salesView.state === "data" ? saleCards(salesView.data, salesView.frame) : []);
  const notesView = $derived(app.portFeeds.view(OPERATIONS_FEED, "notes"));
  const notes = $derived(notesView.state === "data" ? noteCards(notesView.data) : []);
  // A sale is reported at its own port, and no hint says that the player came to it.
  const placeId = $derived(app.roomView?.id);
  $effect(() => {
    void placeId;
    if (activeTab === "law") app.portFeeds.refresh(NETWORK_FEED, ["law_receipts"]);
  });

  const hullId = $derived(app.tacsim.trade.hullId ?? "");
  const hullName = $derived(app.tacsim.trade.hullName ?? app.tacsim.ambient.hullName ?? "Active Hull");

  /** Asks for something that is only read. The answer shows below the window, as it came. */
  function read(cmd: string | null): void {
    if (!cmd) return;
    twice.disarm();
    app.tacsim.logRead(cmd);
    onCmd(cmd);
  }

  function refreshCurrentTab(tab: SquadTab, force = false): void {
    if (force) app.portFeeds.refreshAll(TAB_SECTIONS[tab] ?? []);
    if (tab === "quarters" || tab === "billets" || tab === "relay") {
      app.tacsim.refreshQuartersAndRelay(tab, force);
    } else if (tab === "travel" || tab === "command") {
      app.tacsim.refreshTravelSeatsOrders(tab, force);
    } else if (tab === "field") {
      app.tacsim.refreshFieldAndRigs(force);
    } else if (tab === "party") {
      app.tacsim.refreshSquadAndLog(force);
    }
  }

  function handleInterceptSubmit(ev: SubmitEvent): void {
    ev.preventDefault();
    const cmd = buildInterceptCommand(interceptDraft);
    if (!cmd) {
      actionHint = "Enter a traveler or standing vehicle name to intercept.";
      return;
    }
    interceptDraft = "";
    runAndRefresh(cmd, "travel", "");
  }

  function handleIssueOrder(ev: SubmitEvent): void {
    ev.preventDefault();
    const body = orderBodyDraft;
    const cmd = buildOrderIssueCommand(orderRecipientDraft, body);
    if (order.out) return;
    if (!cmd) {
      actionHint = "Enter both a recipient and an order instruction.";
      return;
    }
    act(cmd, NETWORK_FEED, "envelopes");
    order.send(wordsOf(cmd), () => {
      if (orderBodyDraft === body) orderBodyDraft = "";
    });
  }
  // The recipient is typed by hand, so a refusal is likely.
  const order = sentWords(() => envelopeView, sentOrders);

  /** Sends the player's own act, and asks again for what it changes. */
  function act(cmd: string | null, feed: string, section: string): void {
    if (!cmd) return;
    actionHint = "";
    onCmd(cmd);
    app.portFeeds.refresh(feed, [section]);
  }

  function fileReport(sale: SaleCard): void {
    const cmd = buildLawReportCommand(sale.id);
    if (cmd && twice.press(cmd, sale.names)) act(cmd, NETWORK_FEED, "law_receipts");
  }

  function handleInspectMuster(ev: SubmitEvent): void {
    ev.preventDefault();
    const cmd = buildMusterCommand(musterOpDraft, false);
    if (!cmd) {
      actionHint = "Enter a valid operation id (e.g. op12).";
      return;
    }
    actionHint = "";
    app.tacsim.inspectOperationMuster(musterOpDraft);
  }

  /** The desk's two-press buttons: what each sends, and what it names. */
  const LOCK_NAMES = "locks the operation's roster for good";
  const LEAVE_PARTY_NAMES = "leaves the party";
  const DISBAND_NAMES = "disbands the party for good";
  const RELAY_STOCK_NAMES = "the foundry issues its starting blanks once";
  const RELAY_FUND_NAMES = "pledges six payments of 10,000cr from the Fleet treasury, the first one now";
  const fieldFireCmd = $derived(buildFieldFireContactCommand(fieldBearing, fieldBand || null));
  const fieldRow = $derived(`bearing ${fieldBearing.toUpperCase()}${fieldBand ? `, ${fieldBand} band` : ", any band"}`);
  const fieldFireNames = $derived(`opens fire on ${fieldRow}; it can cost faction standing`);
  const fieldMarkCmd = $derived(buildFieldMarkContactCommand(fieldBearing, fieldBand || null));
  const fieldMarkNames = $derived(`opens a field and marks the contact hostile: ${fieldRow}`);
  // Inside a field the server refuses the fire, and reads N, E, S and W as parties.
  const IN_FIELD = "This opens a field, and you are in one: mark a party below, and fire from your cockpit.";
  // Outside a field the server reads E as east, and a hostile mark there opens a field.
  const NO_FIELD = "This marks a party of the field you are in, and you are in none.";

  function runTwice(cmd: string | null, names: string, scope: SquadTab, errMsg: string): void {
    if (cmd && !twice.press(cmd, names)) {
      actionHint = "";
      return;
    }
    runAndRefresh(cmd, scope, errMsg);
  }

  function selectTab(tab: SquadTab): void {
    activeTab = tab;
    actionHint = "";
    twice.disarm();
    refreshCurrentTab(tab, false);
  }

  function handleFieldOpenFire(): void {
    actionHint = "";
    if (!fieldFireCmd || !twice.press(fieldFireCmd, fieldFireNames)) return;
    // Review B-162: Never follow `+field/fire` with an automatic `+field`/`+tv` refresh;
    // the server pushes `FIELD_OPENED`/`VOID_OFFERED` unsolicited and expires a friendly-fire
    // void offer on the very next command.
    onCmd(fieldFireCmd);
  }

  function runAndRefresh(cmd: string | null, scope: SquadTab, errMsg: string): void {
    if (!cmd) {
      actionHint = errMsg;
      return;
    }
    actionHint = "";
    onCmd(cmd);
    setTimeout(() => refreshCurrentTab(scope, true), 350);
  }

  function handleAddGuest(tenancyId: string): void {
    const cmd = buildGuestAddCommand(guestDraft, tenancyId);
    if (!cmd) {
      actionHint = "Enter a valid character name or dbref to invite into your quarters.";
      return;
    }
    guestDraft = "";
    runAndRefresh(cmd, "quarters", "");
  }

  function handleCreateParty(ev: SubmitEvent): void {
    ev.preventDefault();
    const cmd = buildPartyCreateCommand(newPartyName);
    if (!cmd) {
      actionHint = "Enter a short party name using letters, numbers, or spaces.";
      return;
    }
    newPartyName = "";
    runAndRefresh(cmd, "party", "");
  }

  function handleInvite(partyId: string): void {
    const cmd = buildPartyInviteCommand(inviteDraft, partyId);
    if (!cmd) {
      actionHint = "Enter a valid pilot name or dbref to invite.";
      return;
    }
    inviteDraft = "";
    runAndRefresh(cmd, "party", "");
  }

  function handleSetRole(partyId: string): void {
    const cmd = buildPartyRoleCommand(roleMemberDraft, roleLabelDraft, partyId);
    if (!cmd) {
      actionHint = "Enter a member name and a simple role label.";
      return;
    }
    roleMemberDraft = "";
    roleLabelDraft = "";
    runAndRefresh(cmd, "party", "");
  }

  function handleSaveNote(ev: SubmitEvent): void {
    ev.preventDefault();
    const [category, body] = [noteCatDraft, noteBodyDraft];
    const cmd = buildNoteWriteCommand(category, body);
    if (saving.out) return;
    if (!cmd) {
      actionHint = "Enter a category of letters, digits, '-', '_' and '.', and the text of the note.";
      return;
    }
    act(cmd, OPERATIONS_FEED, "notes");
    saving.send(cmd.slice("+note me/".length), () => {
      if (noteCatDraft !== category || noteBodyDraft !== body) return;
      noteCatDraft = "";
      noteBodyDraft = "";
    });
  }
  // The server can refuse a note that is too long, or one more than it keeps.
  const saving = sentWords(() => notesView, savedNote, true);

  function editNote(note: NoteCard): void {
    noteCatDraft = note.category;
    // The box is one line, and takes the line breaks out without a space.
    noteBodyDraft = note.text.replace(/[\r\n]+/g, " ");
    actionHint = "";
  }

  const eraseNames = (note: NoteCard): string => `deletes your note ${note.category} for good`;

  function eraseNote(note: NoteCard): void {
    const cmd = buildNoteDeleteCommand(note.category);
    if (cmd && twice.press(cmd, eraseNames(note))) act(cmd, OPERATIONS_FEED, "notes");
  }
</script>

{#snippet cut(list: unknown)}
  {#if cutLine(list)}<div class="sq-sub">{cutLine(list)}</div>{/if}
{/snippet}

<div class="sq-shell" role="dialog" aria-modal="true" aria-label="Squad and Captain's Log Desk">
  <header class="sq-header">
    <div>
      <div class="sq-eyebrow">Operations, Quarters, Relay &amp; Flight Records</div>
      <h2 class="sq-title">Squad, Quarters &amp; Captain's Log</h2>
    </div>
    <div class="sq-header-actions">
      <button
        type="button"
        class="sq-btn"
        disabled={activeTab === "blackbox"}
        onclick={() => {
          twice.disarm();
          refreshCurrentTab(activeTab, true);
        }}
      >
        Refresh
      </button>
      <button type="button" class="sq-btn close" onclick={onClose}>Close</button>
    </div>
  </header>

  <nav class="sq-tabs" aria-label="Squad and Log sections">
    <button
      type="button"
      class="sq-tab"
      class:active={activeTab === "party"}
      onclick={() => selectTab("party")}
    >
      Party &amp; Squadron
      {#if squad.invitations.length > 0}
        <span class="sq-pill alert">{squad.invitations.length} inv</span>
      {:else if squad.parties.length > 0}
        <span class="sq-pill">{squad.parties.length}</span>
      {/if}
    </button>
    <button
      type="button"
      class="sq-tab"
      class:active={activeTab === "quarters"}
      onclick={() => selectTab("quarters")}
    >
      Quarters
      {#if qr.tenancies.length > 0}
        <span class="sq-pill">{qr.tenancies.length}</span>
      {/if}
    </button>
    <button
      type="button"
      class="sq-tab"
      class:active={activeTab === "billets"}
      onclick={() => selectTab("billets")}
    >
      Billets
      {#if qr.billets.length > 0}
        <span class="sq-pill">{qr.billets.length}</span>
      {/if}
    </button>
    <button
      type="button"
      class="sq-tab"
      class:active={activeTab === "relay"}
      onclick={() => selectTab("relay")}
    >
      Relay Net
      {#if relayCount > 0}
        <span class="sq-pill">{relayCount}</span>
      {/if}
    </button>
    <button
      type="button"
      class="sq-tab"
      class:active={activeTab === "travel"}
      onclick={() => selectTab("travel")}
    >
      Travel &amp; Watch
      {#if tso.isTraveling || tso.activeWatchCheckpoint}
        <span class="sq-pill warn">Active</span>
      {:else if tso.routes.length > 0}
        <span class="sq-pill">{tso.routes.length}</span>
      {/if}
    </button>
    <button
      type="button"
      class="sq-tab"
      class:active={activeTab === "command"}
      onclick={() => selectTab("command")}
    >
      Seats &amp; Orders
      {#if pendingAckCount > 0}
        <span class="sq-pill alert">{pendingAckCount} ack</span>
      {:else if tso.activeSeatId}
        <span class="sq-pill warn">Seat</span>
      {:else if tso.seats.length > 0 || standingCount > 0}
        <span class="sq-pill">{tso.seats.length + standingCount}</span>
      {/if}
    </button>
    <button
      type="button"
      class="sq-tab"
      class:active={activeTab === "field"}
      onclick={() => selectTab("field")}
    >
      Field &amp; Rigs
      {#if fr.friendlyFireVoidPending}
        <span class="sq-pill alert">Void FF</span>
      {:else if fr.inField}
        <span class="sq-pill warn">Field</span>
      {:else if fr.rigs.some((r) => !r.isEmpty)}
        <span class="sq-pill">{fr.rigs.filter((r) => !r.isEmpty).length}</span>
      {/if}
    </button>
    <button
      type="button"
      class="sq-tab"
      class:active={activeTab === "blackbox"}
      onclick={() => selectTab("blackbox")}
    >
      Hull Black Box
    </button>
    <button
      type="button"
      class="sq-tab"
      class:active={activeTab === "law"}
      onclick={() => selectTab("law")}
    >
      Customs &amp; Law
      {#if sales.length > 0}
        <span class="sq-pill warn">{sales.length}</span>
      {/if}
    </button>
    <button
      type="button"
      class="sq-tab"
      class:active={activeTab === "notes"}
      onclick={() => selectTab("notes")}
    >
      Captain's Notes
      {#if notes.length > 0}
        <span class="sq-pill">{notes.length}</span>
      {/if}
    </button>
  </nav>

  {#if actionHint}
    <div class="sq-hint">{actionHint}</div>
  {/if}
  <SecondPressLine {twice} />

  <div class="sq-body">
    {#if activeTab === "party"}
      <form class="sq-create-bar" onsubmit={handleCreateParty}>
        <input
          type="text"
          class="sq-input"
          aria-label="New party or squadron name"
          placeholder="Form a new party or convoy (e.g. Stickney Escort)..."
          bind:value={newPartyName}
          maxlength="48"
        />
        <button type="submit" class="sq-btn accent">Form Party</button>
      </form>

      {#if squad.invitations.length > 0}
        <section class="sq-section">
          <div class="sq-section-title">Pending Invitations</div>
          <div class="sq-list">
            {#each squad.invitations as inv (inv.partyId)}
              <div class="sq-card invite">
                <div class="sq-card-row">
                  <div>
                    <div class="sq-card-name">#{inv.partyId} {inv.partyName}</div>
                    <div class="sq-sub">Invited by {inv.fromLeader}</div>
                  </div>
                  <div class="sq-actions">
                    <button
                      type="button"
                      class="sq-btn accent"
                      onclick={() =>
                        runAndRefresh(buildPartyAcceptCommand(inv.partyId), "party", "Invalid party id.")}
                    >
                      Accept
                    </button>
                    <button
                      type="button"
                      class="sq-btn danger"
                      onclick={() =>
                        runAndRefresh(buildPartyDeclineCommand(inv.partyId), "party", "Invalid party id.")}
                    >
                      Decline
                    </button>
                  </div>
                </div>
              </div>
            {/each}
          </div>
        </section>
      {/if}

      <section class="sq-section">
        <div class="sq-section-title">Active Parties</div>
        {#if squad.parties.length === 0}
          <div class="sq-empty">
            {squad.partyNotice || "You are not currently in any party. Form one above or wait for an invitation."}
          </div>
        {:else}
          <div class="sq-list">
            {#each squad.parties as party (party.id)}
              <div class="sq-card" class:locked={party.isLocked}>
                <div class="sq-card-row">
                  <div>
                    <div class="sq-card-name">
                      #{party.id} {party.name}
                      <span class="sq-badge" class:warn={party.isLocked}>{party.status}</span>
                    </div>
                    <div class="sq-sub">Leader: {party.leader}</div>
                  </div>
                  {#if !party.isLocked}
                    <div class="sq-actions">
                      <button
                        type="button"
                        class="sq-btn"
                        class:danger={twice.armed(buildPartyLeaveCommand(party.id), LEAVE_PARTY_NAMES)}
                        onclick={() => runTwice(buildPartyLeaveCommand(party.id), LEAVE_PARTY_NAMES, "party", "Could not leave party.")}
                      >
                        {twice.armed(buildPartyLeaveCommand(party.id), LEAVE_PARTY_NAMES) ? "Confirm Leave" : "Leave"}
                      </button>
                      <button
                        type="button"
                        class="sq-btn danger"
                        onclick={() => runTwice(buildPartyDisbandCommand(party.id), DISBAND_NAMES, "party", "Could not disband party.")}
                      >
                        {twice.armed(buildPartyDisbandCommand(party.id), DISBAND_NAMES) ? "Confirm Disband" : "Disband"}
                      </button>
                    </div>
                  {/if}
                </div>

                <div class="sq-chip-row">
                  {#each party.members as mem (mem.name)}
                    <div class="sq-chip">
                      <span>{mem.name}</span>
                      {#if mem.role}
                        <span class="sq-role">{mem.role}</span>
                      {/if}
                      {#if !party.isLocked && mem.name.toLowerCase() !== party.leader.toLowerCase()}
                        {@const kick = buildPartyKickCommand(mem.name, party.id)}
                        {@const kickNames = `removes ${mem.name} from the party`}
                        <button
                          type="button"
                          class="sq-chip-x"
                          title={`Remove ${mem.name}`}
                          onclick={() => runTwice(kick, kickNames, "party", "Could not remove member.")}
                        >
                          {twice.armed(kick, kickNames) ? "Remove?" : "×"}
                        </button>
                      {/if}
                    </div>
                  {/each}
                </div>

                {#if party.invited.length > 0}
                  <div class="sq-sub">
                    Pending invites:
                    {#each party.invited as invName (invName)}
                      <span class="sq-inv-chip">
                        {invName}
                        {#if !party.isLocked}
                          <button
                            type="button"
                            class="sq-chip-x"
                            title={`Cancel invitation for ${invName}`}
                            onclick={() =>
                              runAndRefresh(
                                buildPartyUninviteCommand(invName, party.id),
                                "party",
                                "Could not cancel invitation.",
                              )}
                          >
                            ×
                          </button>
                        {/if}
                      </span>
                    {/each}
                  </div>
                {/if}

                {#if !party.isLocked}
                  <div class="sq-inline-controls">
                    <div class="sq-inline-group">
                      <input
                        type="text"
                        class="sq-input compact"
                        aria-label={`Invite pilot to party ${party.id}`}
                        placeholder="Invite pilot name..."
                        bind:value={inviteDraft}
                      />
                      <button
                        type="button"
                        class="sq-btn accent"
                        onclick={() => handleInvite(party.id)}
                      >
                        Invite
                      </button>
                    </div>
                    <div class="sq-inline-group">
                      <input
                        type="text"
                        class="sq-input compact"
                        aria-label={`Member for role in party ${party.id}`}
                        placeholder="Member..."
                        bind:value={roleMemberDraft}
                      />
                      <input
                        type="text"
                        class="sq-input compact"
                        aria-label={`Role label in party ${party.id}`}
                        placeholder="Role (blank clears)..."
                        bind:value={roleLabelDraft}
                      />
                      <button
                        type="button"
                        class="sq-btn"
                        onclick={() => handleSetRole(party.id)}
                      >
                        Set Role
                      </button>
                    </div>
                  </div>
                {/if}
              </div>
            {/each}
          </div>
        {/if}
      </section>
    {:else if activeTab === "quarters"}
      <section class="sq-section">
        <div class="sq-section-title">Residence &amp; Guest Access</div>
        {#if qr.tenancies.length === 0}
          <div class="sq-empty">
            {qr.homeNotice || "You have no home and no standing guest invitation."}
          </div>
        {:else}
          <div class="sq-list">
            {#each qr.tenancies as home, idx (`${home.tenancyId}-${home.propertyName}-${idx}`)}
              <div class="sq-card">
                <div class="sq-card-row">
                  <div>
                    <div class="sq-card-name">
                      {home.propertyName}
                      {#if home.isGuestOnly}
                        <span class="sq-badge">Guest Access</span>
                      {:else}
                        <span class="sq-badge accent">Tenancy #{home.tenancyId} · {home.status}</span>
                      {/if}
                    </div>
                    {#if !home.isGuestOnly && home.tenants.length > 0}
                      <div class="sq-sub">Tenants: {home.tenants.join(", ")}</div>
                    {/if}
                  </div>
                  {#if !home.isGuestOnly}
                    {@const leaveNames = `moves out of ${home.propertyName} (#${home.tenancyId}) for good`}
                    <button
                      type="button"
                      class="sq-btn danger"
                      onclick={() => runTwice(buildHomeLeaveCommand(home.tenancyId), leaveNames, "quarters", "")}
                    >
                      {twice.armed(buildHomeLeaveCommand(home.tenancyId), leaveNames) ? "Confirm Move Out" : "Move Out"}
                    </button>
                  {/if}
                </div>

                {#if home.pendingNotice}
                  <div class="sq-prose">Notice: {home.pendingNotice}</div>
                {/if}

                {#if !home.isGuestOnly}
                  <div class="sq-chip-row">
                    {#if home.guests.length === 0}
                      <span class="sq-sub">No guests admitted.</span>
                    {:else}
                      {#each home.guests as guestName (guestName)}
                        <span class="sq-chip">
                          {guestName}
                          <button
                            type="button"
                            class="sq-chip-x"
                            title={`Remove guest ${guestName}`}
                            onclick={() =>
                              runAndRefresh(
                                buildGuestRemoveCommand(guestName, home.tenancyId),
                                "quarters",
                                "Invalid guest name.",
                              )}
                          >
                            ×
                          </button>
                        </span>
                      {/each}
                    {/if}
                  </div>
                  <div class="sq-inline-group">
                    <input
                      type="text"
                      class="sq-input compact"
                      aria-label={`Admit guest to tenancy ${home.tenancyId}`}
                      placeholder="Admit guest by name..."
                      bind:value={guestDraft}
                    />
                    <button
                      type="button"
                      class="sq-btn accent"
                      onclick={() => handleAddGuest(home.tenancyId)}
                    >
                      Admit Guest
                    </button>
                  </div>
                {/if}
              </div>
            {/each}
          </div>
        {/if}
      </section>
    {:else if activeTab === "billets"}
      <section class="sq-section">
        <div class="sq-section-title">Active Control Billets &amp; Foreground Focus</div>
        <div class="sq-sub">
          Switch foreground control between ships, rigs, or assigned proxy stations with one click.
        </div>
        {#if qr.billets.length === 0}
          <div class="sq-empty">
            {qr.billetsNotice || "You hold no active control billets."}
          </div>
        {:else}
          <div class="sq-list">
            {#each qr.billets as billet, idx (`${billet.unitName}-${billet.stationId}-${idx}`)}
              <div class="sq-card" class:invite={billet.isFocused}>
                <div class="sq-card-row">
                  <div>
                    <div class="sq-card-name">
                      {billet.unitName} · {billet.stationId}
                      {#if billet.isFocused}
                        <span class="sq-badge accent">Focused</span>
                      {/if}
                      {#if billet.isProxySeat}
                        <span class="sq-badge warn">Proxy Seat</span>
                      {/if}
                    </div>
                    <div class="sq-sub">Role: {billet.role}</div>
                  </div>
                  <div class="sq-actions">
                    {#if billet.isFocused}
                      <button
                        type="button"
                        class="sq-btn warn"
                        onclick={() =>
                          runAndRefresh(
                            buildReleaseFocusCommand(billet.isProxySeat),
                            "billets",
                            "Could not release focus.",
                          )}
                      >
                        {billet.isProxySeat ? "Leave Seat" : "Release Focus"}
                      </button>
                    {:else}
                      <button
                        type="button"
                        class="sq-btn accent"
                        onclick={() =>
                          runAndRefresh(
                            buildStationCommand("+focus", billet.unitName, billet.stationId),
                            "billets",
                            "Invalid unit or station billet.",
                          )}
                      >
                        Take Control
                      </button>
                    {/if}
                  </div>
                </div>
              </div>
            {/each}
          </div>
        {/if}
      </section>
    {:else if activeTab === "relay"}
      <section class="sq-section">
        <div class="sq-section-title">Corridor Relay Board &amp; Light-Speed Tariffs</div>
        <PortSection view={relayView} onRefresh={refreshFeeds}>
          {#snippet children(relays)}
            {@const links = relayCards(relays)}
            <div class="sq-sub">{tariffLine(relays)}</div>
            {#if speaksForLine(relays)}<div class="sq-sub">{speaksForLine(relays)}</div>{/if}
            {#if links.length === 0}
              <div class="sq-empty">{emptyLine(relayPairs(relays), "No public relay service.")}</div>
            {:else}
              <div class="sq-list">
                {#each links as link, i (i)}
                  <div class="sq-card">
                    <div class="sq-card-row">
                      <div class="sq-card-name">{link.title}</div>
                      <div class="sq-actions">
                        <span class="sq-badge">{link.serviceClass}</span>
                        <span
                          class="sq-badge"
                          class:accent={link.service === "Served"}
                          class:warn={link.service === "Throttled"}
                          class:danger={link.service === "Suspended"}
                        >
                          {link.service}
                        </span>
                      </div>
                    </div>
                    <div class="sq-sub">Link state: {link.state}</div>
                    {#each link.notes as note, ni (ni)}<div class="sq-sub">{note}</div>{/each}
                  </div>
                {/each}
              </div>
              {@render cut(relayPairs(relays))}
            {/if}
          {/snippet}
        </PortSection>

        <div class="sq-card-row">
          <div class="sq-section-title">Arrived Relay Receipts</div>
          <button type="button" class="sq-btn accent" onclick={() => read("+relay/receipts")}>Read Receipts</button>
        </div>
      </section>

      <section class="sq-section">
        <div class="sq-card-row">
          <div>
            <div class="sq-section-title">Lunar Relay Foundry &amp; Mobile Relay Fleet</div>
            <div class="sq-sub">
              Manufacture commercial relay pairs at Luna and track the Concord relief hull commissioning.
            </div>
          </div>
          <div class="sq-actions">
            <button
              type="button"
              class="sq-btn"
              onclick={() => runTwice(buildRelayPairStockCommand(), RELAY_STOCK_NAMES, "relay", "")}
            >
              {twice.armed(buildRelayPairStockCommand(), RELAY_STOCK_NAMES) ? "Confirm Issue" : "Issue Stock"}
            </button>
            <button
              type="button"
              class="sq-btn accent"
              onclick={() => runTwice(buildRelayFleetFundCommand(), RELAY_FUND_NAMES, "relay", "")}
            >
              {twice.armed(buildRelayFleetFundCommand(), RELAY_FUND_NAMES) ? "Confirm Fund" : "Fund Fleet"}
            </button>
            <button
              type="button"
              class="sq-btn warn"
              onclick={() => runAndRefresh(buildRelayFleetConsentCommand(), "relay", "")}
            >
              Postmaster Consent
            </button>
          </div>
        </div>

        {#if rfm.hasFleetData}
          <div class="sq-card invite">
            <div class="sq-card-row">
              <div class="sq-card-name">
                A Half Afloat · Hull #{rfm.fleetHullId}
                <span class="sq-badge accent">{rfm.fleetProgress} / {rfm.fleetProgressMax}</span>
                <span class="sq-badge">Treasury {rfm.treasuryPayments}/{rfm.treasuryPaymentsMax}</span>
              </div>
              <div class="sq-actions">
                <span class="sq-badge" class:accent={rfm.postmasterConsent}>
                  {rfm.postmasterConsent ? "Consent Recorded" : "Needs Consent"}
                </span>
                <span class="sq-badge" class:accent={rfm.refitDone}>
                  {rfm.refitDone ? "Refitted" : "Awaiting Refit"}
                </span>
                <span class="sq-badge" class:accent={rfm.mounted}>
                  {rfm.mounted ? "Mounted" : "Unmounted"}
                </span>
              </div>
            </div>
            <div class="sq-create-bar">
              <input
                type="text"
                class="sq-input"
                aria-label="Mobile fleet refit work order hex"
                placeholder="Work order hex (16 chars) for fleet refit..."
                bind:value={relayRefitWoDraft}
                maxlength="24"
              />
              <button
                type="button"
                class="sq-btn accent"
                disabled={!relayRefitWoDraft.trim()}
                onclick={() => {
                  const wo = relayRefitWoDraft;
                  relayRefitWoDraft = "";
                  runAndRefresh(buildRelayFleetRefitCommand(wo), "relay", "Enter a 16-char hex work order.");
                }}
              >
                Refit Fleet
              </button>
              <button
                type="button"
                class="sq-btn danger"
                onclick={() => runAndRefresh(buildRelayFleetRemoveCommand(), "relay", "")}
              >
                Remove Pair
              </button>
            </div>
          </div>
        {:else if rfm.fleetNotice}
          <div class="sq-sub">{rfm.fleetNotice}</div>
        {/if}

        {#if rfm.hasFoundryData}
          <div class="sq-card">
            <div class="sq-card-row">
              <div class="sq-card-name">
                Lunar Relay Foundry #{rfm.facilityId} (Org {rfm.ownerOrg})
              </div>
              <div class="sq-actions">
                <span class="sq-badge">Blanks {rfm.blanksIssued}/{rfm.installableLimit}</span>
                <span class="sq-badge accent">Receipts {rfm.receiptsCount}/{rfm.installableLimit}</span>
              </div>
            </div>
            <div class="sq-sub">
              Vault {rfm.vaultId} · Blanks received: {rfm.blanksReceived} · Original stock: {rfm.originalStockIssued ? "Issued" : "Pending"}
            </div>
            {#if rfm.receipts.length > 0}
              <div class="sq-list">
                {#each rfm.receipts as rec (rec.workOrderHex)}
                  <div class="sq-card-row">
                    <div class="sq-sub">
                      WO <code>{rec.workOrderHex}</code> · Lot {rec.consumedLot} · {rec.collected ? "Collected" : "Ready"}
                    </div>
                    {#if !rec.collected}
                      <button
                        type="button"
                        class="sq-btn accent"
                        onclick={() =>
                          runAndRefresh(
                            buildRelayPairCollectCommand(rec.workOrderHex),
                            "relay",
                            "Invalid work order.",
                          )}
                      >
                        Collect Pair
                      </button>
                    {/if}
                  </div>
                {/each}
              </div>
            {/if}
            <div class="sq-create-bar">
              <input
                type="text"
                class="sq-input"
                aria-label="Relay cargo half dbref"
                placeholder="Relay cargo half #id (load, unload, or discover)..."
                bind:value={relayCargoDraft}
                maxlength="20"
              />
              <button
                type="button"
                class="sq-btn accent"
                disabled={!relayCargoDraft.trim()}
                onclick={() => {
                  const id = relayCargoDraft;
                  relayCargoDraft = "";
                  runAndRefresh(buildRelayPairCargoCommand(true, id), "relay", "Enter a relay half id.");
                }}
              >
                Load
              </button>
              <button
                type="button"
                class="sq-btn warn"
                disabled={!relayCargoDraft.trim()}
                onclick={() => {
                  const id = relayCargoDraft;
                  relayCargoDraft = "";
                  runAndRefresh(buildRelayPairCargoCommand(false, id), "relay", "Enter a relay half id.");
                }}
              >
                Unload
              </button>
              <button
                type="button"
                class="sq-btn"
                disabled={!relayCargoDraft.trim()}
                onclick={() => {
                  const id = relayCargoDraft;
                  relayCargoDraft = "";
                  runAndRefresh(buildRelayPairDiscoverCommand(id), "relay", "Enter a relay half id.");
                }}
              >
                Discover
              </button>
            </div>
          </div>
        {:else if rfm.foundryNotice}
          <div class="sq-sub">{rfm.foundryNotice}</div>
        {/if}
      </section>
    {:else if activeTab === "travel"}
      <section class="sq-section">
        <div class="sq-card-row">
          <div>
            <div class="sq-section-title">Journey Status &amp; Routes</div>
            <div class="sq-sub">
              {tso.travelStatusText || "Checking active road journeys and carrier passages..."}
            </div>
          </div>
          {#if tso.isTraveling && !tso.isAboardCarrier}
            <button
              type="button"
              class="sq-btn danger"
              onclick={() => runAndRefresh(buildTravelCancelCommand(), "travel", "")}
            >
              Turn Back / Stop
            </button>
          {/if}
        </div>

        {#if tso.standingVehicle}
          <div class="sq-preview-banner">
            <div class="sq-preview-text">
              Standing vehicle here: <strong>{tso.standingVehicle}</strong> — board it to travel, or hold its doors below.
            </div>
            <button
              type="button"
              class="sq-btn warn"
              onclick={() =>
                runAndRefresh(
                  buildInterceptCommand(tso.standingVehicle),
                  "travel",
                  "Invalid vehicle name.",
                )}
            >
              Hold Vehicle
            </button>
          </div>
        {/if}

        {#if tso.routes.length === 0}
          <div class="sq-empty">
            {tso.travelNotice || "No road routes listed from this location."}
          </div>
        {:else}
          <div class="sq-list">
            {#each tso.routes as route, idx (`${route.place}-${route.mode}-${idx}`)}
              <div class="sq-card">
                <div class="sq-card-row">
                  <div>
                    <div class="sq-card-name">
                      {route.place}
                      <span class="sq-badge accent">{route.mode}</span>
                      <span class="sq-badge">{route.eta}</span>
                    </div>
                    <div class="sq-sub">
                      Via {route.way}{route.leavesFrom ? ` · Leaves from ${route.leavesFrom}` : ""}
                    </div>
                  </div>
                  <button
                    type="button"
                    class="sq-btn accent"
                    disabled={tso.isTraveling}
                    onclick={() =>
                      runAndRefresh(
                        buildTravelDepartCommand(
                          route.place,
                          route.isStrandedEnd ? null : route.mode,
                        ),
                        "travel",
                        "Invalid route.",
                      )}
                  >
                    Depart
                  </button>
                </div>
              </div>
            {/each}
          </div>
        {/if}
      </section>

      <section class="sq-section">
        <div class="sq-card-row">
          <div>
            <div class="sq-section-title">Checkpoint Watch &amp; Interception</div>
            <div class="sq-sub">
              {#if tso.activeWatchCheckpoint}
                Watching <strong>{tso.activeWatchCheckpoint}</strong> along the {tso.activeWatchWay}.
              {:else}
                Stake out a road checkpoint or intercept an arriving traveler or standing vehicle.
              {/if}
            </div>
          </div>
          {#if tso.activeWatchCheckpoint}
            <button
              type="button"
              class="sq-btn danger"
              onclick={() => runAndRefresh(buildStakeoutEndCommand(), "travel", "")}
            >
              End Watch
            </button>
          {/if}
        </div>

        {#if tso.checkpoints.length === 0}
          <div class="sq-empty">
            {tso.watchNotice || "No watchable checkpoints on roads out of this location."}
          </div>
        {:else}
          <div class="sq-list">
            {#each tso.checkpoints as cp (cp.name)}
              <div class="sq-card">
                <div class="sq-card-row">
                  <div>
                    <div class="sq-card-name">{cp.name}</div>
                    <div class="sq-sub">On the {cp.way}</div>
                  </div>
                  <button
                    type="button"
                    class="sq-btn warn"
                    disabled={tso.isTraveling}
                    onclick={() =>
                      runAndRefresh(
                        buildStakeoutStartCommand(cp.name),
                        "travel",
                        "Invalid checkpoint.",
                      )}
                  >
                    Watch Checkpoint
                  </button>
                </div>
              </div>
            {/each}
          </div>
        {/if}

        <form class="sq-create-bar" onsubmit={handleInterceptSubmit}>
          <input
            type="text"
            class="sq-input"
            aria-label="Traveler or vehicle to intercept"
            placeholder="Traveler or standing vehicle name..."
            bind:value={interceptDraft}
            maxlength="64"
          />
          <button type="submit" class="sq-btn warn">Intercept / Hold</button>
          <button
            type="button"
            class="sq-btn"
            disabled={!interceptDraft.trim()}
            onclick={() => {
              const target = interceptDraft;
              interceptDraft = "";
              runAndRefresh(buildInterceptReleaseCommand(target), "travel", "Enter a target name.");
            }}
          >
            Release
          </button>
        </form>

        {#if tso.heldTarget || tso.pendingInterceptTarget}
          <div class="sq-preview-banner">
            <div class="sq-preview-text">
              {#if tso.heldTarget}
                Holding <strong>{tso.heldTarget}</strong> here.
              {:else}
                Waiting to intercept <strong>{tso.pendingInterceptTarget}</strong>.
              {/if}
            </div>
            <button
              type="button"
              class="sq-btn"
              onclick={() =>
                runAndRefresh(
                  buildInterceptReleaseCommand(tso.heldTarget || tso.pendingInterceptTarget),
                  "travel",
                  "No active target.",
                )}
            >
              Release {tso.heldTarget || tso.pendingInterceptTarget}
            </button>
          </div>
        {:else if tso.interceptNotice}
          <div class="sq-sub">{tso.interceptNotice}</div>
        {/if}
      </section>
    {:else if activeTab === "command"}
      <section class="sq-section">
        <div class="sq-card-row">
          <div>
            <div class="sq-section-title">Proxy Seats &amp; Crew Call</div>
            <div class="sq-sub">
              Accept an offered crew-call seat, then activate it when ready to drive the NPC station.
            </div>
          </div>
          {#if tso.activeSeatId}
            <button
              type="button"
              class="sq-btn danger"
              onclick={() => runAndRefresh(buildSeatLeaveCommand(), "command", "")}
            >
              Leave Seat ({tso.activeSeatId})
            </button>
          {/if}
        </div>

        {#if tso.activeSeatId}
          <div class="sq-preview-banner">
            <div class="sq-preview-text">
              Driving seat <strong>{tso.activeSeatId}</strong> — directing <strong>{tso.activeSeatNpc}</strong>
              at <code>{tso.activeSeatStation}</code>.
            </div>
          </div>
        {/if}

        {#if tso.seats.length === 0}
          <div class="sq-empty">
            {tso.seatsNotice || "No proxy seats are currently offered to you."}
          </div>
        {:else}
          <div class="sq-list">
            {#each tso.seats as seat (`${seat.operationId}-${seat.seatId}`)}
              <div class="sq-card">
                <div class="sq-card-row">
                  <div>
                    <div class="sq-card-name">
                      {seat.seatId} · {seat.operationId}
                      <span class="sq-badge accent">{seat.station}</span>
                      {#if seat.isAcceptedByMe}
                        <span class="sq-badge warn">Dormant</span>
                      {:else if seat.isTaken}
                        <span class="sq-badge">Taken</span>
                      {:else}
                        <span class="sq-badge accent">Open</span>
                      {/if}
                    </div>
                  </div>
                  <div class="sq-actions">
                    {#if !seat.isTaken}
                      <button
                        type="button"
                        class="sq-btn accent"
                        onclick={() =>
                          runAndRefresh(
                            buildSeatAcceptCommand(seat.operationId, seat.seatId),
                            "command",
                            "Invalid seat reference.",
                          )}
                      >
                        Accept
                      </button>
                      <button
                        type="button"
                        class="sq-btn danger"
                        onclick={() =>
                          runAndRefresh(
                            buildSeatDeclineCommand(seat.operationId, seat.seatId),
                            "command",
                            "Invalid seat reference.",
                          )}
                      >
                        Decline
                      </button>
                    {:else}
                      <button
                        type="button"
                        class="sq-btn warn"
                        onclick={() =>
                          runAndRefresh(
                            buildSeatActivateCommand(seat.operationId, seat.seatId),
                            "command",
                            "Invalid seat reference.",
                          )}
                      >
                        Activate
                      </button>
                    {/if}
                  </div>
                </div>
              </div>
            {/each}
          </div>
        {/if}
      </section>

      <section class="sq-section">
        <div class="sq-section-title">Standing Orders &amp; Command Envelopes</div>
        <form class="sq-note-form" onsubmit={handleIssueOrder}>
          <input
            type="text"
            class="sq-input cat"
            aria-label="Order recipient"
            placeholder="Recipient (unit or pilot)"
            bind:value={orderRecipientDraft}
            maxlength="64"
          />
          <input
            type="text"
            class="sq-input"
            aria-label="Order instructions"
            placeholder="Issue an order envelope (arrives at light-speed/relay latency)..."
            bind:value={orderBodyDraft}
            maxlength="300"
          />
          <button type="submit" class="sq-btn accent" disabled={order.out}>Issue Order</button>
        </form>

        <PortSection view={envelopeView} onRefresh={refreshFeeds}>
          {#snippet children(list)}
            {#if envelopes.length === 0}
              <div class="sq-empty">{emptyLine(list, "No traffic.")}</div>
            {:else}
              <div class="sq-list">
                {#each envelopes as env, i (i)}
                  <div class="sq-card" class:invite={env.standing}>
                    <div class="sq-card-row">
                      <div>
                        <div class="sq-card-name">
                          {env.title}
                          <span
                            class="sq-badge"
                            class:accent={env.state === "Acknowledged"}
                            class:warn={env.state === "Delivered" || env.state === "Transmitted"}
                            class:danger={env.state === "Expired"}
                          >
                            {env.state}
                          </span>
                        </div>
                        <div class="sq-sub">From {env.from}{env.to ? ` to ${env.to}` : ""} · Age {env.age}</div>
                        <div class="sq-sub">{env.words}</div>
                      </div>
                      {#if env.acknowledge?.offered}
                        <div class="sq-actions">
                          {#if env.acknowledge.reason}<span class="sq-sub">{env.acknowledge.reason}</span>{/if}
                          <button
                            type="button"
                            class="sq-btn accent"
                            disabled={env.acknowledge.disabled}
                            onclick={() => act(buildOrderAckCommand(env.id), NETWORK_FEED, "envelopes")}
                          >
                            Acknowledge
                          </button>
                        </div>
                      {/if}
                    </div>
                  </div>
                {/each}
              </div>
              {@render cut(list)}
            {/if}
          {/snippet}
        </PortSection>
      </section>

      <section class="sq-section">
        <div class="sq-card-row">
          <div>
            <div class="sq-section-title">Operation Muster &amp; Roster Lock</div>
            <div class="sq-sub">
              Inspect human, NPC, and vacant station assignments for an operation, or lock its roster before launch.
            </div>
          </div>
          {#if rfm.hasMusterData && rfm.musterOperationId && !rfm.rosterLocked}
            <button
              type="button"
              class="sq-btn danger"
              onclick={() => runTwice(buildMusterCommand(rfm.musterOperationId, true), LOCK_NAMES, "command", "Invalid operation id.")}
            >
              {twice.armed(buildMusterCommand(rfm.musterOperationId, true), LOCK_NAMES)
                ? `Confirm Lock (${rfm.musterOperationId})`
                : `Lock Roster (${rfm.musterOperationId})`}
            </button>
          {/if}
        </div>

        <form class="sq-create-bar" onsubmit={handleInspectMuster}>
          <input
            type="text"
            class="sq-input"
            aria-label="Operation id for muster inspection"
            placeholder="Operation id (e.g. op12)..."
            bind:value={musterOpDraft}
            maxlength="24"
          />
          <button type="submit" class="sq-btn accent">Check Muster</button>
        </form>

        {#if rfm.hasMusterData}
          <div class="sq-card">
            <div class="sq-card-row">
              <div class="sq-card-name">
                Operation {rfm.musterOperationId}
                <span class="sq-badge" class:warn={rfm.rosterLocked} class:accent={!rfm.rosterLocked}>
                  {rfm.rosterLocked ? "Roster Locked" : "Roster Open"}
                </span>
              </div>
              <span class="sq-badge" class:danger={rfm.vacancies > 0}>
                {rfm.vacancies} {rfm.vacancies === 1 ? "Vacancy" : "Vacancies"}
              </span>
            </div>
            {#if rfm.musterSlots.length === 0}
              <div class="sq-sub">{rfm.musterNotice || "No committed units on this operation."}</div>
            {:else}
              <div class="sq-list">
                {#each rfm.musterSlots as slot, idx (`${slot.unitName}-${slot.station}-${idx}`)}
                  <div class="sq-card-row">
                    <div class="sq-sub">
                      <strong>{slot.unitName}</strong> · <code>{slot.station}</code>
                    </div>
                    <span class="sq-badge" class:danger={slot.isVacant} class:accent={!slot.isVacant}>
                      {slot.fillLabel}
                    </span>
                  </div>
                {/each}
              </div>
            {/if}
          </div>
        {/if}
      </section>
    {:else if activeTab === "field"}
      <section class="sq-section">
        <div class="sq-card-row">
          <div>
            <div class="sq-section-title">Tactical Ground Field &amp; ROE</div>
            <div class="sq-sub">
              {#if fr.inField}
                Field #{fr.fieldOrdinal} open on <strong>{fr.fieldSite}</strong>
                {fr.myPartyLetter ? ` · Party ${fr.myPartyLetter}` : ""}
                {fr.partiesCount > 0 ? ` · ${fr.partiesCount} parties on ground` : ""}
              {:else}
                {fr.fieldNotice || "No active ground field holds a party of yours."}
              {/if}
            </div>
          </div>
          {#if fr.friendlyFireVoidPending}
            <button
              type="button"
              class="sq-btn danger"
              onclick={() => runAndRefresh(buildFieldVoidCommand(), "field", "")}
            >
              Void Friendly Fire
            </button>
          {/if}
        </div>

        {#if fr.friendlyFireVoidPending}
          <div class="sq-preview-banner">
            <div class="sq-preview-text">{fr.friendlyFireAlert}</div>
          </div>
        {/if}

        <div class="sq-card">
          <div class="sq-card-name">Surface Contact Engagement (Bearing &amp; Range Band)</div>
          <div class="sq-actions">
            {#each FIELD_BEARINGS as b (b)}
              <button
                type="button"
                class="sq-btn"
                class:accent={fieldBearing === b}
                onclick={() => (fieldBearing = b)}
              >
                {b.toUpperCase()}
              </button>
            {/each}
          </div>
          <div class="sq-actions">
            {#each FIELD_BANDS as bd (bd || "any")}
              <button
                type="button"
                class="sq-btn"
                class:warn={fieldBand === bd}
                onclick={() => (fieldBand = bd)}
              >
                {bd ? bd[0]?.toUpperCase() + bd.slice(1) : "Any Band"}
              </button>
            {/each}
            <button
              type="button"
              class="sq-btn warn"
              disabled={fr.inField}
              title={fr.inField ? IN_FIELD : undefined}
              onclick={() => runTwice(fieldMarkCmd, fieldMarkNames, "field", "Pick a bearing.")}
            >
              {twice.armed(fieldMarkCmd, fieldMarkNames) ? "Confirm Hostile?" : "Mark Hostile"}
            </button>
            <button
              type="button"
              class="sq-btn danger"
              disabled={fr.inField}
              title={fr.inField ? IN_FIELD : undefined}
              onclick={handleFieldOpenFire}
            >
              {twice.armed(fieldFireCmd, fieldFireNames) ? "Confirm Fire?" : "Open Fire"}
            </button>
          </div>
        </div>

        <div class="sq-card">
          <div class="sq-card-name">In-Field Party ROE Marks</div>
          <div class="sq-actions">
            {#each FIELD_PARTY_LETTERS as letter (letter)}
              <button
                type="button"
                class="sq-btn"
                class:accent={fieldPartyLetter === letter}
                onclick={() => (fieldPartyLetter = letter)}
              >
                Party {letter}
              </button>
            {/each}
            <button
              type="button"
              class="sq-btn danger"
              disabled={!fr.inField}
              title={fr.inField ? undefined : NO_FIELD}
              onclick={() =>
                runAndRefresh(
                  buildFieldMarkPartyCommand(fieldPartyLetter, "hostile"),
                  "field",
                  "Invalid party.",
                )}
            >
              Hostile
            </button>
            <button
              type="button"
              class="sq-btn accent"
              disabled={!fr.inField}
              title={fr.inField ? undefined : NO_FIELD}
              onclick={() =>
                runAndRefresh(
                  buildFieldMarkPartyCommand(fieldPartyLetter, "friendly"),
                  "field",
                  "Invalid party.",
                )}
            >
              Friendly
            </button>
            <button
              type="button"
              class="sq-btn"
              disabled={!fr.inField}
              title={fr.inField ? undefined : NO_FIELD}
              onclick={() =>
                runAndRefresh(
                  buildFieldMarkPartyCommand(fieldPartyLetter, "clear"),
                  "field",
                  "Invalid party.",
                )}
            >
              Clear Mark
            </button>
          </div>
          {#if fr.partyMarks.length > 0}
            <div class="sq-actions">
              {#each fr.partyMarks as pm (pm.partyLetter)}
                <span
                  class="sq-badge"
                  class:danger={pm.mark.toLowerCase() === "hostile"}
                  class:accent={pm.mark.toLowerCase() === "friendly"}
                >
                  Party {pm.partyLetter}: {pm.mark}
                </span>
              {/each}
            </div>
          {/if}
        </div>
      </section>

      <section class="sq-section">
        <div class="sq-card-row">
          <div>
            <div class="sq-section-title">Dray-P Terrain Vehicle Rig Bay</div>
            <div class="sq-sub">
              Lease prospecting rigs or armed escort tanks at Occator, board cabs, and set autonomous posture.
            </div>
          </div>
          <div class="sq-actions">
            <button
              type="button"
              class="sq-btn"
              onclick={() => runAndRefresh(buildTvBayCommand(true), "field", "")}
            >
              Enter Bay
            </button>
            <button
              type="button"
              class="sq-btn"
              onclick={() => runAndRefresh(buildTvBayCommand(false), "field", "")}
            >
              Exit Bay
            </button>
            <button
              type="button"
              class="sq-btn"
              class:warn={fr.quietSoundings}
              onclick={() => runAndRefresh(buildTvQuietCommand(!fr.quietSoundings), "field", "")}
            >
              {fr.quietSoundings ? "Soundings Muted" : "Mute Soundings"}
            </button>
          </div>
        </div>

        <div class="sq-actions">
          <button
            type="button"
            class="sq-btn accent"
            onclick={() => runAndRefresh(buildTvLeaseCommand(false, false), "field", "")}
          >
            Preview Prospector Lease
          </button>
          <button
            type="button"
            class="sq-btn warn"
            onclick={() => runAndRefresh(buildTvLeaseCommand(true, false), "field", "")}
          >
            Preview Escort Tank Lease
          </button>
        </div>

        {#if fr.pendingLeasePreviewCmd}
          <div class="sq-preview-banner">
            <div class="sq-preview-text">{fr.pendingLeasePreviewText}</div>
            <button
              type="button"
              class="sq-btn accent"
              onclick={() => runAndRefresh(fr.pendingLeasePreviewCmd, "field", "")}
            >
              Sign Lease
            </button>
          </div>
        {/if}

        {#if fr.pendingReturnSlot > 0}
          <div class="sq-preview-banner">
            <div class="sq-preview-text">{fr.pendingReturnPreviewText}</div>
            <button
              type="button"
              class="sq-btn danger"
              onclick={() =>
                runAndRefresh(
                  buildTvReturnCommand(fr.pendingReturnSlot, true),
                  "field",
                  "Invalid slot.",
                )}
            >
              Confirm Return Rig {fr.pendingReturnSlot}
            </button>
          </div>
        {/if}

        {#if fr.rigs.length === 0}
          <div class="sq-empty">
            {fr.rigsNotice || "No Dray-P terrain rigs detected. Dock a Dray-P or click Refresh."}
          </div>
        {:else}
          <div class="sq-list">
            {#each fr.rigs as rig (rig.slot)}
              <div class="sq-card">
                <div class="sq-card-row">
                  <div>
                    <div class="sq-card-name">
                      Rig {rig.slot}: {rig.isEmpty ? "Empty Slot" : rig.mark}
                      {#if !rig.isEmpty}
                        <span class="sq-badge accent">{rig.chargePct}% Charge</span>
                        <span
                          class="sq-badge"
                          class:accent={rig.leaseStatus === "active"}
                          class:warn={rig.leaseStatus === "past_term"}
                          class:danger={rig.leaseStatus === "forfeit" || rig.leaseStatus === "ended"}
                        >
                          {rig.leaseStatus.replace("_", " ")}
                        </span>
                      {/if}
                    </div>
                    <div class="sq-sub">
                      {#if rig.isEmpty}
                        {rig.leaseDetail || "Free bay slot ready for Occator lease."}
                      {:else}
                        {rig.where} · {rig.leaseDetail} · Hopper: {rig.hopper}
                      {/if}
                    </div>
                  </div>
                </div>

                {#if !rig.isEmpty}
                  <div class="sq-actions">
                    <button
                      type="button"
                      class="sq-btn accent"
                      onclick={() => runAndRefresh(buildTvBoardCommand(rig.slot, true), "field", "")}
                    >
                      Board Cab
                    </button>
                    <button
                      type="button"
                      class="sq-btn"
                      onclick={() => runAndRefresh(buildTvBoardCommand(rig.slot, false), "field", "")}
                    >
                      Leave Cab
                    </button>
                    <button
                      type="button"
                      class="sq-btn"
                      onclick={() =>
                        runAndRefresh(buildTvPostureCommand(rig.slot, "return"), "field", "")}
                    >
                      Posture: Return
                    </button>
                    <button
                      type="button"
                      class="sq-btn warn"
                      onclick={() =>
                        runAndRefresh(buildTvPostureCommand(rig.slot, "guard"), "field", "")}
                    >
                      Posture: Guard
                    </button>
                    <button
                      type="button"
                      class="sq-btn"
                      onclick={() =>
                        runAndRefresh(buildTvPostureCommand(rig.slot, "hold"), "field", "")}
                    >
                      Posture: Hold
                    </button>
                    <button
                      type="button"
                      class="sq-btn"
                      onclick={() => runAndRefresh(buildTvPlanClearCommand(rig.slot), "field", "")}
                    >
                      Clear Plan
                    </button>
                    <button
                      type="button"
                      class="sq-btn danger"
                      onclick={() =>
                        runAndRefresh(buildTvReturnCommand(rig.slot, false), "field", "")}
                    >
                      Return Rig
                    </button>
                  </div>
                {/if}
              </div>
            {/each}
          </div>
        {/if}
      </section>
    {:else if activeTab === "blackbox"}
      <section class="sq-section">
        <div class="sq-card-row">
          <div>
            <div class="sq-section-title">Flight Recorder — {hullName} {hullId ? `(${hullId})` : ""}</div>
            <div class="sq-sub">Sealed departure and recovery log recorded by the hull black box.</div>
          </div>
          <button
            type="button"
            class="sq-btn accent"
            disabled={!hullId}
            onclick={() => read(buildBlackBoxCommand(hullId, 24))}
          >
            Read Recorder
          </button>
        </div>

        {#if !hullId}
          <div class="sq-empty">No titled or leased hull detected yet. Open Ship Trade or board a hull first.</div>
        {/if}
      </section>
    {:else if activeTab === "law"}
      <section class="sq-section">
        <div class="sq-section-title">Restricted-Goods Private Sale Receipts</div>
        <div class="sq-sub">
          Each side of a private sale of restricted goods gets a receipt. For one IC day you can report the other side
          at that port, if they lacked the papers. They are not told who reported.
        </div>
        <PortSection view={salesView} onRefresh={refreshFeeds}>
          {#snippet children(list)}
            {#if sales.length === 0}
              <div class="sq-empty">
                {emptyLine(list, "You hold no receipts of private sales of restricted goods.")}
              </div>
            {:else}
              <div class="sq-list">
                {#each sales as sale, i (i)}
                  <div class="sq-card">
                    <div class="sq-card-row">
                      <div>
                        <div class="sq-card-name">
                          {sale.title}
                          {#if sale.isReported}<span class="sq-badge">Reported</span>{/if}
                        </div>
                        <div class="sq-sub">{sale.detail}</div>
                      </div>
                      {#if sale.report.offered}
                        <div class="sq-actions">
                          {#if sale.report.reason}<span class="sq-sub">{sale.report.reason}</span>{/if}
                          <button
                            type="button"
                            class="sq-btn warn"
                            disabled={sale.report.disabled}
                            onclick={() => fileReport(sale)}
                          >
                            {twice.armed(buildLawReportCommand(sale.id), sale.names) ? "Confirm Report" : "File Report"}
                          </button>
                        </div>
                      {/if}
                    </div>
                  </div>
                {/each}
              </div>
              {@render cut(list)}
            {/if}
          {/snippet}
        </PortSection>
      </section>
    {:else}
      <section class="sq-section">
        <div class="sq-section-title">Captain's Character Notes</div>
        <form class="sq-note-form" onsubmit={handleSaveNote}>
          <input
            type="text"
            class="sq-input cat"
            aria-label="Note category"
            placeholder="Category (e.g. route)"
            bind:value={noteCatDraft}
            maxlength="64"
          />
          <input
            type="text"
            class="sq-input"
            aria-label="Note content"
            placeholder="Write a personal dossier or operational note..."
            bind:value={noteBodyDraft}
          />
          <button type="submit" class="sq-btn accent" disabled={saving.out}>Save Note</button>
        </form>

        <PortSection view={notesView} onRefresh={refreshFeeds}>
          {#snippet children(list)}
            {#if notes.length === 0}
              <div class="sq-empty">{emptyLine(list, "You have no notes.")}</div>
            {:else}
              <div class="sq-list">
                {#each notes as note, i (i)}
                  <div class="sq-card">
                    <div class="sq-card-row">
                      <div class="sq-card-name">
                        {note.category}
                        <span class="sq-badge" class:accent={note.approval === "Approved"}>{note.approval}</span>
                      </div>
                      <div class="sq-actions">
                        {#each new Set([note.edit.reason, note.erase.reason]) as reason (reason)}
                          {#if reason}<span class="sq-sub">{reason}</span>{/if}
                        {/each}
                        {#if note.edit.offered}
                          <button type="button" class="sq-btn" disabled={note.edit.disabled} onclick={() => editNote(note)}>
                            Edit
                          </button>
                        {/if}
                        {#if note.erase.offered}
                          <button
                            type="button"
                            class="sq-btn danger"
                            disabled={note.erase.disabled}
                            onclick={() => eraseNote(note)}
                          >
                            {twice.armed(buildNoteDeleteCommand(note.category), eraseNames(note)) ? "Confirm Delete" : "Delete"}
                          </button>
                        {/if}
                      </div>
                    </div>
                    <div class="sq-prose">{note.text}</div>
                  </div>
                {/each}
              </div>
              {@render cut(list)}
            {/if}
          {/snippet}
        </PortSection>
      </section>
    {/if}
  </div>
</div>

<style>
  .sq-shell {
    width: min(920px, 94vw);
    max-height: 85vh;
    display: flex;
    flex-direction: column;
    background: linear-gradient(165deg, rgba(10, 20, 34, 0.98), rgba(6, 13, 24, 0.99));
    border: 1px solid rgba(92, 212, 232, 0.34);
    border-radius: 12px;
    box-shadow: 0 24px 64px rgba(0, 0, 0, 0.72);
    color: #e6f2fa;
    overflow: hidden;
  }

  .sq-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 14px 18px 12px;
    border-bottom: 1px solid rgba(92, 212, 232, 0.22);
    background: rgba(14, 28, 46, 0.75);
  }

  .sq-eyebrow {
    font-size: 0.7rem;
    letter-spacing: 0.1em;
    text-transform: uppercase;
    color: #6ce4dc;
    font-weight: 700;
  }

  .sq-title {
    margin: 2px 0 0;
    font-size: 1.15rem;
    font-weight: 700;
    color: #f0f8ff;
  }

  .sq-header-actions,
  .sq-actions {
    display: flex;
    gap: 8px;
    align-items: center;
  }

  .sq-tabs {
    display: flex;
    gap: 6px;
    padding: 10px 18px;
    border-bottom: 1px solid rgba(110, 170, 210, 0.16);
    background: rgba(8, 16, 28, 0.7);
    flex-wrap: wrap;
  }

  .sq-tab {
    display: inline-flex;
    align-items: center;
    gap: 7px;
    padding: 7px 13px;
    border-radius: 7px;
    border: 1px solid rgba(120, 175, 215, 0.22);
    background: rgba(16, 30, 48, 0.65);
    color: #a9c6dd;
    font-size: 0.82rem;
    font-weight: 600;
    cursor: pointer;
  }

  .sq-tab.active {
    background: rgba(30, 96, 120, 0.68);
    border-color: rgba(96, 232, 224, 0.68);
    color: #ffffff;
  }

  .sq-pill {
    padding: 1px 6px;
    border-radius: 999px;
    font-size: 0.72rem;
    background: rgba(120, 200, 235, 0.22);
    color: #c8f1ff;
  }

  .sq-pill.alert {
    background: rgba(235, 86, 98, 0.34);
    color: #ffd0d4;
  }

  .sq-pill.warn {
    background: rgba(242, 174, 62, 0.28);
    color: #ffe3ad;
  }

  .sq-hint {
    margin: 10px 18px 0;
    padding: 8px 11px;
    border-radius: 7px;
    background: rgba(212, 134, 42, 0.24);
    border: 1px solid rgba(245, 178, 86, 0.45);
    font-size: 0.8rem;
    color: #ffe2ad;
  }

  .sq-body {
    padding: 14px 18px 18px;
    overflow-y: auto;
    flex: 1;
    display: flex;
    flex-direction: column;
    gap: 14px;
    min-height: 360px;
  }

  .sq-section {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }

  .sq-section-title {
    font-size: 0.78rem;
    font-weight: 700;
    letter-spacing: 0.08em;
    text-transform: uppercase;
    color: #79d8e8;
  }

  .sq-create-bar,
  .sq-note-form {
    display: flex;
    gap: 8px;
    flex-wrap: wrap;
  }

  .sq-input {
    flex: 1;
    min-width: 180px;
    padding: 7px 11px;
    border-radius: 7px;
    border: 1px solid rgba(110, 170, 210, 0.3);
    background: rgba(7, 15, 25, 0.9);
    color: #eef7ff;
    font-size: 0.83rem;
  }

  .sq-input.cat {
    flex: 0 0 165px;
    min-width: 130px;
  }

  .sq-input.compact {
    min-width: 120px;
    padding: 5px 9px;
    font-size: 0.79rem;
  }

  .sq-list {
    display: flex;
    flex-direction: column;
    gap: 9px;
  }

  .sq-card {
    background: rgba(15, 29, 46, 0.8);
    border: 1px solid rgba(112, 174, 216, 0.22);
    border-radius: 8px;
    padding: 11px 13px;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }

  .sq-card.invite {
    border-color: rgba(96, 232, 198, 0.56);
    background: rgba(16, 44, 52, 0.76);
  }

  .sq-card.locked {
    border-color: rgba(242, 174, 62, 0.48);
  }

  .sq-card-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    flex-wrap: wrap;
  }

  .sq-card-name {
    font-weight: 700;
    font-size: 0.93rem;
    color: #f0f8ff;
    display: flex;
    align-items: center;
    gap: 7px;
    flex-wrap: wrap;
  }

  .sq-sub {
    font-size: 0.79rem;
    color: #9ab8cf;
  }

  .sq-prose {
    font-size: 0.84rem;
    line-height: 1.45;
    color: #e4f2fc;
  }

  .sq-badge {
    font-size: 0.69rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    padding: 2px 7px;
    border-radius: 5px;
    background: rgba(64, 152, 198, 0.28);
    color: #b8ecff;
  }

  .sq-badge.accent {
    background: rgba(52, 190, 144, 0.28);
    color: #9cf8d2;
  }

  .sq-badge.warn {
    background: rgba(238, 174, 62, 0.28);
    color: #ffe2a8;
  }

  .sq-badge.danger {
    background: rgba(235, 84, 96, 0.3);
    color: #ffc2c8;
  }

  .sq-chip-row {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
  }

  .sq-chip,
  .sq-inv-chip {
    display: inline-flex;
    align-items: center;
    gap: 6px;
    padding: 4px 9px;
    border-radius: 999px;
    background: rgba(24, 46, 68, 0.88);
    border: 1px solid rgba(114, 176, 218, 0.28);
    font-size: 0.79rem;
    color: #e4f2fc;
  }

  .sq-inv-chip {
    margin-left: 6px;
    background: rgba(34, 64, 82, 0.72);
  }

  .sq-role {
    font-size: 0.72rem;
    font-weight: 700;
    color: #7eece2;
  }

  .sq-chip-x {
    border: none;
    background: transparent;
    color: #ff98a0;
    font-weight: 800;
    cursor: pointer;
    padding: 0 2px;
    line-height: 1;
  }

  .sq-inline-controls {
    display: flex;
    flex-direction: column;
    gap: 7px;
    padding-top: 6px;
    border-top: 1px solid rgba(110, 170, 210, 0.14);
  }

  .sq-inline-group {
    display: flex;
    gap: 6px;
    flex-wrap: wrap;
  }

  .sq-preview-banner {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 12px;
    flex-wrap: wrap;
    padding: 10px 12px;
    border-radius: 8px;
    background: rgba(154, 48, 58, 0.28);
    border: 1px solid rgba(242, 114, 124, 0.56);
  }

  .sq-preview-text {
    font-size: 0.82rem;
    color: #ffe2e4;
    flex: 1;
  }

  .sq-empty {
    padding: 20px 14px;
    text-align: center;
    font-size: 0.83rem;
    color: #8eb0ca;
    background: rgba(8, 16, 28, 0.56);
    border-radius: 7px;
    border: 1px dashed rgba(110, 170, 210, 0.22);
  }

  .sq-btn {
    border-radius: 7px;
    padding: 6px 12px;
    font-size: 0.78rem;
    font-weight: 700;
    cursor: pointer;
    border: 1px solid rgba(116, 180, 220, 0.32);
    background: rgba(20, 38, 58, 0.85);
    color: #e2f2ff;
  }

  .sq-btn:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }

  .sq-btn.accent {
    background: rgba(26, 128, 108, 0.86);
    border-color: rgba(96, 238, 198, 0.62);
    color: #ffffff;
  }

  .sq-btn.warn {
    background: rgba(154, 106, 28, 0.84);
    border-color: rgba(246, 196, 98, 0.56);
    color: #fff4d8;
  }

  .sq-btn.danger,
  .sq-btn.close {
    background: rgba(132, 42, 50, 0.78);
    border-color: rgba(235, 112, 122, 0.5);
    color: #ffe6e8;
  }
</style>
