<script lang="ts">
  // Interactive corner Station & Ship Deckplan Minimap (Wave 164).
  // Mirrors Unity's `TacSimTacticalMinimap.cs`: room short-codes, shared-wall doorway
  // indicators (highlighting exits from the current room), inter-floor stair chevrons,
  // gold quest beacons, deck switcher, and 1-click room/compartment walk-to navigation.

  import {
    computeShipMinimapLayout,
    computeStationMinimapLayout,
    findShipExitPath,
    findStationExitPath,
    type AtlasNeighborhoodPack,
    type ShipUnitTemplate,
  } from "$lib/tacsim/spatial";
  import { computeOrbitalRadarPlot, formatSpaceStrikeBandTag } from "$lib/tacsim/space-fire";

  let {
    stationPack,
    shipTemplate,
    isAboardShip,
    activeRoomEntry,
    activeShipCompartment,
    questRoomEntry = null,
    questShipCompartment = null,
    questIsTurnIn = false,
    questRecoverRig = false,
    statusCue = null,
    orbitalHolotank = null,
    orbitalLockId = null,
    orbitalLockFacet = null,
    orbitalYawDeg = null,
    orbitalLeadFlightMs = null,
    orbitalRadarActive = false,
    orbitalDryDv = false,
    orbitalDockingActive = false,
    orbitalHullWrecked = false,
    radarZoomIdx = $bindable(1),
    onCmd,
  }: {
    stationPack: AtlasNeighborhoodPack;
    shipTemplate: ShipUnitTemplate;
    isAboardShip: boolean;
    activeRoomEntry: string | null;
    activeShipCompartment: string | null;
    questRoomEntry?: string | null;
    questShipCompartment?: string | null;
    questIsTurnIn?: boolean;
    questRecoverRig?: boolean;
    statusCue?: {
      text: string;
      tone: "ready" | "warn" | "info";
      action?: string;
      title?: string;
    } | null;
    orbitalHolotank?: unknown;
    orbitalLockId?: string | null;
    orbitalLockFacet?: string | null;
    orbitalYawDeg?: number | null;
    orbitalLeadFlightMs?: number | null;
    orbitalRadarActive?: boolean;
    orbitalDryDv?: boolean;
    orbitalDockingActive?: boolean;
    orbitalHullWrecked?: boolean;
    radarZoomIdx?: number;
    onCmd: (cmd: string) => void;
  } = $props();

  let collapsed = $state(false);
  let manualFloorOffset = $state<number | null>(null);
  let lastPlayerFloor = $state<number | null>(null);
  const RADAR_ZOOMS = [0.5, 1, 2, 4] as const;
  let radarModeOverride = $state<"radar" | "deck" | null>(null);
  let lastOrbitalRadarActive = $state<boolean | null>(null);
  const radarZoom = $derived(RADAR_ZOOMS[radarZoomIdx] ?? 1);

  // Review B-49: Reset manual radar/deck override whenever orbital radar availability changes
  // (e.g. entering or leaving a space bubble) so auto-radar resumes cleanly.
  $effect(() => {
    const active = orbitalRadarActive;
    if (lastOrbitalRadarActive !== null && lastOrbitalRadarActive !== active) {
      radarModeOverride = null;
    }
    lastOrbitalRadarActive = active;
  });

  // Review B-48: Preserve one decimal place for sub-10 km non-integer radar rings (e.g. 8 km -> 2.7k, 5.3k, 8k).
  function formatRadarRingKm(km: number): string {
    const safe = Math.max(0.1, km);
    const roundedInt = Math.round(safe);
    if (safe >= 10 || Math.abs(safe - roundedInt) < 0.05) {
      return `${roundedInt}k`;
    }
    return `${Number(safe.toFixed(1))}k`;
  }

  function stepRadarZoom(delta: number): void {
    radarZoomIdx = Math.max(0, Math.min(RADAR_ZOOMS.length - 1, radarZoomIdx + delta));
  }

  const orbitalRadarPlot = $derived(
    isAboardShip
      ? computeOrbitalRadarPlot(orbitalHolotank, orbitalLockId, orbitalYawDeg, radarZoom, orbitalLeadFlightMs)
      : null,
  );
  const lockedStrikeBandTag = $derived(formatSpaceStrikeBandTag(orbitalLockFacet));
  const showOrbitalRadar = $derived(
    orbitalRadarPlot !== null &&
      (radarModeOverride === "radar" || (radarModeOverride === null && orbitalRadarActive)),
  );

  const playerRoom = $derived(activeRoomEntry ? stationPack.rooms.get(activeRoomEntry) ?? null : null);
  const playerFloor = $derived(playerRoom?.floorIndex ?? 0);

  $effect(() => {
    const pf = playerFloor;
    if (lastPlayerFloor !== pf) {
      lastPlayerFloor = pf;
      manualFloorOffset = null;
    }
  });

  const inspectedFloor = $derived(manualFloorOffset ?? playerFloor);
  const stationLayout = $derived(
    computeStationMinimapLayout(stationPack, inspectedFloor, activeRoomEntry, 180),
  );
  const shipBoxes = $derived(computeShipMinimapLayout(shipTemplate, activeShipCompartment));
  const shipHatchLinks = $derived.by(() => {
    const byId = new Map(shipBoxes.map((b) => [b.id.toLowerCase(), b]));
    const pairs: ReadonlyArray<readonly [string, string, "up" | "down" | null]> = [
      ["bridge", "passage", "up"],
      ["crew", "passage", null],
      ["passage", "airlock", null],
      ["passage", "hold", "down"],
      ["bay", "hold", null],
      ["hold", "engineering", null],
    ];
    const links: Array<{
      key: string;
      x1: number;
      y1: number;
      x2: number;
      y2: number;
      touchesActive: boolean;
      stair: "up" | "down" | null;
      sx: number;
      sy: number;
    }> = [];
    for (const [aId, bId, stair] of pairs) {
      const a = byId.get(aId);
      const b = byId.get(bId);
      if (!a || !b) continue;
      const vertical = Math.abs(a.cy - b.cy) >= Math.abs(a.cx - b.cx);
      let x1: number;
      let y1: number;
      let x2: number;
      let y2: number;
      let sx: number;
      let sy: number;
      if (vertical) {
        const mx = (Math.max(a.x, b.x) + Math.min(a.x + a.w, b.x + b.w)) * 0.5;
        const my = a.cy < b.cy ? (a.y + a.h + b.y) * 0.5 : (b.y + b.h + a.y) * 0.5;
        x1 = mx;
        y1 = my - 4;
        x2 = mx;
        y2 = my + 4;
        sx = mx + 10;
        sy = my + 3;
      } else {
        const mx = a.cx < b.cx ? (a.x + a.w + b.x) * 0.5 : (b.x + b.w + a.x) * 0.5;
        const my = (Math.max(a.y, b.y) + Math.min(a.y + a.h, b.y + b.h)) * 0.5;
        x1 = mx - 4;
        y1 = my;
        x2 = mx + 4;
        y2 = my;
        sx = mx;
        sy = my - 6;
      }
      links.push({
        key: `${aId}-${bId}`,
        x1,
        y1,
        x2,
        y2,
        touchesActive: a.isActive || b.isActive,
        stair,
        sx,
        sy,
      });
    }
    return links;
  });

  const questRoomObj = $derived(questRoomEntry ? stationPack.rooms.get(questRoomEntry) ?? null : null);
  const questFloorDelta = $derived(
    questRoomObj ? questRoomObj.floorIndex - stationLayout.floorIndex : 0,
  );

  function stepFloor(delta: number): void {
    const floors = stationLayout.floors;
    if (floors.length <= 1) return;
    const idx = floors.indexOf(stationLayout.floorIndex);
    if (idx >= 0) {
      const nextIdx = Math.max(0, Math.min(floors.length - 1, idx + delta));
      manualFloorOffset = floors[nextIdx] ?? stationLayout.floorIndex;
      return;
    }
    const candidates =
      delta > 0
        ? floors.filter((f) => f > stationLayout.floorIndex)
        : floors.filter((f) => f < stationLayout.floorIndex);
    if (candidates.length === 0) return;
    manualFloorOffset = delta > 0 ? candidates[0]! : candidates[candidates.length - 1]!;
  }

  function clickStationRoom(targetEntry: string): void {
    if (!activeRoomEntry || targetEntry === activeRoomEntry) return;
    const hops = findStationExitPath(stationPack, activeRoomEntry, targetEntry);
    const first = hops[0];
    if (first?.command) {
      onCmd(first.command);
    }
  }

  function clickShipCompartment(targetComp: string): void {
    if (orbitalDockingActive || !activeShipCompartment || targetComp === activeShipCompartment) return;
    const hops = findShipExitPath(shipTemplate, activeShipCompartment, targetComp);
    const first = hops[0];
    if (first?.command) {
      onCmd(first.command);
    }
  }
