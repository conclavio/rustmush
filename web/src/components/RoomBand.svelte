<script lang="ts">
  // The room band (interface plan I4): name and id, zone, weather icon and
  // state, IC clock and season, the scene pill, the exits as buttons with
  // their nav keys (D-I-19), and the presence pills (NPCs thinking, people
  // typing) — all from `RoomView` plus `ambient`, read defensively.
  import type { GameApp } from "$lib/game.svelte";
  import { exitCommand } from "$lib/keys";
  import { clockText, roomBand } from "$lib/roomband";
  import {
    computeNextQuestExitBreadcrumb,
    computeShipQuestBreadcrumb,
    exitMatchesQuestBreadcrumb,
    normalizePortVenueTarget,
  } from "$lib/tacsim/spatial";
  import { applyNpcAddressPrefill, extractActiveRoomNpcChips } from "$lib/tacsim/trade";
  import { isSpaceDockingActive, isSpaceHullDisabled } from "$lib/tacsim/space-fire";
  import {
    GUIDED_TOUR_KEYS,
    formatQuestHoldReadinessSummary,
    guidedStepNumber,
    inferStationPortFromRoomEntry,
    needsOriginPortProcurement,
    needsSurfaceExpeditionBoarding,
    resolveQuestShipTargetCompartment,
    resolveStowageObjectiveRoom,
    sortRoomQuestMarkers,
  } from "$lib/stores/quests.svelte";

  let { app, onCmd }: { app: GameApp; onCmd: (cmd: string) => void } = $props();

  const aboardDockingActive = $derived(
    Boolean(
      app.tacsim?.isAboardShip &&
        isSpaceDockingActive(app.picture?.spaceMode, app.picture?.spaceDockingData),
    ),
  );
  const aboardHullWrecked = $derived(
    Boolean(app.tacsim?.isAboardShip && isSpaceHullDisabled(app.tacsim?.spaceFire)),
  );
  const aboardUnderWay = $derived(
    Boolean(app.tacsim?.isAboardShip && app.tacsim?.trade?.voyage),
  );

  function walkExit(name: string): void {
    if (aboardDockingActive) return;
    const cmd = exitCommand(name);
    if (cmd !== null) {
      onCmd(cmd);
    }
  }

  const band = $derived(roomBand(app.roomView, app.screens.exits));

  const roomNpcAddress = $derived.by(() =>
    extractActiveRoomNpcChips(
      app.roomView?.contents,
      app.tacsim?.ambient?.npcIds,
      app.tacsim?.ambient?.dormantNpcIds,
      app.tacsim?.ambient?.playerIds,
      4,
    ),
  );

  function isNpcThinking(fullName: string, shortName: string): boolean {
    const lowFull = fullName.toLowerCase();
    const lowShort = shortName.toLowerCase();
    return app.presence.thinking.some(
      (t) => t.name.toLowerCase() === lowFull || t.name.toLowerCase() === lowShort,
    );
  }

  function addressNpcInComposer(fullName: string): void {
    const current = app.composer?.text() ?? "";
    const next = applyNpcAddressPrefill(current, fullName, roomNpcAddress.allActorNames);
    app.focusComposer(next);
  }

  const extraThinkingPills = $derived(
    app.presence.thinking.filter(
      (t) =>
        !roomNpcAddress.chips.some(
          (c) =>
            c.fullName.toLowerCase() === t.name.toLowerCase() ||
            c.shortName.toLowerCase() === t.name.toLowerCase(),
        ),
    ),
  );

  const trackedQuest = $derived(
    app.quests
      ? (app.quests.active.find((q) => q.key === app.quests.trackedKey) ?? app.quests.active[0] ?? null)
      : null,
  );
  const liveStowage = $derived(
    app.tacsim?.ambient?.ownStowage ??
      app.tacsim?.ambient?.stowage ??
      (app.tacsim?.trade?.hullId ? app.tacsim.trade.stowage : null),
  );
  const step6RecoverRigFirst = $derived(
    Boolean(
      trackedQuest &&
        liveStowage &&
        formatQuestHoldReadinessSummary(trackedQuest, liveStowage)?.tag === "[RECOVER RIG FIRST]",
    ),
  );

  const questBreadcrumb = $derived.by(() => {
    const quests = app.quests;
    const tacsim = app.tacsim;
    if (!quests || !tacsim) return null;
    const tracked = trackedQuest;
    const nextOffer = !tracked ? quests.nextGuidedOffer : null;
    if (tacsim.isAboardShip) {
      if (tacsim.seatedAtBridgeHelm || aboardDockingActive) return null;
      const settledPad = Boolean(tacsim.ambient?.settledPad);
      const dockedPortId =
        tacsim.ambient?.docked && !settledPad
          ? normalizePortVenueTarget(tacsim.ambient?.port ?? tacsim.trade?.hullPort)
          : null;
      let targetComp = resolveQuestShipTargetCompartment(
        quests.active,
        quests.trackedKey,
        dockedPortId,
        settledPad,
        nextOffer,
        liveStowage,
      );
      if (!targetComp && nextOffer) {
        const targetPort = inferStationPortFromRoomEntry(nextOffer.giverRoomEntry);
        targetComp = dockedPortId && targetPort && dockedPortId === targetPort ? "airlock" : "bridge";
      }
      const currentComp =
        (tacsim.view3dOpen ? tacsim.physicalLocationKey : null) ?? tacsim.serverShipCompartment;
      return computeShipQuestBreadcrumb(tacsim.shipTemplate, currentComp, targetComp);
    }
    const currentEntry =
      (tacsim.view3dOpen ? tacsim.physicalLocationKey : null) ?? tacsim.serverStationRoomEntry;
    const currentPort =
      inferStationPortFromRoomEntry(currentEntry) ??
      tacsim.ambient?.port ??
      tacsim.trade?.hullPort ??
      null;
    const refitClearRoom = resolveStowageObjectiveRoom(
      quests.active,
      quests.trackedKey,
      liveStowage,
      currentPort,
      nextOffer,
    );
    const targetEntry =
      refitClearRoom ||
      tracked?.nextRoomEntry ||
      tracked?.checkpoints.find((c) => !c.checked && !c.liveReady && c.roomEntry)?.roomEntry ||
      nextOffer?.giverRoomEntry ||
      null;
    const needsOriginExchange = needsOriginPortProcurement(
      quests.active,
      quests.trackedKey,
      liveStowage,
    );
    const needsShipExpedition = needsSurfaceExpeditionBoarding(
      quests.active,
      quests.trackedKey,
      liveStowage,
      currentPort,
    );
    return computeNextQuestExitBreadcrumb(
      tacsim.stationPack,
      currentEntry,
      targetEntry,
      needsOriginExchange,
      needsShipExpedition,
    );
  });

  const WEATHER_ICONS: Record<string, string> = {
    clear: "☀",
    sunny: "☀",
    cloudy: "☁",
    overcast: "☁",
    rain: "🌧",
    drizzle: "🌦",
    storm: "⛈",
    thunder: "⛈",
    snow: "❄",
    fog: "🌫",
    mist: "🌫",
    wind: "🌬",
  };

  function weatherIcon(icon: string): string {
    return WEATHER_ICONS[icon.toLowerCase()] ?? "";
  }

  let now = $state(Date.now());
  $effect(() => {
    const timer = setInterval(() => {
      now = Date.now();
      app.presence.prune(now);
    }, 1000);
    return () => clearInterval(timer);
  });
