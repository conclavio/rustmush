<script lang="ts" generics="Props extends Record<string, unknown>">
  // Draws a component whose code the browser fetches only when it is first asked for, so that the
  // login page does not carry it (doc 53 unit CL.15, ruling Q-53-27). With `onClose` the component
  // is a window that `open` shows and hides: it is fetched when it first opens, and then stays.
  // Nothing here reloads the page by itself, because a reload drops what is typed elsewhere.
  import { untrack, type Component } from "svelte";
  import { fetchMissingStyles, pageIsOutdated } from "$lib/lazy";

  let {
    name,
    load,
    props,
    open = true,
    onClose,
  }: {
    /** What the player calls it, as in "Loading the trade window…". */
    name: string;
    load: () => Promise<{ default: Component<Props> }>;
    props: Props;
    open?: boolean;
    onClose?: () => void;
  } = $props();

  // Set once for each try: another promise would draw the panel anew, and drop what is typed in it.
  let attempt = $state.raw<ReturnType<typeof load> | null>(null);
  $effect.pre(() => {
    if (open && attempt === null) attempt = untrack(load);
  });

  function retry(): void {
    attempt = fetchMissingStyles().then(load);
  }

  // Only while the notice is drawn: the loaded window has its own rule for Escape.
  function closeOnEscape(): () => void {
    const onKeydown = (ev: KeyboardEvent): void => {
      if (ev.key !== "Escape") return;
      ev.preventDefault();
      onClose?.();
    };
    window.addEventListener("keydown", onKeydown);
    return () => window.removeEventListener("keydown", onKeydown);
  }
</script>

{#snippet loading()}
  <p class="lazy-line" role="status">Loading {name}…</p>
{/snippet}

{#snippet failed()}
  {#await pageIsOutdated() then outdated}
    <p class="lazy-line" role="alert">
      {#if outdated}
        The game was updated after this page was opened. Reload the page to open {name}.
      {:else}
        The page could not fetch {name}. Check the connection and try again. If it still fails, reload the page.
      {/if}
      A reload drops what you typed and did not send or save.
    </p>
    <div class="lazy-row">
      {#if !outdated}<button type="button" onclick={retry}>Try again</button>{/if}
      <button type="button" onclick={() => location.reload()}>Reload the page</button>
    </div>
  {/await}
{/snippet}

<!-- The line stands where the component will: in its place on the screen, or as a window over it. -->
{#snippet notice(body: typeof loading)}
  {#if !onClose}
    <div class="lazy-notice">{@render body()}</div>
  {:else if open}
    <div class="lazy-backdrop" {@attach closeOnEscape}>
      <div class="lazy-notice lazy-window" role="dialog" aria-label={name}>
        {@render body()}
        <div class="lazy-row"><button type="button" onclick={onClose}>Close</button></div>
      </div>
    </div>
  {/if}
{/snippet}

{#if attempt !== null}
  {#await attempt}
    {@render notice(loading)}
  {:then module}
    <module.default {...props} />
  {:catch}
    {@render notice(failed)}
  {/await}
{/if}

<style>
  .lazy-notice {
    display: flex;
    flex-direction: column;
    gap: 0.6rem;
    padding: 0.8rem;
  }

  .lazy-line {
    margin: 0;
    color: var(--fg-muted);
    font-size: 0.85rem;
  }

  .lazy-row {
    display: flex;
    gap: 0.5rem;
  }

  .lazy-row button {
    background: var(--bg-input);
    color: var(--fg);
    border: 1px solid var(--border);
    border-radius: 6px;
    padding: 0.3rem 0.8rem;
    font: inherit;
    font-size: 0.82rem;
    cursor: pointer;
  }

  .lazy-backdrop {
    position: fixed;
    inset: 0;
    background: rgb(0 0 0 / 55%);
    display: flex;
    align-items: center;
    justify-content: center;
    z-index: 50;
  }

  .lazy-window {
    background: var(--bg-panel);
    border: 1px solid var(--border);
    border-radius: 10px;
    width: min(22rem, calc(100vw - 2rem));
  }
</style>
