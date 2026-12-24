<script lang="ts">
  // The World window: factions, territory, the legal record with support tickets, the scene, intel and
  // the site builder. All of it comes from the server's feeds (doc 53 units CL.40a, CL.60 and CL.61) but the
  // end-user register, which still reads printed text. What is only read (clocks, chronicle, legal record, recap, relationships, lore) is asked
  // for with a button, and the server's words show below the window.

  import PortSection from "./PortSection.svelte";
  import SecondPressLine from "./SecondPressLine.svelte";
  import type { GameApp } from "$lib/game.svelte";
  import { WHOLE, type FeedParams, type Shown } from "$lib/stores/portFeeds.svelte";
  import { secondPress } from "$lib/tacsim/secondPress.svelte";
  import { SENT, SentWords, sentWords, wordsOf } from "$lib/tacsim/sentWords.svelte";
  import {
    buildEndUserApplyCommand,
    buildNewRequestCommand,
    buildPayFineCommand,
    buildTicketCommentCommand,
    type EndUserRegistryStatus,
  } from "$lib/tacsim/complianceAndTickets";
  import {
    buildIntelClearCommand,
    buildNpcLoreCommand,
    buildNpcRelationshipCommand,
    buildRecapCommand,
    buildTimestopCommand,
    type TimestopAction,
  } from "$lib/tacsim/sceneAndNpcIntel";
  import {
    answerCommand,
    BUILD_FEED,
    BUILD_SECTIONS,
    feedbackCommand,
    oneProposal,
    placeCards,
    placeCommand,
    proposalCards,
    proposalDetail,
    proposalsWithBrief,
    repliesWith,
    requestCards,
    requestsNote,
    standingLine,
    tooLong,
    WHOSE_WORDS,
    type BuildAct,
    type PlaceCard,
  } from "$lib/tacsim/siteBuilder";
  import { nextOperationTime, operationCard, OPERATION_SECTION, type WorkAct } from "$lib/tacsim/isidisOperation";
  import { whyOff } from "$lib/tacsim/squadFeeds";
  import {
    cutLine,
    dossier,
    emptyLine,
    EVERY_TICKET,
    factionCards,
    fineCards,
    FINANCE_FEED,
    finesNote,
    holdingLines,
    INTEL_FEED,
    intelCards,
    canLeaveScene,
    NETWORK_FEED,
    noSceneLine,
    OPERATIONS_FEED,
    OWED_BY_AN_ORGANIZATION,
    regionCards,
    sceneCard,
    sceneIsOver,
    SCENES_FEED,
    stanceLines,
    ticketCards,
    ticketThread,
    UNKNOWN,
    type FineCard,
    type Standing,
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

  type WorldTab =
    | "factions"
    | "territory"
    | "reading"
    | "compliance"
    | "scene"
    | "intel"
    | "build";
  let activeTab = $state<WorldTab>("factions");

  const comp = $derived(app.tacsim.complianceAndTickets);
  const presentNpcs = $derived(app.tacsim.visibleActors.filter((a) => a.isNpc));

  let selectedFaction = $state("");
  let selectedTicket = $state("");
  let selectedProposal = $state("");

  /** What each tab reads. The other desks on a tab still ask with a command. */
  const TAB_SECTIONS: Partial<Record<WorldTab, readonly Shown[]>> = {
    factions: [[NETWORK_FEED, ["factions", "my_memberships"]]],
    territory: [[NETWORK_FEED, ["regions", OPERATION_SECTION]]],
    compliance: [
      [FINANCE_FEED, ["obligations"]],
      [OPERATIONS_FEED, ["tickets"], EVERY_TICKET],
    ],
    scene: [[SCENES_FEED, [WHOLE]]],
    intel: [[INTEL_FEED, [WHOLE]]],
    build: [[BUILD_FEED, BUILD_SECTIONS]],
  };
  const ofFaction = $derived<FeedParams>({ faction: selectedFaction });
  const ofTicket = $derived<FeedParams>({ ticket_id: Number(selectedTicket) });
  const dossierOpen = $derived(activeTab === "factions" && selectedFaction !== "");
  $effect(() => app.portFeeds.showAll(TAB_SECTIONS[activeTab] ?? []));
  $effect(() => (dossierOpen ? app.portFeeds.show(NETWORK_FEED, ["regions", "stances"]) : undefined));
  $effect(() => (dossierOpen ? app.portFeeds.show(NETWORK_FEED, ["factions"], ofFaction) : undefined));
  $effect(() =>
    activeTab === "compliance" && selectedTicket !== ""
      ? app.portFeeds.show(OPERATIONS_FEED, ["tickets"], ofTicket)
      : undefined,
  );
  const ofProposal = $derived(oneProposal(selectedProposal));
  $effect(() =>
    activeTab === "build" && selectedProposal !== ""
      ? app.portFeeds.show(BUILD_FEED, ["proposals"], ofProposal)
      : undefined,
  );

  /** The section, or null while there is none to show. */
  function held(feed: string, section: string, params: FeedParams = {}): unknown {
    const view = app.portFeeds.view(feed, section, params);
    return view.state === "data" ? view.data : null;
  }
  const memberships = $derived(held(NETWORK_FEED, "my_memberships"));
  const factionCount = $derived(factionCards(held(NETWORK_FEED, "factions"), null).length);
  const contestedCount = $derived(regionCards(held(NETWORK_FEED, "regions")).filter((r) => r.contested).length);
  const fineCount = $derived(fineCards(held(FINANCE_FEED, "obligations")).length);
  const ticketCount = $derived(ticketCards(held(OPERATIONS_FEED, "tickets", EVERY_TICKET)).length);
  const operationView = $derived(app.portFeeds.view(NETWORK_FEED, OPERATION_SECTION));
  const operation = $derived(operationView.state === "data" ? operationCard(operationView.data, operationView.frame) : null);
  // No hint tells of the operation. So ask once when its window opens or closes on the screen, and when the player comes
  // to another place, by which the server says what they may take. The store asks when their ship docks or leaves.
  $effect(() => {
    if (activeTab !== "territory" || operationView.state !== "data") return;
    const left = nextOperationTime(operationView.data, operationView.frame);
    if (left === null) return;
    // A timer takes no more than 24 days.
    const wait = Math.min(left * 1_000, 2 ** 31 - 1);
    const timer = setTimeout(() => app.portFeeds.refresh(NETWORK_FEED, [OPERATION_SECTION]), wait);
    return () => clearTimeout(timer);
  });
  const placeId = $derived(app.roomView?.id);
  $effect(() => {
    void placeId;
    if (activeTab === "territory") app.portFeeds.refresh(NETWORK_FEED, [OPERATION_SECTION]);
    // The place where the player stands comes first.
    if (activeTab === "build") app.portFeeds.refresh(BUILD_FEED, ["places"]);
  });
  const sceneView = $derived(app.portFeeds.view(SCENES_FEED, WHOLE));
  const inScene = $derived(sceneView.state === "data" && !sceneIsOver(sceneView.data));
  /** The scene that is over, or null. */
  const lastScene = $derived(sceneView.state === "data" && !inScene ? sceneView.data : null);
  const proposalCount = $derived(proposalCards(held(BUILD_FEED, "proposals")).length);
  const intelCount = $derived(intelCards(held(INTEL_FEED, WHOLE), 0).length);

  /** Asks again for what the open tab shows. */
  function refreshFeeds(): void {
    app.portFeeds.refreshAll(TAB_SECTIONS[activeTab] ?? []);
    if (dossierOpen) app.portFeeds.refresh(NETWORK_FEED, ["regions", "stances"]);
  }

  /** Sends the player's own act, and asks again for what it changes. */
  function act(cmd: string, feed: string, section: string): void {
    onCmd(cmd);
    app.portFeeds.refresh(feed, [section]);
  }

  let reqTitle = $state("");
  let reqBody = $state("");
  let replyBody = $state("");
  let intelFilter = $state("");
  let intelSubject = $state("");
  let npcTarget = $state("");
  let npcLoreTopic = $state("");
  /** The archive page last asked for, or null for the newest. */
  let chroniclePage = $state<number | null>(null);
  let recapPage = $state<number | null>(null);
  let buildKind = $state("shop");
  let buildWhere = $state("");
  let buildProse = $state("");
  // Each proposal keeps its own drafts: feedback by its id, an answer by its id and the question.
  let buildFeedbackDrafts = $state<Record<string, string>>({});
  let buildAnswerDrafts = $state<Record<string, string>>({});
  const twice = secondPress(() => app);
  const CLEAR_INTEL_NAMES = "clears your personal intel for good";
  const SCENE_ENDS: Partial<Record<TimestopAction, string>> = {
    leave: "leaves the paused scene",
    end: "ends the scene for everyone in it",
  };

  const BUILD_KIND_PRESETS = ["shop", "park", "house", "cantina", "workshop", "office"] as const;

  /** Asks for something that is only read. The answer shows below the window, as it came. */
  function read(cmd: string | null): void {
    if (!cmd) return;
    twice.disarm();
    app.tacsim.logRead(cmd);
    onCmd(cmd);
  }
  function readChronicle(page: number | null): void {
    chroniclePage = page;
    read(page === null ? "+chronicle" : `+chronicle/archive ${page}`);
  }
  function readRecap(page: number | null): void {
    recapPage = page;
    read(buildRecapCommand(page));
  }

  /** The desk that still reads printed text. */
  function askInText(tab: WorldTab, force: boolean): void {
    if (tab === "compliance") app.tacsim.refreshEndUser(force);
  }

  function refreshCurrentTab(): void {
    twice.disarm();
    refreshFeeds();
    askInText(activeTab, true);
  }

  function selectTab(tab: WorldTab): void {
    activeTab = tab;
    twice.disarm();
    askInText(tab, false);
  }

  /** Sends an act of the site builder. Each changes the proposals, the standing and the places. */
  function actOnSites(cmd: string): void {
    onCmd(cmd);
    app.portFeeds.refresh(BUILD_FEED, BUILD_SECTIONS);
  }

  const sentBrief = sentWords(() => app.portFeeds.view(BUILD_FEED, "proposals"), proposalsWithBrief);
  function submitBuildProposal(place: PlaceCard): void {
    const brief = buildProse;
    const cmd = placeCommand(buildKind, place.id, brief);
    if (!cmd || sentBrief.out) return;
    actOnSites(cmd);
    sentBrief.send(wordsOf(cmd), () => {
      if (buildProse === brief) buildProse = "";
    });
  }

  const viewOf = (id: string) => app.portFeeds.view(BUILD_FEED, "proposals", oneProposal(id));
  const proposalView = $derived(viewOf(selectedProposal));
  /** Each proposal keeps what is on its way, as it keeps its drafts: somebody can open another before the answer is there. */
  const sentFor: Record<string, { toAgent: SentWords; build: SentWords }> = {};
  const startSent = (id: string) => ({
    toAgent: new SentWords(() => viewOf(id), repliesWith),
    build: new SentWords(() => viewOf(id), () => []),
  });
  const sent = $derived((sentFor[selectedProposal] ??= startSent(selectedProposal)));
  /** An answer or feedback, and an act on the proposal. Each goes out once. */
  const sentToAgent = $derived(sent.toAgent);
  const sentBuild = $derived(sent.build);
  $effect(() => sentToAgent.settle());
  $effect(() => sentBuild.settle());

  function submitBuildAnswer(proposalId: string, number: string): void {
    const key = `${proposalId}/${number}`;
    const draft = buildAnswerDrafts[key] ?? "";
    const cmd = answerCommand(proposalId, number, draft);
    if (!cmd || sentToAgent.out) return;
    actOnSites(cmd);
    sentToAgent.send(`${number}=${wordsOf(cmd)}`, () => {
      if (buildAnswerDrafts[key] === draft) buildAnswerDrafts[key] = "";
    });
  }

  function submitBuildFeedback(proposalId: string): void {
    const draft = buildFeedbackDrafts[proposalId] ?? "";
    const cmd = feedbackCommand(proposalId, draft);
    if (!cmd || sentToAgent.out) return;
    actOnSites(cmd);
    sentToAgent.send(`=${wordsOf(cmd)}`, () => {
      if (buildFeedbackDrafts[proposalId] === draft) buildFeedbackDrafts[proposalId] = "";
    });
  }

  function actOnProposal(it: BuildAct): void {
    if (it.command === null || sentBuild.out || !twice.press(it.command, it.names)) return;
    actOnSites(it.command);
    sentBuild.send(it.command, () => {});
  }

  /** The words of a reviewer are in the ticket. */
  function readTicket(id: string): void {
    selectTab("compliance");
    selectTicket(id);
  }

  function runTimestop(action: TimestopAction): void {
    const ends = SCENE_ENDS[action];
    if (ends && !twice.press(buildTimestopCommand(action), ends)) return;
    act(buildTimestopCommand(action), SCENES_FEED, WHOLE);
  }

  function handleClearIntel(): void {
    if (!twice.press(buildIntelClearCommand(), CLEAR_INTEL_NAMES)) return;
    act(buildIntelClearCommand(), INTEL_FEED, WHOLE);
  }

  function pickPresentNpc(name: string): void {
    npcTarget = name;
    read(buildNpcRelationshipCommand(name));
  }

  const payNames = (fine: FineCard): string => `pays ${fine.amount}`;

  function payFine(fine: FineCard): void {
    const cmd = buildPayFineCommand(fine.id);
    if (cmd && twice.press(cmd, payNames(fine))) act(cmd, FINANCE_FEED, "obligations");
  }

  function applyEndUser(confirm: boolean): void {
    onCmd(buildEndUserApplyCommand(confirm));
  }

  function submitSupportRequest(): void {
    const [title, body] = [reqTitle, reqBody];
    const cmd = buildNewRequestCommand(title, body);
    if (!cmd || request.out) return;
    act(cmd, OPERATIONS_FEED, "tickets");
    request.send(cmd.slice("+request ".length, cmd.indexOf("=")), () => {
      if (reqTitle !== title || reqBody !== body) return;
      reqTitle = "";
      reqBody = "";
    });
  }

  const request = sentWords(
    () => app.portFeeds.view(OPERATIONS_FEED, "tickets", EVERY_TICKET),
    (title, tickets) => ticketCards(tickets).filter((ticket) => ticket.title === title).map(({ id }) => id),
  );

  /** One box serves every ticket: words for the last one must not go to this one. */
  function selectTicket(id: string): void {
    if (id !== selectedTicket) {
      replyBody = "";
      sentReply.forget();
    }
    selectedTicket = id;
  }

  const thread = $derived(app.portFeeds.view(OPERATIONS_FEED, "tickets", ofTicket));
  // The server can refuse a reply: no hint says that somebody closed the ticket meanwhile.
  const sentReply = sentWords(
    () => thread,
    (words, tickets, frame) =>
      (ticketThread(tickets, frame)?.comments ?? [])
        .filter(({ text }) => text === words)
        .map(({ index }) => String(index)),
  );

  function submitTicketReply(): void {
    const body = replyBody;
    const cmd = buildTicketCommentCommand(selectedTicket, body);
    if (!cmd || sentReply.out) return;
    act(cmd, OPERATIONS_FEED, "tickets");
    sentReply.send(wordsOf(cmd), () => {
      if (replyBody === body) replyBody = "";
    });
  }

  function endUserLabel(status: EndUserRegistryStatus): string {
    switch (status) {
      case "registered":
        return "Registered";
      case "suspended":
        return "Suspended";
      case "unlisted":
        return "Not Registered";
      case "closed":
        return "Closed";
      default:
        return "Unchecked";
    }
  }

  function endUserBadgeClass(status: EndUserRegistryStatus): string {
    switch (status) {
      case "registered":
        return "member";
      case "suspended":
        return "alert";
      case "unlisted":
        return "warn";
      default:
        return "muted";
    }
  }

  /** A job or a sale goes out once, and waits for the operation to be read again. */
  const sentWork = sentWords(() => operationView, () => []);
  function takeWork(work: WorkAct): void {
    if (work.command === null || sentWork.out || !twice.press(work.command, work.names)) return;
    act(work.command, NETWORK_FEED, OPERATION_SECTION);
    sentWork.send(work.command, () => {});
  }

  function formatSigned(n: number | null): string {
    if (n === null) return UNKNOWN;
    return n >= 0 ? `+${n}` : `${n}`;
  }

  function segmentSlots(total: number): number[] {
    const count = Math.max(1, Math.min(16, total));
    return Array.from({ length: count }, (_, i) => i);
  }

  function clockUrgency(filled: number, segments: number): "done" | "critical" | "warn" | "steady" {
    if (segments <= 0) return "steady";
    if (filled >= segments) return "done";
    const ratio = filled / segments;
    if (ratio >= 0.75) return "critical";
    if (ratio >= 0.5) return "warn";
    return "steady";
  }

  /** How full the tank farm is of what decides the operation, or null when that is unknown. */
  function farmPercent({ level, target }: { level: number | null; target: number | null }): number | null {
    if (level === null || target === null || target <= 0) return null;
    return Math.max(0, Math.min(100, Math.round((level / target) * 100)));
  }
</script>

<!-- The newest page of something that is only read, and the pages of its archive. Page 0 is the newest archived one. -->
{#snippet pages(label: string, page: number | null, open: (page: number | null) => void)}
  <div class="wm-chron-nav">
    <button type="button" class="wm-btn-accent" onclick={() => open(null)}>{label}</button>
    {#if page !== null && page > 0}
      <button type="button" class="wm-btn-ghost" onclick={() => open(page - 1)}>Newer Page</button>
    {/if}
    <button type="button" class="wm-btn-ghost" onclick={() => open(page === null ? 0 : page + 1)}>
      {page === null ? "Archive" : "Older Page"}
    </button>
  </div>
{/snippet}

{#snippet cut(list: unknown)}
  {#if cutLine(list)}<div class="wm-card-sub">{cutLine(list)}</div>{/if}
{/snippet}

{#snippet standingBar(standing: Standing, wide: boolean)}
  <div class={wide ? "" : "wm-standing-row"}>
    <span class="wm-band tone-{standing.tone}">{standing.band}</span>
    <span class="wm-score tone-{standing.tone}">
      {wide ? `(${formatSigned(standing.score)} / 100)` : formatSigned(standing.score)}
    </span>
  </div>
  {#if standing.score !== null}
    <div class="wm-meter-track" class:wide aria-label={`Standing ${standing.score}`}>
      <div class="wm-meter-mid"></div>
      <div class="wm-meter-fill tone-{standing.tone}" style={`width: ${standing.percent}%`}></div>
    </div>
  {/if}
{/snippet}

{#snippet told(lines: readonly string[], lead: boolean)}
  {#if lines.length > 0}
    <div class="wm-dossier-block">
      {#each lines as line, idx (idx)}
        <div class="wm-dossier-line" class:lead={lead && idx === 0}>{line}</div>
      {/each}
    </div>
  {/if}
{/snippet}

<!-- A scene, and what its driver can do. One that is over is only read: people still answer how it ended. -->
{#snippet sceneBox(scene: unknown)}
  {@const card = sceneCard(scene)}
  {@const over = sceneIsOver(scene)}
  <div class="wm-op-card" class:live={!over}>
    <div class="wm-card-top">
      <span class="wm-card-name">{card.title}</span>
      <span class="wm-badge" class:warn={card.paused} class:member={!card.paused && !over}>{card.status}</span>
    </div>
    {#if !over}
      <p class="wm-prose accent">{card.turn}</p>
      {#each card.notes as note, i (i)}
        <p class="wm-prose">{note}</p>
      {/each}
    {/if}

    {#if card.participants.length > 0}
      <div class="wm-subhead">Turn Order</div>
      <div class="wm-receipts">
        {#each card.participants as p, idx (idx)}
          <div class="wm-receipt">
            <span class="wm-delta" class:pos={p.isCurrentTurn && !over}>#{idx + 1}</span>
            <span class="wm-receipt-reason">{p.name}</span>
            {#if p.isCurrentTurn && !over}
              <span class="wm-badge member">Current Turn</span>
            {/if}
          </div>
        {/each}
      </div>
    {/if}

    {#if card.consent.length > 0}
      <div class="wm-subhead">Consent Record</div>
      {@render told(card.consent, false)}
    {/if}

    {#if !over}
      <div class="wm-fine-actions">
        <button type="button" class="wm-btn-accent" onclick={() => runTimestop("next")}>
          Next Turn
        </button>
        <button
          type="button"
          class="wm-btn-ghost"
          onclick={() => runTimestop(card.paused ? "resume" : "pause")}
        >
          {card.paused ? "Resume" : "Pause"}
        </button>
        <button type="button" class="wm-btn-ghost" onclick={() => runTimestop("rewind")}>
          Rewind
        </button>
        {#if canLeaveScene(scene, app.session.character?.id ?? null)}
          <button type="button" class="wm-btn-ghost" onclick={() => runTimestop("leave")}>
            {twice.armed(buildTimestopCommand("leave"), SCENE_ENDS.leave) ? "Confirm Leave?" : "Leave"}
          </button>
        {/if}
        <button type="button" class="wm-btn-close" onclick={() => runTimestop("end")}>
          {twice.armed(buildTimestopCommand("end"), SCENE_ENDS.end) ? "Confirm End Scene?" : "End Scene"}
        </button>
      </div>
    {/if}
  </div>
{/snippet}

<div class="wm-shell" role="dialog" aria-modal="true" aria-label="World Affairs Desk">
  <header class="wm-header">
    <div class="wm-title-group">
      <div class="wm-eyebrow">Corridor Intelligence &amp; Politics</div>
      <h2 class="wm-title">World Affairs Desk</h2>
    </div>
    <div class="wm-header-actions">
      <button
        type="button"
        class="wm-btn-ghost"
        disabled={activeTab === "reading"}
        onclick={refreshCurrentTab}
      >
        Refresh
      </button>
      <button type="button" class="wm-btn-close" onclick={onClose}>Close</button>
    </div>
  </header>

  <nav class="wm-tabs" aria-label="World Affairs sections">
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "factions"}
      onclick={() => selectTab("factions")}
    >
      Factions &amp; Standing
      {#if factionCount > 0}
        <span class="wm-pill">{factionCount}</span>
      {/if}
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "territory"}
      onclick={() => selectTab("territory")}
    >
      Territory &amp; Operation
      {#if operation?.isActive}
        <span class="wm-pill alert">Live</span>
      {:else if contestedCount > 0}
        <span class="wm-pill warn">{contestedCount}</span>
      {/if}
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "reading"}
      onclick={() => selectTab("reading")}
    >
      Clocks &amp; Chronicle
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "compliance"}
      onclick={() => selectTab("compliance")}
    >
      Record &amp; Tickets
      {#if fineCount > 0}
        <span class="wm-pill alert">{fineCount}</span>
      {:else if ticketCount > 0}
        <span class="wm-pill">{ticketCount}</span>
      {/if}
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "scene"}
      onclick={() => selectTab("scene")}
    >
      Scene &amp; Recap
      {#if inScene}
        <span class="wm-pill alert">Live</span>
      {/if}
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "intel"}
      onclick={() => selectTab("intel")}
    >
      Intel &amp; NPCs
      {#if intelCount > 0}
        <span class="wm-pill">{intelCount}</span>
      {/if}
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "build"}
      onclick={() => selectTab("build")}
    >
      Site Builder
      {#if proposalCount > 0}
        <span class="wm-pill">{proposalCount}</span>
      {/if}
    </button>
  </nav>

  <SecondPressLine {twice} />
  <div class="wm-body">
    {#if activeTab === "factions"}
      <div class="wm-split">
        <section class="wm-pane">
          <div class="wm-pane-title">Known Factions &amp; Reputation</div>
          <PortSection view={app.portFeeds.view(NETWORK_FEED, "factions")} onRefresh={refreshFeeds}>
            {#snippet children(factions)}
              {@const cards = factionCards(factions, memberships)}
              {#if cards.length === 0}
                <div class="wm-empty">{emptyLine(factions, "No factions are known.")}</div>
              {:else}
                <div class="wm-card-list">
                  {#each cards as fac, i (i)}
                    <button
                      type="button"
                      class="wm-faction-card"
                      class:selected={selectedFaction === fac.name}
                      onclick={() => (selectedFaction = fac.name)}
                    >
                      <div class="wm-card-top">
                        <span class="wm-card-name">{fac.name}</span>
                        <div class="wm-badges">
                          {#if fac.isHidden}
                            <span class="wm-badge alert">Hidden</span>
                          {/if}
                          {#if fac.title}
                            <span class="wm-badge member">{fac.title}</span>
                          {/if}
                        </div>
                      </div>
                      {#if fac.standing}
                        {@render standingBar(fac.standing, false)}
                      {:else}
                        <div class="wm-card-sub">Click to inspect charter, holdings, and standing.</div>
                      {/if}
                    </button>
                  {/each}
                </div>
                {@render cut(factions)}
              {/if}
            {/snippet}
          </PortSection>
        </section>

        <section class="wm-pane detail">
          <div class="wm-pane-title">
            {selectedFaction ? `${selectedFaction} — Dossier` : "Faction Dossier"}
          </div>
          {#if !selectedFaction}
            <div class="wm-empty">
              Select a faction on the left to inspect its charter, known members, holdings, declared
              stances, and your recent standing receipts.
            </div>
          {:else}
            <PortSection view={app.portFeeds.view(NETWORK_FEED, "factions", ofFaction)} onRefresh={refreshFeeds}>
              {#snippet children(found)}
                {@const one = dossier(found, memberships)}
                {#if !one}
                  <div class="wm-empty compact">No such faction.</div>
                {:else}
                  {#if one.standing}
                    <div class="wm-dossier-standing">{@render standingBar(one.standing, true)}</div>
                  {/if}
                  {@render told(one.lines, true)}
                  <!-- The feed has neither the end of a long charter nor the accounts of the faction. -->
                  <div class="wm-fine-actions">
                    <button type="button" class="wm-btn-ghost" onclick={() => read(`+faction ${selectedFaction}`)}>
                      Read Charter &amp; Accounts
                    </button>
                  </div>
                  <PortSection view={app.portFeeds.view(NETWORK_FEED, "regions")} onRefresh={refreshFeeds}>
                    {#snippet children(regions)}
                      {@render told(holdingLines(selectedFaction, regions), false)}
                    {/snippet}
                  </PortSection>
                  {#if one.membership}{@render told([one.membership], false)}{/if}
                  <PortSection view={app.portFeeds.view(NETWORK_FEED, "stances")} onRefresh={refreshFeeds}>
                    {#snippet children(stances)}
                      {@render told(stanceLines(selectedFaction, stances), false)}
                    {/snippet}
                  </PortSection>

                  <!-- A faction that keeps itself hidden tells nobody where they stand. -->
                  {#if one.standing}
                    <div class="wm-subhead">Standing Cause Receipts</div>
                    {#if one.receipts === null}
                      <div class="wm-empty compact">{UNKNOWN}</div>
                    {:else if one.receipts.length === 0}
                      <div class="wm-empty compact">
                        No recorded standing receipts yet for {selectedFaction}.
                      </div>
                    {:else}
                      <div class="wm-receipts">
                        {#each one.receipts as rec, i (i)}
                          <div class="wm-receipt" class:voided={rec.voided}>
                            <span class="wm-delta" class:pos={(rec.delta ?? 0) > 0} class:neg={(rec.delta ?? 0) < 0}>
                              {formatSigned(rec.delta)}
                            </span>
                            <span class="wm-receipt-reason">{rec.reason}</span>
                            <span class="wm-receipt-cause">{rec.cause}</span>
                            {#if rec.voided}
                              <span class="wm-badge muted">Voided</span>
                            {/if}
                          </div>
                        {/each}
                      </div>
                    {/if}
                  {/if}
                {/if}
              {/snippet}
            </PortSection>
          {/if}
        </section>
      </div>
    {:else if activeTab === "territory"}
      <div class="wm-split">
        <section class="wm-pane">
          <div class="wm-pane-title">Isidis Concession Operation</div>
          <PortSection view={operationView} onRefresh={refreshFeeds}>
            {#snippet children(section, frame)}
              {@const op = operationCard(section, frame)}
              {@const percent = farmPercent(op.farm)}
              <div class="wm-op-card" class:live={op.isActive}>
                <div class="wm-card-top">
                  <span class="wm-card-name">{op.title}</span>
                  <span class="wm-badge" class:alert={op.isActive}>{op.phase}</span>
                </div>
                {#each op.lines as line, i (i)}
                  <p class="wm-prose">{line}</p>
                {/each}

                {#if percent !== null}
                  <div class="wm-tank-box">
                    <div class="wm-standing-row">
                      <span>Occator Tank Farm ({op.farm.good})</span>
                      <span>{op.farm.level} / {op.farm.target} t</span>
                    </div>
                    <div class="wm-meter-track wide">
                      <div class="wm-meter-fill tone-warm" style={`width: ${percent}%`}></div>
                    </div>
                  </div>
                {/if}

                {#if op.clocks === null}
                  <div class="wm-card-sub">The clocks: {UNKNOWN}</div>
                {:else if op.clocks.length > 0}
                  <div class="wm-op-clocks">
                    {#each op.clocks as clk, idx (idx)}
                      <div class="wm-mini-clock urg-{clockUrgency(clk.filled ?? 0, clk.segments ?? 0)}">
                        <div class="wm-standing-row">
                          <span>{clk.title} ({clk.side})</span>
                          <span>{clk.filled ?? UNKNOWN} / {clk.segments ?? UNKNOWN}</span>
                        </div>
                        {#if clk.filled !== null && clk.segments !== null}
                          <div class="wm-pips compact">
                            {#each segmentSlots(clk.segments) as slot (slot)}
                              <div class="wm-pip" class:filled={slot < clk.filled}></div>
                            {/each}
                          </div>
                        {/if}
                      </div>
                    {/each}
                  </div>
                {/if}

                {#if op.work !== null}
                  <div class="wm-subhead">Work for It</div>
                  <div class="wm-work-list">
                    {#each op.work as job (job.key)}
                      <div class="wm-work-card">
                        <div class="wm-work-info">
                          <div class="wm-work-head">
                            <span class="wm-badge">{job.title}</span>
                            <span class="wm-work-pay">{job.pay}</span>
                          </div>
                          <div class="wm-card-sub">{job.detail}</div>
                          {#each whyOff(job.acts) as line (line)}
                            <div class="wm-card-sub">{line}</div>
                          {/each}
                        </div>
                        <div class="wm-fine-actions">
                          {#each job.acts as it, i (i)}
                            {#if it.offered}
                              {@const armed = twice.armed(it.command, it.names)}
                              <button
                                type="button"
                                class={armed ? "wm-btn-danger" : "wm-btn-accent"}
                                disabled={it.disabled || sentWork.out}
                                onclick={() => takeWork(it)}
                              >
                                {#if it.command !== null && sentWork.words === it.command}
                                  {SENT}
                                {:else}
                                  {armed ? `Confirm ${it.label}` : it.label}
                                {/if}
                              </button>
                            {/if}
                          {/each}
                        </div>
                      </div>
                    {/each}
                  </div>
                  {#if op.workNote}<div class="wm-card-sub">{op.workNote}</div>{/if}
                {/if}

                <div class="wm-holder-note">{op.holder}</div>
                {#if op.past.length > 0}
                  <div class="wm-subhead">Past Operations</div>
                  {@render told(op.past, false)}
                {/if}
              </div>
            {/snippet}
          </PortSection>
        </section>

        <section class="wm-pane">
          <div class="wm-pane-title">Corridor Territory Holdings</div>
          <PortSection view={app.portFeeds.view(NETWORK_FEED, "regions")} onRefresh={refreshFeeds}>
            {#snippet children(regions)}
              {@const cards = regionCards(regions)}
              {#if cards.length === 0}
                <div class="wm-empty">{emptyLine(regions, "No territory is mapped.")}</div>
              {:else}
                <div class="wm-card-list">
                  {#each cards as region, i (i)}
                    <div class="wm-territory-card" class:contested={region.contested}>
                      <div class="wm-card-top">
                        <span class="wm-card-name">{region.name}</span>
                        {#if region.holds === null}
                          <span class="wm-badge muted">{UNKNOWN}</span>
                        {:else if region.holds.length === 0}
                          <span class="wm-badge muted">Unclaimed</span>
                        {:else if region.contested}
                          <span class="wm-badge alert">Contested</span>
                        {:else}
                          <span class="wm-badge member">Held</span>
                        {/if}
                      </div>
                      {#each region.holds ?? [] as hold, hi (hi)}
                        <div class="wm-hold-row">
                          <span class="wm-hold-holder">{hold.holder}</span>
                          <span class="wm-badge muted">{hold.kind}</span>
                          <span class="wm-hold-since">since {hold.since}</span>
                        </div>
                        {#if hold.contestedBy === null || hold.contestedBy.length > 0}
                          <div class="wm-hold-contest">
                            Contested by: {hold.contestedBy?.join(", ") ?? UNKNOWN}
                          </div>
                        {/if}
                      {/each}
                      {#if region.footprint}
                        <div class="wm-card-sub">{region.footprint}</div>
                      {/if}
                    </div>
                  {/each}
                </div>
                {@render cut(regions)}
              {/if}
            {/snippet}
          </PortSection>
        </section>
      </div>
    {:else if activeTab === "compliance"}
      <div class="wm-split">
        <section class="wm-pane">
          <div class="wm-pane-title">Legal Record &amp; Registry Compliance</div>
          <div class="wm-fine-actions">
            <button type="button" class="wm-btn-accent" onclick={() => read("+record")}>Read Record</button>
          </div>
          <div class="wm-card-sub">
            The record shows below. Each unpaid fine of your own has a button here. {OWED_BY_AN_ORGANIZATION}
          </div>
          <PortSection view={app.portFeeds.view(FINANCE_FEED, "obligations")} onRefresh={refreshFeeds}>
            {#snippet children(obligations)}
              {#each fineCards(obligations) as fine, i (i)}
                {@const armed = twice.armed(buildPayFineCommand(fine.id), payNames(fine))}
                {#if fine.pay.offered}
                  <div class="wm-fine-actions">
                    <button
                      type="button"
                      class={armed ? "wm-btn-danger" : "wm-btn-accent"}
                      disabled={fine.pay.disabled}
                      onclick={() => payFine(fine)}
                    >
                      {armed ? "Confirm Pay" : `Pay ${fine.kind}`} #{fine.id} ({fine.amount})
                    </button>
                    {#if fine.pay.reason}<span class="wm-card-sub">{fine.pay.reason}</span>{/if}
                  </div>
                {/if}
              {/each}
              {#if finesNote(obligations)}<div class="wm-card-sub">{finesNote(obligations)}</div>{/if}
            {/snippet}
          </PortSection>

          <div class="wm-subhead">Class III End-User Registry</div>
          <div class="wm-op-card" class:live={comp.endUserStatus === "registered"}>
            <div class="wm-card-top">
              <span class="wm-card-name">
                {comp.endUserAccountId
                  ? `End-User Account #${comp.endUserAccountId}`
                  : "Class III End-User License"}
              </span>
              <span class={`wm-badge ${endUserBadgeClass(comp.endUserStatus)}`}>
                {endUserLabel(comp.endUserStatus)}
              </span>
            </div>
            {#if comp.endUserMessage}
              <p class="wm-prose">{comp.endUserMessage}</p>
            {:else}
              <p class="wm-prose">
                Required for licensed Class III ordnance and restricted hardware transfers.
              </p>
            {/if}
            {#if comp.endUserStatus === "unlisted" || comp.endUserStatus === "unknown"}
              <div class="wm-fine-actions">
                {#if comp.endUserPreviewArmed}
                  <button
                    type="button"
                    class="wm-btn-accent"
                    onclick={() => applyEndUser(true)}
                  >
                    Confirm Registration {comp.endUserFeeText ? `(${comp.endUserFeeText})` : ""}
                  </button>
                {:else}
                  <button
                    type="button"
                    class="wm-btn-ghost"
                    onclick={() => applyEndUser(false)}
                  >
                    Check Fee &amp; Apply
                  </button>
                {/if}
              </div>
            {/if}
          </div>
        </section>

        <section class="wm-pane detail">
          <div class="wm-chron-bar">
            <div class="wm-pane-title">Support Tickets &amp; Requests</div>
            <!-- The list below holds the reader's own. Staff read the rest of their queues here. -->
            <button type="button" class="wm-btn-ghost" onclick={() => read("+jobs")}>Read Queues</button>
          </div>

          <form
            class="wm-ticket-form"
            onsubmit={(e) => {
              e.preventDefault();
              submitSupportRequest();
            }}
          >
            <input
              type="text"
              class="wm-input"
              maxlength="80"
              placeholder="New request title (e.g. Stuck airlock)"
              aria-label="Support request title"
              bind:value={reqTitle}
            />
            <div class="wm-reply-bar">
              <input
                type="text"
                class="wm-input"
                maxlength="500"
                placeholder="Describe the issue or request..."
                aria-label="Support request details"
                bind:value={reqBody}
              />
              <button
                type="submit"
                class="wm-btn-accent"
                disabled={request.out || !reqTitle.trim() || !reqBody.trim()}
              >
                File Request
              </button>
            </div>
          </form>

          <PortSection view={app.portFeeds.view(OPERATIONS_FEED, "tickets", EVERY_TICKET)} onRefresh={refreshFeeds}>
            {#snippet children(tickets)}
              {@const cards = ticketCards(tickets)}
              {#if cards.length === 0}
                <div class="wm-empty compact">
                  {emptyLine(
                    tickets,
                    "You have opened no ticket, and none is assigned to you. Use the form above to file one.",
                  )}
                </div>
              {:else}
                <div class="wm-card-list">
                  {#each cards as ticket, i (i)}
                    <button
                      type="button"
                      class="wm-faction-card"
                      class:selected={selectedTicket === ticket.id}
                      onclick={() => selectTicket(ticket.id)}
                    >
                      <div class="wm-card-top">
                        <span class="wm-card-name">#{ticket.id} {ticket.title}</span>
                        <div class="wm-badges">
                          <span class="wm-badge muted">{ticket.queue}</span>
                          <span
                            class="wm-badge"
                            class:member={ticket.status === "Resolved"}
                            class:warn={ticket.status === "Open"}
                            class:alert={ticket.status === "Denied"}
                          >
                            {ticket.status}
                          </span>
                        </div>
                      </div>
                      <div class="wm-card-sub">
                        Opened by {ticket.opener} · Assignee: {ticket.assignee}
                      </div>
                    </button>
                  {/each}
                </div>
                {@render cut(tickets)}
              {/if}
            {/snippet}
          </PortSection>

          {#if selectedTicket}
            <PortSection view={thread} onRefresh={refreshFeeds}>
              {#snippet children(tickets, frame)}
                {@const ticket = ticketThread(tickets, frame)}
                {#if !ticket}
                  <div class="wm-empty compact">You have no ticket #{selectedTicket}.</div>
                {:else}
                  <div class="wm-subhead">Ticket #{ticket.id} [{ticket.queue}] — {ticket.title}</div>
                  <div class="wm-dossier-block">
                    <div class="wm-dossier-line lead">
                      Status: {ticket.status} · Opener: {ticket.opener} · Assignee: {ticket.assignee}
                    </div>
                    <div class="wm-dossier-line">{ticket.timing}</div>
                    {#if ticket.tags}
                      <div class="wm-dossier-line">Tags: {ticket.tags}</div>
                    {/if}
                  </div>

                  {#if ticket.comments === null}
                    <div class="wm-empty compact">Comments: {UNKNOWN}</div>
                  {:else if ticket.comments.length === 0}
                    <div class="wm-empty compact">No comments.</div>
                  {:else}
                    <div class="wm-receipts">
                      {#each ticket.comments as c, i (i)}
                        <div class="wm-comment-card">
                          <div class="wm-standing-row">
                            <span>#{c.index} {c.author}</span>
                            <span class="wm-hold-since">{c.age}</span>
                          </div>
                          <p class="wm-prose">{c.text}</p>
                        </div>
                        {#if c.index === 1 && ticket.leftOut > 0}
                          <div class="wm-card-sub">{ticket.leftOut} more not shown.</div>
                        {/if}
                      {/each}
                    </div>
                  {/if}
                  {#if ticket.isClosed}
                    <div class="wm-card-sub">
                      This ticket is closed and takes no reply. File a new request if you need more.
                    </div>
                  {/if}
                  <!-- Words that the server refused stay to be read, also when the ticket was closed meanwhile. -->
                  {#if !ticket.isClosed || replyBody}
                    <form
                      class="wm-reply-bar"
                      onsubmit={(e) => {
                        e.preventDefault();
                        submitTicketReply();
                      }}
                    >
                      <input
                        type="text"
                        class="wm-input"
                        maxlength="500"
                        placeholder={`Reply on ticket #${selectedTicket}...`}
                        aria-label="Ticket comment reply"
                        bind:value={replyBody}
                      />
                      <button
                        type="submit"
                        class="wm-btn-accent"
                        disabled={ticket.isClosed || sentReply.out || !replyBody.trim()}
                      >
                        Reply
                      </button>
                    </form>
                  {/if}
                {/if}
              {/snippet}
            </PortSection>
          {/if}
        </section>
      </div>
    {:else if activeTab === "scene"}
      <div class="wm-split">
        <section class="wm-pane">
          <div class="wm-pane-title">Turn-Based Roleplay Scene</div>

          {#if sceneView.state === "not_here" || lastScene}
            {#if lastScene}{@render sceneBox(lastScene)}{/if}
            <div class="wm-empty compact">{noSceneLine(app.roomView?.ambient?.["scene"], lastScene)}</div>
            <div class="wm-fine-actions">
              <button
                type="button"
                class="wm-btn-accent"
                onclick={() => runTimestop("start")}
              >
                Start Timestop
              </button>
            </div>
          {:else}
            <PortSection view={sceneView} onRefresh={refreshFeeds}>
              {#snippet children(scene)}
                {@render sceneBox(scene)}
              {/snippet}
            </PortSection>
          {/if}
        </section>

        <section class="wm-pane detail">
          <div class="wm-chron-bar">
            <div class="wm-pane-title">Witnessed Scene Recap</div>
            <button type="button" class="wm-btn-ghost" onclick={() => read("+timestop/log")}>Read Timeline</button>
            {@render pages("Read Recap", recapPage, readRecap)}
          </div>
        </section>
      </div>
    {:else if activeTab === "intel"}
      <div class="wm-split">
        <section class="wm-pane">
          <div class="wm-chron-bar">
            <div class="wm-pane-title">Informant Intel Log</div>
            <button
              type="button"
              class="wm-btn-close"
              onclick={handleClearIntel}
            >
              {twice.armed(buildIntelClearCommand(), CLEAR_INTEL_NAMES) ? "Confirm Clear Personal" : "Clear Personal"}
            </button>
          </div>

          <form
            class="wm-reply-bar"
            onsubmit={(e) => {
              e.preventDefault();
              intelSubject = intelFilter.trim();
            }}
          >
            <input
              type="text"
              class="wm-input"
              maxlength="64"
              placeholder="Filter intel by subject name..."
              aria-label="Filter informant intel subject"
              bind:value={intelFilter}
            />
            <button type="submit" class="wm-btn-ghost">Filter</button>
          </form>

          <PortSection view={app.portFeeds.view(INTEL_FEED, WHOLE)} onRefresh={refreshFeeds}>
            {#snippet children(intel)}
              {@const cards = intelCards(intel, Date.now() / 1_000, intelSubject)}
              {#if cards.length === 0}
                <div class="wm-empty compact">
                  {emptyLine(
                    (intel as { records?: unknown }).records,
                    intelSubject
                      ? `No intel on file about ${intelSubject}.`
                      : "You have no intel on file. Your informants report here when they have something to tell you.",
                  )}
                </div>
              {:else}
                <div class="wm-card-list">
                  {#each cards as rec, ii (ii)}
                    <div class="wm-territory-card">
                      <div class="wm-card-top">
                        <span class="wm-card-name">{rec.subject}</span>
                        <div class="wm-badges">
                          <span class="wm-badge">{rec.kind}</span>
                          <span class="wm-badge muted">{rec.ago} ago</span>
                          {#if rec.pool}
                            <span class="wm-badge member">To {rec.pool}</span>
                          {/if}
                        </div>
                      </div>
                      <p class="wm-prose">{rec.detail}</p>
                      <div class="wm-card-sub">
                        {rec.room ? `In ${rec.room} · ` : ""}Source: {rec.provenance}
                      </div>
                    </div>
                  {/each}
                </div>
              {/if}
            {/snippet}
          </PortSection>
        </section>

        <section class="wm-pane detail">
          <div class="wm-pane-title">Private NPC Trust &amp; Authored Lore</div>

          {#if presentNpcs.length > 0}
            <div class="wm-subhead">Present in Room</div>
            <div class="wm-fine-actions">
              {#each presentNpcs as actor (actor.id)}
                <button
                  type="button"
                  class="wm-btn-ghost"
                  class:active={npcTarget.toLowerCase() === actor.name.toLowerCase()}
                  onclick={() => pickPresentNpc(actor.name)}
                >
                  {actor.name}
                </button>
              {/each}
            </div>
          {/if}

          <form
            class="wm-reply-bar"
            onsubmit={(e) => {
              e.preventDefault();
              read(buildNpcRelationshipCommand(npcTarget));
            }}
          >
            <input
              type="text"
              class="wm-input"
              maxlength="64"
              placeholder="Present NPC name..."
              aria-label="Present NPC name for private query"
              bind:value={npcTarget}
            />
            <button
              type="submit"
              class="wm-btn-accent"
              disabled={!npcTarget.trim()}
            >
              Read Relationship
            </button>
          </form>

          <div class="wm-subhead">Ask Private Authored Lore</div>
          <form
            class="wm-reply-bar"
            onsubmit={(e) => {
              e.preventDefault();
              read(buildNpcLoreCommand(npcTarget, npcLoreTopic));
            }}
          >
            <input
              type="text"
              class="wm-input"
              maxlength="128"
              placeholder="Exact lore topic (e.g. ceres charter)..."
              aria-label="Private NPC lore topic"
              bind:value={npcLoreTopic}
            />
            <button
              type="submit"
              class="wm-btn-accent"
              disabled={!npcTarget.trim() || !npcLoreTopic.trim()}
            >
              Ask Lore
            </button>
          </form>

        </section>
      </div>
    {:else if activeTab === "build"}
      <div class="wm-split">
        <section class="wm-pane">
          <div class="wm-pane-title">Propose a New Neighborhood Site</div>
          <div class="wm-fine-actions">
            {#each BUILD_KIND_PRESETS as preset (preset)}
              <button
                type="button"
                class="wm-btn-ghost"
                class:active={buildKind === preset}
                onclick={() => (buildKind = preset)}
              >
                {preset[0]?.toUpperCase() + preset.slice(1)}
              </button>
            {/each}
          </div>

          <PortSection view={app.portFeeds.view(BUILD_FEED, "places")} onRefresh={refreshFeeds}>
            {#snippet children(places, frame)}
              {@const cards = placeCards(places)}
              {@const place = cards.find((card) => card.id === buildWhere) ?? cards[0]}
              {#if !place}
                <div class="wm-empty compact">{emptyLine(places, "No neighborhood takes sites now.")}</div>
              {:else}
                {@const long = tooLong(buildProse, frame["max_brief_bytes"])}
                {@render told(cards.map((card) => card.line), false)}
                <form
                  class="wm-ticket-form"
                  onsubmit={(e) => {
                    e.preventDefault();
                    submitBuildProposal(place);
                  }}
                >
                  <div class="wm-reply-bar">
                    <input
                      type="text"
                      class="wm-input"
                      placeholder="Site kind, one word (e.g. shop, park)..."
                      aria-label="Site proposal kind"
                      bind:value={buildKind}
                    />
                    <select
                      class="wm-input"
                      aria-label="Site proposal neighborhood"
                      bind:value={() => place.id, (id) => (buildWhere = id)}
                    >
                      {#each cards as card, i (i)}
                        <option value={card.id}>{card.name}</option>
                      {/each}
                    </select>
                  </div>
                  <div class="wm-reply-bar">
                    <input
                      type="text"
                      class="wm-input"
                      placeholder="Describe the site atmosphere, layout, and purpose..."
                      aria-label="Site proposal description"
                      bind:value={buildProse}
                    />
                    {#if place.gate.offered}
                      <button
                        type="submit"
                        class="wm-btn-accent"
                        disabled={place.gate.disabled ||
                          sentBrief.out ||
                          long !== "" ||
                          placeCommand(buildKind, place.id, buildProse) === null}
                      >
                        Propose
                      </button>
                    {/if}
                  </div>
                  {#each whyOff([{ ...place.gate, label: "Propose", command: null }]) as line (line)}
                    <div class="wm-card-sub">{line}</div>
                  {/each}
                  {#if long}<div class="wm-card-sub">{long}</div>{/if}
                </form>
                {@render cut(places)}
              {/if}
            {/snippet}
          </PortSection>

          <div class="wm-subhead">Your Proposals</div>
          <PortSection view={app.portFeeds.view(BUILD_FEED, "proposals")} onRefresh={refreshFeeds}>
            {#snippet children(proposals)}
              {@const cards = proposalCards(proposals)}
              {#if cards.length === 0}
                <div class="wm-empty compact">
                  {emptyLine(proposals, "You have no proposal. Describe a site above, and the building agent plans it.")}
                </div>
              {:else}
                <div class="wm-card-list">
                  {#each cards as prop, i (i)}
                    <button
                      type="button"
                      class="wm-faction-card"
                      class:selected={selectedProposal === prop.id}
                      onclick={() => (selectedProposal = prop.id)}
                    >
                      <div class="wm-card-top">
                        <span class="wm-card-name">{prop.title}</span>
                        <span class="wm-badge {prop.tone}">{prop.status}</span>
                      </div>
                      <div class="wm-card-sub">{prop.asked}</div>
                    </button>
                  {/each}
                </div>
              {/if}
              {@render cut(proposals)}
            {/snippet}
          </PortSection>

          <div class="wm-subhead">Your Standing</div>
          <PortSection view={app.portFeeds.view(BUILD_FEED, "standing")} onRefresh={refreshFeeds}>
            {#snippet children(standing)}
              <div class="wm-card-sub">{standingLine(standing)}</div>
              {#each requestCards(standing) as request, i (i)}
                <div class="wm-standing-row">
                  <span>{request.line}</span>
                  {#if request.ticket}
                    <button type="button" class="wm-btn-ghost" onclick={() => readTicket(request.ticket)}>
                      Read Ticket #{request.ticket}
                    </button>
                  {/if}
                </div>
              {/each}
              {#if requestsNote(standing)}<div class="wm-card-sub">{requestsNote(standing)}</div>{/if}
            {/snippet}
          </PortSection>
        </section>

        <section class="wm-pane detail">
          {#if selectedProposal === ""}
            <div class="wm-pane-title">Proposal Blueprint &amp; Q&amp;A</div>
            <div class="wm-empty compact">
              Select one of your proposals on the left to read its plan, what the check found, and what the building agent asks.
            </div>
          {:else}
            <PortSection view={proposalView} onRefresh={refreshFeeds}>
              {#snippet children(proposals, frame)}
                {@const sel = proposalDetail(proposals)}
                {#if !sel}
                  <div class="wm-empty compact">You have no proposal #{selectedProposal}.</div>
                {:else}
                  <div class="wm-pane-title">{sel.title} — {sel.status}</div>
                  <div class="wm-dossier-block">
                    <div class="wm-dossier-line lead">{sel.asked}</div>
                    {#each sel.lines as line, i (i)}
                      <div class="wm-dossier-line">{line}</div>
                    {/each}
                  </div>
                  <div class="wm-fine-actions">
                    {#each [sel.build, sel.withdraw] as it (it.label)}
                      {#if it.offered}
                        {@const armed = twice.armed(it.command, it.names)}
                        <button
                          type="button"
                          class={armed ? "wm-btn-danger" : "wm-btn-accent"}
                          disabled={it.disabled || sentBuild.out}
                          onclick={() => actOnProposal(it)}
                        >
                          {#if it.command !== null && sentBuild.words === it.command}
                            {SENT}
                          {:else}
                            {armed ? `Confirm ${it.label}` : it.label}
                          {/if}
                        </button>
                      {/if}
                    {/each}
                  </div>
                  {#each sel.reasons as line (line)}
                    <div class="wm-card-sub">{line}</div>
                  {/each}
                  <div class="wm-card-sub">{WHOSE_WORDS}</div>

                  {#if sel.questions === null}
                    <div class="wm-subhead">The Building Agent Asks</div>
                    <div class="wm-empty compact">{emptyLine(null, "")}</div>
                  {:else if sel.questions.length > 0}
                    <div class="wm-subhead">The Building Agent Asks</div>
                    <div class="wm-card-list">
                      {#each sel.questions as q, i (i)}
                        {@const key = `${sel.id}/${q.number}`}
                        {@const draft = buildAnswerDrafts[key] ?? ""}
                        {@const long = tooLong(draft, frame["max_answer_bytes"])}
                        <div class="wm-comment-card">
                          <span>{q.number}. {q.text}</span>
                          <p class="wm-prose">{q.answer}</p>
                          <!-- Words that the server refused stay to be read, also when it takes none any more. -->
                          {#if q.gate.offered && (!q.gate.disabled || draft)}
                            <form
                              class="wm-reply-bar"
                              onsubmit={(e) => {
                                e.preventDefault();
                                submitBuildAnswer(sel.id, q.number);
                              }}
                            >
                              <input
                                type="text"
                                class="wm-input"
                                placeholder={`Answer question ${q.number}...`}
                                aria-label={`Answer for proposal question ${q.number}`}
                                bind:value={() => draft, (text) => (buildAnswerDrafts[key] = text)}
                              />
                              <button
                                type="submit"
                                class="wm-btn-accent"
                                disabled={q.gate.disabled ||
                                  sentToAgent.out ||
                                  long !== "" ||
                                  answerCommand(sel.id, q.number, draft) === null}
                              >
                                Answer
                              </button>
                            </form>
                          {/if}
                          {#if long}<div class="wm-card-sub">{long}</div>{/if}
                        </div>
                      {/each}
                    </div>
                    {#if sel.questionsCut}<div class="wm-card-sub">{sel.questionsCut}</div>{/if}
                  {/if}

                  {#each sel.told as part (part.title)}
                    <div class="wm-subhead">{part.title}</div>
                    {@render told(part.lines, false)}
                  {/each}

                  {#if sel.feedback.offered && (!sel.feedback.disabled || buildFeedbackDrafts[sel.id])}
                    {@const draft = buildFeedbackDrafts[sel.id] ?? ""}
                    {@const long = tooLong(draft, frame["max_answer_bytes"])}
                    <form
                      class="wm-reply-bar"
                      onsubmit={(e) => {
                        e.preventDefault();
                        submitBuildFeedback(sel.id);
                      }}
                    >
                      <input
                        type="text"
                        class="wm-input"
                        placeholder="Tell the building agent what to change..."
                        aria-label="Site proposal feedback"
                        bind:value={() => draft, (text) => (buildFeedbackDrafts[sel.id] = text)}
                      />
                      <button
                        type="submit"
                        class="wm-btn-ghost"
                        disabled={sel.feedback.disabled ||
                          sentToAgent.out ||
                          long !== "" ||
                          feedbackCommand(sel.id, draft) === null}
                      >
                        Send Feedback
                      </button>
                    </form>
                    {#if long}<div class="wm-card-sub">{long}</div>{/if}
                  {/if}
                {/if}
              {/snippet}
            </PortSection>
          {/if}
        </section>
      </div>
    {:else}
      <section class="wm-pane full">
        <div class="wm-pane-title">Faction Progress Clocks</div>
        <div class="wm-fine-actions">
          <button type="button" class="wm-btn-accent" onclick={() => read("+clocks")}>Read Clocks</button>
        </div>
        <div class="wm-chron-bar">
          <div class="wm-pane-title">Corridor Chronicle</div>
          {@render pages("Read Chronicle", chroniclePage, readChronicle)}
        </div>
      </section>
    {/if}
  </div>
</div>

<style>
  .wm-shell {
    width: min(980px, 94vw);
    max-height: 86vh;
    display: flex;
    flex-direction: column;
    background: linear-gradient(165deg, rgba(10, 20, 34, 0.98), rgba(6, 13, 24, 0.99));
    border: 1px solid rgba(92, 212, 232, 0.34);
    border-radius: 12px;
    box-shadow: 0 24px 64px rgba(0, 0, 0, 0.72);
    color: #e6f2fa;
    overflow: hidden;
  }

  .wm-header {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 14px 18px 12px;
    border-bottom: 1px solid rgba(92, 212, 232, 0.22);
    background: rgba(14, 28, 46, 0.75);
  }

  .wm-eyebrow {
    font-size: 0.7rem;
    letter-spacing: 0.1em;
    text-transform: uppercase;
    color: #6ce4dc;
    font-weight: 700;
  }

  .wm-title {
    margin: 2px 0 0;
    font-size: 1.15rem;
    font-weight: 700;
    color: #f0f8ff;
  }

  .wm-header-actions {
    display: flex;
    gap: 8px;
  }

  .wm-tabs {
    display: flex;
    gap: 6px;
    padding: 10px 18px;
    border-bottom: 1px solid rgba(110, 170, 210, 0.16);
    background: rgba(8, 16, 28, 0.7);
    flex-wrap: wrap;
  }

  .wm-tab {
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
    transition: background 0.15s, border-color 0.15s, color 0.15s;
  }

  .wm-tab:hover {
    background: rgba(26, 48, 72, 0.85);
    color: #eef7ff;
  }

  .wm-tab.active {
    background: rgba(30, 96, 120, 0.68);
    border-color: rgba(96, 232, 224, 0.68);
    color: #ffffff;
  }

  .wm-pill {
    padding: 1px 6px;
    border-radius: 999px;
    font-size: 0.72rem;
    background: rgba(120, 200, 235, 0.22);
    color: #c8f1ff;
  }

  .wm-pill.alert {
    background: rgba(235, 86, 98, 0.32);
    color: #ffc8cc;
  }

  .wm-pill.warn {
    background: rgba(242, 174, 62, 0.28);
    color: #ffe3ad;
  }

  .wm-body {
    padding: 14px 18px 18px;
    overflow-y: auto;
    flex: 1;
    min-height: 360px;
  }

  .wm-split {
    display: grid;
    grid-template-columns: minmax(280px, 1fr) minmax(300px, 1.1fr);
    gap: 14px;
  }

  @media (max-width: 720px) {
    .wm-split {
      grid-template-columns: 1fr;
    }
  }

  .wm-pane {
    background: rgba(10, 19, 32, 0.78);
    border: 1px solid rgba(110, 170, 210, 0.16);
    border-radius: 9px;
    padding: 12px;
    display: flex;
    flex-direction: column;
    gap: 10px;
  }

  .wm-pane.full {
    min-height: 340px;
  }

  .wm-pane-title {
    font-size: 0.78rem;
    font-weight: 700;
    letter-spacing: 0.08em;
    text-transform: uppercase;
    color: #79d8e8;
  }

  .wm-subhead {
    margin-top: 6px;
    font-size: 0.74rem;
    font-weight: 700;
    letter-spacing: 0.07em;
    text-transform: uppercase;
    color: #9ec0d8;
  }

  .wm-card-list {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }

  .wm-faction-card,
  .wm-territory-card,
  .wm-op-card {
    text-align: left;
    background: rgba(16, 30, 48, 0.78);
    border: 1px solid rgba(112, 174, 216, 0.22);
    border-radius: 8px;
    padding: 10px 12px;
    color: inherit;
    display: flex;
    flex-direction: column;
    gap: 6px;
  }

  .wm-faction-card {
    cursor: pointer;
    transition: border-color 0.15s, background 0.15s;
  }

  .wm-faction-card:hover {
    border-color: rgba(100, 224, 232, 0.52);
    background: rgba(22, 42, 66, 0.88);
  }

  .wm-faction-card.selected {
    border-color: rgba(94, 238, 224, 0.82);
    background: rgba(24, 58, 78, 0.85);
  }

  .wm-territory-card.contested,
  .wm-op-card.live {
    border-color: rgba(245, 166, 76, 0.56);
  }

  .wm-card-top {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
  }

  .wm-card-name {
    font-weight: 700;
    font-size: 0.92rem;
    color: #f0f8ff;
  }

  .wm-card-sub {
    font-size: 0.78rem;
    color: #9bb8cf;
  }

  .wm-badges {
    display: flex;
    flex-wrap: wrap;
    gap: 5px;
  }

  .wm-badge {
    font-size: 0.69rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    padding: 2px 7px;
    border-radius: 5px;
    background: rgba(64, 152, 198, 0.28);
    color: #b8ecff;
  }

  .wm-badge.member {
    background: rgba(58, 196, 146, 0.26);
    color: #98f7cf;
  }

  .wm-badge.muted {
    background: rgba(120, 150, 180, 0.2);
    color: #b0c8dc;
  }

  .wm-badge.alert {
    background: rgba(235, 84, 96, 0.28);
    color: #ffc2c8;
  }

  .wm-badge.warn {
    background: rgba(238, 174, 62, 0.26);
    color: #ffe2a8;
  }

  .wm-standing-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    font-size: 0.8rem;
    font-weight: 600;
  }

  .tone-allied {
    color: #55ecff;
  }

  .tone-warm {
    color: #62eb9e;
  }

  .tone-neutral {
    color: #9fc0d8;
  }

  .tone-cold {
    color: #ffaa5e;
  }

  .tone-hostile {
    color: #ff6674;
  }

  .wm-meter-track {
    position: relative;
    height: 7px;
    border-radius: 999px;
    background: rgba(10, 18, 28, 0.9);
    border: 1px solid rgba(112, 165, 204, 0.22);
    overflow: hidden;
  }

  .wm-meter-track.wide {
    height: 9px;
  }

  .wm-meter-mid {
    position: absolute;
    left: 50%;
    top: 0;
    bottom: 0;
    width: 1px;
    background: rgba(255, 255, 255, 0.26);
  }

  .wm-meter-fill {
    height: 100%;
    border-radius: 999px;
    transition: width 0.25s ease;
  }

  .wm-meter-fill.tone-allied {
    background: linear-gradient(90deg, #28a6cc, #55ecff);
  }

  .wm-meter-fill.tone-warm {
    background: linear-gradient(90deg, #289e6e, #62eb9e);
  }

  .wm-meter-fill.tone-neutral {
    background: linear-gradient(90deg, #4f6c86, #8cb0cc);
  }

  .wm-meter-fill.tone-cold {
    background: linear-gradient(90deg, #c26a26, #ffaa5e);
  }

  .wm-meter-fill.tone-hostile {
    background: linear-gradient(90deg, #b82c3a, #ff6674);
  }

  .wm-dossier-standing {
    display: flex;
    flex-direction: column;
    gap: 6px;
    padding: 8px 10px;
    border-radius: 7px;
    background: rgba(15, 28, 44, 0.85);
  }

  .wm-dossier-block {
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 8px 10px;
    border-radius: 7px;
    background: rgba(8, 16, 26, 0.72);
    font-size: 0.82rem;
    line-height: 1.42;
    color: #d6e7f4;
  }

  .wm-dossier-line {
    white-space: pre-wrap;
  }

  .wm-dossier-line.lead {
    font-weight: 700;
    color: #ffffff;
  }

  .wm-receipts {
    display: flex;
    flex-direction: column;
    gap: 5px;
  }

  .wm-receipt {
    display: flex;
    align-items: center;
    gap: 8px;
    flex-wrap: wrap;
    padding: 6px 9px;
    border-radius: 6px;
    background: rgba(15, 28, 44, 0.72);
    font-size: 0.79rem;
  }

  .wm-receipt.voided {
    opacity: 0.58;
    text-decoration: line-through;
  }

  .wm-delta {
    font-weight: 800;
    min-width: 34px;
  }

  .wm-delta.pos {
    color: #62eb9e;
  }

  .wm-delta.neg {
    color: #ff6c78;
  }

  .wm-receipt-reason {
    flex: 1;
    color: #e4f0fa;
  }

  .wm-receipt-cause {
    font-family: ui-monospace, SFMono-Regular, Menlo, Consolas, monospace;
    font-size: 0.73rem;
    color: #88aec9;
  }

  .wm-pips {
    display: flex;
    gap: 4px;
    margin-top: 2px;
  }

  .wm-pip {
    flex: 1;
    height: 11px;
    border-radius: 3px;
    background: rgba(12, 22, 34, 0.92);
    border: 1px solid rgba(114, 174, 214, 0.24);
  }

  .wm-pips.compact .wm-pip {
    height: 8px;
  }

  .urg-steady .wm-pip.filled {
    background: linear-gradient(180deg, #5ce4f2, #2692b8);
    border-color: #7bf0fa;
  }

  .urg-warn .wm-pip.filled {
    background: linear-gradient(180deg, #ffce66, #cc8224);
    border-color: #ffe094;
  }

  .urg-critical .wm-pip.filled,
  .urg-done .wm-pip.filled {
    background: linear-gradient(180deg, #ff747e, #c43040);
    border-color: #ff9ca4;
  }

  .wm-prose {
    margin: 0;
    font-size: 0.82rem;
    line-height: 1.44;
    color: #d6e7f4;
  }

  .wm-prose.accent {
    color: #ffe29c;
    font-weight: 600;
  }

  .wm-tank-box,
  .wm-mini-clock {
    display: flex;
    flex-direction: column;
    gap: 5px;
    padding: 8px 10px;
    border-radius: 7px;
    background: rgba(9, 18, 30, 0.78);
  }

  .wm-op-clocks,
  .wm-work-list {
    display: flex;
    flex-direction: column;
    gap: 7px;
  }

  .wm-work-card {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    padding: 8px 10px;
    border-radius: 7px;
    background: rgba(14, 29, 46, 0.86);
    border: 1px solid rgba(92, 200, 215, 0.28);
  }

  .wm-work-info {
    display: flex;
    flex-direction: column;
    gap: 3px;
  }

  .wm-work-head {
    display: flex;
    align-items: center;
    gap: 8px;
  }

  .wm-work-pay {
    font-weight: 700;
    font-size: 0.82rem;
    color: #72f0ad;
  }

  .wm-holder-note {
    margin-top: 4px;
    padding-top: 8px;
    border-top: 1px solid rgba(110, 170, 210, 0.16);
    font-size: 0.79rem;
    color: #a9c7de;
  }

  .wm-hold-row {
    display: flex;
    align-items: center;
    gap: 7px;
    flex-wrap: wrap;
    font-size: 0.82rem;
  }

  .wm-hold-holder {
    font-weight: 600;
    color: #dff0fc;
  }

  .wm-hold-since {
    font-size: 0.76rem;
    color: #8eb0c9;
  }

  .wm-hold-contest {
    font-size: 0.78rem;
    color: #ffb072;
    font-weight: 600;
  }

  .wm-chron-bar {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
    flex-wrap: wrap;
  }

  .wm-chron-nav {
    display: flex;
    gap: 6px;
  }

  .wm-empty {
    padding: 20px 14px;
    text-align: center;
    font-size: 0.83rem;
    color: #8eb0ca;
    background: rgba(8, 16, 28, 0.56);
    border-radius: 7px;
    border: 1px dashed rgba(110, 170, 210, 0.22);
  }

  .wm-empty.compact {
    padding: 12px;
  }

  .wm-btn-ghost,
  .wm-btn-close,
  .wm-btn-accent {
    border-radius: 7px;
    padding: 6px 12px;
    font-size: 0.78rem;
    font-weight: 700;
    cursor: pointer;
    border: 1px solid rgba(116, 180, 220, 0.32);
    background: rgba(20, 38, 58, 0.85);
    color: #e2f2ff;
  }

  .wm-btn-ghost:hover,
  .wm-btn-ghost.active {
    background: rgba(34, 88, 114, 0.78);
    border-color: rgba(96, 232, 224, 0.6);
  }

  .wm-btn-close {
    background: rgba(128, 40, 48, 0.72);
    border-color: rgba(235, 112, 122, 0.48);
  }

  .wm-btn-close:hover {
    background: rgba(164, 52, 62, 0.85);
  }

  .wm-btn-accent {
    background: rgba(28, 134, 112, 0.85);
    border-color: rgba(96, 238, 198, 0.62);
    color: #ffffff;
  }

  .wm-btn-accent:hover {
    background: rgba(38, 166, 138, 0.92);
  }

  .wm-btn-accent:disabled {
    opacity: 0.45;
    cursor: not-allowed;
  }

  .wm-fine-actions {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
    margin-top: 4px;
  }

  .wm-ticket-form {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }

  .wm-reply-bar {
    display: flex;
    gap: 6px;
    align-items: center;
  }

  .wm-input {
    flex: 1;
    min-width: 0;
    padding: 6px 9px;
    border-radius: 6px;
    border: 1px solid rgba(112, 174, 216, 0.28);
    background: rgba(7, 14, 24, 0.9);
    color: #eaf5ff;
    font-size: 0.8rem;
  }

  .wm-input:focus {
    outline: none;
    border-color: rgba(94, 232, 224, 0.72);
  }

  .wm-comment-card {
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 7px 10px;
    border-radius: 6px;
    background: rgba(14, 26, 42, 0.82);
    border: 1px solid rgba(110, 170, 210, 0.16);
  }
</style>
