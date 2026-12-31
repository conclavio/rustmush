<script lang="ts">
  // A look as the game's own picture module sees it: its model drawn from any side, and the rules that a
  // repository test holds every shipped look to (doc 31 cut UD.2). Both run in the browser.
  import { onMount } from "svelte";
  import { checkLookAgainstUnits } from "$lib/content/look-editor";
  import type { UnitCatalogEntry } from "$lib/content/store";
  import { localCapable, pixelModule } from "$lib/pixel/local";
  import type { PixelModule } from "$lib/pixel/wasm";
  import type { JsonValue } from "$lib/proto";

  let { look, units }: { look: JsonValue | null; units: ReadonlyArray<UnitCatalogEntry> } = $props();

  const FACINGS = ["front", "front_right", "right", "rear_right", "rear", "rear_left", "left", "front_left"];

  let module = $state.raw<PixelModule | null>(null);
  let canvas = $state<HTMLCanvasElement | null>(null);
  let view = $state<"fp" | "iso">("fp");
  let facing = $state<string>("front_right");
  let pose = $state<number>(0);

  const model = $derived(
    look && typeof look === "object" && !Array.isArray(look) && typeof look.model === "string" ? look.model : "",
  );
  const check = $derived(
    module ? checkLookAgainstUnits(look, units, (l, rules) => module!.checkLook(l, rules)) : null,
  );

  onMount(() => {
    let gone = false;
    if (localCapable()) {
      pixelModule()
        .then((loaded) => {
          if (!gone) module = loaded;
        })
        .catch(() => {
          // The line below says that there is no picture.
        });
    }
    return () => {
      gone = true;
    };
  });

  $effect(() => {
    const ctx = canvas?.getContext("2d");
    if (!module || !canvas || !ctx) return;
    ctx.clearRect(0, 0, canvas.width, canvas.height);
    const shot = model ? module.preview({ model, view, size: 96, facing, pose, team: "red" }) : null;
    if (!shot) return;
    canvas.width = shot.side;
    canvas.height = shot.side;
    ctx.putImageData(new ImageData(shot.rgba, shot.side, shot.side), 0, 0);
  });
</script>

{#if module}
  <div class="picture" data-testid="look-picture">
    <canvas bind:this={canvas} width="96" height="96" aria-label="Model preview"></canvas>
    <div class="controls">
      <select bind:value={view} aria-label="View">
        <option value="fp">first person</option>
        <option value="iso">2.5D</option>
      </select>
      <select bind:value={facing} aria-label="Facing">
        {#each FACINGS as f (f)}<option value={f}>{f.replace("_", " ")}</option>{/each}
      </select>
      <select bind:value={pose} aria-label="Pose">
        <option value={0}>still</option>
        <option value={1}>moving</option>
        <option value={5}>wreck</option>
      </select>
    </div>
  </div>
  {#each check?.refusals ?? [] as line (line)}<p class="refusal" role="alert">look: {line}</p>{/each}
  {#each check?.notes ?? [] as line (line)}<p class="note">look: {line}</p>{/each}
{:else}
  <p class="note">The picture module is not here, so the model is not drawn and the look is not checked against its units.</p>
{/if}

<style>
  .picture {
    display: flex;
    gap: 0.5rem;
    align-items: flex-start;
  }

  canvas {
    width: 160px;
    height: 160px;
    image-rendering: pixelated;
    background: #0d1117;
    border: 1px solid #30363d;
  }

  .controls {
    display: flex;
    flex-direction: column;
    gap: 0.3rem;
  }

  select {
    background: #0d1117;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 0.15rem 0.3rem;
  }

  p {
    margin: 0;
    font-size: 11px;
  }

  .refusal {
    color: #ff7b72;
  }

  .note {
    color: #d29922;
  }
</style>