</script>

<div class="band">
  {#if !band}
    <span class="muted">No room yet — <code>look</code> when you are in.</span>
  {:else}
    <span class="name">{band.name}</span>
    <span class="dbref">{band.id}</span>
    {#if band.zone}<span class="sep">·</span><span class="zone">{band.zone}</span>{/if}
    {#if band.weather}
      <span class="sep">·</span>
      <!-- The chip shows the module's PROSE when it sent any, falling back to
           the bare state (I4-C20). The prose used to be a tooltip only, which
           is why I3's interim `Weather:` scrollback line could not be retired:
           the fact was visible nowhere else. -->
      <span class="weather" title={band.weather.state}>
        {#if weatherIcon(band.weather.icon)}<span aria-hidden="true">{weatherIcon(band.weather.icon)}</span>{/if}
        {band.weather.line ?? band.weather.state}{#if band.weather.temp !== null}<span class="muted"> {band.weather.temp}°</span>{/if}
      </span>
    {/if}
    {#if band.clock}
      <span class="sep">·</span>
      <span class="clock" title="in-character time">
        {clockText(band.clock)}{#if band.clock.season}<span class="muted"> {band.clock.season}</span>{/if}
      </span>
    {/if}
    {#if band.scene}
      <span class="pill scene" title={band.scene.status}>
        {band.scene.title}{#if band.scene.round !== null}<span class="muted"> r{band.scene.round}{#if band.scene.turn !== null}·t{band.scene.turn}{/if}</span>{/if}
      </span>
    {/if}
    {@const sortedRoomMarkers = sortRoomQuestMarkers(app.quests?.roomMarkers ?? [])}
    {#each sortedRoomMarkers as qm (qm.npcId)}
      {@const stepNo = guidedStepNumber(qm.questKey)}
      {@const isRecover =
        step6RecoverRigFirst &&
        qm.marker === "turn_in" &&
        (!qm.questKey || !trackedQuest?.key || qm.questKey === trackedQuest.key)}
      <button
        type="button"
        class="qmarker"
        data-marker={isRecover ? "recover" : qm.marker}
        title={isRecover
          ? `${qm.npcName} — Recover Rig First (+tv/1 recover go) before turning in${stepNo !== null ? ` [Step ${stepNo}/${GUIDED_TOUR_KEYS.length}]` : ""}`
          : `${qm.npcName} — ${qm.questTitle}${stepNo !== null ? ` [Step ${stepNo}/${GUIDED_TOUR_KEYS.length}]` : ""}${qm.questCount > 1 ? ` (+${qm.questCount - 1} more)` : ""}`}
        onclick={() => {
          if (qm.marker === "passenger") {
            addressNpcInComposer(qm.npcName);
          } else if (qm.marker === "crew_hire") {
            app.send("+sortie/crew");
          } else {
            app.quests?.openNpcDialog(qm.npcId);
          }
        }}
      >
        <span class="qsym" aria-hidden="true">{isRecover ? "!" : qm.symbol}</span>{qm.npcName}
        {#if isRecover}
          <span class="qrole">Recover Rig</span>
        {:else if qm.marker === "turn_in"}
          <span class="qrole">Turn In</span>
        {:else if qm.marker === "available"}
          <span class="qrole">Offer</span>
        {:else if qm.marker === "passenger"}
          <span class="qrole">Passage</span>
        {:else if qm.marker === "crew_hire"}
          <span class="qrole">Crew</span>
        {/if}
        {#if stepNo !== null}
          <span class="qstep">Step {stepNo}/{GUIDED_TOUR_KEYS.length}</span>
        {/if}
        {#if qm.questCount > 1}
          <span class="qcount">×{qm.questCount}</span>
        {/if}
      </button>
    {/each}
    {#if sortedRoomMarkers.length === 0 && (app.quests?.active?.length ?? 0) === 0}
      {#if app.quests?.nextGuidedOffer}
        {@const nextOffer = app.quests.nextGuidedOffer}
        <button
          type="button"
          class="qmarker"
          data-marker="available"
          aria-label="next guided quest step"
          title="Next Guided Step ({nextOffer.step}/{GUIDED_TOUR_KEYS.length}): Speak with {nextOffer.giverLabel} in {nextOffer.giverRoomName}"
          onclick={() => app.quests?.openLog("completed")}
        >
          <span class="qsym" aria-hidden="true">!</span>Next: {nextOffer.giverLabel}
          <span class="qrole">{nextOffer.giverRoomName}</span>
          <span class="qstep">Step {nextOffer.step}/{GUIDED_TOUR_KEYS.length}</span>
        </button>
      {:else if app.quests?.guidedTourProgress?.allDone}
        <button
          type="button"
          class="qmarker qmaster"
          data-marker="mastered"
          aria-label="guided tour mastered"
          title="Guided Corridor Tour Complete ({GUIDED_TOUR_KEYS.length}/{GUIDED_TOUR_KEYS.length}) — Open Quest Log"
          onclick={() => app.quests?.openLog("completed")}
        >
          <span class="qsym" aria-hidden="true">★</span>Corridor Captain
          <span class="qstep">{GUIDED_TOUR_KEYS.length}/{GUIDED_TOUR_KEYS.length}</span>
        </button>
      {/if}
    {/if}
    <span class="grow"></span>
    {#if roomNpcAddress.chips.length > 0}
      <span class="npc-talk-chips" aria-label="quick address room npcs">
        <span class="npc-talk-label">Talk:</span>
        {#each roomNpcAddress.chips as npc (npc.fullName)}
          {@const thinking = isNpcThinking(npc.fullName, npc.shortName)}
          <button
            type="button"
            class="npc-chip"
            class:thinking
            title={thinking
              ? `${npc.fullName} is thinking… (click to address as "${npc.shortName}, ")`
              : `Address ${npc.fullName} directly ("say ${npc.shortName}, ")`}
            onclick={() => addressNpcInComposer(npc.fullName)}
          >
            {npc.shortName}{#if thinking}…{/if}
          </button>
        {/each}
      </span>
    {/if}
    {#each extraThinkingPills as t (t.name)}
      <span class="pill thinking" title="the NPC is thinking">{t.name}…</span>
    {/each}
    {#each app.presence.composing as c (c.name)}
      <span class="pill typing">{c.name} is typing</span>
    {/each}
    {@const hasMatchedRoomExit = band.exits.some((e, i) =>
      exitMatchesQuestBreadcrumb(e.name, app.roomView?.exits[i]?.aliases, questBreadcrumb),
    )}
    {@const showBoardChip =
      !hasMatchedRoomExit && questBreadcrumb?.nextExitCommand === "+ship/board"}
    {@const showLeaveChip =
      !hasMatchedRoomExit &&
      !aboardHullWrecked &&
      !aboardDockingActive &&
      !aboardUnderWay &&
      questBreadcrumb?.nextExitCommand === "+ship/leave"}
    {@const showBayChip =
      !hasMatchedRoomExit &&
      (questBreadcrumb?.nextExitCommand === "+tv/bay in" ||
        questBreadcrumb?.nextExitCommand === "+tv/bay")}
    {#if band.exits.length > 0 || showBoardChip || showLeaveChip || showBayChip}
      <span class="exits" aria-label="exits">
        {#each band.exits as exit, i (`${i}\0${exit.name}`)}
          {@const rawAliases = app.roomView?.exits[i]?.aliases}
          {@const isQuestExit = exitMatchesQuestBreadcrumb(exit.name, rawAliases, questBreadcrumb)}
          {@const baseTitle = exit.key ? `${exit.name} (key ${exit.key})` : exit.name}
          {@const exitTitle = aboardDockingActive
            ? "6-DOF docking approach active — abort dock first"
            : isQuestExit && questBreadcrumb
              ? `Quest route (${questBreadcrumb.hops} ${questBreadcrumb.hops === 1 ? "hop" : "hops"} to ${questBreadcrumb.targetRoomName}) · ${baseTitle}`
              : baseTitle}
          <button
            type="button"
            class="exit"
            class:quest-exit={!aboardDockingActive && isQuestExit}
            data-quest-exit={!aboardDockingActive && isQuestExit ? "true" : undefined}
            disabled={aboardDockingActive}
            onclick={() => walkExit(exit.name)}
            title={exitTitle}
          >
            {#if isQuestExit}<span class="qexit-badge" aria-hidden="true">★</span>{/if}{#if exit.key}<kbd>{exit.key}</kbd>{/if}{exit.name}
          </button>
        {/each}
        {#if showBoardChip}
          <button
            type="button"
            class="exit quest-exit"
            data-quest-exit="true"
            onclick={() => onCmd("+ship/board")}
            title="Quest route · +ship/board"
          >
            <span class="qexit-badge" aria-hidden="true">★</span>Board Ship
          </button>
        {:else if showLeaveChip}
          <button
            type="button"
            class="exit quest-exit"
            data-quest-exit="true"
            onclick={() => onCmd("+ship/leave")}
            title="Quest route · +ship/leave"
          >
            <span class="qexit-badge" aria-hidden="true">★</span>Cycle Ashore
          </button>
        {:else if showBayChip}
          <button
            type="button"
            class="exit quest-exit"
            data-quest-exit="true"
            data-recover={step6RecoverRigFirst ? "true" : undefined}
            onclick={() => onCmd("+tv/bay in")}
            title={step6RecoverRigFirst ? "Recover Rig First · +tv/bay in" : "Quest route · +tv/bay in"}
          >
            {#if step6RecoverRigFirst}
              <span class="qexit-badge" aria-hidden="true">!</span>Enter Vehicle Bay (Recover)
            {:else}
              <span class="qexit-badge" aria-hidden="true">★</span>Enter Vehicle Bay
            {/if}
          </button>
        {/if}
      </span>
    {/if}
  {/if}
</div>

<style>
  .band {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.35rem;
    padding: 0.35rem 0.75rem;
    border-bottom: 1px solid var(--border);
    background: var(--bg-panel);
    font-size: 0.85rem;
    min-height: 2rem;
  }

  .name {
    color: var(--c-room);
    font-weight: 700;
  }

  .dbref {
    color: var(--fg-faint);
    font-size: 0.75rem;
  }

  .sep {
    color: var(--fg-faint);
  }

  .zone,
  .clock,
  .weather {
    color: var(--fg-muted);
  }

  .muted {
    color: var(--fg-muted);
  }

  code {
    font-family: var(--font-mono);
    background: var(--bg-input);
    border-radius: 4px;
    padding: 0.05em 0.3em;
  }

  .grow {
    flex: 1;
  }

  .pill {
    border-radius: 999px;
    padding: 0 0.55rem;
    font-size: 0.75rem;
    border: 1px solid var(--border);
    color: var(--fg-muted);
  }

  .pill.scene {
    border-color: var(--accent-dim);
    color: var(--accent);
  }

  .pill.thinking {
    border-color: var(--c-npc);
    color: var(--c-npc);
  }

  .npc-talk-chips {
    display: inline-flex;
    align-items: center;
    gap: 0.28rem;
  }

  .npc-talk-label {
    font-size: 0.72rem;
    color: var(--fg-muted);
    letter-spacing: 0.03em;
  }

  .npc-chip {
    border-radius: 999px;
    padding: 0.05rem 0.52rem;
    font: inherit;
    font-size: 0.74rem;
    font-weight: 600;
    cursor: pointer;
    border: 1px solid rgba(56, 189, 248, 0.45);
    background: rgba(14, 116, 144, 0.22);
    color: #bae6fd;
  }

  .npc-chip:hover {
    border-color: #38bdf8;
    background: rgba(14, 116, 144, 0.38);
  }

  .npc-chip.thinking {
    border-color: #fbbf24;
    background: rgba(217, 119, 6, 0.28);
    color: #fde68a;
  }

  .pill.typing {
    border-color: var(--c-player);
    color: var(--c-player);
  }

  .qmarker {
    display: inline-flex;
    align-items: center;
    gap: 0.3rem;
    border-radius: 999px;
    padding: 0.08rem 0.55rem 0.08rem 0.35rem;
    font: inherit;
    font-size: 0.76rem;
    font-weight: 600;
    cursor: pointer;
    border: 1px solid #d4a64a;
    background: rgba(212, 166, 74, 0.14);
    color: #fde68a;
  }

  .qmarker[data-marker="turn_in"] {
    border-color: #fbbf24;
    background: rgba(251, 191, 36, 0.22);
    color: #fef3c7;
    box-shadow: 0 0 8px rgba(251, 191, 36, 0.35);
  }

  .qmarker[data-marker="recover"] {
    border-color: #f87171;
    background: rgba(127, 29, 29, 0.36);
    color: #fecaca;
    box-shadow: 0 0 8px rgba(248, 113, 113, 0.35);
  }

  .qmarker[data-marker="recover"] .qsym {
    background: #f87171;
    color: #450a0a;
  }

  .qmarker[data-marker="in_progress"] {
    border-color: #64748b;
    background: rgba(100, 116, 139, 0.18);
    color: #cbd5e1;
  }

  .qmarker[data-marker="passenger"] {
    border-color: #34d399;
    background: rgba(16, 185, 129, 0.2);
    color: #d1fae5;
  }

  .qmarker[data-marker="passenger"] .qsym {
    background: #34d399;
    color: #052e16;
  }

  .qmarker[data-marker="crew_hire"] {
    border-color: #38bdf8;
    background: rgba(14, 165, 233, 0.2);
    color: #e0f2fe;
  }

  .qmarker[data-marker="crew_hire"] .qsym {
    background: #38bdf8;
    color: #082f49;
  }

  .qmarker.qmaster {
    border-color: #34d399;
    background: rgba(16, 185, 129, 0.2);
    color: #d1fae5;
  }

  .qmarker.qmaster .qsym {
    background: #34d399;
    color: #052e16;
  }

  .qmarker:hover {
    filter: brightness(1.12);
  }

  .qsym {
    display: inline-flex;
    align-items: center;
    justify-content: center;
    width: 1.05rem;
    height: 1.05rem;
    border-radius: 999px;
    font-weight: 800;
    font-size: 0.72rem;
    background: #fbbf24;
    color: #161103;
  }

  .qmarker[data-marker="in_progress"] .qsym {
    background: #475569;
    color: #e2e8f0;
  }

  .qrole {
    font-size: 0.66rem;
    text-transform: uppercase;
    letter-spacing: 0.04em;
    opacity: 0.88;
  }

  .qstep {
    font-size: 0.64rem;
    font-weight: 700;
    padding: 0 0.3rem;
    border-radius: 999px;
    border: 1px solid rgba(52, 211, 153, 0.45);
    background: rgba(52, 211, 153, 0.16);
    color: #a7f3d0;
    letter-spacing: 0.02em;
  }

  .qcount {
    font-size: 0.68rem;
    font-weight: 700;
    padding: 0 0.25rem;
    border-radius: 999px;
    background: rgba(251, 191, 36, 0.24);
    color: #fef3c7;
  }

  .exits {
    display: inline-flex;
    gap: 0.3rem;
    flex-wrap: wrap;
  }

  .exit {
    background: none;
    border: 1px solid var(--border);
    border-radius: 6px;
    color: var(--c-exit);
    cursor: pointer;
    font: inherit;
    font-size: 0.8rem;
    padding: 0.1rem 0.5rem;
    display: inline-flex;
    align-items: center;
    gap: 0.3rem;
  }

  .exit:hover {
    border-color: var(--c-exit);
  }

  .exit.quest-exit {
    border-color: #fbbf24;
    background: rgba(251, 191, 36, 0.16);
    color: #fef3c7;
    font-weight: 600;
    box-shadow: 0 0 8px rgba(251, 191, 36, 0.28);
  }

  .exit.quest-exit:hover {
    border-color: #fde68a;
    filter: brightness(1.1);
  }

  .exit.quest-exit[data-recover="true"] {
    border-color: #f87171;
    background: rgba(127, 29, 29, 0.36);
    color: #fecaca;
    box-shadow: 0 0 8px rgba(248, 113, 113, 0.32);
  }

  .exit.quest-exit[data-recover="true"] .qexit-badge {
    color: #fca5a5;
    font-weight: 800;
  }

  .qexit-badge {
    color: #fbbf24;
    font-size: 0.78rem;
    line-height: 1;
  }

  kbd {
    font-family: var(--font-mono);
    font-size: 0.7rem;
    background: var(--bg-input);
    border-radius: 3px;
    padding: 0 0.25rem;
    color: var(--fg-muted);
  }
</style>
