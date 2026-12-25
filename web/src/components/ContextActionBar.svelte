<script lang="ts">
  // Unified WoW-style Context-Swapping Bottom Numbered Action Bar (`[1]`–`[8]`).
  // Swaps smoothly between Station Walk, Ship Deck, Space Helm, Surface Rig, and Ground Combat
  // while keeping identical numbered keycap ergonomics, focus readout, stance-swap chime, and
  // keypress pulse feedback across every Web gameplay viewport.

  import { dialogIsOpen } from "$lib/keys";
  import { tacsimAudio } from "$lib/tacsim/audio";

  export type ActionBarContext =
    | "Station Walk"
    | "Ship Deck"
    | "Space Helm"
    | "Surface Rig"
    | "Ground Combat";

  export type ActionBarTone = "default" | "ready" | "warn" | "quest" | "recover" | "danger";

  export interface ContextActionSlot {
    id: string;
    label: string;
    title?: string;
    tone?: ActionBarTone;
    accent?: boolean;
    extraClass?: string;
    ariaExpanded?: boolean;
    disabled?: boolean;
    /** Wave 203: Compact readiness/ammo/state badge rendered inside the hotkey button (`Ready`, `3s`, `84%`). */
    badge?: string;
    /** Wave 203: Cooldown / heat / fill sweep fraction in `[0, 1]` drawn along the bottom edge of the slot. */
    cooldownFrac?: number;
    onTrigger: () => void;
  }

  let {
    context,
    slots,
    focusSummary = null,
    focusTone = "default",
    enableHotkeys = true,
    ariaLabel = "context action bar",
    compact = false,
  }: {
    context: ActionBarContext;
    slots: readonly ContextActionSlot[];
    focusSummary?: string | null;
    focusTone?: ActionBarTone;
    enableHotkeys?: boolean;
    ariaLabel?: string;
    compact?: boolean;
  } = $props();

  const visibleSlots = $derived(slots.slice(0, 8));
  const stanceSlug = $derived(context.toLowerCase().replace(/\s+/g, "-"));

  let stanceFlash = $state(false);
  let pressedSlotIdx = $state<number | null>(null);
  let prevContext: ActionBarContext | null = null;
  let stanceTimer: ReturnType<typeof setTimeout> | null = null;
  let pressTimer: ReturnType<typeof setTimeout> | null = null;

  $effect(() => {
    const cur = context;
    if (prevContext !== null && prevContext !== cur) {
      stanceFlash = true;
      tacsimAudio.playUiChime();
      if (stanceTimer) clearTimeout(stanceTimer);
      stanceTimer = setTimeout(() => {
        stanceFlash = false;
        stanceTimer = null;
      }, 550);
    }
    prevContext = cur;
    return () => {
      if (stanceTimer) {
        clearTimeout(stanceTimer);
        stanceTimer = null;
      }
      if (pressTimer) {
        clearTimeout(pressTimer);
        pressTimer = null;
      }
    };
  });

  function triggerSlot(idx: number, slot: ContextActionSlot): void {
    pressedSlotIdx = idx;
    tacsimAudio.playUiChime();
    if (pressTimer) clearTimeout(pressTimer);
    pressTimer = setTimeout(() => {
      pressedSlotIdx = null;
      pressTimer = null;
    }, 260);
    slot.onTrigger();
  }

  function isEditableTarget(target: EventTarget | null): boolean {
    if (!(target instanceof HTMLElement)) return false;
    const tag = target.tagName;
    if (tag === "INPUT" || tag === "TEXTAREA" || tag === "SELECT") return true;
    return target.isContentEditable;
  }

  function onWindowKeyDown(ev: KeyboardEvent): void {
    if (!enableHotkeys) return;
    if (ev.repeat || ev.ctrlKey || ev.altKey || ev.metaKey) return;
    if (isEditableTarget(ev.target)) return;
    if (dialogIsOpen()) return;
    const digit = Number(ev.key);
    if (!Number.isInteger(digit) || digit < 1 || digit > 8) return;
    const slot = visibleSlots[digit - 1];
    if (!slot || slot.disabled) return;
    ev.preventDefault();
    triggerSlot(digit - 1, slot);
  }
</script>

<svelte:window onkeydown={onWindowKeyDown} />

<div
  class="ctx-action-bar"
  class:compact
  class:stance-flash={stanceFlash}
  data-context={stanceSlug}
  data-stance-flash={stanceFlash ? "true" : "false"}
  role="toolbar"
  aria-label={ariaLabel}
