<script lang="ts">
  // The questions that the game asks (interface plan I10, D-I-21). The one that
  // the player looks at is a centered dialog, on a phone a bottom sheet (the
  // CSS); the others wait on a card over whatever window is open. Only a press
  // on an answer answers, and none that was on its way before the player could
  // have read the question. Esc, Later and a click beside put the question back on
  // the card and send nothing. The server owns the effect; this only sends a
  // RespondChoice. A line-only or disconnected client never sees a question, and
  // the server applies its default.
  import { onDestroy, untrack } from "svelte";
  import type { GameApp } from "$lib/game.svelte";
  import { plainText, renderRich } from "$lib/render";
  import type { RespondChoice } from "$lib/proto";
  import { overModals } from "$lib/overModals";
  import { answerFits, requestTimeLeft } from "$lib/stores/requests.svelte";

  import RichLine from "./RichLine.svelte";

  let { app }: { app: GameApp } = $props();

  const req = $derived(app.requests.open);
  const waiting = $derived(app.requests.waiting);
  const next = $derived(waiting[0]);

  let error = $state("");
  let dialog = $state<HTMLDialogElement>();
  let returnFocus: HTMLElement | null = null;
  /** The player opened the question, so its field may take the keys. One that opened by itself takes none of them. */
  let isAskedFor = false;
  /** How long a question that has just opened takes no press: a double click on the last answer would answer this one too. */
  const UNREAD_MS = 500;
  let openedAt = Number.NEGATIVE_INFINITY;

  /** The time of the server, for the words of what is left. */
  let now = $state(untrack(() => app.requests.now()));
  $effect(() => {
    if (app.requests.pending.length === 0) return;
    const tick = (): void => {
      now = app.requests.now();
      app.requests.expireDue();
    };
    untrack(tick);
    const timer = setInterval(tick, 1_000);
    return () => clearInterval(timer);
  });

  // Native modality makes the background inert and keeps Tab in the dialog.
  // Keep it open from one question to the next, restoring the original focus
  // only when it closes; the underlying composer keeps its draft.
  const openId = $derived(req?.id ?? null);
  $effect(() => {
    const id = openId;
    const d = dialog;
    if (!d) return;
    if (id === null) {
      d.close();
      giveBack();
      return;
    }
    error = "";
    openedAt = performance.now();
    if (d.open) {
      isAskedFor = true;
    } else {
      returnFocus = document.activeElement instanceof HTMLElement ? document.activeElement : null;
      d.showModal();
    }
    // Never a button: a key that is held down, or meant for the game, would answer.
    const field = isAskedFor ? d.querySelector<HTMLElement>("input") : null;
    (field ?? d).focus();
    isAskedFor = false;
  });

  function giveBack(): void {
    if (returnFocus?.isConnected) returnFocus.focus();
    returnFocus = null;
  }

  onDestroy(() => {
    dialog?.close();
    giveBack();
  });

  function show(id: number): void {
    isAskedFor = true;
    app.requests.show(id);
  }

  const isUnread = (): boolean => performance.now() - openedAt < UNREAD_MS;

  function answer(choice: RespondChoice): void {
    if (!req || isUnread()) return;
    if (choice.t === "text" && !answerFits(choice.d)) {
      error = "That is too long for the game. Shorten it.";
    } else if (!app.respond(req.id, choice)) {
      error = "Your answer was not sent. Reconnect, then try again.";
    }
  }

  function onKey(event: KeyboardEvent): void {
    // The window under the question, and the game, get no key of it. Esc would close the window too.
    event.stopPropagation();
    if (event.key !== "Tab" || !dialog) return;
    const controls = [...dialog.querySelectorAll<HTMLElement>("input:not(:disabled), button:not(:disabled), a[href], [tabindex='0']")];
    const first = controls[0];
    const last = controls.at(-1);
    if (event.shiftKey && (document.activeElement === first || document.activeElement === dialog)) {
      event.preventDefault();
      last?.focus();
    } else if (!event.shiftKey && document.activeElement === last) {
      event.preventDefault();
      first?.focus();
    }
  }

  /** The dialog gets the clicks on its backdrop too. */
  function onPress(event: MouseEvent): void {
    if (event.target !== dialog || !dialog || isUnread()) return;
    const { left, right, top, bottom } = dialog.getBoundingClientRect();
    const isInside = event.clientX >= left && event.clientX <= right && event.clientY >= top && event.clientY <= bottom;
    if (!isInside) app.requests.setAside();
  }
</script>

