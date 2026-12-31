<script lang="ts">
  import type { SecondPress } from "$lib/tacsim/secondPress.svelte";

  /** What the next press sends: the act in words, and its exact lines. */
  let { twice }: { twice: SecondPress } = $props();
</script>

{#if twice.waiting}
  <p class="second-press" role="status">
    Press again to send{twice.waiting.names ? `: ${twice.waiting.names}` : ""}
    <code>{twice.waiting.sends}</code>
  </p>
{/if}

<style>
  .second-press {
    margin: 0;
    padding: 6px 10px;
    border: 1px solid #d9a441;
    border-radius: 6px;
    background: rgba(64, 44, 12, 0.94);
    color: #ffdf9e;
    font-size: 0.82rem;
  }
  .second-press code {
    white-space: pre-line;
  }
</style>