</script>

<aside class="mm-dock" class:collapsed aria-label="tactical minimap">
  <header class="mm-head">
    <span class="mm-title">
      {#if showOrbitalRadar && orbitalRadarPlot}
        Orbital Radar ({orbitalRadarPlot.rangeKm} km){#if orbitalRadarPlot.hostileCount > 0}
          <span class="mm-foe-hdr"
            >· {orbitalRadarPlot.hostileCount} {orbitalRadarPlot.hostileCount === 1 ? "Foe" : "Foes"}</span
          >
        {/if}{#if orbitalRadarPlot.derelictCount > 0}
          <span class="mm-hulk-hdr"
            >· {orbitalRadarPlot.derelictCount} {orbitalRadarPlot.derelictCount === 1 ? "Hulk" : "Hulks"}</span
          >
        {/if}{#if orbitalRadarPlot.lockedBlip}
          {@const lockedBlipMeta = orbitalRadarPlot.blips.find((b) => b.locked)}
          {#if lockedBlipMeta}
            {@const lockSuffix =
              lockedBlipMeta.kind === "derelict"
                ? " [Hulk]"
                : lockedBlipMeta.kind === "friendly"
                  ? " [Ally]"
                  : lockedBlipMeta.kind === "rock"
                    ? " [Rock]"
                    : !orbitalHullWrecked && !orbitalDockingActive && orbitalRadarPlot.lockedInPdc
                      ? " [In PDC]"
                      : ""}
            <span
              class="mm-lock-hdr"
              data-lock-kind={lockedBlipMeta.kind}
              aria-label="orbital radar locked target"
              >· Lock {lockedBlipMeta.label}{lockSuffix}</span
            >
          {/if}
        {/if}{#if orbitalRadarPlot.outgoingTorpedoCount > 0}
          <span class="mm-out-torp-hdr"
            >· {orbitalRadarPlot.outgoingTorpedoCount} Out{#if orbitalRadarPlot.minOutgoingTorpedoTtiS !== null}
              {" "}T-{orbitalRadarPlot.minOutgoingTorpedoTtiS}s{/if}</span
          >
        {/if}{#if orbitalRadarPlot.incomingTorpedoCount > 0}
          <span class="mm-torp-hdr"
            >· {orbitalRadarPlot.incomingTorpedoCount} In{#if orbitalRadarPlot.minIncomingTorpedoTtiS !== null}
              {" "}T-{orbitalRadarPlot.minIncomingTorpedoTtiS}s{/if}</span
          >
        {/if}{#if !orbitalHullWrecked && !orbitalDockingActive && orbitalRadarPlot.ownBurnG !== null}
          <span class="mm-burn-hdr"> · {orbitalRadarPlot.ownBurnG.toFixed(1)}G</span>
        {/if}{#if orbitalHullWrecked}
          <span class="mm-wreck-alert">[Wreck]</span>
        {/if}{#if orbitalDryDv}
          <span class="mm-dv-alert">[0 dV]</span>
        {/if}{#if orbitalDockingActive}
          <span class="mm-dock-hdr">[Docking]</span>
        {/if}{#if !orbitalHullWrecked && !orbitalDockingActive && orbitalRadarPlot.pdcAlert}
          <span class="mm-pdc-alert">[PDC Alert]</span>
        {/if}
      {:else if isAboardShip}
        {shipTemplate.label || "Ship"} · Deckplan{#if orbitalHullWrecked}
          {" "}<span class="mm-wreck-alert">[Wreck]</span>
        {/if}{#if orbitalDockingActive}
          {" "}<span class="mm-dock-hdr">[Docking]</span>
        {/if}
      {:else}
        Deck {stationLayout.floorIndex + 1} · {stationPack.name}
        {#if questRoomObj && questFloorDelta !== 0}
          <span class="mm-qdelta" class:recover={questRecoverRig}>
            [{questFloorDelta > 0 ? "▲" : "▼"} D{questRoomObj.floorIndex + 1}{questRecoverRig ? "!" : questIsTurnIn ? "?" : "!"}]
          </span>
        {/if}
      {/if}
    </span>
    <div class="mm-head-btns">
      {#if isAboardShip && !collapsed && orbitalRadarPlot !== null}
        {#if showOrbitalRadar}
          <button
            type="button"
            class="mm-btn"
            title="Zoom radar in"
            aria-label="Zoom radar in"
            disabled={radarZoomIdx >= RADAR_ZOOMS.length - 1}
            onclick={() => stepRadarZoom(+1)}
          >+</button>
          <button
            type="button"
            class="mm-btn"
            title="Zoom radar out"
            aria-label="Zoom radar out"
            disabled={radarZoomIdx <= 0}
            onclick={() => stepRadarZoom(-1)}
          >−</button>
        {/if}
        <button
          type="button"
          class="mm-btn mm-mode-btn"
          aria-pressed={showOrbitalRadar}
          title={showOrbitalRadar ? "Switch to ship deckplan" : "Switch to orbital radar"}
          aria-label="Toggle orbital radar and deckplan"
          onclick={() => (radarModeOverride = showOrbitalRadar ? "deck" : "radar")}
        >
          {showOrbitalRadar ? "Deck" : "Radar"}
        </button>
      {/if}
      {#if !isAboardShip && !collapsed && stationLayout.floors.length > 1}
        {@const floorIdx = stationLayout.floors.indexOf(stationLayout.floorIndex)}
        {@const canStepUp =
          floorIdx >= 0
            ? floorIdx < stationLayout.floors.length - 1
            : stationLayout.floors.some((f) => f > stationLayout.floorIndex)}
        {@const canStepDown =
          floorIdx >= 0
            ? floorIdx > 0
            : stationLayout.floors.some((f) => f < stationLayout.floorIndex)}
        <button
          type="button"
          class="mm-btn"
          title="Deck up"
          aria-label="Deck up"
          disabled={!canStepUp}
          onclick={() => stepFloor(+1)}
        >
          ▲
        </button>
        <button
          type="button"
          class="mm-btn"
          title="Deck down"
          aria-label="Deck down"
          disabled={!canStepDown}
          onclick={() => stepFloor(-1)}
        >
          ▼
        </button>
      {/if}
      <button
        type="button"
        class="mm-btn"
        aria-expanded={!collapsed}
        title={collapsed ? "Expand minimap" : "Collapse minimap"}
        aria-label={collapsed ? "Expand minimap" : "Collapse minimap"}
        onclick={() => (collapsed = !collapsed)}
      >
        {collapsed ? "+" : "—"}
      </button>
    </div>
  </header>

  {#if !collapsed}
    <div class="mm-body">
      {#if showOrbitalRadar && orbitalRadarPlot}
        <svg class="mm-svg" viewBox="0 0 180 180" role="img" aria-label="orbital tactical radar">
          <circle cx="90" cy="90" r="26" class="mm-radar-ring" />
          <circle cx="90" cy="90" r="52" class="mm-radar-ring" />
          <circle cx="90" cy="90" r="78" class="mm-radar-ring" />
          <text x="92" y="66" class="mm-ring-lbl">{formatRadarRingKm(orbitalRadarPlot.rangeKm / 3)}</text>
          <text x="92" y="40" class="mm-ring-lbl">{formatRadarRingKm((orbitalRadarPlot.rangeKm * 2) / 3)}</text>
          <text x="92" y="16" class="mm-ring-lbl">{formatRadarRingKm(orbitalRadarPlot.rangeKm)}</text>
          <line x1="90" y1="10" x2="90" y2="170" class="mm-radar-axis" />
          <line x1="10" y1="90" x2="170" y2="90" class="mm-radar-axis" />
          <text x="90" y="9" text-anchor="middle" class="mm-cardinal">N</text>
          <text x="174" y="93" text-anchor="middle" class="mm-cardinal">E</text>
          <text x="90" y="178" text-anchor="middle" class="mm-cardinal">S</text>
          <text x="6" y="93" text-anchor="middle" class="mm-cardinal">W</text>
          {#if orbitalRadarPlot.pdcRadiusPx !== null}
            <circle
              cx="90"
              cy="90"
              r={orbitalRadarPlot.pdcRadiusPx}
              class="mm-pdc-ring"
              class:alert={!orbitalHullWrecked && !orbitalDockingActive && orbitalRadarPlot.pdcAlert}
              data-pdc-alert={!orbitalHullWrecked && !orbitalDockingActive && orbitalRadarPlot.pdcAlert ? "true" : "false"}
            />
          {/if}
          {#if !orbitalHullWrecked && !orbitalDockingActive && orbitalRadarPlot.lockedBlip}
            <line
              x1="90"
              y1="90"
              x2={orbitalRadarPlot.lockedBlip.x}
              y2={orbitalRadarPlot.lockedBlip.y}
              class="mm-lock-line"
              data-kind={orbitalRadarPlot.lockedBlip.kind}
            />
          {/if}
          {#if !orbitalHullWrecked && orbitalRadarPlot.lockedBlip && orbitalRadarPlot.leadPip}
            <line
              x1={orbitalRadarPlot.lockedBlip.x}
              y1={orbitalRadarPlot.lockedBlip.y}
              x2={orbitalRadarPlot.leadPip.x}
              y2={orbitalRadarPlot.leadPip.y}
              class="mm-lead-line"
            />
            <g
              class="mm-lead-pip"
              role="button"
              tabindex={orbitalDockingActive ? -1 : 0}
              aria-disabled={orbitalDockingActive ? "true" : undefined}
              aria-label="Slew nose to ballistic lead intercept"
              onclick={() => {
                if (!orbitalDockingActive) onCmd(orbitalRadarPlot.leadPip!.command);
              }}
              onkeydown={(e) => {
                if (!orbitalDockingActive && (e.key === "Enter" || e.key === " ")) {
                  e.preventDefault();
                  onCmd(orbitalRadarPlot.leadPip!.command);
                }
              }}
            >
              <title>{orbitalDockingActive
                ? "6-DOF docking approach active — abort dock first"
                : `Lead intercept (${orbitalRadarPlot.leadPip.flightSec}s): ${orbitalRadarPlot.leadPip.command}`}</title>
              <polygon
                points={`${orbitalRadarPlot.leadPip.x},${orbitalRadarPlot.leadPip.y - 4.5} ${orbitalRadarPlot.leadPip.x + 4.5},${orbitalRadarPlot.leadPip.y} ${orbitalRadarPlot.leadPip.x},${orbitalRadarPlot.leadPip.y + 4.5} ${orbitalRadarPlot.leadPip.x - 4.5},${orbitalRadarPlot.leadPip.y}`}
                class="mm-lead-diamond"
              />
            </g>
          {/if}
          {#if orbitalRadarPlot.ownVelTip}
            <line
              x1="90"
              y1="90"
              x2={orbitalRadarPlot.ownVelTip.x}
              y2={orbitalRadarPlot.ownVelTip.y}
              class="mm-own-vel"
            />
            <circle
              cx={orbitalRadarPlot.ownVelTip.x}
              cy={orbitalRadarPlot.ownVelTip.y}
              r="2.2"
              class="mm-own-vel-tip"
            />
          {/if}
          {#if !orbitalHullWrecked && !orbitalDockingActive && orbitalRadarPlot.ownAccelTip}
            <line
              x1="90"
              y1="90"
              x2={orbitalRadarPlot.ownAccelTip.x}
              y2={orbitalRadarPlot.ownAccelTip.y}
              class="mm-own-accel"
            />
            <circle
              cx={orbitalRadarPlot.ownAccelTip.x}
              cy={orbitalRadarPlot.ownAccelTip.y}
              r="2.2"
              class="mm-own-accel-tip"
            />
          {/if}
          <polygon
            points={orbitalRadarPlot.spinalConePoints}
            class="mm-spinal-cone"
            class:on-bore={!orbitalHullWrecked && !orbitalDockingActive && orbitalRadarPlot.spinalOnBore}
            data-on-bore={!orbitalHullWrecked && !orbitalDockingActive && orbitalRadarPlot.spinalOnBore ? "true" : "false"}
          />
          <g transform={`translate(90, 90) rotate(${orbitalRadarPlot.shipYawDeg})`}>
            <polygon points="0,-7 4.5,5 0,2.5 -4.5,5" class="mm-self-chevron" />
          </g>
          {#each orbitalRadarPlot.blips as blip (blip.id)}
            {#if blip.command}
              {@const rockDryBlocked = blip.kind === "rock" && orbitalDryDv}
              {@const blipBlocked = orbitalHullWrecked || orbitalDockingActive || rockDryBlocked}
              <g
                class="mm-radar-blip"
                role="button"
                tabindex={blipBlocked ? -1 : 0}
                aria-disabled={blipBlocked ? "true" : undefined}
                data-wrecked={orbitalHullWrecked ? "true" : undefined}
                data-dry-dv={rockDryBlocked ? "true" : undefined}
                aria-label={`${blip.kind === "rock" ? "Approach" : "Lock"} ${blip.label}`}
                onclick={() => {
                  if (!blipBlocked) onCmd(blip.command!);
                }}
                onkeydown={(ev) => {
                  if (!blipBlocked && (ev.key === "Enter" || ev.key === " ")) {
                    ev.preventDefault();
                    onCmd(blip.command!);
                  }
                }}
              >
                <title>{orbitalHullWrecked
                  ? "Hull wrecked — sensors offline"
                  : orbitalDockingActive
                    ? "6-DOF docking approach active — abort dock first"
                    : rockDryBlocked
                      ? "Out of propellant (0 m/s dV)"
                      : blip.command}</title>
                {#if blip.vxPx !== null && blip.vyPx !== null}
                  <line
                    x1={blip.x}
                    y1={blip.y}
                    x2={blip.vxPx}
                    y2={blip.vyPx}
                    class="mm-blip-vel"
                    data-kind={blip.kind}
                  />
                {/if}
                <circle
                  cx={blip.x}
                  cy={blip.y}
                  r="4"
                  class="mm-blip-dot"
                  data-kind={blip.kind}
                  data-clamped={blip.clamped ? "true" : undefined}
                />
                {#if blip.clamped}
                  <circle
                    cx={blip.x}
                    cy={blip.y}
                    r="6.2"
                    class="mm-blip-clamped"
                    data-kind={blip.kind}
                    aria-label="contact beyond radar range"
                  />
                {/if}
                {#if typeof blip.deltaZKm === "number" && Math.abs(blip.deltaZKm) >= 1}
                  <text
                    x={blip.x - 7}
                    y={blip.y - 3}
                    class="mm-blip-alt"
                    data-alt={blip.deltaZKm > 0 ? "above" : "below"}
                  >{blip.deltaZKm > 0 ? "▲" : "▼"}</text>
                {/if}
                {#if !orbitalHullWrecked && !orbitalDockingActive && blip.locked}
                  <circle cx={blip.x} cy={blip.y} r="7.5" class="mm-blip-lock" data-kind={blip.kind} />
                {/if}
                {#if blip.locked || blip.kind === "hostile" || blip.kind === "derelict"}
                  <text
                    x={Math.min(148, blip.x + 6)}
                    y={blip.y + 3}
                    class="mm-blip-lbl"
                    class:locked={blip.locked}
                  >{blip.label.slice(0, 10)}{#if !orbitalHullWrecked && !orbitalDockingActive && blip.locked && lockedStrikeBandTag && blip.kind !== "derelict" && blip.kind !== "friendly" && blip.kind !== "rock"}{" "}[{lockedStrikeBandTag}]{/if}</text>
                {/if}
              </g>
            {:else}
              {#if blip.targetX !== null && blip.targetY !== null}
                <line
                  x1={blip.x}
                  y1={blip.y}
                  x2={blip.targetX}
                  y2={blip.targetY}
                  class="mm-torp-vec"
                  data-kind={blip.kind}
                />
              {/if}
              <circle cx={blip.x} cy={blip.y} r="2.8" class="mm-blip-dot mm-torp-dot" data-kind={blip.kind} />
            {/if}
          {/each}
        </svg>
      {:else if isAboardShip}
        <svg class="mm-svg" viewBox="0 0 180 180" role="img" aria-label="ship interior deckplan">
          {#each shipBoxes as comp (comp.id)}
            {@const isQuestComp =
              !orbitalDockingActive &&
              Boolean(questShipCompartment) &&
              comp.id.toLowerCase() === (questShipCompartment ?? "").toLowerCase()}
            {@const isSimBay = comp.id.toLowerCase() === "engineering"}
            <g
              class="mm-room"
              role="button"
              tabindex={orbitalDockingActive ? -1 : 0}
              aria-disabled={orbitalDockingActive ? "true" : undefined}
              aria-label={`Move to ${comp.name}`}
              onclick={() => clickShipCompartment(comp.id)}
              onkeydown={(ev) => {
                if (!orbitalDockingActive && (ev.key === "Enter" || ev.key === " ")) {
                  ev.preventDefault();
                  clickShipCompartment(comp.id);
                }
              }}
            >
              <title>{orbitalDockingActive
                ? "6-DOF docking approach active — abort dock first"
                : `Move to ${comp.name}`}</title>
              <rect
                x={comp.x}
                y={comp.y}
                width={comp.w}
                height={comp.h}
                rx="3"
                class="mm-rect"
                class:active={comp.isActive}
                class:quest={isQuestComp}
                class:sim-bay={isSimBay && !isQuestComp && !comp.isActive}
                class:recover={isQuestComp && questRecoverRig}
              />
              <text x={comp.cx} y={comp.cy + 3} class="mm-lbl" class:active={comp.isActive} class:quest={isQuestComp} class:sim-bay={isSimBay && !isQuestComp && !comp.isActive}>
                {comp.shortCode}
              </text>
              {#if comp.isActive}
                <circle cx={comp.x + 7} cy={comp.y + 7} r="3" class="mm-player-dot" />
              {/if}
              {#if isSimBay}
                <circle
                  cx={comp.x + comp.w - 6}
                  cy={comp.y + 6}
                  r="3"
                  class="mm-sim-dot"
                  data-sim-beacon="true"
                />
              {/if}
              {#if isQuestComp}
                <circle
                  cx={comp.x + comp.w - 7}
                  cy={comp.y + 7}
                  r="4"
                  class="mm-quest-dot"
                  class:recover={questRecoverRig}
                />
              {/if}
            </g>
          {/each}
          {#each shipHatchLinks as link (link.key)}
            <line
              x1={link.x1}
              y1={link.y1}
              x2={link.x2}
              y2={link.y2}
              class="mm-door"
              class:active-door={link.touchesActive}
              data-ship-hatch={link.key}
            />
            {#if link.stair}
              <text
                x={link.sx}
                y={link.sy}
                class="mm-stair"
                class:up={link.stair === "up"}
                class:down={link.stair === "down"}
              >
                {link.stair === "up" ? "▲" : "▼"}
              </text>
            {/if}
          {/each}
        </svg>
      {:else}
        <svg class="mm-svg" viewBox="0 0 180 180" role="img" aria-label="station floorplan minimap">
          <text x="90" y="9" class="mm-compass">N</text>
          {#each stationLayout.rooms as rm (rm.entryId)}
            {@const isQuestRm =
              Boolean(questRoomEntry) &&
              rm.entryId.toLowerCase() === (questRoomEntry ?? "").toLowerCase()}
            <g
              class="mm-room"
              role="button"
              tabindex="0"
              aria-label={`Walk to ${rm.name}`}
              onclick={() => clickStationRoom(rm.entryId)}
              onkeydown={(ev) => {
                if (ev.key === "Enter" || ev.key === " ") {
                  ev.preventDefault();
                  clickStationRoom(rm.entryId);
                }
              }}
            >
              <rect
                x={rm.x}
                y={rm.y}
                width={rm.w}
                height={rm.h}
                class="mm-rect"
                class:active={rm.isActive}
                class:quest={isQuestRm}
                class:recover={isQuestRm && questRecoverRig}
              />
              {#if rm.w >= 20 && rm.h >= 14}
                <text x={rm.cx} y={rm.cy + 3} class="mm-lbl" class:active={rm.isActive} class:quest={isQuestRm}>
                  {rm.shortCode}
                </text>
              {/if}
              {#if rm.isActive}
                <circle cx={rm.cx} cy={Math.min(rm.y + rm.h - 4, rm.cy + 9)} r="3" class="mm-player-dot" />
              {/if}
              {#if isQuestRm}
                <circle
                  cx={rm.cx}
                  cy={Math.max(rm.y + 5, rm.cy - 8)}
                  r="4.5"
                  class="mm-quest-dot"
                  class:recover={questRecoverRig}
                />
              {/if}
            </g>
          {/each}

          {#each stationLayout.doors as door (door.id)}
            <line
              x1={door.x1}
              y1={door.y1}
              x2={door.x2}
              y2={door.y2}
              class="mm-door"
              class:active-door={door.touchesActive}
              class:locked-door={door.locked}
              data-door-id={door.id}
            />
          {/each}

          {#each stationLayout.stairs as st (st.id)}
            <text x={st.x} y={st.y + 3} class="mm-stair" class:up={st.goesUp} class:down={!st.goesUp}>
              {st.goesUp ? "▲" : "▼"}
            </text>
          {/each}
        </svg>
      {/if}
    </div>
    {#if statusCue}
      <div class="mm-cue-wrap">
        {#if statusCue.action}
          <button
            type="button"
            class="mm-cue"
            class:ready={statusCue.tone === "ready"}
            class:warn={statusCue.tone === "warn"}
            aria-label="minimap corridor status cue"
            title={statusCue.title ?? statusCue.text}
            onclick={() => onCmd(statusCue.action!)}
          >
            {statusCue.text}
          </button>
        {:else}
          <span
            class="mm-cue"
            class:ready={statusCue.tone === "ready"}
            class:warn={statusCue.tone === "warn"}
            role="status"
            aria-label="minimap corridor status cue"
            title={statusCue.title ?? statusCue.text}
          >
            {statusCue.text}
          </span>
        {/if}
      </div>
    {/if}
  {/if}
</aside>

<style>
  .mm-dock {
    position: absolute;
    top: 0.55rem;
    left: 0.65rem;
    z-index: 4;
    width: 194px;
    border-radius: 7px;
    border: 1px solid rgb(78 158 214 / 52%);
    background: rgb(6 13 24 / 88%);
    backdrop-filter: blur(4px);
    box-shadow: 0 4px 14px rgb(0 0 0 / 48%);
    font-family: var(--font-mono);
    user-select: none;
  }

  .mm-dock.collapsed {
    width: auto;
    max-width: 210px;
  }

  .mm-head {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 0.25rem;
    padding: 0.22rem 0.4rem;
    background: rgb(14 30 50 / 92%);
    border-bottom: 1px solid rgb(72 138 188 / 35%);
    border-radius: 6px 6px 0 0;
  }

  .mm-dock.collapsed .mm-head {
    border-bottom: none;
    border-radius: 6px;
  }

  .mm-title {
    font-size: 0.64rem;
    font-weight: 700;
    color: #8ee0ff;
    text-transform: uppercase;
    letter-spacing: 0.03em;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  .mm-qdelta {
    color: #fde047;
    margin-left: 0.2rem;
  }

  .mm-qdelta.recover {
    color: #f87171;
  }

  .mm-head-btns {
    display: flex;
    align-items: center;
    gap: 0.16rem;
    flex: none;
  }

  .mm-btn {
    border: 1px solid rgb(82 146 196 / 45%);
    background: rgb(20 42 66 / 90%);
    color: #cceaff;
    font-size: 0.62rem;
    font-weight: 700;
    line-height: 1;
    padding: 0.12rem 0.28rem;
    border-radius: 3px;
    cursor: pointer;
  }

  .mm-btn:hover {
    background: rgb(32 68 102 / 95%);
  }

  .mm-body {
    padding: 0.22rem;
  }

  .mm-svg {
    display: block;
    width: 100%;
    height: 168px;
    background: #070d16;
    border-radius: 4px;
  }

  .mm-room {
    cursor: pointer;
  }

  .mm-rect {
    fill: #142234;
    stroke: #446686;
    stroke-width: 1.2;
  }

  .mm-room:hover .mm-rect {
    fill: #1d354f;
  }

  .mm-rect.active {
    fill: #1c5470;
    stroke: #5ce2ff;
    stroke-width: 1.6;
  }

  .mm-rect.quest {
    fill: #3e3416;
    stroke: #ffd630;
    stroke-width: 1.6;
  }

  .mm-rect.recover {
    fill: #4e1e1c;
    stroke: #ff7662;
    stroke-width: 1.6;
  }

  .mm-rect.sim-bay {
    fill: #103044;
    stroke: #48d0f5;
    stroke-width: 1.4;
  }

  .mm-lbl {
    fill: #a8c8e4;
    font-size: 7.5px;
    font-weight: 700;
    text-anchor: middle;
    pointer-events: none;
  }

  .mm-lbl.active {
    fill: #e0faff;
  }

  .mm-lbl.quest {
    fill: #fef08a;
  }

  .mm-lbl.sim-bay {
    fill: #7dd3fc;
  }

  .mm-player-dot {
    fill: #6effb4;
    stroke: #07121e;
    stroke-width: 1;
    pointer-events: none;
  }

  .mm-sim-dot {
    fill: #38bdf8;
    stroke: #061826;
    stroke-width: 1;
    pointer-events: none;
  }

  .mm-quest-dot {
    fill: #fbbf24;
    stroke: #241904;
    stroke-width: 1;
    pointer-events: none;
  }

  .mm-quest-dot.recover {
    fill: #f87171;
  }

  .mm-door {
    stroke: #5fcebe;
    stroke-width: 2.6;
    stroke-linecap: round;
    pointer-events: none;
  }

  .mm-door.active-door {
    stroke: #96ffe0;
    stroke-width: 3.4;
  }

  .mm-door.locked-door {
    stroke: #ec564e;
    stroke-width: 2.8;
  }

  .mm-stair {
    font-size: 8px;
    font-weight: 800;
    text-anchor: middle;
    pointer-events: none;
  }

  .mm-stair.up {
    fill: #6ee8ff;
  }

  .mm-stair.down {
    fill: #ffc654;
  }

  .mm-compass {
    fill: #f2d972;
    font-size: 8px;
    font-weight: 800;
    text-anchor: middle;
    pointer-events: none;
  }

  .mm-cue-wrap {
    padding: 0 0.24rem 0.26rem;
  }

  .mm-cue {
    display: block;
    width: 100%;
    padding: 0.16rem 0.34rem;
    border-radius: 4px;
    border: 1px solid rgb(56 189 248 / 45%);
    background: rgb(10 28 46 / 92%);
    color: #bae6fd;
    font: inherit;
    font-size: 0.62rem;
    font-weight: 700;
    text-align: center;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }

  button.mm-cue {
    cursor: pointer;
  }

  button.mm-cue:hover {
    filter: brightness(1.14);
  }

  .mm-cue.ready {
    border-color: rgb(52 211 153 / 58%);
    background: rgb(10 42 32 / 92%);
    color: #a7f3d0;
  }

  .mm-cue.warn {
    border-color: rgb(251 191 36 / 62%);
    background: rgb(52 32 8 / 92%);
    color: #fef3c7;
  }

  .mm-pdc-alert,
  .mm-wreck-alert {
    color: #f87171;
    margin-left: 0.25rem;
    font-weight: 800;
  }

  .mm-dv-alert {
    color: #fb923c;
    margin-left: 0.25rem;
    font-weight: 800;
  }

  .mm-dock-hdr {
    color: #5eead4;
    margin-left: 0.25rem;
    font-weight: 800;
  }

  .mm-radar-blip[aria-disabled="true"],
  .mm-radar-blip[data-dry-dv="true"] {
    opacity: 0.42;
    cursor: not-allowed;
  }

  .mm-mode-btn {
    padding: 0 0.28rem;
    width: auto;
    font-size: 0.62rem;
  }

  .mm-radar-ring {
    fill: none;
    stroke: #1f3c55;
    stroke-width: 1;
  }

  .mm-radar-axis {
    stroke: #173044;
    stroke-width: 0.8;
  }

  .mm-pdc-ring {
    fill: none;
    stroke: #38bdf8;
    stroke-width: 1.3;
    stroke-dasharray: 3 2;
  }

  .mm-pdc-ring.alert {
    stroke: #f87171;
    stroke-width: 1.9;
    stroke-dasharray: none;
  }

  .mm-lock-line {
    stroke: #fde047;
    stroke-width: 1.2;
    stroke-dasharray: 3 2;
    pointer-events: none;
  }

  .mm-lock-line[data-kind="friendly"] {
    stroke: #38bdf8;
  }

  .mm-lock-line[data-kind="derelict"] {
    stroke: #34d399;
  }

  .mm-self-chevron {
    fill: #52ffb2;
    pointer-events: none;
  }

  .mm-radar-blip {
    cursor: pointer;
  }

  .mm-blip-dot[data-kind="hostile"] {
    fill: #ff524c;
  }

  .mm-blip-dot[data-kind="friendly"] {
    fill: #56e894;
  }

  .mm-blip-dot[data-kind="derelict"] {
    fill: #34d399;
  }

  .mm-blip-dot[data-kind="rock"] {
    fill: #ecc24e;
  }

  .mm-blip-dot[data-kind="neutral"] {
    fill: #66c6f8;
  }

  .mm-blip-dot[data-kind="torpedo_in"] {
    fill: #ff6024;
    pointer-events: none;
  }

  .mm-blip-dot[data-kind="torpedo_out"] {
    fill: #38bdf8;
    pointer-events: none;
  }

  .mm-torp-dot {
    pointer-events: none;
  }

  .mm-blip-clamped {
    fill: none;
    stroke: #94a3b8;
    stroke-width: 1;
    stroke-dasharray: 2 1.5;
    pointer-events: none;
  }

  .mm-blip-lock {
    fill: none;
    stroke: #fde047;
    stroke-width: 1.3;
    pointer-events: none;
  }

  .mm-blip-lock[data-kind="friendly"] {
    stroke: #38bdf8;
  }

  .mm-blip-lock[data-kind="derelict"] {
    stroke: #34d399;
  }

  .mm-blip-vel {
    stroke: #94a3b8;
    stroke-width: 1.1;
    pointer-events: none;
  }

  .mm-blip-vel[data-kind="hostile"] {
    stroke: #fca5a5;
  }

  .mm-own-vel {
    stroke: #38bdf8;
    stroke-width: 1.5;
    stroke-dasharray: 3 2;
    pointer-events: none;
  }

  .mm-own-vel-tip {
    fill: #7dd3fc;
    pointer-events: none;
  }

  .mm-own-accel {
    stroke: #fb923c;
    stroke-width: 1.7;
    pointer-events: none;
  }

  .mm-own-accel-tip {
    fill: #fdba74;
    pointer-events: none;
  }

  .mm-burn-hdr {
    color: #fb923c;
    font-weight: 700;
  }

  .mm-hulk-hdr {
    color: #34d399;
    font-weight: 700;
    margin-left: 0.2rem;
  }

  .mm-lock-hdr {
    color: #fbbf24;
    font-weight: 700;
    margin-left: 0.2rem;
  }

  .mm-lock-hdr[data-lock-kind="friendly"] {
    color: #38bdf8;
  }

  .mm-lock-hdr[data-lock-kind="derelict"] {
    color: #34d399;
  }

  .mm-cardinal {
    fill: #64748b;
    font-size: 7.5px;
    font-weight: 700;
    font-family: var(--font-mono);
    pointer-events: none;
  }

  .mm-ring-lbl {
    fill: #64748b;
    font-size: 6px;
    font-family: var(--font-mono);
    pointer-events: none;
  }

  .mm-torp-hdr {
    margin-left: 0.28rem;
    color: #fdba74;
    font-weight: 700;
  }

  .mm-out-torp-hdr {
    margin-left: 0.28rem;
    color: #38bdf8;
    font-weight: 700;
  }

  .mm-foe-hdr {
    margin-left: 0.28rem;
    color: #f87171;
    font-weight: 700;
  }

  .mm-torp-vec {
    stroke: #fb923c;
    stroke-width: 1.1;
    stroke-dasharray: 2.5 2;
    pointer-events: none;
  }

  .mm-torp-vec[data-kind="torpedo_out"] {
    stroke: #38bdf8;
  }

  .mm-lead-line {
    stroke: #6ee7b7;
    stroke-width: 1.2;
    stroke-dasharray: 2 2;
    pointer-events: none;
  }

  .mm-lead-pip {
    cursor: pointer;
  }

  .mm-lead-diamond {
    fill: rgb(250 204 21 / 25%);
    stroke: #fde047;
    stroke-width: 1.3;
  }

  .mm-blip-lbl {
    fill: #cbd5e1;
    font-size: 6.5px;
    font-weight: 700;
    pointer-events: none;
  }

  .mm-blip-lbl.locked {
    fill: #fde047;
  }

  .mm-blip-alt {
    fill: #7dd3fc;
    font-size: 6px;
    font-weight: 700;
    pointer-events: none;
  }

  .mm-blip-alt[data-alt="below"] {
    fill: #c4b5fd;
  }

  .mm-spinal-cone {
    fill: rgb(56 189 248 / 12%);
    stroke: rgb(56 189 248 / 38%);
    stroke-width: 0.9;
    stroke-dasharray: 2 2;
    pointer-events: none;
  }

  .mm-spinal-cone.on-bore {
    fill: rgb(52 211 153 / 22%);
    stroke: rgb(52 211 153 / 78%);
    stroke-dasharray: none;
  }
</style>
