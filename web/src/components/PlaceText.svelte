<script lang="ts">
  // What the chosen port or mining site is and why a pilot goes there, as the server says it.
  import type { PlaceAbout } from "$lib/tacsim/placeAbout";

  let { name, place }: { name: string; place: PlaceAbout | null } = $props();
</script>

{#if place}
  <div class="place" role="note" aria-label={`about ${name}`}>
    <p><strong>{name}</strong> · {place.kind}</p>
    <p>{place.about}</p>
    <p>{place.why}</p>
  </div>
{/if}

<style>
  .place {
    margin: 0.4rem 0;
    font-size: 0.8rem;
    line-height: 1.4;
    overflow-wrap: anywhere;
  }
  p {
    margin: 0 0 0.2rem;
  }
</style>
