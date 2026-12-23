<script lang="ts">
  // Wave O + Wave R: Visual World Affairs Desk — Factions & Reputation, Progress Clocks,
  // Territory Control & Isidis Operation, Corridor Chronicle, and Compliance / Support Tickets.

  import SecondPressLine from "./SecondPressLine.svelte";
  import type { GameApp } from "$lib/game.svelte";
  import { parseDebtLines } from "$lib/tacsim/economy";
  import { secondPress } from "$lib/tacsim/secondPress.svelte";
  import {
    buildEndUserApplyCommand,
    buildNewRequestCommand,
    buildPayFineCommand,
    buildTicketCommentCommand,
    type EndUserRegistryStatus,
  } from "$lib/tacsim/complianceAndTickets";
  import {
    buildIntelClearCommand,
    buildTimestopCommand,
    type TimestopAction,
  } from "$lib/tacsim/sceneAndNpcIntel";
  import {
    buildProposalAnswerCommand,
    buildProposalFeedbackCommand,
    buildProposalGoCommand,
    buildProposalPlaceCommand,
    buildProposalWithdrawCommand,
  } from "$lib/tacsim/worldgenBuilder";
  import {
    buildOperationAcceptCommand,
    normalizeStandingPercent,
    standingTone,
    type OperationWorkOffer,
  } from "$lib/tacsim/worldAffairs";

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
    | "clocks"
    | "territory"
    | "chronicle"
    | "compliance"
    | "scene"
    | "intel"
    | "build";
  let activeTab = $state<WorldTab>("factions");

  const world = $derived(app.tacsim.worldAffairs);
  const comp = $derived(app.tacsim.complianceAndTickets);
  const si = $derived(app.tacsim.sceneAndNpcIntel);
  const wg = $derived(app.tacsim.worldgenBuilder);
  const presentNpcs = $derived(app.tacsim.visibleActors.filter((a) => a.isNpc));
  const selectedFaction = $derived(
    world.factions.find(
      (f) => f.name.toLowerCase() === world.selectedFactionName.toLowerCase(),
    ) ?? null,
  );
  const contestedCount = $derived(
    world.territories.filter((r) => r.holdings.some((h) => h.contestedBy.length > 0)).length,
  );
  const complianceAlertCount = $derived(
    comp.offenses.length + comp.restrictions.length + comp.impoundedHulls.length,
  );

  let reqTitle = $state("");
  let reqBody = $state("");
  let replyBody = $state("");
  let intelFilter = $state("");
  let npcTarget = $state("");
  let npcLoreTopic = $state("");
  let buildKind = $state("shop");
  let buildWhere = $state("");
  let buildProse = $state("");
  // Each proposal keeps its own drafts: feedback by its id, an answer by its id and the question.
  let buildFeedbackDrafts = $state<Record<string, string>>({});
  let buildAnswerDrafts = $state<Record<string, string>>({});
  const twice = secondPress(() => app);
  const CLEAR_INTEL_NAMES = "clears your personal intel for good";
  const WITHDRAW_NAMES = "withdraws the proposal";
  const SCENE_ENDS: Partial<Record<TimestopAction, string>> = {
    leave: "leaves the paused scene",
    end: "ends the scene for everyone in it",
  };

  const BUILD_KIND_PRESETS = ["shop", "park", "house", "cantina", "workshop", "office"] as const;

  function refreshCurrentTab(): void {
    twice.disarm();
    if (activeTab === "compliance") {
      app.tacsim.refreshComplianceAndTickets(true);
    } else if (activeTab === "scene") {
      app.tacsim.refreshSceneAndRecap(true);
    } else if (activeTab === "intel") {
      app.tacsim.refreshIntelLog(intelFilter, true);
    } else if (activeTab === "build") {
      app.tacsim.refreshWorldgenBuilder(true);
    } else {
      app.tacsim.refreshWorldAffairs(activeTab, true);
    }
  }

  function selectTab(tab: WorldTab): void {
    activeTab = tab;
    twice.disarm();
    if (tab === "compliance") {
      app.tacsim.refreshComplianceAndTickets(false);
    } else if (tab === "scene") {
      app.tacsim.refreshSceneAndRecap(false);
    } else if (tab === "intel") {
      app.tacsim.refreshIntelLog(intelFilter, false);
    } else if (tab === "build") {
      app.tacsim.refreshWorldgenBuilder(false);
    } else {
      app.tacsim.refreshWorldAffairs(tab, false);
    }
  }

  function submitBuildProposal(): void {
    const cmd = buildProposalPlaceCommand(buildKind, buildWhere, buildProse);
    if (!cmd) return;
    onCmd(cmd);
    buildProse = "";
    setTimeout(() => app.tacsim.refreshWorldgenBuilder(true), 350);
  }

  function submitBuildAnswer(proposalId: string, qNum: number): void {
    const draft = buildAnswerDrafts[`${proposalId}/${qNum}`] ?? "";
    const cmd = buildProposalAnswerCommand(proposalId, qNum, draft);
    if (!cmd) return;
    onCmd(cmd);
    buildAnswerDrafts[`${proposalId}/${qNum}`] = "";
    setTimeout(() => app.tacsim.inspectBuildProposal(proposalId), 350);
  }

  function submitBuildFeedback(proposalId: string): void {
    const cmd = buildProposalFeedbackCommand(proposalId, buildFeedbackDrafts[proposalId] ?? "");
    if (!cmd) return;
    onCmd(cmd);
    buildFeedbackDrafts[proposalId] = "";
    setTimeout(() => app.tacsim.inspectBuildProposal(proposalId), 350);
  }

  function handleWithdrawProposal(proposalId: string): void {
    const cmd = buildProposalWithdrawCommand(proposalId);
    if (cmd && twice.press(cmd, WITHDRAW_NAMES)) {
      onCmd(cmd);
      setTimeout(() => app.tacsim.refreshWorldgenBuilder(true), 350);
    }
  }

  function runTimestop(action: TimestopAction): void {
    const ends = SCENE_ENDS[action];
    if (ends && !twice.press(buildTimestopCommand(action), ends)) return;
    onCmd(buildTimestopCommand(action));
    setTimeout(() => app.tacsim.refreshSceneAndRecap(true), 300);
  }

  function handleClearIntel(): void {
    if (!twice.press(buildIntelClearCommand(), CLEAR_INTEL_NAMES)) return;
    onCmd(buildIntelClearCommand());
    setTimeout(() => app.tacsim.refreshIntelLog(intelFilter, true), 300);
  }

  function pickPresentNpc(name: string): void {
    npcTarget = name;
    app.tacsim.queryNpcRelationship(name);
  }

  function submitNpcLore(): void {
    if (!npcTarget.trim() || !npcLoreTopic.trim()) return;
    app.tacsim.queryNpcLore(npcTarget, npcLoreTopic);
  }

  /** What each fine costs. The offense's own line on the same record names it. */
  const fineAmounts = $derived(
    new Map(
      parseDebtLines(comp.offenses.map((o) => `${o.polity}: ${o.detail}`)).debts.map((d) => [
        d.id,
        d.amountText,
      ]),
    ),
  );

  function payFine(fineId: string): void {
    const cmd = buildPayFineCommand(fineId);
    const amount = fineAmounts.get(fineId);
    if (!amount) app.tacsim.refreshComplianceAndTickets(true);
    else if (cmd && twice.press(cmd, `pays ${amount}`)) {
      onCmd(cmd);
      setTimeout(() => app.tacsim.refreshComplianceAndTickets(true), 350);
    }
  }

  function applyEndUser(confirm: boolean): void {
    onCmd(buildEndUserApplyCommand(confirm));
  }

  function inspectTicket(jobId: string): void {
    app.tacsim.inspectSupportTicket(jobId);
  }

  function submitSupportRequest(): void {
    const cmd = buildNewRequestCommand(reqTitle, reqBody);
    if (!cmd) return;
    onCmd(cmd);
    reqTitle = "";
    reqBody = "";
  }

  function submitTicketReply(): void {
    if (!comp.selectedTicket) return;
    const cmd = buildTicketCommentCommand(comp.selectedTicket.id, replyBody);
    if (!cmd) return;
    onCmd(cmd);
    replyBody = "";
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

  function inspectFaction(name: string): void {
    app.tacsim.inspectWorldFaction(name);
  }

  /** What takes the work: the sale into a bid, or the job's own command with `go`. And its words. */
  function opWorkAct(offer: OperationWorkOffer): [string | null, string] {
    const cmd = buildOperationAcceptCommand(offer, app.tacsim.trade.hullId);
    return offer.kind === "bid"
      ? [cmd, `sells all that you hold into the bid at ${offer.pay}`]
      : [cmd && `${cmd} go`, `pays ${offer.pay}`];
  }

  function acceptOpWork(offer: OperationWorkOffer): void {
    const preview = offer.kind === "bid" ? null : buildOperationAcceptCommand(offer, app.tacsim.trade.hullId);
    const [go, names] = opWorkAct(offer);
    // The first press on a haul or an escort shows the server's preview. A bid has none.
    const cmd = twice.press(go, names) ? go : preview;
    if (cmd) onCmd(cmd);
  }

  function opWorkLabel(offer: OperationWorkOffer): string {
    const act = offer.kind === "bid" ? "Sell All" : "Accept";
    return twice.armed(...opWorkAct(offer)) ? `Confirm ${act}` : act;
  }

  function requestArchivePage(page: number): void {
    if (page < 0) return;
    app.tacsim.requestChronicleArchivePage(page);
  }

  function formatSigned(n: number): string {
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

  function tankFarmPct(): number {
    const cur = world.operation.tankFarmCurrentT;
    const thr = world.operation.tankFarmThresholdT;
    if (cur === null || thr === null || thr <= 0) return 0;
    return Math.max(0, Math.min(100, Math.round((cur / thr) * 100)));
  }
</script>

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
      {#if world.factions.length > 0}
        <span class="wm-pill">{world.factions.length}</span>
      {/if}
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "clocks"}
      onclick={() => selectTab("clocks")}
    >
      Progress Clocks
      {#if world.clocks.length > 0}
        <span class="wm-pill">{world.clocks.length}</span>
      {/if}
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "territory"}
      onclick={() => selectTab("territory")}
    >
      Territory &amp; Operation
      {#if world.operation.isActive}
        <span class="wm-pill alert">Live</span>
      {:else if contestedCount > 0}
        <span class="wm-pill warn">{contestedCount}</span>
      {/if}
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "chronicle"}
      onclick={() => selectTab("chronicle")}
    >
      Corridor Chronicle
      {#if world.chronicle.length > 0}
        <span class="wm-pill">{world.chronicle.length}</span>
      {/if}
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "compliance"}
      onclick={() => selectTab("compliance")}
    >
      Record &amp; Tickets
      {#if complianceAlertCount > 0}
        <span class="wm-pill alert">{complianceAlertCount}</span>
      {:else if comp.tickets.length > 0}
        <span class="wm-pill">{comp.tickets.length}</span>
      {/if}
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "scene"}
      onclick={() => selectTab("scene")}
    >
      Scene &amp; Recap
      {#if si.inScene}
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
      {#if si.intelRecords.length > 0}
        <span class="wm-pill">{si.intelRecords.length}</span>
      {/if}
    </button>
    <button
      type="button"
      class="wm-tab"
      class:active={activeTab === "build"}
      onclick={() => selectTab("build")}
    >
      Site Builder
      {#if wg.proposals.length > 0}
        <span class="wm-pill">{wg.proposals.length}</span>
      {/if}
    </button>
  </nav>

  <SecondPressLine {twice} />
  <div class="wm-body">
    {#if activeTab === "factions"}
      <div class="wm-split">
        <section class="wm-pane">
          <div class="wm-pane-title">Known Factions &amp; Reputation</div>
          {#if world.factions.length === 0}
            <div class="wm-empty">
              No factions loaded yet. Click Refresh to pull public faction rosters and your standing.
            </div>
          {:else}
            <div class="wm-card-list">
              {#each world.factions as fac (fac.name)}
                {@const tone = standingTone(fac.standingScore, fac.standingBand)}
                {@const pct = normalizeStandingPercent(fac.standingScore)}
                <button
                  type="button"
                  class="wm-faction-card"
                  class:selected={world.selectedFactionName.toLowerCase() === fac.name.toLowerCase()}
                  onclick={() => inspectFaction(fac.name)}
                >
                  <div class="wm-card-top">
                    <span class="wm-card-name">{fac.name}</span>
                    <div class="wm-badges">
                      {#if fac.isMember}
                        <span class="wm-badge member">{fac.memberTitle || "Member"}</span>
                      {/if}
                      {#if fac.knownMembers > 0}
                        <span class="wm-badge muted">{fac.knownMembers} known</span>
                      {/if}
                    </div>
                  </div>
                  {#if fac.hasStanding}
                    <div class="wm-standing-row">
                      <span class="wm-band tone-{tone}">{fac.standingBand}</span>
                      <span class="wm-score tone-{tone}">{formatSigned(fac.standingScore)}</span>
                    </div>
                    <div class="wm-meter-track" aria-label={`Standing ${fac.standingScore}`}>
                      <div class="wm-meter-mid"></div>
                      <div class="wm-meter-fill tone-{tone}" style={`width: ${pct}%`}></div>
                    </div>
                  {:else}
                    <div class="wm-card-sub">Click to inspect charter, holdings, and standing.</div>
                  {/if}
                </button>
              {/each}
            </div>
          {/if}
        </section>

        <section class="wm-pane detail">
          <div class="wm-pane-title">
            {world.selectedFactionName ? `${world.selectedFactionName} — Dossier` : "Faction Dossier"}
          </div>
          {#if !world.selectedFactionName}
            <div class="wm-empty">
              Select a faction on the left to inspect its charter, known members, holdings, declared
              stances, and your recent standing receipts.
            </div>
          {:else}
            {#if selectedFaction?.hasStanding}
              {@const tone = standingTone(selectedFaction.standingScore, selectedFaction.standingBand)}
              <div class="wm-dossier-standing">
                <div>
                  <span class="wm-band tone-{tone}">{selectedFaction.standingBand}</span>
                  <span class="wm-score tone-{tone}">
                    ({formatSigned(selectedFaction.standingScore)} / 100)
                  </span>
                </div>
                <div class="wm-meter-track wide">
                  <div class="wm-meter-mid"></div>
                  <div
                    class="wm-meter-fill tone-{tone}"
                    style={`width: ${normalizeStandingPercent(selectedFaction.standingScore)}%`}
                  ></div>
                </div>
              </div>
            {/if}

            {#if world.selectedFactionDossierLines.length > 0}
              <div class="wm-dossier-block">
                {#each world.selectedFactionDossierLines as line, idx (idx)}
                  <div class="wm-dossier-line" class:lead={idx === 0}>{line}</div>
                {/each}
              </div>
            {:else}
              <div class="wm-empty compact">Fetching faction charter and roster...</div>
            {/if}

            <div class="wm-subhead">Standing Cause Receipts</div>
            {#if world.selectedFactionReceipts.length === 0}
              <div class="wm-empty compact">
                No recorded standing receipts yet for {world.selectedFactionName}.
              </div>
            {:else}
              <div class="wm-receipts">
                {#each world.selectedFactionReceipts as rec, i (i)}
                  <div class="wm-receipt" class:voided={rec.voided}>
                    <span class="wm-delta" class:pos={rec.delta > 0} class:neg={rec.delta < 0}>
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
        </section>
      </div>
    {:else if activeTab === "clocks"}
      <section class="wm-pane full">
        <div class="wm-pane-title">Active Faction Progress Clocks</div>
        {#if world.clocks.length === 0}
          <div class="wm-empty">
            No active faction progress clocks are currently visible to you.
          </div>
        {:else}
          <div class="wm-clock-grid">
            {#each world.clocks as clk, idx (`${clk.faction}-${clk.title}-${idx}`)}
              {@const urg = clockUrgency(clk.filled, clk.segments)}
              <div class="wm-clock-card urg-{urg}">
                <div class="wm-card-top">
                  <span class="wm-card-name">{clk.title}</span>
                  <span class="wm-clock-count urg-{urg}">
                    {clk.filled} / {clk.segments}
                  </span>
                </div>
                <div class="wm-clock-faction">{clk.faction}</div>
                <div class="wm-pips" aria-label={`${clk.filled} of ${clk.segments} segments filled`}>
                  {#each segmentSlots(clk.segments) as slot (slot)}
                    <div class="wm-pip" class:filled={slot < clk.filled}></div>
                  {/each}
                </div>
              </div>
            {/each}
          </div>
        {/if}
      </section>
    {:else if activeTab === "territory"}
      <div class="wm-split">
        <section class="wm-pane">
          <div class="wm-pane-title">Isidis Concession Operation</div>
          {#if !world.operation.hasData}
            <div class="wm-empty">
              Loading Isidis Concession operational brief...
            </div>
          {:else}
            <div class="wm-op-card" class:live={world.operation.isActive}>
              <div class="wm-card-top">
                <span class="wm-card-name">
                  {world.operation.isActive
                    ? `Operation #${world.operation.operationId}`
                    : "Standby — No Operation Declared"}
                </span>
                <span class="wm-badge" class:alert={world.operation.isActive}>
                  {world.operation.isActive ? "Active" : "Quiet"}
                </span>
              </div>
              <p class="wm-prose">{world.operation.headline}</p>
              {#if world.operation.windowLine}
                <p class="wm-prose accent">{world.operation.windowLine}</p>
              {/if}
              {#if world.operation.stake}
                <p class="wm-prose">{world.operation.stake}</p>
              {/if}

              {#if world.operation.tankFarmThresholdT !== null}
                <div class="wm-tank-box">
                  <div class="wm-standing-row">
                    <span>Occator Tank Farm ({world.operation.tankFarmGood})</span>
                    <span>
                      {world.operation.tankFarmCurrentT ?? "—"} / {world.operation.tankFarmThresholdT} t
                    </span>
                  </div>
                  <div class="wm-meter-track wide">
                    <div class="wm-meter-fill tone-warm" style={`width: ${tankFarmPct()}%`}></div>
                  </div>
                </div>
              {/if}

              {#if world.operation.clocks.length > 0}
                <div class="wm-op-clocks">
                  {#each world.operation.clocks as clk, idx (idx)}
                    {@const urg = clockUrgency(clk.filled, clk.segments)}
                    <div class="wm-mini-clock urg-{urg}">
                      <div class="wm-standing-row">
                        <span>{clk.title} ({clk.faction})</span>
                        <span>{clk.filled} / {clk.segments}</span>
                      </div>
                      <div class="wm-pips compact">
                        {#each segmentSlots(clk.segments) as slot (slot)}
                          <div class="wm-pip" class:filled={slot < clk.filled}></div>
                        {/each}
                      </div>
                    </div>
                  {/each}
                </div>
              {/if}

              {#if world.operation.openWork.length > 0}
                <div class="wm-subhead">Open Operation Contracts</div>
                <div class="wm-work-list">
                  {#each world.operation.openWork as offer (`${offer.kind}-${offer.jobId}`)}
                    <div class="wm-work-card">
                      <div class="wm-work-info">
                        <div class="wm-work-head">
                          <span class="wm-badge">
                            {offer.kind === "haul" ? "Haul" : offer.kind === "bid" ? "Bid" : "Escort"} #{offer.jobId}
                          </span>
                          <span class="wm-work-pay">{offer.pay}</span>
                        </div>
                        <div class="wm-card-sub">{offer.summary} · At {offer.venue}</div>
                      </div>
                      <button
                        type="button"
                        class="wm-btn-accent"
                        onclick={() => acceptOpWork(offer)}
                      >
                        {opWorkLabel(offer)}
                      </button>
                    </div>
                  {/each}
                </div>
              {/if}

              {#if world.operation.holderLine}
                <div class="wm-holder-note">{world.operation.holderLine}</div>
              {/if}
            </div>
          {/if}
        </section>

        <section class="wm-pane">
          <div class="wm-pane-title">Corridor Territory Holdings</div>
          {#if world.territories.length === 0}
            <div class="wm-empty">No corridor territories are currently mapped.</div>
          {:else}
            <div class="wm-card-list">
              {#each world.territories as region (region.name)}
                {@const isContested = region.holdings.some((h) => h.contestedBy.length > 0)}
                <div class="wm-territory-card" class:contested={isContested}>
                  <div class="wm-card-top">
                    <span class="wm-card-name">{region.name}</span>
                    {#if region.isUnclaimed}
                      <span class="wm-badge muted">Unclaimed</span>
                    {:else if isContested}
                      <span class="wm-badge alert">Contested</span>
                    {:else}
                      <span class="wm-badge member">Held</span>
                    {/if}
                  </div>
                  {#if !region.isUnclaimed}
                    {#each region.holdings as hold, hi (hi)}
                      <div class="wm-hold-row">
                        <span class="wm-hold-holder">{hold.holder}</span>
                        {#if hold.kind}
                          <span class="wm-badge muted">{hold.kind}</span>
                        {/if}
                        {#if hold.sinceDate}
                          <span class="wm-hold-since">since {hold.sinceDate}</span>
                        {/if}
                      </div>
                      {#if hold.contestedBy.length > 0}
                        <div class="wm-hold-contest">
                          Contested by: {hold.contestedBy.join(", ")}
                        </div>
                      {/if}
                    {/each}
                  {/if}
                  {#if region.mapFootprint}
                    <div class="wm-card-sub">{region.mapFootprint}</div>
                  {/if}
                </div>
              {/each}
            </div>
          {/if}
        </section>
      </div>
    {:else if activeTab === "compliance"}
      <div class="wm-split">
        <section class="wm-pane">
          <div class="wm-pane-title">Legal Record &amp; Registry Compliance</div>

          {#if comp.impoundedHulls.length > 0}
            <div class="wm-impound-banner">
              <strong>Impounded Core Alert</strong>
              {#each comp.impoundedHulls as hull (hull)}
                <div>Registry holds the core fitted on {hull} impounded.</div>
              {/each}
            </div>
          {/if}

          {#if !comp.hasRecordData}
            <div class="wm-empty compact">
              Loading your legal standing and restrictions... Click Refresh if empty.
            </div>
          {:else if comp.offenses.length === 0 && comp.restrictions.length === 0 && comp.impoundedHulls.length === 0}
            <div class="wm-notice">
              Clean legal record — no proven offenses, active restrictions, or impounded cores.
            </div>
          {:else}
            {#if comp.restrictions.length > 0}
              <div class="wm-subhead">Active Restrictions</div>
              <div class="wm-card-list">
                {#each comp.restrictions as res, ri (`${res.polity}-${ri}`)}
                  <div class="wm-territory-card contested">
                    <div class="wm-card-top">
                      <span class="wm-card-name">{res.polity}</span>
                      <span class="wm-badge alert">Restricted</span>
                    </div>
                    <p class="wm-prose">{res.detail}</p>
                    {#if res.unpaidFineIds.length > 0}
                      <div class="wm-fine-actions">
                        {#each res.unpaidFineIds as fid (fid)}
                          {@const amount = fineAmounts.get(fid)}
                          {@const armed = twice.armed(buildPayFineCommand(fid), `pays ${amount}`)}
                          <button
                            type="button"
                            class={armed ? "wm-btn-danger" : "wm-btn-accent"}
                            onclick={() => payFine(fid)}
                          >
                            {amount
                              ? `${armed ? "Confirm Pay" : "Pay Fine"} #${fid} (${amount})`
                              : `Read Fine #${fid}`}
                          </button>
                        {/each}
                      </div>
                    {/if}
                  </div>
                {/each}
              </div>
            {/if}

            {#if comp.offenses.length > 0}
              <div class="wm-subhead">Proven Offenses</div>
              <div class="wm-card-list">
                {#each comp.offenses as off, oi (`${off.polity}-${oi}`)}
                  <div class="wm-territory-card">
                    <div class="wm-card-top">
                      <span class="wm-card-name">{off.polity}</span>
                      <span class="wm-badge warn">Proven</span>
                    </div>
                    <p class="wm-prose">{off.detail}</p>
                  </div>
                {/each}
              </div>
            {/if}

            {#if comp.standingLosses.length > 0}
              <div class="wm-subhead">Standing Penalty (Permanent)</div>
              <div class="wm-receipts">
                {#each comp.standingLosses as loss (loss.polity)}
                  <div class="wm-receipt">
                    <span class="wm-delta neg">{loss.score}</span>
                    <span class="wm-receipt-reason">{loss.polity}</span>
                    <span class="wm-badge muted">Unrestorable</span>
                  </div>
                {/each}
              </div>
            {/if}
          {/if}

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
          <div class="wm-pane-title">Support Tickets &amp; Requests</div>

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
                disabled={!reqTitle.trim() || !reqBody.trim()}
              >
                File Request
              </button>
            </div>
          </form>

          {#if comp.ticketsNotice}
            <div class="wm-notice">{comp.ticketsNotice}</div>
          {/if}

          {#if comp.tickets.length === 0}
            <div class="wm-empty compact">
              No open or recent support tickets found. Use the form above to file one.
            </div>
          {:else}
            <div class="wm-card-list">
              {#each comp.tickets as ticket (ticket.id)}
                <button
                  type="button"
                  class="wm-faction-card"
                  class:selected={comp.selectedTicket?.id === ticket.id}
                  onclick={() => inspectTicket(ticket.id)}
                >
                  <div class="wm-card-top">
                    <span class="wm-card-name">#{ticket.id} {ticket.title}</span>
                    <div class="wm-badges">
                      <span class="wm-badge muted">{ticket.queue}</span>
                      <span
                        class="wm-badge"
                        class:member={ticket.status.toLowerCase() === "resolved"}
                        class:warn={ticket.status.toLowerCase() === "open"}
                        class:alert={ticket.status.toLowerCase() === "denied"}
                      >
                        {ticket.status}
                      </span>
                    </div>
                  </div>
                  <div class="wm-card-sub">
                    Opened by {ticket.opener} · Assignee: {ticket.assignee || "Unassigned"}
                  </div>
                </button>
              {/each}
            </div>
          {/if}

          {#if comp.selectedTicket}
            <div class="wm-subhead">
              Ticket #{comp.selectedTicket.id} [{comp.selectedTicket.queue}] — {comp.selectedTicket.title}
            </div>
            <div class="wm-dossier-block">
              <div class="wm-dossier-line lead">
                Status: {comp.selectedTicket.status} · Opener: {comp.selectedTicket.opener} ·
                Assignee: {comp.selectedTicket.assignee}
              </div>
              {#if comp.selectedTicket.timingLine}
                <div class="wm-dossier-line">{comp.selectedTicket.timingLine}</div>
              {/if}
              {#if comp.selectedTicket.tags}
                <div class="wm-dossier-line">Tags: {comp.selectedTicket.tags}</div>
              {/if}
            </div>

            {#if comp.selectedTicket.comments.length === 0}
              <div class="wm-empty compact">No comments on this ticket yet.</div>
            {:else}
              <div class="wm-receipts">
                {#each comp.selectedTicket.comments as c (c.index)}
                  <div class="wm-comment-card">
                    <div class="wm-standing-row">
                      <span>#{c.index} {c.author}</span>
                      <span class="wm-hold-since">{c.age}</span>
                    </div>
                    <p class="wm-prose">{c.text}</p>
                  </div>
                {/each}
              </div>
            {/if}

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
                placeholder={`Reply on ticket #${comp.selectedTicket.id}...`}
                aria-label="Ticket comment reply"
                bind:value={replyBody}
              />
              <button
                type="submit"
                class="wm-btn-accent"
                disabled={!replyBody.trim()}
              >
                Reply
              </button>
            </form>
          {/if}
        </section>
      </div>
    {:else if activeTab === "scene"}
      <div class="wm-split">
        <section class="wm-pane">
          <div class="wm-pane-title">Turn-Based Roleplay Scene</div>

          {#if !si.inScene}
            <div class="wm-empty compact">
              No active timestop scene in this room. Freeze the room into structured turn order to coordinate a scene.
            </div>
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
            {@const isPaused = si.sceneStatus.toLowerCase() === "paused"}
            <div class="wm-op-card live">
              <div class="wm-card-top">
                <span class="wm-card-name">
                  {si.sceneTitle || "Active Scene"} {si.sceneId ? `(#${si.sceneId})` : ""}
                </span>
                <span class="wm-badge" class:warn={isPaused} class:member={!isPaused}>
                  {si.sceneStatus || "Active"}
                </span>
              </div>
              {#if si.turnLine}
                <p class="wm-prose accent">{si.turnLine}</p>
              {/if}
              {#if si.nudgeLine}
                <p class="wm-prose">{si.nudgeLine}</p>
              {/if}

              {#if si.participants.length > 0}
                <div class="wm-subhead">Turn Order</div>
                <div class="wm-receipts">
                  {#each si.participants as p, idx (`${p.name}-${idx}`)}
                    <div class="wm-receipt">
                      <span class="wm-delta" class:pos={p.isCurrentTurn}>#{idx + 1}</span>
                      <span class="wm-receipt-reason">{p.name}</span>
                      {#if p.isCurrentTurn}
                        <span class="wm-badge member">Current Turn</span>
                      {/if}
                    </div>
                  {/each}
                </div>
              {/if}

              {#if si.consentLines.length > 0}
                <div class="wm-subhead">Consent Record</div>
                <div class="wm-dossier-block">
                  {#each si.consentLines as cLine, ci (ci)}
                    <div class="wm-dossier-line">{cLine}</div>
                  {/each}
                </div>
              {/if}

              <div class="wm-fine-actions">
                <button type="button" class="wm-btn-accent" onclick={() => runTimestop("next")}>
                  Next Turn
                </button>
                <button
                  type="button"
                  class="wm-btn-ghost"
                  onclick={() => runTimestop(isPaused ? "resume" : "pause")}
                >
                  {isPaused ? "Resume" : "Pause"}
                </button>
                <button type="button" class="wm-btn-ghost" onclick={() => runTimestop("rewind")}>
                  Rewind
                </button>
                <button type="button" class="wm-btn-ghost" onclick={() => runTimestop("leave")}>
                  {twice.armed(buildTimestopCommand("leave"), SCENE_ENDS.leave) ? "Confirm Leave?" : "Leave"}
                </button>
                <button type="button" class="wm-btn-close" onclick={() => runTimestop("end")}>
                  {twice.armed(buildTimestopCommand("end"), SCENE_ENDS.end) ? "Confirm End Scene?" : "End Scene"}
                </button>
              </div>
            </div>
          {/if}
        </section>

        <section class="wm-pane detail">
          <div class="wm-chron-bar">
            <div class="wm-pane-title">
              {si.recapArchivePage === null
                ? "Witnessed Scene Recap"
                : `Recap Archive — Page ${si.recapArchivePage}`}
            </div>
            <div class="wm-chron-nav">
              <button
                type="button"
                class="wm-btn-ghost"
                class:active={si.recapArchivePage === null}
                onclick={() => app.tacsim.refreshSceneAndRecap(true)}
              >
                Current
              </button>
              {#if si.recapArchivePage !== null && si.recapArchivePage > 0}
                <button
                  type="button"
                  class="wm-btn-ghost"
                  onclick={() => app.tacsim.requestRecapArchivePage((si.recapArchivePage ?? 1) - 1)}
                >
                  Newer
                </button>
              {/if}
              <button
                type="button"
                class="wm-btn-ghost"
                onclick={() =>
                  app.tacsim.requestRecapArchivePage(
                    si.recapArchivePage === null ? 0 : si.recapArchivePage + 1,
                  )}
              >
                Older Archive
              </button>
            </div>
          </div>

          {#if si.recapNotice}
            <div class="wm-notice">{si.recapNotice}</div>
          {/if}

          {#if si.recapLines.length === 0}
            <div class="wm-empty compact">
              No witnessed recap lines loaded for the current scene yet.
            </div>
          {:else}
            <div class="wm-dossier-block">
              {#each si.recapLines as rLine, ri (ri)}
                <div class="wm-dossier-line">{rLine}</div>
              {/each}
            </div>
          {/if}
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
              app.tacsim.refreshIntelLog(intelFilter, true);
            }}
          >
            <input
              type="text"
              class="wm-input"
              maxlength="64"
              placeholder="Filter intel by subject name or dbref..."
              aria-label="Filter informant intel subject"
              bind:value={intelFilter}
            />
            <button type="submit" class="wm-btn-ghost">Filter</button>
          </form>

          {#if si.intelNotice}
            <div class="wm-notice">{si.intelNotice}</div>
          {/if}

          {#if si.intelRecords.length === 0}
            <div class="wm-empty compact">
              No informant intel records on file yet.
            </div>
          {:else}
            <div class="wm-card-list">
              {#each si.intelRecords as rec, ii (`${rec.subject}-${rec.ago}-${ii}`)}
                <div class="wm-territory-card">
                  <div class="wm-card-top">
                    <span class="wm-card-name">{rec.subject}</span>
                    <div class="wm-badges">
                      <span class="wm-badge">{rec.kind}</span>
                      <span class="wm-badge muted">{rec.ago} ago</span>
                      {#if rec.factionPool}
                        <span class="wm-badge member">To {rec.factionPool}</span>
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
              if (npcTarget.trim()) app.tacsim.queryNpcRelationship(npcTarget);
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

          {#if si.relationship.hasData}
            <div class="wm-op-card live">
              <div class="wm-card-top">
                <span class="wm-card-name">
                  {si.relationship.targetNpc || "Present NPC"}
                </span>
                <span class="wm-badge member">{si.relationship.familiarity || "Known"}</span>
              </div>
              <div class="wm-badges">
                {#if si.relationship.trust}
                  <span class="wm-badge">Trust: {si.relationship.trust}</span>
                {/if}
                {#if si.relationship.disposition}
                  <span class="wm-badge warn">Disposition: {si.relationship.disposition}</span>
                {/if}
                {#if si.relationship.factionName}
                  <span class="wm-badge muted">
                    {si.relationship.factionName}: {si.relationship.factionStandingBand}
                  </span>
                {/if}
              </div>
              {#if si.relationship.notice}
                <div class="wm-card-sub">{si.relationship.notice}</div>
              {/if}
            </div>
          {:else if si.relationship.notice}
            <div class="wm-notice">{si.relationship.notice}</div>
          {/if}

          <div class="wm-subhead">Ask Private Authored Lore</div>
          <form
            class="wm-reply-bar"
            onsubmit={(e) => {
              e.preventDefault();
              submitNpcLore();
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

          {#if si.loreNotice}
            <div class="wm-notice">{si.loreNotice}</div>
          {:else if si.loreLines.length > 0}
            <div class="wm-dossier-block">
              {#each si.loreLines as lLine, li (li)}
                <div class="wm-dossier-line">{lLine}</div>
              {/each}
            </div>
          {:else}
            <div class="wm-empty compact">
              Select a present NPC and enter a lore topic to privately query public or trust-gated facts.
            </div>
          {/if}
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

          <form
            class="wm-ticket-form"
            onsubmit={(e) => {
              e.preventDefault();
              submitBuildProposal();
            }}
          >
            <div class="wm-reply-bar">
              <input
                type="text"
                class="wm-input"
                maxlength="24"
                placeholder="Site kind (e.g. shop, park)..."
                aria-label="Site proposal kind"
                bind:value={buildKind}
              />
              <input
                type="text"
                class="wm-input"
                maxlength="48"
                placeholder="Neighborhood (blank = here)"
                aria-label="Site proposal neighborhood"
                bind:value={buildWhere}
              />
            </div>
            <div class="wm-reply-bar">
              <input
                type="text"
                class="wm-input"
                maxlength="400"
                placeholder="Describe the site atmosphere, layout, and purpose..."
                aria-label="Site proposal description"
                bind:value={buildProse}
              />
              <button
                type="submit"
                class="wm-btn-accent"
                disabled={!buildKind.trim() || !buildProse.trim()}
              >
                Propose
              </button>
            </div>
          </form>

          {#if wg.statusNotice}
            <div class="wm-notice">{wg.statusNotice}</div>
          {/if}

          <div class="wm-subhead">Your Proposals</div>
          {#if wg.proposals.length === 0}
            <div class="wm-empty compact">
              No active site proposals yet. Submit a brief above to have the building agent plan it.
            </div>
          {:else}
            <div class="wm-card-list">
              {#each wg.proposals as prop (prop.id)}
                <button
                  type="button"
                  class="wm-faction-card"
                  class:selected={wg.selected?.id === prop.id}
                  onclick={() => app.tacsim.inspectBuildProposal(prop.id)}
                >
                  <div class="wm-card-top">
                    <span class="wm-card-name">Proposal #{prop.id}</span>
                    <span
                      class="wm-badge"
                      class:member={prop.status.toLowerCase() === "ready"}
                      class:warn={prop.status.toLowerCase().includes("answer") || prop.status.toLowerCase().includes("plan")}
                    >
                      {prop.status}
                    </span>
                  </div>
                  <div class="wm-card-sub">{prop.summary}</div>
                </button>
              {/each}
            </div>
          {/if}
        </section>

        <section class="wm-pane detail">
          <div class="wm-pane-title">
            {wg.selected ? `Proposal #${wg.selected.id} — ${wg.selected.status}` : "Proposal Blueprint & Q&A"}
          </div>
          {#if !wg.selected}
            <div class="wm-empty compact">
              Select one of your proposals on the left to inspect its pack, validator findings, and agent questions.
            </div>
          {:else}
            {@const sel = wg.selected}
            <div class="wm-dossier-block">
              <div class="wm-dossier-line lead">
                Author: {sel.author} · {sel.meta}
              </div>
              {#if sel.brief}
                <div class="wm-dossier-line">{sel.brief}</div>
              {/if}
              {#if sel.packLine}
                <div class="wm-dossier-line">{sel.packLine}</div>
              {/if}
              {#if sel.nextHint}
                <div class="wm-dossier-line">Next step: {sel.nextHint}</div>
              {/if}
            </div>

            <div class="wm-fine-actions">
              {#if sel.status.toLowerCase() === "ready"}
                <button
                  type="button"
                  class="wm-btn-accent"
                  onclick={() => {
                    const cmd = buildProposalGoCommand(sel.id);
                    if (cmd) {
                      onCmd(cmd);
                      setTimeout(() => app.tacsim.refreshWorldgenBuilder(true), 350);
                    }
                  }}
                >
                  Build Site Now
                </button>
              {/if}
              <button
                type="button"
                class="wm-btn-close"
                onclick={() => handleWithdrawProposal(sel.id)}
              >
                {twice.armed(buildProposalWithdrawCommand(sel.id), WITHDRAW_NAMES) ? "Confirm Withdraw" : "Withdraw"}
              </button>
            </div>

            {#if sel.questions.length > 0}
              <div class="wm-subhead">Agent Questions</div>
              <div class="wm-card-list">
                {#each sel.questions as q (q.number)}
                  <div class="wm-comment-card">
                    <div class="wm-standing-row">
                      <span>Q{q.number}. {q.text}</span>
                      <span class="wm-badge" class:warn={q.unanswered} class:member={!q.unanswered}>
                        {q.unanswered ? "Unanswered" : "Answered"}
                      </span>
                    </div>
                    {#if !q.unanswered}
                      <p class="wm-prose">{q.answer}</p>
                    {/if}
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
                        maxlength="400"
                        placeholder={`Answer question #${q.number}...`}
                        aria-label={`Answer for proposal question ${q.number}`}
                        bind:value={
                          () => buildAnswerDrafts[`${sel.id}/${q.number}`] ?? "",
                          (text) => (buildAnswerDrafts[`${sel.id}/${q.number}`] = text)
                        }
                      />
                      <button type="submit" class="wm-btn-accent">Answer</button>
                    </form>
                  </div>
                {/each}
              </div>
            {/if}

            {#if sel.findings.length > 0}
              <div class="wm-subhead">Validator Findings ({sel.blockingFindings} blocking)</div>
              <div class="wm-dossier-block">
                {#each sel.findings as fl, fi (fi)}
                  <div class="wm-dossier-line">{fl}</div>
                {/each}
              </div>
            {/if}

            <div class="wm-subhead">Steer Planning Feedback</div>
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
                maxlength="400"
                placeholder="Request layout or tone adjustments..."
                aria-label="Site proposal feedback"
                bind:value={
                  () => buildFeedbackDrafts[sel.id] ?? "", (text) => (buildFeedbackDrafts[sel.id] = text)
                }
              />
              <button
                type="submit"
                class="wm-btn-ghost"
                disabled={!buildFeedbackDrafts[sel.id]?.trim()}
              >
                Send Feedback
              </button>
            </form>
          {/if}
        </section>
      </div>
    {:else}
      <section class="wm-pane full">
        <div class="wm-chron-bar">
          <div class="wm-pane-title">
            {world.chronicleArchivePage === null
              ? "Recent Corridor Chronicle"
              : `Chronicle Archive — Page ${world.chronicleArchivePage}`}
          </div>
          <div class="wm-chron-nav">
            <button
              type="button"
              class="wm-btn-ghost"
              class:active={world.chronicleArchivePage === null}
              onclick={() => app.tacsim.refreshWorldAffairs("chronicle", true)}
            >
              Recent
            </button>
            {#if world.chronicleArchivePage !== null && world.chronicleArchivePage > 0}
              <button
                type="button"
                class="wm-btn-ghost"
                onclick={() => requestArchivePage((world.chronicleArchivePage ?? 1) - 1)}
              >
                Newer Page
              </button>
            {/if}
            <button
              type="button"
              class="wm-btn-ghost"
              onclick={() =>
                requestArchivePage(
                  world.chronicleArchivePage === null ? 0 : world.chronicleArchivePage + 1,
                )}
            >
              Older Archive
            </button>
          </div>
        </div>

        {#if world.chronicleNotice}
          <div class="wm-notice">{world.chronicleNotice}</div>
        {/if}

        {#if world.chronicle.length === 0}
          <div class="wm-empty">
            No chronicle entries loaded yet. Click Recent to fetch recorded canon events.
          </div>
        {:else}
          <div class="wm-timeline">
            {#each world.chronicle as entry, idx (idx)}
              <article class="wm-event" class:retconned={entry.retconned}>
                <div class="wm-event-dot"></div>
                <div class="wm-event-content">
                  <div class="wm-event-summary">{entry.summary}</div>
                  {#if entry.entities.length > 0 || entry.retconned}
                    <div class="wm-badges">
                      {#each entry.entities as ent (ent)}
                        <span class="wm-badge muted">{ent}</span>
                      {/each}
                      {#if entry.retconned}
                        <span class="wm-badge warn">Retconned</span>
                      {/if}
                    </div>
                  {/if}
                </div>
              </article>
            {/each}
          </div>
        {/if}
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
  .wm-clock-card,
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

  .wm-clock-grid {
    display: grid;
    grid-template-columns: repeat(auto-fill, minmax(260px, 1fr));
    gap: 10px;
  }

  .wm-clock-faction {
    font-size: 0.78rem;
    color: #90b5cf;
  }

  .wm-clock-count {
    font-size: 0.82rem;
    font-weight: 800;
  }

  .wm-clock-count.urg-steady {
    color: #6de4f5;
  }

  .wm-clock-count.urg-warn {
    color: #ffd06b;
  }

  .wm-clock-count.urg-critical,
  .wm-clock-count.urg-done {
    color: #ff6e78;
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

  .wm-notice {
    padding: 7px 10px;
    border-radius: 6px;
    background: rgba(42, 92, 126, 0.34);
    border: 1px solid rgba(96, 204, 232, 0.32);
    font-size: 0.8rem;
    color: #ccefff;
  }

  .wm-timeline {
    display: flex;
    flex-direction: column;
    gap: 10px;
    padding-left: 6px;
    border-left: 2px solid rgba(94, 212, 224, 0.28);
  }

  .wm-event {
    display: flex;
    gap: 10px;
    align-items: flex-start;
    padding: 8px 11px;
    border-radius: 7px;
    background: rgba(15, 29, 46, 0.76);
  }

  .wm-event.retconned {
    opacity: 0.62;
  }

  .wm-event.retconned .wm-event-summary {
    text-decoration: line-through;
  }

  .wm-event-dot {
    width: 8px;
    height: 8px;
    border-radius: 50%;
    background: #62e4dc;
    margin-top: 6px;
    flex-shrink: 0;
  }

  .wm-event-content {
    display: flex;
    flex-direction: column;
    gap: 5px;
    flex: 1;
  }

  .wm-event-summary {
    font-size: 0.84rem;
    line-height: 1.44;
    color: #eaf5ff;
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

  .wm-impound-banner {
    display: flex;
    flex-direction: column;
    gap: 4px;
    padding: 9px 11px;
    border-radius: 7px;
    background: rgba(154, 34, 46, 0.34);
    border: 1px solid rgba(255, 114, 126, 0.56);
    color: #ffd6da;
    font-size: 0.81rem;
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
