<script lang="ts">
  // The Registry's part of the Mind Workshop (doc 53 unit CL.36): rate, file, update and claim. The words and the
  // requests are in `mind-registry.ts`.
  import { onDestroy } from "svelte";

  import { registryAct, type RegistryAct, type RegistryKind } from "$lib/mind-registry";
  import type { MindsStore } from "$lib/stores/minds.svelte";
  import { SecondPress } from "$lib/tacsim/secondPress.svelte";

  let { minds }: { minds: MindsStore } = $props();
  let form = $state({ revision: "", charter: "", filed: "", hulls: "", text: "" });
  let missing = $state("");
  // A change of the form is another act, and asks anew.
  const twice = new SecondPress();
  onDestroy(() => twice.disarm());
  // Without one the newest saved revision is meant.
  const typed = $derived({ ...form, name: minds.name, revision: form.revision.trim() || String(minds.base?.revision ?? "") });

  const LABELS: Record<RegistryKind, string> = { rate: "Rate", file: "File", update: "Update", claim: "File a claim" };
  const actOf = (kind: RegistryKind): RegistryAct | null => {
    const act = registryAct(kind, typed);
    return typeof act === "string" ? null : act;
  };
  function press(kind: RegistryKind): void {
    const act = registryAct(kind, typed);
    missing = typeof act === "string" ? act : "";
    if (typeof act === "string") return twice.disarm();
    if (act.names === "" || twice.press(JSON.stringify(act.request), act.names)) void minds.registry(act.request);
  }
</script>

{#snippet button(kind: RegistryKind)}
  {@const act = actOf(kind)}
  <button type="button" disabled={minds.busy} onclick={() => press(kind)}>{act && twice.armed(JSON.stringify(act.request), act.names) ? `Confirm: ${act.names}` : LABELS[kind]}</button>
{/snippet}

<details>
  <summary>Registry: rating, filing and claims</summary>
  <p>The Registry rates a saved revision, and a rated one can be filed. The first filing reserves a charter: file again once that is confirmed. The outcome comes in the log.</p>
  {#if missing}<p role="alert">{missing}</p>{/if}
  <label>Saved revision of {minds.name || "the open mind"}
    <input bind:value={form.revision} maxlength="64" placeholder={String(minds.base?.revision ?? "")} disabled={minds.busy} /></label>
  {@render button("rate")}
  <label>Charter name (optional)<input bind:value={form.charter} maxlength="64" disabled={minds.busy} /></label>
  {@render button("file")}
  <label>Filed mind number<input bind:value={form.filed} inputmode="numeric" maxlength="20" disabled={minds.busy} /></label>
  {@render button("update")}
  <label>Hulls that you saw<input bind:value={form.hulls} maxlength="200" placeholder="#77 #91" disabled={minds.busy} /></label>
  <label>Your claim<input bind:value={form.text} maxlength="500" disabled={minds.busy} /></label>
  {@render button("claim")}
</details>

<style>
  details { margin: .8rem 0; }
  label { display: grid; gap: .25rem; margin: .4rem 0; }
  input { max-width: 100%; min-width: 0; font: inherit; }
</style>