{#if next && !req}
  <section class="card" use:overModals aria-label="questions from the game">
    <p>
      <strong role="status">{waiting.length === 1 ? "1 question waits" : `${waiting.length} questions wait`}</strong>
      {#if next.deadlineMs !== null}<span class="time">{requestTimeLeft(next.deadlineMs, now)}</span>{/if}
      <span class="words">{plainText(next.prompt)}</span>
    </p>
    <!-- The press leaves the focus where the player writes, so it is given back there. -->
    <button type="button" class="primary" onmousedown={(event) => event.preventDefault()} onclick={() => show(next.id)}>Answer</button>
  </section>
{/if}

<!-- Esc and the button Later do for the keyboard what a click beside does. -->
<!-- svelte-ignore a11y_no_noninteractive_element_interactions -->
<dialog
  bind:this={dialog}
  class="sheet"
  tabindex="-1"
  aria-label="the game is asking you something"
  onkeydown={onKey}
  onclick={onPress}
  oncancel={(event) => {
    event.preventDefault();
    app.requests.setAside();
  }}
  onclose={() => {
    // A browser can close it without asking first.
    if (req) app.requests.setAside();
  }}
>
  {#if req}
      <div class="prompt">
        <RichLine line={renderRich(req.prompt)} onCmd={() => {}} />
      </div>

      {#if req.deadlineMs !== null || waiting.length > 0}
        <p class="time">
          {[requestTimeLeft(req.deadlineMs, now), waiting.length > 0 ? `${waiting.length} more` : ""].filter(Boolean).join(" · ")}
        </p>
      {/if}

      {#if req.kind === "confirm"}
        <div class="actions">
          <button type="button" class="primary" onclick={() => answer({ t: "confirm", d: true })}>
            Yes
          </button>
          <button type="button" onclick={() => answer({ t: "confirm", d: false })}>No</button>
        </div>
      {:else if req.kind === "choice"}
        <div class="actions wrap">
          {#each req.options as o (o.id)}
            <button type="button" onclick={() => answer({ t: "choose", d: o.id })}>{o.label}</button>
          {/each}
        </div>
      {:else}
        <form
          class="textform"
          onsubmit={(e) => {
            e.preventDefault();
            if (req.draft.trim().length > 0) {
              answer({ t: "text", d: req.draft.trim() });
            }
          }}
        >
          <input
            type="text"
            aria-label="Your answer"
            value={req.draft}
            oninput={(event) => app.requests.write(req.id, event.currentTarget.value)}
            placeholder={req.kind === "target" ? "a name or #dbref" : "your answer"}
          />
          <button type="submit" class="primary" disabled={req.draft.trim().length === 0}>Send</button>
        </form>
      {/if}

      {#if error}<p class="error" role="status">{error}</p>{/if}
      <div class="actions">
        <button type="button" onclick={() => app.requests.setAside()}>Later (Esc)</button>
        <button type="button" class="cancel" onclick={() => answer({ t: "cancel" })}>Do not answer</button>
      </div>
  {/if}
</dialog>

<style>
  .sheet::backdrop { background: rgb(0 0 0 / 45%); }
  .sheet:not([open]) { display: none; }
  .error { margin: 0; color: var(--fg); font-size: 0.9rem; }

  .sheet {
    color: var(--fg);
    margin: auto;
    max-height: calc(100dvh - 2rem);
    overflow-y: auto;
    box-sizing: border-box;
    background: var(--bg-panel);
    border: 1px solid var(--border);
    border-radius: 10px;
    padding: 1rem 1.1rem;
    width: min(28rem, calc(100vw - 2rem));
    box-shadow: 0 12px 40px rgb(0 0 0 / 45%);
    display: flex;
    flex-direction: column;
    gap: 0.8rem;
  }

  .sheet:focus { outline: none; }

  /* Over every window but the question before a second press, which stands above it. In a native modal dialog it is by `overModals`. */
  .card {
    position: fixed;
    top: 3.4rem;
    left: 50%;
    transform: translateX(-50%);
    z-index: 9999;
    display: flex;
    align-items: center;
    gap: 0.8rem;
    box-sizing: border-box;
    width: max-content;
    max-width: min(34rem, 92vw);
    padding: 0.5rem 0.8rem;
    color: var(--fg);
    background: var(--bg-panel);
    border: 1px solid var(--accent);
    border-radius: 8px;
    box-shadow: 0 6px 20px rgb(0 0 0 / 35%);
  }

  .card p { margin: 0; min-width: 0; flex: 1; }
  .card button { flex: none; }

  .words {
    display: block;
    overflow: hidden;
    text-overflow: ellipsis;
    white-space: nowrap;
  }

  .time { margin: 0; color: var(--fg-muted); font-size: 0.85rem; }

  .prompt {
    font-size: 1rem;
    line-height: 1.4;
  }

  .actions {
    display: flex;
    gap: 0.5rem;
  }

  .actions.wrap {
    flex-wrap: wrap;
  }

  .textform {
    display: flex;
    gap: 0.5rem;
  }

  input {
    flex: 1;
    min-width: 0;
    font: inherit;
    padding: 0.35rem 0.5rem;
    background: var(--bg-input);
    color: var(--fg);
    border: 1px solid var(--border);
    border-radius: 6px;
  }

  input:focus {
    border-color: var(--accent);
  }

  button {
    font: inherit;
    padding: 0.35rem 0.9rem;
    border-radius: 6px;
    border: 1px solid var(--border);
    background: var(--bg-input);
    color: var(--fg);
    cursor: pointer;
  }

  button:disabled {
    opacity: 0.5;
    cursor: default;
  }

  .primary {
    border-color: var(--accent);
    background: var(--accent);
    color: var(--bg);
    font-weight: 600;
  }

  .cancel {
    background: none;
    border: none;
    color: var(--fg-muted);
    padding: 0.2rem 0.3rem;
  }

  .cancel:hover {
    color: var(--fg);
  }

  @media (max-width: 800px) {
    .sheet {
      width: 100vw;
      max-width: 100vw;
      margin: auto 0 0;
      border-radius: 12px 12px 0 0;
      padding-bottom: 1.4rem;
    }
  }
</style>
