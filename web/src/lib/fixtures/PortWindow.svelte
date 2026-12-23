<script lang="ts">
  // A window for the tests of the port feeds: it shows the sections it is told to, as a desk does.
  import PortSection from "../../components/PortSection.svelte";
  import type { GameApp } from "../game.svelte";

  let { app, feed, sections }: { app: GameApp; feed: string; sections: string[] } = $props();

  $effect(() => app.portFeeds.show(feed, sections));
</script>

{#each sections as section (section)}
  <section aria-label={section}>
    <PortSection
      view={app.portFeeds.view(feed, section)}
      onRefresh={() => app.portFeeds.refresh(feed, [section])}
    >
      {#snippet children(data, frame)}
        <output>{JSON.stringify(data)}</output>
        <time>{frame["now_utc"]}</time>
      {/snippet}
    </PortSection>
  </section>
{/each}
