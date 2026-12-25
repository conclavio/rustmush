<script lang="ts">
  // A list to choose from, in place of a field for the number of a vault or a lot (doc 53 unit CL.54a).
  import type { Choices } from "$lib/tacsim/vaults";

  let { label, choices, value, choose }: { label: string; choices: Choices; value: string; choose: (value: string) => void } = $props();
</script>

<select class="mini-input" aria-label={label} {value} onchange={(ev) => choose(ev.currentTarget.value)}>
  <option value="">{choices.hint}</option>
  {#each choices.rows as row (row.value)}
    <option value={row.value}>{row.label}</option>
  {/each}
  {#if choices.more}<option disabled value="more">{choices.more}</option>{/if}
</select>
