<script lang="ts">
  // The text that `copyText` could not put on the clipboard.
  import { onMount } from "svelte";

  let { text, onclose }: { text: string; onclose: () => void } = $props();
  let dialog: HTMLDialogElement;
  let box: HTMLTextAreaElement;

  onMount(() => {
    dialog.showModal();
    box.select();
  });
</script>

<!-- Its keys stay in it: Escape closes this and not the screen below. -->
<dialog bind:this={dialog} aria-label="Copy by hand" {onclose} onkeydown={(ev) => ev.stopPropagation()}>
  <p>Your browser did not allow the copy. The text is selected, so copy it from here.</p>
  <textarea bind:this={box} readonly rows="12" aria-label="text to copy" value={text}></textarea>
  <button type="button" onclick={() => dialog.close()}>Close</button>
</dialog>

<style>
  dialog {
    width: min(700px, 94vw);
    background: var(--bg-panel);
    color: var(--fg);
    border: 1px solid var(--border);
    border-radius: 6px;
  }

  dialog::backdrop {
    background: #000a;
  }

  textarea {
    width: 100%;
    box-sizing: border-box;
    font-family: var(--font-mono);
    background: var(--bg-input);
    color: var(--fg);
    border: 1px solid var(--border);
  }
</style>