>
  <span class="ctx-stance-badge" data-stance={stanceSlug} title={`Active stance: ${context} (Keys 1–8)`}>
    {context}
  </span>
  {#if focusSummary}
    <span
      class="ctx-focus-pill"
      data-focus-pill
      data-tone={focusTone}
      role="status"
      aria-label="active stance focus"
      title={focusSummary}
    >
      {focusSummary}
    </span>
  {/if}
  <div class="ctx-slots quick-actions">
    {#each visibleSlots as slot, idx (slot.id)}
      <button
        type="button"
        class={`ctx-slot-btn qbtn${slot.extraClass ? ` ${slot.extraClass}` : ""}`}
        class:accent={slot.accent}
        class:pressed={pressedSlotIdx === idx}
        data-tone={slot.tone ?? "default"}
        data-slot={idx + 1}
        data-pressed={pressedSlotIdx === idx ? "true" : "false"}
        aria-expanded={slot.ariaExpanded}
        disabled={Boolean(slot.disabled)}
        title={slot.title ? `[${idx + 1}] ${slot.title}` : `[${idx + 1}] ${slot.label}`}
        onclick={() => triggerSlot(idx, slot)}
      >
        <span class="ctx-slot-label">{slot.label}</span>
        {#if slot.badge}
          <span class="ctx-slot-badge" data-slot-badge>{slot.badge}</span>
        {/if}
        {#if typeof slot.cooldownFrac === "number" && slot.cooldownFrac > 0.01}
          <span
            class="ctx-slot-cooldown"
            data-slot-cooldown
            style="transform: scaleX({Math.max(0, Math.min(1, slot.cooldownFrac))});"
            aria-hidden="true"
          ></span>
        {/if}
      </button>
    {/each}
  </div>
</div>

<style>
  .ctx-action-bar {
    display: flex;
    align-items: center;
    gap: 0.45rem;
    padding: 0.34rem 0.65rem;
    background: linear-gradient(180deg, rgba(10, 20, 32, 0.96), rgba(6, 13, 22, 0.98));
    border-top: 1px solid rgba(56, 189, 248, 0.28);
    border-bottom: 1px solid rgba(15, 32, 52, 0.85);
    box-shadow: inset 0 1px 0 rgba(125, 211, 252, 0.14);
    flex-wrap: wrap;
  }

  .ctx-action-bar.compact {
    padding: 0.24rem 0.5rem;
    gap: 0.35rem;
  }

  .ctx-action-bar.stance-flash {
    border-top-color: rgba(125, 211, 252, 0.9);
    box-shadow:
      inset 0 1px 0 rgba(186, 230, 253, 0.55),
      0 0 14px rgba(56, 189, 248, 0.28);
  }

  /* No flex box: it cuts its words without an ellipsis. */
  .ctx-focus-pill {
    display: inline-block;
    padding: 0.16rem 0.5rem;
    font-family: var(--font-mono);
    font-size: 0.69rem;
    font-weight: 700;
    color: #bae6fd;
    background: rgba(8, 22, 36, 0.92);
    border: 1px solid rgba(56, 189, 248, 0.36);
    clip-path: polygon(5px 0, 100% 0, calc(100% - 5px) 100%, 0 100%);
    white-space: nowrap;
    max-width: 19rem;
    overflow: hidden;
    text-overflow: ellipsis;
    flex: 0 1 auto;
  }

  .ctx-focus-pill[data-tone="ready"] {
    color: #a7f3d0;
    border-color: rgba(52, 211, 153, 0.52);
  }

  .ctx-focus-pill[data-tone="warn"],
  .ctx-focus-pill[data-tone="quest"] {
    color: #fde68a;
    border-color: rgba(251, 191, 36, 0.55);
  }

  .ctx-focus-pill[data-tone="recover"],
  .ctx-focus-pill[data-tone="danger"] {
    color: #fecaca;
    border-color: rgba(248, 113, 113, 0.62);
  }

  .ctx-slot-btn.pressed {
    border-color: #e0f2fe;
    box-shadow: 0 0 10px rgba(125, 211, 252, 0.55);
    transform: translateY(1px);
  }

  .ctx-stance-badge {
    display: inline-flex;
    align-items: center;
    padding: 0.18rem 0.55rem;
    font-family: var(--font-mono);
    font-size: 0.67rem;
    font-weight: 800;
    letter-spacing: 0.06em;
    text-transform: uppercase;
    color: #041827;
    background: #38bdf8;
    clip-path: polygon(6px 0, 100% 0, calc(100% - 6px) 100%, 0 100%);
    white-space: nowrap;
    flex: none;
  }

  .ctx-stance-badge[data-stance="ship-deck"] {
    background: #fbbf24;
    color: #271502;
  }

  .ctx-stance-badge[data-stance="space-helm"] {
    background: #60a5fa;
    color: #051630;
  }

  .ctx-stance-badge[data-stance="surface-rig"] {
    background: #34d399;
    color: #022417;
  }

  .ctx-stance-badge[data-stance="ground-combat"] {
    background: #f87171;
    color: #2c0707;
  }

  .ctx-slots {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.3rem;
    flex: 1 1 auto;
  }

  .ctx-slot-btn {
    position: relative;
    display: inline-flex;
    align-items: center;
    gap: 0.32rem;
    padding: 0.22rem 0.55rem 0.22rem 0.34rem;
    font-family: var(--font-mono);
    font-size: 0.74rem;
    font-weight: 600;
    color: #dceeff;
    background: linear-gradient(180deg, rgba(20, 40, 62, 0.94), rgba(11, 24, 38, 0.98));
    border: 1px solid rgba(71, 146, 204, 0.45);
    border-radius: 3px;
    clip-path: polygon(0 0, calc(100% - 5px) 0, 100% 5px, 100% 100%, 5px 100%, 0 calc(100% - 5px));
    cursor: pointer;
    transition: border-color 120ms ease, background 120ms ease, transform 80ms ease;
  }

  .ctx-slot-btn:hover:not(:disabled) {
    border-color: rgba(125, 211, 252, 0.85);
    background: linear-gradient(180deg, rgba(28, 60, 92, 0.96), rgba(15, 36, 56, 0.98));
  }

  .ctx-slot-btn:active:not(:disabled) {
    transform: translateY(1px);
  }

  .ctx-slot-btn:disabled {
    opacity: 0.48;
    cursor: not-allowed;
  }

  .ctx-slot-btn.accent {
    border-color: rgba(56, 189, 248, 0.78);
    background: linear-gradient(180deg, rgba(18, 66, 98, 0.96), rgba(10, 40, 64, 0.98));
  }

  .ctx-slot-btn.quest-dock {
    border-color: #eab308;
    background: linear-gradient(180deg, rgba(78, 56, 12, 0.96), rgba(46, 32, 6, 0.98));
    color: #ffe270;
    font-weight: 700;
  }

  .ctx-slot-btn[data-tone="ready"] {
    border-color: rgba(52, 211, 153, 0.78);
    background: linear-gradient(180deg, rgba(12, 68, 46, 0.96), rgba(8, 44, 30, 0.98));
    color: #d1fae5;
  }

  .ctx-slot-btn[data-tone="warn"] {
    border-color: rgba(251, 191, 36, 0.8);
    background: linear-gradient(180deg, rgba(84, 52, 10, 0.96), rgba(54, 32, 6, 0.98));
    color: #fef3c7;
  }

  .ctx-slot-btn[data-tone="quest"] {
    border-color: rgba(250, 204, 21, 0.82);
    background: linear-gradient(180deg, rgba(78, 56, 12, 0.96), rgba(48, 34, 8, 0.98));
    color: #fef08a;
  }

  .ctx-slot-btn[data-tone="recover"],
  .ctx-slot-btn[data-tone="danger"] {
    border-color: rgba(248, 113, 113, 0.82);
    background: linear-gradient(180deg, rgba(96, 22, 24, 0.96), rgba(62, 14, 16, 0.98));
    color: #fee2e2;
  }

  .ctx-slot-btn::before {
    content: attr(data-slot);
    display: inline-flex;
    align-items: center;
    justify-content: center;
    min-width: 1.15rem;
    height: 1.15rem;
    padding: 0 0.22rem;
    font-family: var(--font-mono);
    font-size: 0.66rem;
    font-weight: 800;
    color: #93c5fd;
    background: rgba(4, 12, 22, 0.88);
    border: 1px solid rgba(125, 211, 252, 0.42);
    border-radius: 2px;
    line-height: 1;
  }

  .ctx-slot-btn[data-tone="ready"]::before {
    color: #6ee7b7;
    border-color: rgba(52, 211, 153, 0.55);
  }

  .ctx-slot-btn[data-tone="warn"]::before,
  .ctx-slot-btn[data-tone="quest"]::before {
    color: #fde047;
    border-color: rgba(251, 191, 36, 0.55);
  }

  .ctx-slot-btn[data-tone="recover"]::before,
  .ctx-slot-btn[data-tone="danger"]::before {
    color: #fca5a5;
    border-color: rgba(248, 113, 113, 0.58);
  }

  .ctx-slot-label {
    white-space: nowrap;
  }

  .ctx-slot-badge {
    display: inline-flex;
    align-items: center;
    padding: 0 0.24rem;
    font-size: 0.62rem;
    font-weight: 800;
    letter-spacing: 0.03em;
    color: #93c5fd;
    background: rgba(4, 12, 22, 0.78);
    border: 1px solid rgba(125, 211, 252, 0.34);
    border-radius: 2px;
    line-height: 1.25;
    white-space: nowrap;
  }

  .ctx-slot-btn[data-tone="ready"] .ctx-slot-badge {
    color: #6ee7b7;
    border-color: rgba(52, 211, 153, 0.45);
  }

  .ctx-slot-btn[data-tone="warn"] .ctx-slot-badge,
  .ctx-slot-btn[data-tone="quest"] .ctx-slot-badge {
    color: #fde047;
    border-color: rgba(251, 191, 36, 0.48);
  }

  .ctx-slot-btn[data-tone="danger"] .ctx-slot-badge,
  .ctx-slot-btn[data-tone="recover"] .ctx-slot-badge {
    color: #fca5a5;
    border-color: rgba(248, 113, 113, 0.5);
  }

  .ctx-slot-cooldown {
    position: absolute;
    left: 2px;
    right: 2px;
    bottom: 1px;
    height: 3px;
    transform-origin: left center;
    background: linear-gradient(90deg, rgba(251, 191, 36, 0.92), rgba(248, 113, 113, 0.95));
    pointer-events: none;
  }
</style>
