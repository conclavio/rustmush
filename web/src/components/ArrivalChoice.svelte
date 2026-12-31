<script lang="ts">
  // When she is to be there (doc 54 unit DP.2): the choices, and an hour in the player's own time.
  import type { ArrivalDraft } from "$lib/tacsim/arrivals";

  let {
    draft = $bindable(),
    options,
    name,
  }: {
    draft: ArrivalDraft;
    /** The choices beside an hour of one's own. The first is the soonest. */
    options: readonly { value: string; label: string }[];
    name: string;
  } = $props();

  const pick = $derived(draft.pick === "hour" || options.some(({ value }) => value === draft.pick) ? draft.pick : "");
</script>

<select aria-label={name} value={pick} onchange={(ev) => (draft = { ...draft, pick: ev.currentTarget.value })}>
  {#each options as { value, label } (value)}
    <option {value}>{label}</option>
  {/each}
  <option value="hour">At an hour</option>
</select>
{#if pick === "hour"}
  <!-- Asked for when the hour is whole, and not on the way. -->
  <input
    type="time"
    aria-label={`${name}, hour in your own time`}
    value={draft.typed}
    onchange={(ev) => (draft = { ...draft, typed: ev.currentTarget.value })}
  />
  <span>your own time</span>
  {#if !draft.typed}<span>Name an hour of your own time. Until then she sails for the soonest arrival.</span>{/if}
{/if}

<style>
  select,
  input {
    font: inherit;
    max-width: 100%;
    color: #ecf4ff;
    background: #0c1824;
    border: 1px solid #315570;
    border-radius: 4px;
    padding: 0.2rem 0.35rem;
  }
  span {
    opacity: 0.8;
  }
</style>
