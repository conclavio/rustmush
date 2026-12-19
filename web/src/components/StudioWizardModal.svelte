<script lang="ts">
  // One-Click Content Creation Wizard modal for generating new Stations,
  // Ships / Combat Units, Unit Looks, Components / Recipes, and Storefronts
  // directly into the Workspace.
  import { onMount } from "svelte";
  import {
    buildNewComponentDraft,
    buildNewLookDraft,
    buildNewStationDraft,
    buildNewUnitDraft,
    type ComponentArchetype,
    type StationArchetype,
    type UnitArchetype,
    type WizardResult,
  } from "$lib/content/studio-wizards";
  import {
    buildStorefrontBundleDraft,
    validateStorefrontBundle,
  } from "$lib/content/storefront-bundle";

  export type WizardDomain = "station" | "unit" | "look" | "component" | "storefront";

  let {
    onGenerate,
    onClose,
    initialDomain = "station",
  }: {
    onGenerate: (result: WizardResult) => void;
    onClose: () => void;
    initialDomain?: WizardDomain;
  } = $props();

  let domain = $state<WizardDomain>("station");
  let slug = $state<string>("vesta_outpost");
  let title = $state<string>("Vesta Outpost");
  let stationArchetype = $state<StationArchetype>("orbital_hub");
  let decks = $state<number>(2);
  let includeStarterCast = $state<boolean>(true);
  let includeRegionPack = $state<boolean>(false);
  let unitArchetype = $state<UnitArchetype>("corvette");
  let componentArchetype = $state<ComponentArchetype>("weapon");

  // Unit Look fields
  let lookUnitId = $state<string>("tacsim.unit.vanguard_tank");
  let lookShortCode = $state<string>("VGD");
  let lookSpriteKind = $state<"vehicle" | "walker" | "drone">("vehicle");
  let lookSectionsText = $state<string>("hull, turret");
  let lookWeaponsText = $state<string>("cannon_105, coax_mg");
  let lookIncludeSprites = $state<boolean>(true);

  // Storefront 3-file bundle fields
  let sfStationSlug = $state<string>("ceres_freeport");
  let sfPortId = $state<string>("ceres_port");
  let sfRoomId = $state<string>("room.c10_slack_line");
  let sfClerkName = $state<string>("Tamsin Sato");
  let sfCapitalMajor = $state<number>(60000);
  let sfGoodId = $state<string>("structural_alloys");
  let sfAskPrice = $state<number>(720);
  let sfStockQty = $state<number>(240);
  let sfBidPrice = $state<number>(0);

  const storefrontValidation = $derived(
    domain === "storefront"
      ? validateStorefrontBundle({
          stationSlug: sfStationSlug,
          portId: sfPortId,
          roomId: sfRoomId,
          vendorSlug: slug,
          orgName: title,
          clerkName: sfClerkName,
          capitalMajor: sfCapitalMajor,
          faction: "company",
          goods: [
            {
              good: sfGoodId,
              askPriceMajor: sfAskPrice,
              stockQty: sfStockQty,
              bidPriceMajor: sfBidPrice > 0 ? sfBidPrice : undefined,
            },
          ],
        })
      : null,
  );

  function switchDomain(next: WizardDomain): void {
    domain = next;
    if (next === "station") {
      slug = "vesta_outpost";
      title = "Vesta Outpost";
    } else if (next === "unit") {
      slug = "clipper_mk1";
      title = "Clipper Fast Hauler";
    } else if (next === "look") {
      slug = "vanguard_tank";
      title = "Vanguard Tank";
      lookUnitId = "tacsim.unit.vanguard_tank";
      lookShortCode = "VGD";
      lookSpriteKind = "vehicle";
      lookSectionsText = "hull, turret";
      lookWeaponsText = "cannon_105, coax_mg";
      lookIncludeSprites = true;
    } else if (next === "storefront") {
      slug = "belt_alloys_factor";
      title = "Belt Alloys Factor";
    } else {
      slug = "rail_75";
      title = "75 mm railgun";
    }
  }

  onMount(() => {
    if (initialDomain !== "station") {
      switchDomain(initialDomain);
    }
  });

  function parseCsvList(raw: string): string[] {
    return raw
      .split(",")
      .map((s) => s.trim())
      .filter((s) => s.length > 0);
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
          includeRegionPack,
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
    } else if (domain === "look") {
      const sections = parseCsvList(lookSectionsText);
      const weaponSlots = parseCsvList(lookWeaponsText);
      onGenerate(
        buildNewLookDraft({
          slug,
          label: title,
          unitId: lookUnitId.trim() || undefined,
          shortCode: lookShortCode.trim() || undefined,
          sections: sections.length > 0 ? sections : undefined,
          weaponSlots: weaponSlots.length > 0 ? weaponSlots : undefined,
          spriteKind: lookSpriteKind,
          includeStarterSprites: lookIncludeSprites,
        }),
      );
    } else if (domain === "storefront") {
      if (storefrontValidation && !storefrontValidation.ok) return;
      onGenerate(
        buildStorefrontBundleDraft({
          stationSlug: sfStationSlug,
          portId: sfPortId,
          roomId: sfRoomId,
          vendorSlug: slug,
          orgName: title,
          clerkName: sfClerkName,
          capitalMajor: sfCapitalMajor,
          faction: "company",
          goods: [
            {
              good: sfGoodId,
              askPriceMajor: sfAskPrice,
              stockQty: sfStockQty,
              bidPriceMajor: sfBidPrice > 0 ? sfBidPrice : undefined,
            },
          ],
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
      class:active={domain === "look"}
      onclick={() => switchDomain("look")}
    >
      New Unit Look
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "component"}
      onclick={() => switchDomain("component")}
    >
      New Component / Recipe
    </button>
    <button
      type="button"
      class="pill"
      class:active={domain === "storefront"}
      onclick={() => switchDomain("storefront")}
    >
      Storefront Bundle (3 Files)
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
      <label class="checkbox-row">
        <input type="checkbox" bind:checked={includeRegionPack} />
        <span>Also generate companion Region Biome pack (atlas/region.&lt;slug&gt;.json)</span>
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
    {:else if domain === "look"}
      <label class="field-label">
        <span>Bound Unit ID</span>
        <input type="text" bind:value={lookUnitId} />
      </label>
      <label class="field-label">
        <span>Short Map Badge (1–4 chars)</span>
        <input type="text" maxlength="4" bind:value={lookShortCode} />
      </label>
      <label class="field-label">
        <span>Silhouette &amp; Sprite Archetype</span>
        <select bind:value={lookSpriteKind}>
          <option value="vehicle">Tracked / Wheeled Vehicle (top view)</option>
          <option value="walker">Biped Walker (upright view)</option>
          <option value="drone">Automated Drone (top view)</option>
        </select>
      </label>
      <label class="field-label">
        <span>Paper-Doll Sections (comma-separated)</span>
        <input type="text" bind:value={lookSectionsText} />
      </label>
      <label class="field-label">
        <span>Weapon Muzzle Slots (comma-separated)</span>
        <input type="text" bind:value={lookWeaponsText} />
      </label>
      <label class="checkbox-row">
        <input type="checkbox" bind:checked={lookIncludeSprites} />
        <span>Also generate starter 4-facing sprite sheet synced to weapon muzzles</span>
      </label>
    {:else if domain === "storefront"}
      <label class="field-label">
        <span>Station Slug</span>
        <input type="text" bind:value={sfStationSlug} />
      </label>
      <label class="field-label">
        <span>Port Entry ID</span>
        <input type="text" bind:value={sfPortId} />
      </label>
      <label class="field-label">
        <span>Room Entry ID</span>
        <input type="text" bind:value={sfRoomId} />
      </label>
      <label class="field-label">
        <span>Signatory Clerk Name</span>
        <input type="text" bind:value={sfClerkName} />
      </label>
      <label class="field-label">
        <span>Starting Capital (cr)</span>
        <input type="number" min="1000" step="1000" bind:value={sfCapitalMajor} />
      </label>
      <label class="field-label">
        <span>Primary Commodity ID</span>
        <input type="text" bind:value={sfGoodId} />
      </label>
      <label class="field-label">
        <span>Ask Price (cr)</span>
        <input type="number" min="1" bind:value={sfAskPrice} />
      </label>
      <label class="field-label">
        <span>Initial Stock Qty</span>
        <input type="number" min="1" bind:value={sfStockQty} />
      </label>
      <label class="field-label">
        <span>Optional Bid Price (0 = ask only)</span>
        <input type="number" min="0" bind:value={sfBidPrice} />
      </label>
      {#if storefrontValidation}
        <div class="bundle-preview">
          <span>
            Links: <code>{storefrontValidation.storefrontItemRef}</code> + <code>{storefrontValidation.signatoryNpcRef}</code>
          </span>
          {#if !storefrontValidation.ok}
            <strong class="bundle-err">{storefrontValidation.errors[0]}</strong>
          {/if}
        </div>
      {/if}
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
  .bundle-preview {
    grid-column: 1 / -1;
    display: flex;
    flex-direction: column;
    gap: 3px;
    font-size: 11px;
    color: #79c0ff;
    background: rgba(88, 166, 255, 0.08);
    border: 1px solid rgba(88, 166, 255, 0.3);
    border-radius: 4px;
    padding: 5px 7px;
  }
  .bundle-err {
    color: #ff7b72;
  }
</style>
