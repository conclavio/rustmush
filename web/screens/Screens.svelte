<script lang="ts">
  // What `src/App.svelte` draws, for an app that the page made.
  import CharSelect from "../src/components/CharSelect.svelte";
  import Game from "../src/components/Game.svelte";
  import Login from "../src/components/Login.svelte";
  import type { GameApp } from "$lib/game.svelte";

  let { app }: { app: GameApp } = $props();
</script>

{#if app.screen === "login"}
  <Login {app} />
{:else if app.screen === "chars"}
  <CharSelect {app} />
{:else}
  <Game {app} />
{/if}
