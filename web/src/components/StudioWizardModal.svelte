<script lang="ts">
  // One-Click Content Creation Wizard modal for generating new Stations,
  // Ships / Combat Units, and Components / Recipes directly into the Workspace.
  import {
    buildNewComponentDraft,
    buildNewStationDraft,
    buildNewUnitDraft,
    type ComponentArchetype,
    type StationArchetype,
    type UnitArchetype,
    type WizardResult,
  } from "$lib/content/studio-wizards";

  let {
    onGenerate,
    onClose,
  }: {
    onGenerate: (result: WizardResult) => void;
    onClose: () => void;
  } = $props();

  let domain = $state<"station" | "unit" | "component">("station");
  let slug = $state<string>("vesta_outpost");
  let title = $state<string>("Vesta Outpost");
  let stationArchetype = $state<StationArchetype>("orbital_hub");
  let decks = $state<number>(2);
  let includeStarterCast = $state<boolean>(true);
  let unitArchetype = $state<UnitArchetype>("corvette");
  let componentArchetype = $state<ComponentArchetype>("weapon");

  function switchDomain(next: "station" | "unit" | "component"): void {
    domain = next;
    if (next === "station") {
      slug = "vesta_outpost";
      title = "Vesta Outpost";
    } else if (next === "unit") {
      slug = "clipper_mk1";
      title = "Clipper Fast Hauler";
    } else {
      slug = "rail_75";
      title = "75 mm railgun";
    }
  }

  function submitWizard(): void {
    if (domain === "station") {
      onGenerate(
        buildNewStationDraft({
          slug,
          name: title,
          archetype: stationArchetype,
          decks,
          includeStarterCast,
        }),
      );
    } else if (domain === "unit") {
      onGenerate(
        buildNewUnitDraft({
          slug,
          label: title,
          archetype: unitArchetype,
        }),
      );
    } else {
      onGenerate(
        buildNewComponentDraft({
          slug,
          label: title,
          archetype: componentArchetype,
        }),
      );
    }
  }
</script>

<div class="wizard-card" role="dialog" aria-label="New Content Creation Wizard">
  <div class="wiz-head">
    <strong>New Content Creation Wizard</strong>
    <button type="button" class="mini-btn" onclick={onClose}>Close</button>
  </div>

  <div class="wiz-tabs">
    <button
      type="button"
      class="pill"
      class:active={domain === "station"}
      onclick={() => switchDomain("station")}
    >
      New Station + Cast
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "unit"}
      onclick={() => switchDomain("unit")}
    >
      New Ship / Unit
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "component"}
      onclick={() => switchDomain("component")}
    >
      New Component / Recipe
    </button>
  </div>

  <div class="wiz-grid">
    <label class="field-label">
      <span>Slug (file &amp; pack id)</span>
      <input type="text" bind:value={slug} />
    </label>
    <label class="field-label">
      <span>Display Name / Label</span>
      <input type="text" bind:value={title} />
    </label>

    {#if domain === "station"}
      <label class="field-label">
        <span>Station Archetype</span>
        <select bind:value={stationArchetype}>
          <option value="orbital_hub">Orbital Hub</option>
          <option value="mining_outpost">Mining Outpost</option>
          <option value="drydock_bay">Drydock Bay</option>
          <option value="relay_platform">Relay Platform</option>
        </select>
      </label>
      <label class="field-label">
        <span>Decks (1–3)</span>
        <input type="number" min="1" max="3" bind:value={decks} />
      </label>
      <label class="checkbox-row">
        <input type="checkbox" bind:checked={includeStarterCast} />
        <span>Also generate companion starter Cast NPCs (Dockmaster + Trade Factor)</span>
      </label>
    {:else if domain === "unit"}
      <label class="field-label">
        <span>Unit / Ship Archetype</span>
        <select bind:value={unitArchetype}>
          <option value="bulk_hauler">Bulk Hauler Ship (Dray class)</option>
          <option value="corvette">Customs Corvette (Capital)</option>
          <option value="line_tank">Line Tank (Armored)</option>
          <option value="scout_recon">Scout Recon Vehicle</option>
          <option value="assault_biped">Assault Biped Walker</option>
          <option value="drone">Automated Drone</option>
        </select>
      </label>
    {:else}
      <label class="field-label">
        <span>Component Kind</span>
        <select bind:value={componentArchetype}>
          <option value="weapon">Ground / Vehicle Weapon</option>
          <option value="sensor_ecm">ECM Jamming Pod</option>
          <option value="space_mount">Space Turret Laser Mount</option>
          <option value="recipe">Industry Crafting Recipe</option>
        </select>
      </label>
    {/if}
  </div>

  <div class="wiz-foot">
    <button type="button" class="primary" onclick={submitWizard}>
      Generate &amp; Stage into Workspace
    </button>
  </div>
</div>

<style>
  .wizard-card {
    background: #141a24;
    border: 1px solid #58a6ff;
    border-radius: 6px;
    padding: 10px;
    margin: 6px 10px;
    display: flex;
    flex-direction: column;
    gap: 8px;
  }
  .wiz-head,
  .wiz-tabs,
  .wiz-foot {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    flex-wrap: wrap;
  }
  .wiz-tabs {
    justify-content: flex-start;
  }
  .wiz-grid {
    display: grid;
    grid-template-columns: repeat(auto-fit, minmax(180px, 1fr));
    gap: 8px;
  }
  .field-label {
    display: flex;
    flex-direction: column;
    gap: 3px;
    font-size: 11px;
    color: #8b949e;
  }
  .field-label input,
  .field-label select {
    background: #0d1117;
    color: #e6edf3;
    border: 1px solid #30363d;
    border-radius: 4px;
    padding: 4px 6px;
    font-size: 12px;
  }
  .checkbox-row {
    display: flex;
    align-items: center;
    gap: 6px;
    font-size: 11px;
    color: #c9d1d9;
    grid-column: 1 / -1;
  }
  .pill,
  .mini-btn {
    background: #21262d;
    border: 1px solid #30363d;
    color: #c9d1d9;
    border-radius: 999px;
    padding: 3px 9px;
    font-size: 11px;
    cursor: pointer;
  }
  .pill.active {
    background: rgba(56, 139, 253, 0.18);
    border-color: #58a6ff;
    color: #79c0ff;
  }
  .primary {
    background: #238636;
    border: 1px solid #2ea043;
    color: #ffffff;
    border-radius: 4px;
    padding: 4px 10px;
    font-size: 11.5px;
    font-weight: 600;
    cursor: pointer;
  }
</style>
