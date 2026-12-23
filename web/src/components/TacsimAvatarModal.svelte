<script lang="ts">
  import type { GameApp } from "$lib/game.svelte";
  import {
    ACCENT_SWATCHES,
    AVATAR_ARCHETYPES,
    AVATAR_GEAR,
    avatarAccessories,
    avatarBangsShow,
    avatarHairShape,
    avatarHasTips,
    avatarHeadCover,
    bangsLabel,
    createDefaultAvatar,
    encodeAvatarSpec,
    EYE_NAMES,
    faceLabel,
    gearToggleLabel,
    HAIR_SWATCHES,
    hairLabel,
    maxBangsForArchetype,
    maxFaceForArchetype,
    maxHairForArchetype,
    OUTFIT_NAMES,
    PRIMARY_SWATCHES,
    randomizeAvatarProfile,
    resolveAvatarAccentHex,
    resolveAvatarEyeHex,
    resolveAvatarHairHex,
    resolveAvatarHairTipHex,
    resolveAvatarSkinHex,
    resolveAvatarSuitHex,
    resolveAvatarTrimHex,
    switchAvatarArchetype,
    type AvatarArchetype,
    type AvatarGearBit,
    type AvatarProfile,
  } from "$lib/tacsim/avatar";

  import { onDestroy } from "svelte";
  import TacsimLookParts from "./TacsimLookParts.svelte";

  let { app, onClose }: { app: GameApp; onClose: () => void } = $props();

  let subTab = $state<"hair" | "gear" | "colors">("hair");
  const draft = $derived<AvatarProfile>(app.tacsim.selfAvatar);
  const draftWire = $derived(encodeAvatarSpec(draft));
  const isSynced = $derived(app.tacsim.avatarSyncedWire === draftWire);

  const hexCss = (n: number): string => `#${n.toString(16).padStart(6, "0")}`;
  const suitFill = $derived(hexCss(resolveAvatarSuitHex(draft)));
  const trimFill = $derived(hexCss(resolveAvatarTrimHex(draft)));
  const accentFill = $derived(hexCss(resolveAvatarAccentHex(draft)));
  const hairFill = $derived(hexCss(resolveAvatarHairHex(draft)));
  const hairTipFill = $derived(hexCss(resolveAvatarHairTipHex(draft)));
  const skinFill = $derived(hexCss(resolveAvatarSkinHex(draft)));
  const eyeFill = $derived(hexCss(resolveAvatarEyeHex(draft)));

  const headCover = $derived(avatarHeadCover(draft));
  const hairShape = $derived(headCover === "hood" ? "short" : avatarHairShape(draft));
  const visorOn = $derived((draft.gear & AVATAR_GEAR.Visor) !== 0);
  const backpackOn = $derived((draft.gear & AVATAR_GEAR.Backpack) !== 0);
  const outerLayerOn = $derived((draft.gear & AVATAR_GEAR.OuterLayer) !== 0);
  const accessories = $derived(avatarAccessories(draft));
  const archInfo = $derived(
    AVATAR_ARCHETYPES.find((a) => a.id === draft.archetype) ?? AVATAR_ARCHETYPES[1]!,
  );

  const GEAR_BITS: ReadonlyArray<AvatarGearBit> = [
    AVATAR_GEAR.Headgear,
    AVATAR_GEAR.Visor,
    AVATAR_GEAR.Backpack,
    AVATAR_GEAR.OuterLayer,
    AVATAR_GEAR.Accessories,
    AVATAR_GEAR.Weathered,
  ];

  onDestroy(() => app.tacsim.discardAvatarEdits());

  function updateDraft(next: AvatarProfile): void {
    app.tacsim.previewSelfAvatar(next);
  }

  function pickArchetype(arch: AvatarArchetype): void {
    updateDraft(switchAvatarArchetype(draft, arch));
  }

  function cycleField(
    field: "face" | "hair" | "bangs" | "eyes" | "outfit",
    delta: number,
  ): void {
    const maxInclusive =
      field === "face"
        ? maxFaceForArchetype(draft.archetype)
        : field === "hair"
          ? maxHairForArchetype(draft.archetype)
          : field === "bangs"
            ? maxBangsForArchetype(draft.archetype)
            : field === "eyes"
              ? 11
              : 5;
    const count = maxInclusive + 1;
    if (count <= 1) return;
    const nextVal = (((draft[field] + delta) % count) + count) % count;
    updateDraft({ ...draft, [field]: nextVal });
  }

  function toggleGear(bit: AvatarGearBit): void {
    const nextGear = (draft.gear & bit) !== 0 ? draft.gear & ~bit : draft.gear | bit;
    updateDraft({ ...draft, gear: nextGear });
  }

  function pickPrimary(hex: string): void {
    updateDraft({ ...draft, primaryHex: hex, outfit: 5 });
  }

  function pickAccent(hex: string): void {
    updateDraft({ ...draft, accentHex: hex, outfit: 5 });
  }

  function handleRandomize(): void {
    updateDraft(randomizeAvatarProfile(draft));
  }

  function handleSave(): void {
    app.tacsim.saveSelfAvatar(draft);
  }

  function handleReset(): void {
    app.tacsim.resetSelfAvatar();
  }
</script>

<div class="avatar-modal" role="dialog" aria-label="Character Customizer">
  <header class="av-hdr">
    <div class="av-title-block">
      <h3>Character Customizer</h3>
      <span class="av-sub">6 Playable Rigs · Server-Synced Across Unity &amp; Web</span>
    </div>
    <button type="button" class="av-close" onclick={onClose} aria-label="Close character customizer">
      Close
    </button>
  </header>

  <div class="av-body">
    <aside class="av-preview-pane">
      <div class="av-stage-card">
        <svg viewBox="0 0 180 230" class="av-svg" role="img" aria-label="Preview of the look you are editing">
          <defs>
            <linearGradient id="avHairGrad" x1="0" y1="0" x2="0" y2="1">
              <stop offset="0%" stop-color={hairFill} />
              <stop offset="100%" stop-color={hairTipFill} />
            </linearGradient>
          </defs>
          <ellipse cx="90" cy="212" rx="48" ry="8" fill={accentFill} opacity="0.22" />
          {#if backpackOn}
            <rect x="64" y="88" width="52" height="54" rx="8" fill="#1e293b" stroke={accentFill} stroke-opacity="0.35" />
          {/if}
          {#if outerLayerOn && draft.archetype === "celeste"}
            <path d="M56 88 L124 88 L134 176 L46 176 Z" fill="#1f2937" opacity="0.88" />
          {/if}
          <!-- Legs -->
          <rect x="69" y="142" width="16" height="58" rx="6" fill="#242c38" />
          <rect x="95" y="142" width="16" height="58" rx="6" fill="#242c38" />
          <rect x="68" y="168" width="18" height="24" rx="4" fill={suitFill} />
          <rect x="94" y="168" width="18" height="24" rx="4" fill={suitFill} />
          <!-- Torso & Arms -->
          <rect x={archInfo.isFemale ? 64 : 58} y="82" width={archInfo.isFemale ? 52 : 64} height="64" rx="12" fill={suitFill} />
          <rect x="70" y="92" width="40" height="24" rx="6" fill={trimFill} opacity="0.72" />
          <rect x={archInfo.isFemale ? 48 : 42} y="86" width="14" height="52" rx="6" fill={suitFill} />
          <rect x={archInfo.isFemale ? 118 : 124} y="86" width="14" height="52" rx="6" fill={suitFill} />
          {#if accessories.includes("belts")}
            <rect class="av-belts" x={archInfo.isFemale ? 62 : 56} y="132" width={archInfo.isFemale ? 56 : 68} height="8" rx="2" fill={trimFill} />
          {/if}
          {#if accessories.includes("bracers")}
            <rect class="av-bracer" x={archInfo.isFemale ? 47 : 41} y="116" width="16" height="13" rx="3" fill={trimFill} />
            <rect class="av-bracer" x={archInfo.isFemale ? 117 : 123} y="116" width="16" height="13" rx="3" fill={trimFill} />
          {/if}
          {#if outerLayerOn && draft.archetype === "astra"}
            <path d="M58 84 Q90 98 122 84 L118 98 Q90 110 62 98 Z" fill={accentFill} opacity="0.85" />
          {:else if outerLayerOn && (draft.archetype === "cyber_m" || draft.archetype === "cyber_f")}
            <path d="M58 80 L72 92 L108 92 L122 80 L124 98 L56 98 Z" fill="#1e293b" stroke={accentFill} stroke-width="1.5" />
          {/if}
          <!-- Head / Hair / Headgear -->
          {#if headCover !== "helmet"}
            {#if hairShape === "back" || hairShape === "long"}
              <rect x="64" y="42" width="52" height={hairShape === "long" ? 56 : 40} rx="14" fill="url(#avHairGrad)" />
            {:else if hairShape === "ponytail"}
              <path d="M104 34 Q130 48 120 88 Q106 72 100 50 Z" fill="url(#avHairGrad)" />
            {/if}
            <circle cx="90" cy="54" r="22" fill={skinFill} />
            <path d="M67 52 Q68 28 90 28 Q112 28 113 52 Q104 40 90 40 Q76 40 67 52 Z" fill={headCover === "hood" ? suitFill : "url(#avHairGrad)"} />
            {#if avatarBangsShow(draft)}
              <path d="M72 44 L80 54 L90 46 L100 54 L108 44 Q90 36 72 44 Z" fill={hairTipFill} />
            {/if}
            {#if headCover === "mask"}
              <rect x="72" y="48" width="36" height="28" rx="8" fill="#1e293b" />
              {#if visorOn}
                <rect x="75" y="52" width="30" height="8" rx="4" fill={accentFill} />
              {/if}
            {:else}
              <circle cx="82" cy="56" r="3" fill={eyeFill} />
              <circle cx="98" cy="56" r="3" fill={eyeFill} />
            {/if}
            {#if accessories.includes("earrings")}
              <circle class="av-earring" cx="67" cy="64" r="3" fill={trimFill} />
              <circle class="av-earring" cx="113" cy="64" r="3" fill={trimFill} />
            {/if}
            {#if accessories.includes("head ornament")}
              <rect class="av-ornament" x="72" y="28" width="36" height="5" rx="2.5" fill={accentFill} />
            {/if}
          {:else}
            <circle cx="90" cy="54" r="24" fill={suitFill} stroke={accentFill} stroke-opacity="0.5" stroke-width="1.5" />
            {#if visorOn}
              <rect x="72" y="48" width="36" height="12" rx="5" fill={accentFill} />
            {:else}
              <rect x="74" y="50" width="32" height="8" rx="3" fill="#0f172a" />
            {/if}
          {/if}
        </svg>
        <div class="av-preview-meta">
          <strong>{archInfo.label}</strong>
          <span>{hairLabel(draft.archetype, draft.hair)} · {OUTFIT_NAMES[draft.outfit]}</span>
        </div>
      </div>

      <div class="av-preview-actions">
        <button type="button" class="av-btn" onclick={handleRandomize}>Randomize</button>
        <button type="button" class="av-btn warn" onclick={handleReset}>Reset</button>
      </div>
      <p class="av-hint">
        Changes preview live on your 3D avatar. Other players see them, and read them in the game's line,
        when you save.
      </p>
    </aside>

    <section class="av-controls-pane">
      <div class="av-section-label">Archetype</div>
      <div class="av-arch-grid">
        {#each AVATAR_ARCHETYPES as arch (arch.id)}
          <button
            type="button"
            class="av-arch-btn"
            class:active={draft.archetype === arch.id}
            onclick={() => pickArchetype(arch.id)}
          >
            {arch.label}
          </button>
        {/each}
      </div>

      <div class="av-subtabs" role="tablist">
        <button type="button" role="tab" aria-selected={subTab === "hair"} class:active={subTab === "hair"} onclick={() => (subTab = "hair")}>
          Hair &amp; Face
        </button>
        <button type="button" role="tab" aria-selected={subTab === "gear"} class:active={subTab === "gear"} onclick={() => (subTab = "gear")}>
          Gear &amp; Outfit
        </button>
        <button type="button" role="tab" aria-selected={subTab === "colors"} class:active={subTab === "colors"} onclick={() => (subTab = "colors")}>
          Suit Colors
        </button>
      </div>

      {#if subTab === "hair"}
        <div class="av-cycle-list">
          <div class="av-cycle-row">
            <span>Face / Skin</span>
            <div class="av-cycle-ctl">
              <button type="button" onclick={() => cycleField("face", -1)} aria-label="Previous face">&lt;</button>
              <strong>{faceLabel(draft.archetype, draft.face)}</strong>
              <button type="button" onclick={() => cycleField("face", 1)} aria-label="Next face">&gt;</button>
            </div>
          </div>
          <div class="av-cycle-row">
            <span>Hairstyle</span>
            <div class="av-cycle-ctl">
              <button type="button" onclick={() => cycleField("hair", -1)} aria-label="Previous hairstyle">&lt;</button>
              <strong>{hairLabel(draft.archetype, draft.hair)}</strong>
              <button type="button" onclick={() => cycleField("hair", 1)} aria-label="Next hairstyle">&gt;</button>
            </div>
          </div>
          <div class="av-cycle-row">
            <span>Bangs / Fringe</span>
            <div class="av-cycle-ctl">
              <button type="button" disabled={maxBangsForArchetype(draft.archetype) === 0} onclick={() => cycleField("bangs", -1)} aria-label="Previous bangs">&lt;</button>
              <strong>{bangsLabel(draft.archetype, draft.bangs)}</strong>
              <button type="button" disabled={maxBangsForArchetype(draft.archetype) === 0} onclick={() => cycleField("bangs", 1)} aria-label="Next bangs">&gt;</button>
            </div>
          </div>
          <div class="av-cycle-row">
            <span>Eye Style</span>
            <div class="av-cycle-ctl">
              <button type="button" onclick={() => cycleField("eyes", -1)} aria-label="Previous eye style">&lt;</button>
              <strong>{EYE_NAMES[draft.eyes] ?? "Blue"}</strong>
              <button type="button" onclick={() => cycleField("eyes", 1)} aria-label="Next eye style">&gt;</button>
            </div>
          </div>
        </div>

        <div class="av-section-label">Hair Color</div>
        <div class="av-swatches">
          {#each HAIR_SWATCHES as sw, i (sw.hex)}
            <button
              type="button"
              class="av-swatch"
              class:active={draft.hairColor === i}
              style={`background:#${sw.hex}`}
              title={sw.name}
              aria-label={`Hair color ${sw.name}`}
              onclick={() => updateDraft({ ...draft, hairColor: i })}
            ></button>
          {/each}
        </div>

        {#if avatarHasTips(draft.archetype)}
          <div class="av-section-label">Hair Tip / Ombre Tint</div>
          <div class="av-swatches">
            <button
              type="button"
              class="av-swatch-text"
              class:active={draft.hairTip === 0}
              onclick={() => updateDraft({ ...draft, hairTip: 0 })}
            >
              Match
            </button>
            {#each HAIR_SWATCHES as sw, i (sw.hex)}
              <button
                type="button"
                class="av-swatch"
                class:active={draft.hairTip === i + 1}
                style={`background:#${sw.hex}`}
                title={`Tip ${sw.name}`}
                aria-label={`Hair tip ${sw.name}`}
                onclick={() => updateDraft({ ...draft, hairTip: i + 1 })}
              ></button>
            {/each}
          </div>
        {/if}
      {:else if subTab === "gear"}
        <div class="av-cycle-row">
          <span>Outfit Palette</span>
          <div class="av-cycle-ctl">
            <button type="button" onclick={() => cycleField("outfit", -1)} aria-label="Previous outfit">&lt;</button>
            <strong>{OUTFIT_NAMES[draft.outfit] ?? "Standard"}</strong>
            <button type="button" onclick={() => cycleField("outfit", 1)} aria-label="Next outfit">&gt;</button>
          </div>
        </div>

        <div class="av-section-label">Modular Gear &amp; Layers</div>
        <div class="av-gear-grid">
          {#each GEAR_BITS as bit (bit)}
            {@const label = gearToggleLabel(draft.archetype, bit)}
            {#if label}
              {@const active = (draft.gear & bit) !== 0}
              <button
                type="button"
                class="av-gear-btn"
                class:active
                onclick={() => toggleGear(bit)}
              >
                <span>{label}</span>
                <em>{active ? "On" : "Off"}</em>
              </button>
            {/if}
          {/each}
        </div>
      {:else}
        <p class="av-hint">
          Selecting a custom suit or accent color activates Custom Trim across both Unity MatID shaders and Web 3D.
        </p>
        <div class="av-section-label">Primary Suit Color</div>
        <div class="av-swatches">
          {#each PRIMARY_SWATCHES as sw (sw.hex)}
            <button
              type="button"
              class="av-swatch lg"
              class:active={draft.primaryHex === sw.hex}
              style={`background:#${sw.hex}`}
              title={sw.name}
              aria-label={`Primary suit color ${sw.name}`}
              onclick={() => pickPrimary(sw.hex)}
            ></button>
          {/each}
        </div>

        <div class="av-section-label">Visor &amp; Accent Glow</div>
        <div class="av-swatches">
          {#each ACCENT_SWATCHES as sw (sw.hex)}
            <button
              type="button"
              class="av-swatch lg"
              class:active={draft.accentHex === sw.hex}
              style={`background:#${sw.hex}`}
              title={sw.name}
              aria-label={`Accent glow ${sw.name}`}
              onclick={() => pickAccent(sw.hex)}
            ></button>
          {/each}
        </div>
      {/if}

      <footer class="av-sync-bar">
        <span class="av-sync-status" class:synced={isSynced}>
          {isSynced ? "Synced with server" : "Unsaved changes"}
        </span>
        <button type="button" class="av-save-btn" onclick={handleSave}>
          Save &amp; Sync Look
        </button>
      </footer>

      <TacsimLookParts tacsim={app.tacsim} editable />
    </section>
  </div>
</div>

<style>
  .avatar-modal {
    background: #0b1422;
    border: 1px solid rgba(56, 189, 248, 0.38);
    border-radius: 10px;
    color: #e2f1ff;
    width: min(760px, 95vw);
    max-height: 86vh;
    display: flex;
    flex-direction: column;
    overflow: hidden;
    box-shadow: 0 20px 48px rgba(0, 0, 0, 0.65);
  }
  .av-hdr {
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding: 12px 16px;
    background: rgba(15, 29, 48, 0.96);
    border-bottom: 1px solid rgba(56, 189, 248, 0.22);
  }
  .av-title-block h3 {
    margin: 0;
    font-size: 0.98rem;
    text-transform: uppercase;
    letter-spacing: 0.06em;
    color: #7dd3fc;
  }
  .av-sub {
    font-size: 0.74rem;
    color: #94a3b8;
  }
  .av-close {
    background: rgba(51, 65, 85, 0.65);
    border: 1px solid rgba(148, 163, 184, 0.35);
    color: #e2e8f0;
    border-radius: 6px;
    padding: 5px 11px;
    cursor: pointer;
    font-size: 0.78rem;
  }
  .av-body {
    display: grid;
    grid-template-columns: 220px 1fr;
    gap: 14px;
    padding: 14px 16px;
    overflow-y: auto;
  }
  @media (max-width: 640px) {
    .av-body {
      grid-template-columns: 1fr;
    }
  }
  .av-preview-pane {
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .av-stage-card {
    background: radial-gradient(circle at 50% 35%, #162944, #09111d);
    border: 1px solid rgba(56, 189, 248, 0.28);
    border-radius: 8px;
    padding: 10px;
    text-align: center;
  }
  .av-svg {
    width: 100%;
    max-width: 170px;
    height: auto;
    display: block;
    margin: 0 auto;
  }
  .av-preview-meta {
    display: flex;
    flex-direction: column;
    gap: 2px;
    margin-top: 6px;
    font-size: 0.78rem;
  }
  .av-preview-meta span {
    color: #94a3b8;
    font-size: 0.72rem;
  }
  .av-preview-actions {
    display: grid;
    grid-template-columns: 1fr 1fr;
    gap: 6px;
  }
  .av-btn {
    background: rgba(30, 58, 95, 0.75);
    border: 1px solid rgba(56, 189, 248, 0.32);
    color: #e2f1ff;
    border-radius: 6px;
    padding: 6px 8px;
    font-size: 0.76rem;
    cursor: pointer;
  }
  .av-btn.warn {
    background: rgba(127, 29, 29, 0.55);
    border-color: rgba(248, 113, 113, 0.35);
  }
  .av-hint {
    margin: 0;
    font-size: 0.72rem;
    color: #94a3b8;
    line-height: 1.35;
  }
  .av-controls-pane {
    display: flex;
    flex-direction: column;
    gap: 10px;
  }
  .av-section-label {
    font-size: 0.7rem;
    font-weight: 700;
    text-transform: uppercase;
    letter-spacing: 0.06em;
    color: #7dd3fc;
  }
  .av-arch-grid {
    display: grid;
    grid-template-columns: repeat(3, minmax(0, 1fr));
    gap: 6px;
  }
  .av-arch-btn {
    background: rgba(21, 38, 60, 0.85);
    border: 1px solid rgba(100, 116, 139, 0.35);
    color: #cbd5e1;
    border-radius: 6px;
    padding: 6px 8px;
    font-size: 0.75rem;
    cursor: pointer;
  }
  .av-arch-btn.active {
    background: rgba(14, 116, 144, 0.55);
    border-color: #38bdf8;
    color: #ffffff;
    font-weight: 600;
  }
  .av-subtabs {
    display: grid;
    grid-template-columns: repeat(3, 1fr);
    gap: 6px;
  }
  .av-subtabs button {
    background: rgba(15, 28, 46, 0.9);
    border: 1px solid rgba(100, 116, 139, 0.3);
    color: #94a3b8;
    border-radius: 6px;
    padding: 6px;
    font-size: 0.74rem;
    font-weight: 600;
    text-transform: uppercase;
    cursor: pointer;
  }
  .av-subtabs button.active {
    background: rgba(2, 132, 199, 0.35);
    border-color: #38bdf8;
    color: #e0f2fe;
  }
  .av-cycle-list {
    display: flex;
    flex-direction: column;
    gap: 6px;
  }
  .av-cycle-row {
    display: flex;
    align-items: center;
    justify-content: space-between;
    background: rgba(15, 29, 48, 0.75);
    border: 1px solid rgba(71, 85, 105, 0.35);
    border-radius: 6px;
    padding: 5px 10px;
    font-size: 0.78rem;
  }
  .av-cycle-ctl {
    display: flex;
    align-items: center;
    gap: 8px;
  }
  .av-cycle-ctl strong {
    min-width: 112px;
    text-align: center;
    color: #f8fafc;
  }
  .av-cycle-ctl button {
    background: rgba(30, 58, 95, 0.8);
    border: 1px solid rgba(56, 189, 248, 0.35);
    color: #e0f2fe;
    border-radius: 4px;
    width: 24px;
    height: 24px;
    cursor: pointer;
  }
  .av-cycle-ctl button:disabled {
    opacity: 0.35;
    cursor: not-allowed;
  }
  .av-swatches {
    display: flex;
    flex-wrap: wrap;
    gap: 6px;
    align-items: center;
  }
  .av-swatch {
    width: 22px;
    height: 22px;
    border-radius: 5px;
    border: 2px solid rgba(255, 255, 255, 0.2);
    cursor: pointer;
    padding: 0;
  }
  .av-swatch.lg {
    width: 28px;
    height: 28px;
  }
  .av-swatch.active {
    border-color: #ffffff;
    box-shadow: 0 0 0 2px #38bdf8;
    transform: scale(1.1);
  }
  .av-swatch-text {
    background: rgba(30, 41, 59, 0.9);
    border: 1px solid rgba(148, 163, 184, 0.35);
    color: #cbd5e1;
    border-radius: 5px;
    padding: 3px 7px;
    font-size: 0.7rem;
    cursor: pointer;
  }
  .av-swatch-text.active {
    border-color: #38bdf8;
    color: #ffffff;
  }
  .av-gear-grid {
    display: grid;
    grid-template-columns: repeat(2, minmax(0, 1fr));
    gap: 6px;
  }
  .av-gear-btn {
    display: flex;
    align-items: center;
    justify-content: space-between;
    background: rgba(15, 29, 48, 0.85);
    border: 1px solid rgba(71, 85, 105, 0.4);
    color: #cbd5e1;
    border-radius: 6px;
    padding: 7px 10px;
    font-size: 0.78rem;
    cursor: pointer;
  }
  .av-gear-btn em {
    font-style: normal;
    font-size: 0.72rem;
    text-transform: uppercase;
    opacity: 0.8;
  }
  .av-gear-btn.active {
    background: rgba(16, 128, 96, 0.38);
    border-color: #34d399;
    color: #ecfdf5;
  }
  .av-sync-bar {
    margin-top: auto;
    display: flex;
    align-items: center;
    justify-content: space-between;
    padding-top: 8px;
    border-top: 1px solid rgba(56, 189, 248, 0.2);
  }
  .av-sync-status {
    font-size: 0.74rem;
    font-weight: 600;
    color: #fbbf24;
  }
  .av-sync-status.synced {
    color: #34d399;
  }
  .av-save-btn {
    background: linear-gradient(135deg, #0d9488, #0284c7);
    border: 1px solid rgba(125, 211, 252, 0.5);
    color: #ffffff;
    border-radius: 6px;
    padding: 7px 14px;
    font-size: 0.78rem;
    font-weight: 700;
    cursor: pointer;
  }
</style>
