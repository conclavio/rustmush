// One-Click Content Creation Wizards for Stations (+ companion Cast NPCs & optional
// Region Biome pack), Ships & Combat Units, Storefront Bundles, and Components/Recipes.
// Generates JSON ready to edit visually and stage into a source-tree PR. The default output of
// every offered wizard is pinned in `crates/tacsim/tests/support/studio_wizards/` and passes the
// server's own Check there; `UNOFFERED_WIZARDS` names the wizards that cannot pass yet.
import type { JsonValue } from "../proto";
import { newPackRegistrationSnippet, type CatalogData, type StudioSubTab } from "./store";
import {
  analyzeWorkspaceQualityRollup,
  type WorkspaceQualityRollupReport,
} from "./workspace-quality-rollup";
import {
  auditWorkspaceCrossPackRefs,
  type WorkspaceCrossPackAuditReport,
} from "./staged-catalog-overlay";
import {
  applyUnitLookToDoc,
  buildUnitFittedDoll,
  type DollViewKind,
  type UnitLookModel,
} from "./look-editor";
import {
  CANONICAL_2350_BANNED_TERMS,
  CANONICAL_2350_POV_RULES,
} from "./region-biome-audit";
import { CANONICAL_MIND_ABI, sha256HexUtf8 } from "./mind-envelope-studio";
import {
  applySpriteSheetToDoc,
  buildStarterSpriteSheet,
  syncSpriteMuzzlesToUnits,
} from "./sprite-sheet-editor";
import { sensorRole } from "./unit-ship-editor";

export type StationArchetype =
  | "orbital_hub"
  | "mining_outpost"
  | "drydock_bay"
  | "relay_platform";

export type UnitArchetype =
  | "bulk_hauler"
  | "corvette"
  | "line_tank"
  | "scout_recon"
  | "assault_biped"
  | "drone";

export type ComponentArchetype = "weapon" | "sensor_ecm" | "space_mount" | "recipe";
export type CorridorArchetype = "belt_trade_spur" | "outer_mining_loop" | "patrol_escort_lane";
export type QuestPackArchetype = "station_onboarding" | "trade_delivery" | "branching_choice_arc";
export type ArenaArchetype = "crossroads_skirmish" | "twin_ridge_assault" | "proving_duel_ground";
export type EncounterArchetype = "frontier_skirmish" | "convoy_interdiction" | "heavy_raider_gauntlet";
export type CastPackArchetype = "station_operations" | "trade_consortium" | "frontier_garrison";
export type RegionBiomeArchetype = "regolith_crater_basin" | "orbital_belt_cluster" | "canyon_ice_shelf";
export type MindDoctrineArchetype = "skirmish_picket" | "armored_vanguard" | "command_overwatch";

export type UnofferedWizard = "corridor" | "encounter";

/**
 * The wizards neither client offers, because the server refuses what they write, and why.
 * A wizard leaves this map when its golden file passes the server's Check.
 */
export const UNOFFERED_WIZARDS: Readonly<Record<UnofferedWizard, string>> = {
  corridor:
    "The game reads one trade lane, lane/ceres_phobos.json. Add ports, bodies and routes to that pack in the Solar Corridor tab.",
  encounter:
    "The game reads one raider table, field/raiders.json. Add parties to that table in the studio.",
};

/** The ground resolutions the engine takes, centimeters (`mush_atlas::record::RESOLUTIONS_CM`). */
export const GROUND_RESOLUTIONS_CM: readonly number[] = [50, 100, 200, 500, 1000, 2500];

export interface WizardGeneratedFile {
  id: string;
  repoPath: string;
  tab: StudioSubTab;
  doc: JsonValue;
  registrationSnippet: string;
}

export interface WizardResult {
  primary: WizardGeneratedFile;
  companions: WizardGeneratedFile[];
  summary: string;
}

export function sanitizeSlug(raw: string, fallback = "custom_entry"): string {
  const cleaned = raw
    .trim()
    .toLowerCase()
    .replace(/[^a-z0-9_]+/g, "_")
    .replace(/^_+|_+$/g, "");
  return cleaned || fallback;
}

/** Generate a complete engine-valid multi-deck Station Neighborhood + optional Cast & Region packs. */
export function buildNewStationDraft(opts: {
  slug: string;
  name: string;
  archetype: StationArchetype;
  decks: number;
  includeStarterCast?: boolean;
  includeRegionPack?: boolean;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "new_station");
  const stationName = opts.name.trim() || slug;
  const deckCount = Math.max(1, Math.min(3, Math.round(opts.decks || 1)));
  const packId = `neighborhood.${slug}`;
  const repoPath = `atlas/neighborhood.${slug}.json`;
  const includeRegion = opts.includeRegionPack !== false;
  const regionId = includeRegion ? `region.${slug}` : "region.ceres_freeport";
  const structureId = `structure.${slug}_hub`;
  const localityId = includeRegion ? `locality.${slug}` : "locality.ceres_freeport";
  const siteId = "site.main";

  const isSurface = opts.archetype === "mining_outpost";
  const isRelay = opts.archetype === "relay_platform";
  const setting = isSurface ? "surface" : "station";
  const siteKind = isRelay ? "relay_compound" : isSurface ? "surface_site" : "site.transit";
  const localityKind = isRelay ? "facility" : isSurface ? "outpost" : "port";

  const deckNamesByArchetype: Record<StationArchetype, string[]> = {
    orbital_hub: ["Docking Concourse", "Public Exchange Deck", "Command & Registry"],
    mining_outpost: ["Surface Landing Pad", "Assay & Ore Locker", "Operations Loft"],
    drydock_bay: ["Slipway Apron", "Fabrication Gallery", "Yard Foreman Deck"],
    relay_platform: ["Berth Airlock", "Signal Core Deck", "Sensor Cupola"],
  };
  const deckNames = deckNamesByArchetype[opts.archetype];

  const floors = Array.from({ length: deckCount }, (_, idx) => ({
    index: idx,
    name: deckNames[idx] ?? `Deck ${idx + 1}`,
    z_offset_m: idx * 5,
    height_m: 4.5,
  }));

  const footprintPoly: Array<[number, number]> = [
    [90, 90],
    [215, 90],
    [215, 135],
    [90, 135],
  ];

  const roomSpecs: Array<
    Array<{
      suffix: string;
      name: string;
      kind: string;
      rect: [[number, number], [number, number]];
      detailKey: string;
      detailProse: string;
      isDock?: boolean;
    }>
  > = [
    [
      {
        suffix: "berth",
        name: `${stationName} Berth`,
        kind: "circulation",
        rect: [
          [100, 100],
          [135, 125],
        ],
        detailKey: "berth manifest",
        detailProse: `Stamped cargo chits, seal indicators, and berth clearance slips posted beside the ${stationName} lock.`,
        isDock: true,
      },
      {
        suffix: "concourse",
        name: `${stationName} Concourse`,
        kind: "circulation",
        rect: [
          [135, 100],
          [170, 125],
        ],
        detailKey: "status board",
        detailProse: `Backlit transit schedule and corridor arrival board bolted along the central bulkhead of ${stationName}.`,
      },
      {
        suffix: "exchange",
        name: `${stationName} Storefront`,
        kind: "indoor",
        rect: [
          [170, 100],
          [205, 125],
        ],
        detailKey: "trade counter",
        detailProse: `Brass-edged ledger counter and spot commodity ticker serving active brokers at ${stationName}.`,
      },
    ],
    [
      {
        suffix: "gallery",
        name: "Upper Gallery",
        kind: "circulation",
        rect: [
          [135, 100],
          [170, 125],
        ],
        detailKey: "deck directory",
        detailProse: `Riveted wayfinding plaque listing upper-deck corridors, lift shafts, and emergency bulkhead seals for ${stationName}.`,
      },
      {
        suffix: "registry",
        name: "Registry & Dispatch",
        kind: "indoor",
        rect: [
          [170, 100],
          [205, 125],
        ],
        detailKey: "registry terminal",
        detailProse: `Sealed charter printer and customs clearance ledger bolted to the ${stationName} dispatch counter.`,
      },
    ],
    [
      {
        suffix: "ops",
        name: "Operations Overlook",
        kind: "indoor",
        rect: [
          [135, 100],
          [170, 125],
        ],
        detailKey: "watch console",
        detailProse: `Traffic telemetry screens and transponder logs tracking inbound hulls approaching ${stationName}.`,
      },
    ],
  ];

  let totalRooms = 0;
  for (let d = 0; d < deckCount; d++) {
    totalRooms += (roomSpecs[d] ?? [1]).length;
  }

  const entries: Record<string, unknown> = {
    neighborhood: {
      kind: "neighborhood",
      def: {
        name: stationName,
        locality: localityId,
        region: regionId,
        setting,
        representation: "authored",
        resolution_cm: 100,
        footprint: footprintPoly,
        hydration: { enabled: false, max_player_sites: 0 },
        room_budget: { target: totalRooms, maximum: totalRooms + 4 },
      },
    },
    [siteId]: {
      kind: "site",
      def: {
        name: stationName,
        site_kind: siteKind,
        footprint: footprintPoly,
      },
    },
    [structureId]: {
      kind: "structure",
      def: {
        site: siteId,
        footprint: footprintPoly,
        floors,
      },
    },
  };

  const firstRoomPerDeck: string[] = [];
  const liftRoomPerDeck: string[] = [];

  for (let d = 0; d < deckCount; d++) {
    const specs = roomSpecs[d] ?? [
      {
        suffix: `deck_${d}_hall`,
        name: `Deck ${d + 1} Hall`,
        kind: "circulation",
        rect: [
          [135, 100],
          [170, 125],
        ] as [[number, number], [number, number]],
        detailKey: "bulkhead plaque",
        detailProse: `Bolted station deck plate listing pressure ratings and emergency seals on Deck ${d + 1} of ${stationName}.`,
      },
    ];
    let prevRoomId: string | null = null;
    for (let idx = 0; idx < specs.length; idx++) {
      const sp = specs[idx]!;
      const rid = `room.${slug}_${sp.suffix}`;
      if (!firstRoomPerDeck[d]) firstRoomPerDeck[d] = rid;
      // Align the lift shaft through the central [135,100]-[170,125] column across decks
      if (d === 0 && idx === 1) liftRoomPerDeck[d] = rid;
      else if (d > 0 && idx === 0) liftRoomPerDeck[d] = rid;
      const roomDef: Record<string, unknown> = {
        name: sp.name,
        kind: sp.kind,
        site: siteId,
        access: "public",
        surface: { floor: [structureId, d] },
        footprint: { rect: sp.rect },
        short_desc: `${sp.name} aboard ${stationName}.`,
        desc: `${sp.name} occupies ${floors[d]?.name ?? "Deck 1"} of ${stationName}. Scuffed deck plates, clear stencil signage, and sealed bulkheads frame the compartment.`,
        details: {
          [sp.detailKey]: sp.detailProse,
        },
      };
      if (sp.isDock) {
        roomDef.markers = ["port.dock"];
      }
      entries[rid] = {
        kind: "room",
        def: roomDef,
      };
      if (prevRoomId) {
        const edgeId = `exit.${prevRoomId.replace("room.", "")}_to_${sp.suffix}`;
        entries[edgeId] = {
          kind: "exit",
          def: {
            from: prevRoomId,
            to: rid,
            names: ["East <E>;e;east", "West <W>;w;west"],
            portal: { mode: "door" },
          },
        };
      }
      prevRoomId = rid;
    }
    if (!liftRoomPerDeck[d]) liftRoomPerDeck[d] = firstRoomPerDeck[d]!;
    if (d > 0) {
      const lower = liftRoomPerDeck[d - 1]!;
      const upper = liftRoomPerDeck[d]!;
      const zLo = (d - 1) * 5;
      const zHi = d * 5;
      entries[`exit.lift_${d - 1}_to_${d}`] = {
        kind: "exit",
        def: {
          from: lower,
          to: upper,
          names: ["Upper Deck <U>;u;up;lift", "Lower Deck <D>;d;down;lift"],
          portal: {
            mode: "ladder",
            dz_m: 5,
            at: [
              [152.5, 112.5, zLo],
              [152.5, 112.5, zHi],
            ],
          },
        },
      };
    }
  }

  // Add storefront exchange manifold in the first deck's storefront room
  const storefrontRoom = `room.${slug}_exchange`;
  entries[`item.${slug}_manifold`] = {
    kind: "item",
    def: {
      name: `${stationName} Exchange Manifold`,
      room: storefrontRoom,
      desc: `Public trade terminal and manifest printer serving ${stationName}.`,
    },
  };

  const stationRequires: Array<{ id: string; version: number }> = [
    { id: regionId, version: 1 },
  ];

  const stationDoc: JsonValue = {
    manifest: {
      id: packId,
      version: 1,
      kind: "neighborhood",
      digest: "0".repeat(64),
      requires: stationRequires,
    },
    entries: entries as JsonValue,
  };

  const companions: WizardGeneratedFile[] = [];
  if (opts.includeStarterCast !== false) {
    const castPackId = `tacsim.cast.${slug}`;
    const castRepoPath = `cast/${slug}.json`;
    const castDoc: JsonValue = {
      manifest: {
        id: castPackId,
        version: 1,
        kind: "campaign_seed",
        digest: "0".repeat(64),
        requires: [{ id: packId, version: 1 }],
      },
      entries: {
        [`npc.${slug}_dockmaster`]: {
          kind: "npc",
          def: {
            name: `${stationName} Dockmaster`,
            tier: "major",
            room_pack: packId,
            room: firstRoomPerDeck[0] ?? storefrontRoom,
            tags: ["corridor_trade", `port_${slug}`],
            profile: {
              persona: `Calm, exacting berthing officer keeping traffic orderly at ${stationName}.`,
              background: `Has overseen docking manifests and berth clearances at ${stationName} for a decade.`,
              speech_style: "Crisp, practical, and attentive to mass and clearance schedules.",
              goals: ["Keep berths clear and manifests accurate."],
              knows: [`${stationName} berth traffic, deck layout, and corridor routes.`],
              does_not_know: ["Sealed military fleet movement orders."],
              fallback: ["Berth log is open on my slate; give me a moment."],
              interfaces: ["quest", "help"],
              command_refs: ["+ship", "+quest"],
            },
          },
        },
        [`npc.${slug}_factor`]: {
          kind: "npc",
          def: {
            name: `${stationName} Trade Factor`,
            tier: "minor",
            room_pack: packId,
            room: storefrontRoom,
            tags: ["corridor_trade", `port_${slug}`],
            profile: {
              persona: `Straight-dealing commodity broker managing the storefront terminal at ${stationName}.`,
              background: `Tracks spot asks, bids, and freight rates across the solar corridor.`,
              speech_style: "Direct and numbers-focused.",
              goals: ["Quote fair spot prices and settle cargo tallies promptly."],
              knows: [`${stationName} storefront bids, asks, and local stock.`],
              does_not_know: ["Private syndicate ledgers."],
              fallback: ["Check the board for live quotes; I settle in credits only."],
              interfaces: ["help"],
              command_refs: ["+market"],
            },
          },
        },
      },
    };
    companions.push({
      id: castPackId,
      repoPath: castRepoPath,
      tab: "npcs",
      doc: castDoc,
      registrationSnippet: newPackRegistrationSnippet(castPackId, castRepoPath),
    });
  }

  if (includeRegion) {
    const regionRepoPath = `atlas/region.${slug}.json`;
    const regionDoc: JsonValue = {
      manifest: {
        id: regionId,
        version: 1,
        kind: "region",
        digest: "0".repeat(64),
        requires: [],
      },
      entries: {
        [regionId]: {
          kind: "region",
          def: {
            name: stationName,
            kind: isSurface ? "surface" : "orbital",
            body: isSurface ? "ceres" : "sol",
            extent: [
              [0, 0],
              [400, 400],
            ],
            datum_m: 0,
            background: {
              surface: isSurface ? "regolith" : "rock",
              mix: [],
              relief_cm: isSurface ? 120 : 0,
              relief_period_cm: 1000,
              seed: 2350,
            },
            ground_resolution_cm: 1000,
            theme: {
              name: "TacSim 2350",
              banned: [
                "warp",
                "hyperspace",
                "FTL",
                "teleport",
                "alien",
                "android",
                "gravity plating",
                "you see",
              ],
              desc_length: "medium",
              pov_rules:
                'Present tense, no second person, no "you see"; no named NPCs in a room desc.',
            },
          },
        },
        [`locality.${slug}`]: {
          kind: "locality",
          def: {
            region: regionId,
            name: stationName,
            kind: localityKind,
            footprint: [
              [0, 0],
              [400, 0],
              [400, 400],
              [0, 400],
            ],
          },
        },
      },
    };
    companions.push({
      id: regionId,
      repoPath: regionRepoPath,
      tab: "corridor",
      doc: regionDoc,
      registrationSnippet: newPackRegistrationSnippet(regionId, regionRepoPath),
    });
  }

  const companionLabels: string[] = [];
  if (opts.includeStarterCast !== false) companionLabels.push("starter Cast NPCs");
  if (includeRegion) companionLabels.push("Region Biome pack");
  // Check knows the packs that the server has applied, not the ones that are only staged.
  const publishOrder = [
    ...(includeRegion ? [regionId] : []),
    packId,
    ...(opts.includeStarterCast !== false ? [`tacsim.cast.${slug}`] : []),
  ];
  const orderNote =
    publishOrder.length > 1
      ? ` Publish in this order: ${publishOrder.join(", ")}. Check refuses a pack until the packs it requires are published.`
      : "";

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "stations",
      doc: stationDoc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions,
    summary: `Generated ${deckCount}-deck ${opts.archetype} station ${stationName} (${repoPath})${companionLabels.length > 0 ? ` + ${companionLabels.join(" + ")}` : ""}.${orderNote}`,
  };
}

/** Generate a complete engine-valid Ship or Combat Unit design pack (`units/<slug>.json`). */
export function buildNewUnitDraft(opts: {
  slug: string;
  label: string;
  archetype: UnitArchetype;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "custom_unit");
  const label = opts.label.trim() || slug;
  const packId = `tacsim.pack.${slug}`;
  const repoPath = `units/${slug}.json`;
  const unitId = `tacsim.unit.${slug}`;

  const isShip = opts.archetype === "bulk_hauler" || opts.archetype === "corvette";
  const isDrone = opts.archetype === "drone";
  const unitClass =
    opts.archetype === "bulk_hauler"
      ? "hauler"
      : opts.archetype === "corvette"
        ? "capital"
        : opts.archetype === "assault_biped"
          ? "walker"
          : isDrone
            ? "drone"
            : "armour";

  const sections = isShip
    ? [
        {
          id: "bow",
          facets: [
            { id: "front", armor: opts.archetype === "corvette" ? 180 : 120 },
            { id: "left", armor: opts.archetype === "corvette" ? 140 : 80 },
            { id: "right", armor: opts.archetype === "corvette" ? 140 : 80 },
            { id: "top", armor: opts.archetype === "corvette" ? 100 : 60 },
          ],
          internals: opts.archetype === "corvette" ? 420 : 320,
          consequences: [{ kind: "destroy_unit" }],
        },
        {
          id: "midships",
          facets: [
            { id: "left", armor: opts.archetype === "corvette" ? 160 : 80 },
            { id: "right", armor: opts.archetype === "corvette" ? 160 : 80 },
            { id: "top", armor: opts.archetype === "corvette" ? 120 : 60 },
          ],
          internals: opts.archetype === "corvette" ? 560 : 420,
          consequences: [{ kind: "slow", percent: 75 }],
        },
        {
          id: "stern",
          facets: [
            { id: "rear", armor: opts.archetype === "corvette" ? 130 : 60 },
            { id: "left", armor: opts.archetype === "corvette" ? 120 : 60 },
            { id: "right", armor: opts.archetype === "corvette" ? 120 : 60 },
          ],
          internals: opts.archetype === "corvette" ? 380 : 260,
          consequences: [{ kind: "disable_motion" }],
        },
      ]
    : isDrone
      ? [
          {
            id: "body",
            facets: [
              { id: "front", armor: 60 },
              { id: "left", armor: 50 },
              { id: "right", armor: 50 },
              { id: "rear", armor: 40 },
              { id: "top", armor: 40 },
            ],
            internals: 60,
            consequences: [{ kind: "destroy_unit" }],
          },
        ]
      : [
          {
            id: "hull",
            facets: [
              { id: "front", armor: opts.archetype === "scout_recon" ? 200 : 400 },
              { id: "left", armor: opts.archetype === "scout_recon" ? 140 : 250 },
              { id: "right", armor: opts.archetype === "scout_recon" ? 140 : 250 },
              { id: "rear", armor: opts.archetype === "scout_recon" ? 100 : 150 },
              { id: "top", armor: opts.archetype === "scout_recon" ? 80 : 100 },
            ],
            internals: opts.archetype === "scout_recon" ? 120 : 200,
            consequences: [{ kind: "destroy_unit" }],
          },
          {
            id: "turret",
            facets: [
              { id: "front", armor: opts.archetype === "scout_recon" ? 150 : 350 },
              { id: "left", armor: opts.archetype === "scout_recon" ? 100 : 220 },
              { id: "right", armor: opts.archetype === "scout_recon" ? 100 : 220 },
              { id: "rear", armor: opts.archetype === "scout_recon" ? 80 : 140 },
            ],
            internals: opts.archetype === "scout_recon" ? 80 : 150,
            consequences: [
              { kind: "remove_weapons", section: "turret" },
              { kind: "destroy_core" },
            ],
          },
        ];

  const facets = isShip
    ? [
        { band: "front", sections: [{ section: "bow", weight: 100 }] },
        {
          band: "left",
          sections: [
            { section: "bow", weight: 30 },
            { section: "midships", weight: 45 },
            { section: "stern", weight: 25 },
          ],
        },
        {
          band: "right",
          sections: [
            { section: "bow", weight: 30 },
            { section: "midships", weight: 45 },
            { section: "stern", weight: 25 },
          ],
        },
        {
          band: "rear",
          sections: [
            { section: "stern", weight: 70 },
            { section: "midships", weight: 30 },
          ],
        },
        {
          band: "top",
          sections: [
            { section: "bow", weight: 30 },
            { section: "midships", weight: 50 },
            { section: "stern", weight: 20 },
          ],
        },
      ]
    : isDrone
      ? [
          { band: "front", sections: [{ section: "body", weight: 100 }] },
          { band: "left", sections: [{ section: "body", weight: 100 }] },
          { band: "right", sections: [{ section: "body", weight: 100 }] },
          { band: "rear", sections: [{ section: "body", weight: 100 }] },
          { band: "top", sections: [{ section: "body", weight: 100 }] },
        ]
      : [
          {
            band: "front",
            sections: [
              { section: "hull", weight: 50 },
              { section: "turret", weight: 50 },
            ],
          },
          {
            band: "left",
            sections: [
              { section: "hull", weight: 65 },
              { section: "turret", weight: 35 },
            ],
          },
          {
            band: "right",
            sections: [
              { section: "hull", weight: 65 },
              { section: "turret", weight: 35 },
            ],
          },
          {
            band: "rear",
            sections: [
              { section: "hull", weight: 70 },
              { section: "turret", weight: 30 },
            ],
          },
          {
            band: "top",
            sections: [
              { section: "hull", weight: 50 },
              { section: "turret", weight: 50 },
            ],
          },
        ];

  const silhouettes = isShip
    ? [
        { band: "front", width_cm: 1800, height_cm: 1600 },
        { band: "left", width_cm: 6000, height_cm: 1600 },
        { band: "right", width_cm: 6000, height_cm: 1600 },
        { band: "rear", width_cm: 1800, height_cm: 1600 },
        { band: "top", width_cm: 6000, height_cm: 1800 },
      ]
    : opts.archetype === "assault_biped"
      ? [
          { band: "front", width_cm: 520, height_cm: 1100 },
          { band: "left", width_cm: 340, height_cm: 1100 },
          { band: "right", width_cm: 340, height_cm: 1100 },
          { band: "rear", width_cm: 520, height_cm: 1100 },
          { band: "top", width_cm: 520, height_cm: 340 },
        ]
      : isDrone
        ? [
            { band: "front", width_cm: 150, height_cm: 100 },
            { band: "left", width_cm: 250, height_cm: 100 },
            { band: "right", width_cm: 250, height_cm: 100 },
            { band: "rear", width_cm: 150, height_cm: 100 },
            { band: "top", width_cm: 250, height_cm: 150 },
          ]
        : opts.archetype === "scout_recon"
          ? [
              { band: "front", width_cm: 260, height_cm: 220 },
              { band: "left", width_cm: 520, height_cm: 220 },
              { band: "right", width_cm: 520, height_cm: 220 },
              { band: "rear", width_cm: 260, height_cm: 220 },
              { band: "top", width_cm: 520, height_cm: 260 },
            ]
          : [
              { band: "front", width_cm: 350, height_cm: 250 },
              { band: "left", width_cm: 700, height_cm: 250 },
              { band: "right", width_cm: 700, height_cm: 250 },
              { band: "rear", width_cm: 350, height_cm: 250 },
              { band: "top", width_cm: 700, height_cm: 350 },
            ];

  const weaponId =
    opts.archetype === "scout_recon" || isDrone
      ? "tacsim.weapon.autocannon_30"
      : "tacsim.weapon.cannon_105";
  const weaponPackId =
    weaponId === "tacsim.weapon.autocannon_30"
      ? "tacsim.pack.autocannon_30"
      : "tacsim.pack.cannon_105";
  const sensorId =
    opts.archetype === "scout_recon"
      ? "tacsim.sensor.thermal_mk1"
      : "tacsim.sensor.visual_mk1";
  const sensorPackId =
    sensorId === "tacsim.sensor.thermal_mk1"
      ? "tacsim.pack.thermal_mk1"
      : "tacsim.pack.visual_mk1";
  const coreId =
    opts.archetype === "corvette"
      ? "tacsim.core.command"
      : opts.archetype === "line_tank" || opts.archetype === "assault_biped"
        ? "tacsim.core.line"
        : "tacsim.core.doctrine";
  const plantId =
    opts.archetype === "corvette"
      ? "tacsim.plant.capital_mk1"
      : opts.archetype === "bulk_hauler"
        ? "tacsim.plant.hauler_mk1"
        : opts.archetype === "assault_biped"
          ? "tacsim.plant.walker_mk1"
          : opts.archetype === "scout_recon" || isDrone
            ? "tacsim.plant.light_mk1"
            : "tacsim.plant.vehicle_mk1";

  const mainSection = isShip ? "midships" : sections[0]!.id;
  const weaponSection = isShip ? "bow" : sections[sections.length > 1 ? 1 : 0]!.id;
  const plantSection = isShip ? "stern" : sections[0]!.id;

  const components: Array<Record<string, unknown>> = [
    {
      id: "primary_weapon",
      section: weaponSection,
      role: {
        kind: "weapon",
        weapon: weaponId,
        coaxial: false,
      },
    },
    {
      id: "main_sensor",
      section: weaponSection,
      role: sensorRole(sensorId),
    },
    {
      id: "core_unit",
      section: mainSection,
      role: { kind: "core", core: coreId },
    },
    {
      id: "power_plant",
      section: plantSection,
      role: {
        kind: "power",
        plant: plantId,
        capability: "tacsim.power",
        states: ["off", "starting", "online"],
        initial: opts.archetype === "corvette" ? "online" : "off",
      },
    },
  ];

  const mobility = isShip
    ? {
        tracked: {
          max_speed_cms: 0,
          accel_cms2: 100,
          brake_cms2: 200,
          turn_rate_mdeg_s: 1000,
          reverse_factor_pct: 0,
        },
      }
    : opts.archetype === "scout_recon"
      ? {
          wheeled: {
            max_speed_cms: 2800,
            accel_cms2: 280,
            brake_cms2: 380,
            turn_rate_mdeg_s: 55000,
            reverse_factor_pct: 60,
          },
        }
      : opts.archetype === "assault_biped"
        ? {
            legged: {
              max_speed_cms: 1200,
              accel_cms2: 160,
              brake_cms2: 240,
              turn_rate_mdeg_s: 45000,
              reverse_factor_pct: 40,
            },
          }
        : isDrone
          ? {
              tracked: {
                max_speed_cms: 2000,
                accel_cms2: 200,
                brake_cms2: 300,
                turn_rate_mdeg_s: 90000,
                reverse_factor_pct: 100,
              },
            }
          : {
              tracked: {
                max_speed_cms: 1500,
                accel_cms2: 100,
                brake_cms2: 200,
                turn_rate_mdeg_s: 30000,
                reverse_factor_pct: 50,
              },
            };

  const def: Record<string, unknown> = {
    label,
    class: unitClass,
    sensor_height_cm: isShip
      ? 1500
      : opts.archetype === "assault_biped"
        ? 900
        : isDrone
          ? 250
          : 180,
    heat_max: isShip ? 1000 : 100,
    heat_dissipation_per_s: isShip ? 30 : 10,
    sections,
    components,
    mobility,
    facets,
    silhouettes,
    note: `Created via Content Studio Unit Wizard (${opts.archetype}).`,
  };

  if (isShip) {
    const isCorvette = opts.archetype === "corvette";
    def.logistics = {
      dry_mass_t: 240,
      berths: 2,
      occupant_allowance_kg: 100,
      payload_ceiling_kg: isCorvette ? 121000 : 181000,
      drive: {
        class: isCorvette ? "patrol_corvette" : "coast_hauler",
        law: {
          flip: {
            accel_mg: isCorvette ? 3000 : 1000,
            exhaust_kms: isCorvette ? 29394 : 26833,
            landing_accel_mg: isCorvette ? 500 : 50,
          },
        },
      },
      stowage: {
        cargo: {
          accepts: ["stow.bulk"],
          limits: {
            "si.mass_kg": isCorvette ? 40000 : 100000,
            "si.volume_l": isCorvette ? 50000 : 120000,
          },
        },
        propellant: {
          accepts: ["stow.propellant"],
          limits: {
            "si.mass_kg": 80000,
          },
        },
        provisions: {
          accepts: ["stow.provisions"],
          limits: {
            "si.mass_kg": 480,
            "si.volume_l": 1200,
          },
        },
      },
    };
    def.interior = {
      space: "airlock",
      store: "stowage",
      berths_slot: { id: "berths", maximum_items: 2 },
      rooms: [
        {
          id: "airlock",
          name: "Airlock",
          kind: "walkable",
          short_desc: `${label} two-place boarding lock with pressure gauge.`,
          desc: `A two-place boarding lock aboard ${label} with suit lockers, grab rails, and a pressure indicator beside the outer hatch.`,
        },
        {
          id: "deck",
          name: "Central Passage",
          kind: "walkable",
          short_desc: `${label} central passage linking lock, bridge, and drive bay.`,
          desc: `Pressurized central spine aboard ${label} lined with cable trays, tie-points, and manifest slates.`,
        },
        {
          id: "bridge",
          name: "Bridge",
          kind: "walkable",
          short_desc: `${label} command bridge with acceleration couches and flight displays.`,
          desc: `Two acceleration couches face flight, tankage, and hold telemetry displays at the bow of ${label}.`,
        },
        {
          id: "engineering",
          name: "Engineering",
          kind: "walkable",
          short_desc: `${label} reactor crawlway and reaction-mass manifold.`,
          desc: `Warm pump housings, reaction-mass isolation valves, and tank gauges fill the aft drive crawlway of ${label}.`,
        },
        {
          id: "stowage",
          name: "Hold Stowage",
          kind: "store",
          desc: `Sealed cargo racks, propellant tankage, and crew stores frames behind the bulkhead plating of ${label}.`,
        },
      ],
      exits: [
        {
          from: "airlock",
          to: "deck",
          names: ["Inner Hatch <IN>;in;inner;deck", "Airlock <AL>;al;airlock;forward"],
        },
        {
          from: "deck",
          to: "bridge",
          names: ["Bridge <U>;bridge;up;u", "Passage <D>;deck;passage;down;d"],
        },
        {
          from: "deck",
          to: "engineering",
          names: ["Engineering <E>;e;engineering;aft", "Passage <F>;f;deck;passage;forward"],
        },
      ],
      gauges: {
        cargo: ["deck", "bridge"],
        propellant: ["engineering", "bridge"],
        provisions: ["deck", "bridge"],
      },
    };
  }

  const doc: JsonValue = {
    manifest: {
      id: packId,
      version: 1,
      kind: "rules_definition",
      digest: "0".repeat(64),
      requires: [
        { id: weaponPackId, version: 1 },
        { id: sensorPackId, version: 1 },
        { id: "tacsim.pack.cores", version: 1 },
        { id: "tacsim.pack.plants", version: 1 },
      ],
    },
    entries: {
      [unitId]: {
        kind: "unit",
        def: def as JsonValue,
      },
    },
  };

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "units",
      doc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions: [],
    summary: `Generated ${opts.archetype} design ${label} (${repoPath}).`,
  };
}

/** Generate a standalone engine-valid Weapon, Sensor/ECM, Space Mount, or Industry Recipe pack. */
export function buildNewComponentDraft(opts: {
  slug: string;
  label: string;
  archetype: ComponentArchetype;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "custom_component");
  const label = opts.label.trim() || slug;
  const packId = `tacsim.pack.${slug}`;
  const folder =
    opts.archetype === "weapon"
      ? "weapons"
      : opts.archetype === "sensor_ecm"
        ? "sensors"
        : opts.archetype === "space_mount"
          ? "space"
          : "industry";
  const repoPath = `${folder}/${slug}.json`;

  let entryId = `tacsim.weapon.${slug}`;
  let kind = "weapon";
  let def: Record<string, unknown> = {};
  const requires: Array<{ id: string; version: number }> = [];

  if (opts.archetype === "weapon") {
    entryId = `tacsim.weapon.${slug}`;
    kind = "weapon";
    requires.push({ id: "tacsim.pack.he_105", version: 1 });
    def = {
      label,
      delivery: "direct",
      mount: { section: "turret", facet: "front" },
      bands: [
        { max_range_cm: 120000, dispersion_mrad: 3 },
        { max_range_cm: 240000, dispersion_mrad: 6 },
      ],
      cycle_ms: 8000,
      ammunition: "tacsim.ammunition.he_105",
      burst_rounds: 1,
      muzzle_speed_cms: 110000,
      heat_per_shot: 0,
      note: "Authored via Content Studio Component Wizard.",
    };
  } else if (opts.archetype === "sensor_ecm") {
    entryId = `tacsim.sensor.${slug}`;
    kind = "sensor";
    def = {
      label,
      max_range_cells: 1,
      max_attenuation: 0,
      classify_after_ms: 0,
      sees_wrecks: false,
      share_range_cells: 0,
      signature: [],
      emission: null,
      jamming: { radius_cells: 8, attenuation_cost: 30, signature_permille: 140 },
      note: "Authored via Content Studio Component Wizard.",
    };
  } else if (opts.archetype === "space_mount") {
    entryId = `tacsim.space_mount.${slug}`;
    kind = "space_mount";
    def = {
      label,
      family: {
        laser: {
          base_damage: 35,
          falloff_half_m: 30000,
          max_range_m: 140000,
          defence_range_m: 45000,
          heat_per_shot_permille: 140,
          modes: { offence: { cycle_ms: 5000 }, defence: { cycle_ms: 4000 } },
        },
      },
      note: "Authored via Content Studio Component Wizard.",
    };
  } else {
    entryId = slug;
    kind = "recipe";
    def = {
      label,
      inputs: [{ commodity: "structural_alloys", units: 4 }],
      outputs: [{ commodity: "industrial_parts", units: 4 }],
      work_units: 6,
      output_lots: "pooled",
      requires: ["tacsim.works"],
    };
  }

  const doc: JsonValue = {
    manifest: {
      id: packId,
      version: 1,
      kind: "rules_definition",
      digest: "0".repeat(64),
      requires,
    },
    entries: {
      [entryId]: { kind, def: def as JsonValue },
    },
  };

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "components",
      doc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions: [],
    summary: `Generated ${opts.archetype} pack ${label} (${repoPath}).`,
  };
}

/** Generate an engine-valid Unit Look (`crates/mush-pixel/looks/<slug>.json`) with fitted paper-doll and optional starter sprite sheet. */
export function buildNewLookDraft(opts: {
  slug: string;
  label: string;
  unitId?: string;
  shortCode?: string;
  sections?: readonly string[];
  /** An empty list is an unarmed unit. Left out, the look gets one mount to start from. */
  weaponSlots?: readonly string[];
  spriteKind?: "vehicle" | "walker" | "drone";
  includeStarterSprites?: boolean;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "custom_look");
  const label = opts.label.trim() || slug;
  const unitId = opts.unitId?.trim() || `tacsim.unit.${slug}`;
  const spriteKind = opts.spriteKind ?? "vehicle";
  const view: DollViewKind = spriteKind === "walker" ? "upright" : "top";
  const shortCode =
    opts.shortCode?.trim().toUpperCase().slice(0, 4) ||
    slug.replace(/[^a-z0-9]/g, "").slice(0, 3).toUpperCase() ||
    "UNT";

  const cleanedSections = (opts.sections ?? [])
    .map((s) => s.trim())
    .filter((s) => s.length > 0);
  const sectionIds =
    cleanedSections.length > 0
      ? cleanedSections
      : spriteKind === "walker"
        ? ["head", "torso", "left_arm", "right_arm", "left_leg", "right_leg"]
        : spriteKind === "drone"
          ? ["body"]
          : ["hull", "turret"];

  const weaponSlots = (opts.weaponSlots ?? ["primary_weapon"])
    .map((s) => s.trim())
    .filter((s) => s.length > 0);

  const weapons: Record<string, string> = {};
  for (const clean of weaponSlots) {
    const low = clean.toLowerCase();
    weapons[clean] = low.includes("autocannon")
      ? "30MM"
      : low.includes("cannon")
        ? "105"
        : low.includes("laser")
          ? "LSR"
          : low.includes("missile")
            ? "MSL"
            : low.includes("machine_gun") || low.includes("mg")
              ? "MG"
              : clean.replace(/[^a-zA-Z0-9]/g, "").toUpperCase().slice(0, 4) || "WPN";
  }

  const sizeWidthCm = spriteKind === "walker" ? 520 : spriteKind === "drone" ? 150 : 350;
  const sizeHeightCm = spriteKind === "walker" ? 1100 : spriteKind === "drone" ? 100 : 250;
  const doll = buildUnitFittedDoll(sectionIds, view);

  const lookModel: UnitLookModel = {
    units: [unitId],
    label,
    short: shortCode,
    model: "",
    sizeWidthCm,
    sizeHeightCm,
    weapons,
    doll,
    hasSprites: opts.includeStarterSprites !== false,
  };

  let doc = applyUnitLookToDoc(null, lookModel);
  if (opts.includeStarterSprites !== false) {
    const starterSheet = buildStarterSpriteSheet(spriteKind, weaponSlots[0] ?? "primary_weapon");
    if (weaponSlots.length === 0) {
      for (const facing of Object.values(starterSheet.facings)) facing.muzzles = {};
    }
    const synced = syncSpriteMuzzlesToUnits(starterSheet, weaponSlots);
    doc = applySpriteSheetToDoc(doc, synced.sheet);
  }

  const repoPath = `crates/mush-pixel/looks/${slug}.json`;
  return {
    primary: {
      id: repoPath,
      repoPath,
      tab: "looks",
      doc,
      registrationSnippet: newPackRegistrationSnippet(repoPath, repoPath),
    },
    companions: [],
    summary: `Generated ${spriteKind} unit look ${label} (${repoPath}).`,
  };
}

/**
 * Generate a draft Solar Corridor trade lane (`lane/<slug>.json`) with two commercial hubs,
 * routes both ways and an optional 16-block mining site.
 *
 * The server refuses this pack, so no client offers it (`UNOFFERED_WIZARDS`): the engine reads
 * one lane, by id, and a port needs a station's rooms, storefronts and signatories.
 */
export function buildNewCorridorDraft(opts: {
  slug: string;
  label: string;
  archetype: CorridorArchetype;
  originName?: string;
  terminusName?: string;
  includeMiningSite?: boolean;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "vesta_ceres_spur");
  const label = opts.label.trim() || "Vesta-Ceres Trade Spur";
  const originName = opts.originName?.trim() || `${label} Anchor`;
  const terminusName = opts.terminusName?.trim() || `${label} Terminus`;
  const includeMiningSite = opts.includeMiningSite !== false;
  const packId = `tacsim.lane.${slug}`;
  const repoPath = `lane/${slug}.json`;

  const isOuter = opts.archetype === "outer_mining_loop";
  const isPatrol = opts.archetype === "patrol_escort_lane";

  const orbitA = isOuter ? 5.15 : isPatrol ? 1.52 : 2.36;
  const phaseA = isOuter ? 190 : isPatrol ? 110 : 255;
  const orbitB = isOuter ? 5.45 : isPatrol ? 2.15 : 2.77;
  const phaseB = isOuter ? 220 : isPatrol ? 145 : 315;
  const transitSeconds = isOuter ? 518400 : isPatrol ? 259200 : 345600;
  const routePropellant = isOuter ? 42 : isPatrol ? 22 : 28;
  const hazard = isOuter || isPatrol ? 2 : 1;
  const interdiction = isPatrol ? 3 : isOuter ? 2 : 1;
  const hubCapital = isPatrol ? 220000 : isOuter ? 180000 : 150000;

  const bodyAId = `${slug}_body_a`;
  const bodyBId = `${slug}_body_b`;
  const locOriginId = `${slug}_origin_loc`;
  const locTermId = `${slug}_terminus_loc`;
  const locSiteId = `${slug}_site_loc`;
  const portOriginId = `${slug}_origin_port`;
  const portTermId = `${slug}_terminus_port`;
  const portSiteId = `${slug}_site_port`;
  const routeO2T = `${slug}_origin_to_terminus`;
  const routeT2O = `${slug}_terminus_to_origin`;
  const routeO2S = `${slug}_origin_to_site`;
  const routeS2O = `${slug}_site_to_origin`;
  const orgOriginId = `${slug}_origin_exchange`;
  const orgTermId = `${slug}_terminus_exchange`;

  const entries: Record<string, JsonValue> = {
    [bodyAId]: {
      kind: "body",
      def: {
        label: `${originName} Primary`,
        orbit_au: orbitA,
        phase_deg_at_epoch: phaseA,
      },
    },
    [bodyBId]: {
      kind: "body",
      def: {
        label: `${terminusName} Primary`,
        orbit_au: orbitB,
        phase_deg_at_epoch: phaseB,
      },
    },
    [locOriginId]: {
      kind: "location",
      def: {
        label: originName,
        body: bodyAId,
        role: "port",
      },
    },
    [locTermId]: {
      kind: "location",
      def: {
        label: terminusName,
        body: bodyBId,
        role: "port",
      },
    },
    [portOriginId]: {
      kind: "port",
      def: {
        venue: originName,
        location: locOriginId,
        orgs: [
          {
            id: orgOriginId,
            name: `${originName} Exchange`,
            faction: "company",
            capital_major: hubCapital,
          },
        ],
        vendors: [
          {
            org: orgOriginId,
            agent: `${portOriginId}.clerk`,
            asks: [
              { good: "propellant", price_major: 45, stock: 500 },
              { good: "provisions", price_major: 12, stock: 500 },
              { good: "metals", price_major: 200, stock: 400 },
              { good: "volatiles", price_major: 100, stock: 500 },
            ],
            bids: [
              { good: "structural_alloys", price_major: 540, intake: 200 },
              { good: "industrial_parts", price_major: 620, intake: 150 },
            ],
          },
        ],
        routes: includeMiningSite ? [routeO2T, routeO2S] : [routeO2T],
      },
    },
    [portTermId]: {
      kind: "port",
      def: {
        venue: terminusName,
        location: locTermId,
        orgs: [
          {
            id: orgTermId,
            name: `${terminusName} Factor`,
            faction: "guild",
            capital_major: hubCapital,
          },
        ],
        vendors: [
          {
            org: orgTermId,
            agent: `${portTermId}.clerk`,
            asks: [
              { good: "propellant", price_major: 45, stock: 500 },
              { good: "provisions", price_major: 12, stock: 500 },
              { good: "structural_alloys", price_major: 400, stock: 300 },
              { good: "industrial_parts", price_major: 460, stock: 250 },
            ],
            bids: [
              { good: "metals", price_major: 280, intake: 200 },
              { good: "volatiles", price_major: 150, intake: 250 },
            ],
          },
        ],
        routes: [routeT2O],
      },
    },
    [routeO2T]: {
      kind: "route",
      def: {
        from: locOriginId,
        to: locTermId,
        duration_seconds: transitSeconds,
        propellant: routePropellant,
        legs: [{ to: locTermId, base_s: transitSeconds, hazard, interdiction }],
      },
    },
    [routeT2O]: {
      kind: "route",
      def: {
        from: locTermId,
        to: locOriginId,
        duration_seconds: transitSeconds,
        propellant: routePropellant,
        legs: [{ to: locOriginId, base_s: transitSeconds, hazard, interdiction }],
      },
    },
  };

  if (includeMiningSite) {
    const blocks: Record<string, JsonValue> = {};
    const letters = ["A", "B", "C", "D", "E", "F", "G", "H", "I", "J", "K", "L", "M", "N", "O", "P"];
    for (let i = 0; i < letters.length; i++) {
      const letter = letters[i]!;
      blocks[letter] = {
        tenure: i < 4 ? "commons" : "open",
        worked_permille: 0,
      };
    }
    entries[locSiteId] = {
      kind: "location",
      def: {
        label: `${originName} Mining Claims`,
        body: bodyAId,
        role: "site",
      },
    };
    entries[portSiteId] = {
      kind: "port",
      def: {
        venue: `${originName} Mining Claims`,
        location: locSiteId,
        orgs: [],
        vendors: [],
        routes: [routeS2O],
        site: {
          tenure: { default: "open" },
          blocks,
        },
      },
    };
    entries[routeO2S] = {
      kind: "route",
      def: {
        from: locOriginId,
        to: locSiteId,
        duration_seconds: 14400,
        propellant: 4,
        legs: [{ to: locSiteId, base_s: 14400, hazard: 1, interdiction: 0 }],
      },
    };
    entries[routeS2O] = {
      kind: "route",
      def: {
        from: locSiteId,
        to: locOriginId,
        duration_seconds: 14400,
        propellant: 4,
        legs: [{ to: locOriginId, base_s: 14400, hazard: 1, interdiction: 0 }],
      },
    };
  }

  const doc: JsonValue = {
    manifest: {
      id: packId,
      version: 1,
      kind: "campaign_seed",
      digest: "0".repeat(64),
      requires: [],
    },
    entries,
  };

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "corridor",
      doc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions: [],
    summary: `Generated ${opts.archetype} Solar Corridor ${label} (${repoPath}, ${includeMiningSite ? "2 hubs + mining site" : "2 hubs"}).`,
  };
}

/**
 * Generate a complete, engine-valid Quest Pack (`quests/<slug>.json`) with
 * UTF-8 budget-compliant narrative prose, pack-qualified prerequisites,
 * zero cycles, and balanced choice groups scoring an advice score of 100% across
 * `auditQuestPack`, `analyzeQuestPackCampaignReadiness`, and pre-stage gates.
 */
export function buildNewQuestPackDraft(opts: {
  slug: string;
  label: string;
  archetype: QuestPackArchetype;
  stationPackId?: string;
  roomEntry?: string;
  /** A public detail of `roomEntry` for the look-at steps; the server refuses one the room lacks. */
  roomDetail?: string;
  giverNpc?: string;
  giverNpcPack?: string;
  destination?: string;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "freeport_dispatch");
  const label = opts.label.trim() || "Freeport Dispatch";
  const arch: QuestPackArchetype =
    opts.archetype === "trade_delivery" || opts.archetype === "branching_choice_arc"
      ? opts.archetype
      : "station_onboarding";
  const stationPackId = opts.stationPackId?.trim() || "neighborhood.ceres_freeport";
  const roomEntry = opts.roomEntry?.trim() || "room.c07_exchange";
  const roomDetail = opts.roomDetail?.trim() || "price board";
  const giverNpc = opts.giverNpc?.trim() || "npc.petrossian";
  const giverNpcPack = opts.giverNpcPack?.trim() || stationPackId;
  const destination = opts.destination?.trim() || "ceres";
  const tradeOrigin = destination.toLowerCase() === "stickney" ? "ceres" : "stickney";

  const packId = `tacsim.quests.${slug}`;
  const repoPath = `quests/${slug}.json`;

  const entries: Record<string, JsonValue> = {};
  let briefProse = "";
  let questCount = 2;

  if (arch === "station_onboarding") {
    const q1 = `quest.${slug}_arrival`;
    const q2 = `quest.${slug}_credentials`;
    briefProse = `${label} offers a two-step station orientation: reading the ${roomDetail} and confirming cooperative enrollment.`;
    entries[q1] = {
      kind: "quest",
      def: {
        npc: giverNpc,
        npc_pack: giverNpcPack,
        prerequisite: "open",
        title: `${label}: Port Orientation`,
        introduction: `Welcome aboard for ${label}. Take a look at the ${roomDetail}, then check back in at the desk.`,
        destination,
        checkpoints: [
          {
            id: "check_board",
            title: `Read the ${roomDetail}`,
            room_pack: stationPackId,
            room_entry: roomEntry,
            detail: roomDetail,
            instructions: `Look at the ${roomDetail} in the room, then report back to record your orientation.`,
          },
        ],
        completion: "Orientation confirmed. You now know your way to the desk and back.",
      },
    };
    entries[q2] = {
      kind: "quest",
      def: {
        npc: giverNpc,
        npc_pack: giverNpcPack,
        prerequisite: { completed: { quest: `${packId}/${q1}` } },
        title: `${label}: Cooperative Papers`,
        introduction: `Once oriented for ${label}, review the cooperative charter terms and confirm your enrollment at the desk if it fits your plans.`,
        destination,
        checkpoints: [
          {
            id: "confirm_coop",
            title: "Confirm cooperative enrollment status",
            room_pack: stationPackId,
            room_entry: roomEntry,
            instructions: "Review the cooperative charter terms at the desk and verify your enrollment to close out the dossier.",
            objective: { kind: "coop_enrolment" },
          },
        ],
        completion: "Cooperative credentials verified and logged for station dispatch.",
      },
    };
  } else if (arch === "trade_delivery") {
    const q1 = `quest.${slug}_dispatch`;
    const q2 = `quest.${slug}_survey`;
    briefProse = `${label} pairs an optional fittings freight run with follow-up orbital survey readings.`;
    entries[q1] = {
      kind: "quest",
      def: {
        npc: giverNpc,
        npc_pack: giverNpcPack,
        prerequisite: "open",
        title: `${label}: Fittings Consignment`,
        introduction: `For ${label}, pick up a tonne of industrial parts at ${tradeOrigin} and settle a live delivery at ${destination}.`,
        destination,
        checkpoints: [
          {
            id: "deliver_parts",
            title: `Deliver industrial parts from ${tradeOrigin} to ${destination}`,
            room_pack: stationPackId,
            room_entry: roomEntry,
            instructions: `Buy at least one tonne of industrial parts at ${tradeOrigin}, sail to ${destination}, sell into a live bid, and report back.`,
            objective: {
              kind: "trade",
              origin: tradeOrigin,
              destination,
              commodity: "industrial_parts",
              quantity: 1,
            },
          },
        ],
        completion: "Consignment delivery verified on the port manifest and logged cleanly.",
      },
    };
    entries[q2] = {
      kind: "quest",
      def: {
        npc: giverNpc,
        npc_pack: giverNpcPack,
        prerequisite: { completed: { quest: `${packId}/${q1}` } },
        title: `${label}: Surface Readings`,
        introduction: `With the freight leg settled for ${label}, gather both a broad surface scan and a close sounding on an active site.`,
        destination,
        checkpoints: [
          {
            id: "site_scan",
            title: "Complete a broad surface scan",
            room_pack: stationPackId,
            room_entry: roomEntry,
            instructions: "Run a surface scan on an active claims site and log the receipt at the exchange desk.",
            objective: { kind: "survey", mode: "scan" },
          },
          {
            id: "site_sound",
            title: "Complete a close surface sounding",
            room_pack: stationPackId,
            room_entry: roomEntry,
            instructions: "Follow the scan with a surface sounding on the same or another site, then return to close out the survey.",
            objective: { kind: "survey", mode: "sound" },
          },
        ],
        completion: "Both surface scan and sounding receipts verified without disclosing private chart data.",
      },
    };
  } else {
    questCount = 3;
    const qRoot = `quest.${slug}_briefing`;
    const qTrade = `quest.${slug}_trade_branch`;
    const qSurvey = `quest.${slug}_survey_branch`;
    const choiceGroup = `tacsim.${slug}_branch`;
    briefProse = `${label} begins with an open briefing and branches into two mutually exclusive contracts: commercial freight or field survey.`;
    entries[qRoot] = {
      kind: "quest",
      def: {
        npc: giverNpc,
        npc_pack: giverNpcPack,
        prerequisite: "open",
        title: `${label}: Operations Briefing`,
        introduction: `Read the ${roomDetail} for ${label} before choosing either the freight contract or the survey assignment.`,
        destination,
        checkpoints: [
          {
            id: "review_brief",
            title: `Read the ${roomDetail}`,
            room_pack: stationPackId,
            room_entry: roomEntry,
            detail: roomDetail,
            instructions: `Look at the ${roomDetail} in the room, then return to pick your follow-up assignment.`,
          },
        ],
        completion: "Briefing logged. Both the commercial freight path and the survey path are now open.",
      },
    };
    entries[qTrade] = {
      kind: "quest",
      def: {
        npc: giverNpc,
        npc_pack: giverNpcPack,
        prerequisite: { completed: { quest: `${packId}/${qRoot}` } },
        choice: { group: choiceGroup, path: "trade" },
        title: `${label}: Commercial Freight Path`,
        introduction: `Choose the freight track for ${label} to haul industrial parts from ${tradeOrigin} into ${destination}. Selecting this branch closes the survey alternative.`,
        destination,
        checkpoints: [
          {
            id: "branch_trade",
            title: `Complete ${tradeOrigin}-to-${destination} freight delivery`,
            room_pack: stationPackId,
            room_entry: roomEntry,
            instructions: `Purchase industrial parts at ${tradeOrigin}, sell them at ${destination}, and return to confirm settlement.`,
            objective: {
              kind: "trade",
              origin: tradeOrigin,
              destination,
              commodity: "industrial_parts",
              quantity: 1,
            },
          },
        ],
        completion: "Commercial freight branch completed and credited to your station record.",
      },
    };
    entries[qSurvey] = {
      kind: "quest",
      def: {
        npc: giverNpc,
        npc_pack: giverNpcPack,
        prerequisite: { completed: { quest: `${packId}/${qRoot}` } },
        choice: { group: choiceGroup, path: "survey" },
        title: `${label}: Field Survey Path`,
        introduction: `Choose the instrument track for ${label} to log a fresh scan and sounding on an active site. Selecting this branch closes the freight alternative.`,
        destination,
        checkpoints: [
          {
            id: "branch_scan",
            title: "Log a fresh surface scan",
            room_pack: stationPackId,
            room_entry: roomEntry,
            instructions: "Complete a surface scan at an active site and check in at the exchange desk.",
            objective: { kind: "survey", mode: "scan" },
          },
          {
            id: "branch_sound",
            title: "Log a matching surface sounding",
            room_pack: stationPackId,
            room_entry: roomEntry,
            instructions: "Complete a surface sounding and return to finalize the field survey branch.",
            objective: { kind: "survey", mode: "sound" },
          },
        ],
        completion: "Field survey branch completed and verified at the exchange desk.",
      },
    };
  }

  const doc: JsonValue = {
    manifest: {
      id: packId,
      version: 1,
      kind: "campaign_seed",
      digest: "0".repeat(64),
      // The server fills in each pack that a quest names, at its live version.
      requires: [],
    },
    brief: {
      prose: briefProse,
    },
    entries,
  };

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "quests",
      doc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions: [],
    summary: `Generated ${arch} quest pack ${label} (${repoPath}, ${questCount} quests).`,
  };
}

/**
 * Generate a Tactical Arena pack (`arenas/<slug>.json`) on the shipped Proving Ground, the one
 * arena ground that every world has: Red and Blue entry zones and spawns, a waypoint graph and key
 * spots on that ground's roads, and one Hold objective. The compact archetype takes the ground's
 * south-west quarter.
 */
export function buildNewArenaDraft(opts: {
  slug: string;
  label: string;
  archetype: ArenaArchetype;
  unitId?: string;
  holdSeconds?: number;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "dust_basin");
  const label = opts.label.trim() || "Dust Basin";
  const arch: ArenaArchetype =
    opts.archetype === "twin_ridge_assault" || opts.archetype === "proving_duel_ground"
      ? opts.archetype
      : "crossroads_skirmish";
  const unitId = opts.unitId?.trim() || "tacsim.unit.line_tank";
  const defaultHoldS =
    arch === "twin_ridge_assault" ? 180 : arch === "proving_duel_ground" ? 90 : 120;
  const holdSeconds =
    opts.holdSeconds !== undefined && Number.isFinite(opts.holdSeconds)
      ? Math.max(10, Math.min(3600, Math.round(opts.holdSeconds)))
      : defaultHoldS;

  const packId = `tacsim.pack.${slug}`;
  const entryId = `tacsim.arena.${slug}`;
  const repoPath = `arenas/${slug}.json`;
  const isCompact = arch === "proving_duel_ground";
  const cols = isCompact ? 128 : 256;
  const rows = isCompact ? 128 : 256;
  const redEdgeX = 15;
  const blueStartX = cols - 16;
  const radiusCells = arch === "twin_ridge_assault" ? 8 : isCompact ? 5 : 6;

  // The Proving Ground (tacsim::ground): a river at columns 62 to 66 with a ford at rows 92 to
  // 102, a road along row 97, and one along column 129.
  const nodes: Array<{ id: string; x: number; y: number }> = isCompact
    ? [
        { id: "muster_red", x: 8, y: 97 },
        { id: "west_bank", x: 32, y: 97 },
        { id: "ford", x: 64, y: 97 },
        { id: "east_bank", x: 96, y: 97 },
        { id: "muster_blue", x: 120, y: 97 },
      ]
    : [
        { id: "muster_red", x: 8, y: 97 },
        { id: "west_ford", x: 64, y: 97 },
        { id: "xroads", x: 129, y: 97 },
        { id: "east_road", x: 200, y: 97 },
        { id: "muster_blue", x: 248, y: 97 },
        { id: "north_road", x: 129, y: 192 },
        { id: "south_road", x: 129, y: 32 },
      ];

  const edges: Array<[string, string]> = isCompact
    ? [
        ["muster_red", "west_bank"],
        ["west_bank", "ford"],
        ["ford", "east_bank"],
        ["east_bank", "muster_blue"],
      ]
    : [
        ["muster_red", "west_ford"],
        ["west_ford", "xroads"],
        ["xroads", "east_road"],
        ["east_road", "muster_blue"],
        ["xroads", "north_road"],
        ["xroads", "south_road"],
      ];

  if (arch === "twin_ridge_assault") {
    nodes.push({ id: "north_barn", x: 106, y: 194 }, { id: "east_compound", x: 208, y: 148 });
    edges.push(["north_road", "north_barn"], ["east_road", "east_compound"]);
  }

  const keySpots: Array<{ name: string; x: number; y: number }> = isCompact
    ? [
        { name: "West Bank", x: 32, y: 97 },
        { name: "Central Ford", x: 64, y: 97 },
        { name: "East Bank", x: 96, y: 97 },
      ]
    : [
        { name: "West Ford", x: 64, y: 97 },
        { name: "Central Crossroads", x: 129, y: 97 },
        { name: "East Road", x: 200, y: 97 },
        { name: "North Road", x: 129, y: 192 },
        { name: "South Road", x: 129, y: 32 },
      ];

  const redOffsets: Array<[number, number]> = isCompact
    ? [
        [6, 97],
        [4, 97],
      ]
    : [
        [6, 97],
        [6, 95],
        [6, 99],
        [6, 93],
      ];
  if (arch === "twin_ridge_assault") redOffsets.push([6, 101], [4, 94]);

  const tanks: Array<Record<string, unknown>> = [];
  for (const team of ["red", "blue"] as const) {
    redOffsets.forEach(([rx, ry], i) => {
      tanks.push({
        id: `${team}_${i + 1}`,
        name: `${team === "red" ? "Red" : "Blue"} Tank ${i + 1}`,
        team,
        x: team === "red" ? rx : cols - 1 - rx,
        y: ry,
        heading_mdeg: team === "red" ? 90000 : 270000,
        unit: unitId,
      });
    });
  }

  const doc: JsonValue = {
    manifest: {
      id: packId,
      version: 1,
      kind: "campaign_seed",
      digest: "0".repeat(64),
      requires: [],
    },
    entries: {
      [entryId]: {
        kind: "arena",
        def: {
          label,
          pack: "tacsim.proving_ground",
          region: "region.proving_ground",
          tiles: isCompact
            ? ["field.q0_0"]
            : ["field.q0_0", "field.q1_0", "field.q0_1", "field.q1_1"],
          origin_m: [20000, 20000],
          cols,
          rows,
          cell_cm: 1000,
          entry_zones: [
            { team: "red", x0: 0, y0: 0, x1: redEdgeX, y1: rows - 1 },
            { team: "blue", x0: blueStartX, y0: 0, x1: cols - 1, y1: rows - 1 },
          ],
          key_spots: keySpots,
          waypoints: {
            nodes,
            edges,
          },
          modes: [
            {
              mode: "hold",
              spot: isCompact ? "Central Ford" : "Central Crossroads",
              radius_cells: radiusCells,
              hold_ms: holdSeconds * 1000,
            },
          ],
          tanks,
          note: `Created via Content Studio Arena Wizard on the Proving Ground (${arch}, ${cols}x${rows}, ${redOffsets.length}v${redOffsets.length}).`,
        } as JsonValue,
      },
    },
  };

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "components",
      doc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions: [],
    summary: `Generated ${arch} tactical arena ${label} (${repoPath}, ${cols}x${rows}, ${redOffsets.length}v${redOffsets.length}).`,
  };
}

/**
 * Generate a Schema-5 Frontier Raider Encounter table (`field/<slug>.json`) with
 * valid carrier ramp reach, monotonically escalating director threat gates, heavy-wave
 * cooldown respite, and bounded resolve scoring an advice score of 100% across all Encounter
 * auditors, campaign curve checks, and pre-stage workspace gates.
 *
 * The server refuses this file, so no client offers it (`UNOFFERED_WIZARDS`): the engine reads
 * one raider table, `field/raiders.json`, and the parties belong in it.
 */
export function buildNewEncounterDraft(opts: {
  slug: string;
  label: string;
  archetype: EncounterArchetype;
  sitePortId?: string;
  carrierUnit?: string;
  primaryHullUnit?: string;
  heavyHullUnit?: string;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "belt_raiders");
  const label = opts.label.trim() || "Belt Raiders";
  const arch: EncounterArchetype =
    opts.archetype === "convoy_interdiction" || opts.archetype === "heavy_raider_gauntlet"
      ? opts.archetype
      : "frontier_skirmish";
  const sitePortId = opts.sitePortId?.trim() || "ahuna_port";
  const carrierUnit = opts.carrierUnit?.trim() || "tacsim.unit.dray";
  const primaryHullUnit = opts.primaryHullUnit?.trim() || "tacsim.unit.line_tank";
  const heavyHullUnit = opts.heavyHullUnit?.trim() || "tacsim.unit.heavy_mk1";

  const packId = `tacsim.field.${slug}`;
  const repoPath = `field/${slug}.json`;

  interface WaveSpec {
    suffix: string;
    waveLabel: string;
    leader: string;
    organization: string;
    resolvePermille: number;
    carrierName: string;
    cell: [number, number];
    ramp: [number, number];
    headingMdeg: number;
    hulls: Array<{ unit: string; name: string }>;
    presenceFlights: number;
    oreKg: number;
    cooldownIcS: number;
  }

  let waves: WaveSpec[];
  if (arch === "convoy_interdiction") {
    waves = [
      {
        suffix: "picket",
        waveLabel: `${label} Picket`,
        leader: "Dario Kest",
        organization: `${label} Corsairs`,
        resolvePermille: 500,
        carrierName: `${label} Cutter`,
        cell: [24, -6],
        ramp: [27, -6],
        headingMdeg: 90000,
        hulls: [
          { unit: primaryHullUnit, name: `${label} Picket One` },
          { unit: primaryHullUnit, name: `${label} Picket Two` },
        ],
        presenceFlights: 2,
        oreKg: 800,
        cooldownIcS: 28800,
      },
      {
        suffix: "ambush",
        waveLabel: `${label} Ambush`,
        leader: "Maren Voss",
        organization: `${label} Corsairs`,
        resolvePermille: 650,
        carrierName: `${label} Lander`,
        cell: [-28, 10],
        ramp: [-25, 10],
        headingMdeg: 90000,
        hulls: [
          { unit: primaryHullUnit, name: `${label} Ambush One` },
          { unit: primaryHullUnit, name: `${label} Ambush Two` },
          { unit: primaryHullUnit, name: `${label} Ambush Three` },
        ],
        presenceFlights: 3,
        oreKg: 1500,
        cooldownIcS: 36000,
      },
      {
        suffix: "interdictor",
        waveLabel: `${label} Interdictors`,
        leader: "Sora Lind",
        organization: `${label} Corsairs`,
        resolvePermille: 750,
        carrierName: `${label} Heavy Barge`,
        cell: [38, 16],
        ramp: [41, 16],
        headingMdeg: 270000,
        hulls: [
          { unit: primaryHullUnit, name: `${label} Escort One` },
          { unit: primaryHullUnit, name: `${label} Escort Two` },
          { unit: primaryHullUnit, name: `${label} Escort Three` },
          { unit: heavyHullUnit, name: `${label} Hammer` },
        ],
        presenceFlights: 4,
        oreKg: 2400,
        cooldownIcS: 43200,
      },
    ];
  } else if (arch === "heavy_raider_gauntlet") {
    waves = [
      {
        suffix: "vanguard",
        waveLabel: `${label} Vanguard`,
        leader: "Renn Taro",
        organization: `${label} Bastion`,
        resolvePermille: 600,
        carrierName: `${label} Vanguard Barge`,
        cell: [28, -8],
        ramp: [31, -8],
        headingMdeg: 90000,
        hulls: [
          { unit: primaryHullUnit, name: `${label} Vanguard One` },
          { unit: primaryHullUnit, name: `${label} Vanguard Two` },
          { unit: primaryHullUnit, name: `${label} Vanguard Three` },
        ],
        presenceFlights: 3,
        oreKg: 1000,
        cooldownIcS: 28800,
      },
      {
        suffix: "breach",
        waveLabel: `${label} Breach Column`,
        leader: "Kira Solis",
        organization: `${label} Bastion`,
        resolvePermille: 750,
        carrierName: `${label} Breach Barge`,
        cell: [36, 10],
        ramp: [39, 10],
        headingMdeg: 270000,
        hulls: [
          { unit: primaryHullUnit, name: `${label} Breach One` },
          { unit: primaryHullUnit, name: `${label} Breach Two` },
          { unit: primaryHullUnit, name: `${label} Breach Three` },
          { unit: heavyHullUnit, name: `${label} Anvil` },
        ],
        presenceFlights: 4,
        oreKg: 2000,
        cooldownIcS: 43200,
      },
      {
        suffix: "siege",
        waveLabel: `${label} Siege Line`,
        leader: "Vex Korin",
        organization: `${label} Bastion`,
        resolvePermille: 900,
        carrierName: `${label} Siege Barge`,
        cell: [42, -14],
        ramp: [39, -14],
        headingMdeg: 270000,
        hulls: [
          { unit: heavyHullUnit, name: `${label} Siege One` },
          { unit: heavyHullUnit, name: `${label} Siege Two` },
          { unit: heavyHullUnit, name: `${label} Siege Three` },
          { unit: primaryHullUnit, name: `${label} Escort One` },
          { unit: primaryHullUnit, name: `${label} Escort Two` },
          { unit: primaryHullUnit, name: `${label} Escort Three` },
        ],
        presenceFlights: 5,
        oreKg: 3200,
        cooldownIcS: 57600,
      },
    ];
  } else {
    waves = [
      {
        suffix: "scouts",
        waveLabel: `${label} Scouts`,
        leader: "Varga Kest",
        organization: `${label} Outriders`,
        resolvePermille: 450,
        carrierName: `${label} Skiff`,
        cell: [26, -4],
        ramp: [29, -4],
        headingMdeg: 90000,
        hulls: [
          { unit: primaryHullUnit, name: `${label} Scout One` },
          { unit: primaryHullUnit, name: `${label} Scout Two` },
        ],
        presenceFlights: 2,
        oreKg: 600,
        cooldownIcS: 28800,
      },
      {
        suffix: "line",
        waveLabel: `${label} Raiders`,
        leader: "Oda Marrin",
        organization: `${label} Syndicate`,
        resolvePermille: 650,
        carrierName: `${label} Barge`,
        cell: [36, 12],
        ramp: [39, 12],
        headingMdeg: 270000,
        hulls: [
          { unit: primaryHullUnit, name: `${label} Raider One` },
          { unit: primaryHullUnit, name: `${label} Raider Two` },
          { unit: primaryHullUnit, name: `${label} Raider Three` },
        ],
        presenceFlights: 3,
        oreKg: 1200,
        cooldownIcS: 43200,
      },
    ];
  }

  let totalHulls = 0;
  const raiders = waves.map((w, i) => {
    totalHulls += w.hulls.length;
    return {
      id: `tacsim.raider.${slug}_${w.suffix}`,
      label: w.waveLabel,
      leader: w.leader,
      // The server takes an organization once in the table.
      organization: i === 0 ? w.organization : `${w.organization} ${i + 1}`,
      resolve_permille: w.resolvePermille,
      site: sitePortId,
      carrier: {
        unit: carrierUnit,
        name: w.carrierName,
        cell: [w.cell[0], w.cell[1]],
        heading_mdeg: w.headingMdeg,
        ramp: [w.ramp[0], w.ramp[1]],
      },
      units: w.hulls.map((h) => ({
        unit: h.unit,
        name: h.name,
        heading_mdeg: w.headingMdeg,
      })),
      director: {
        presence_flights: w.presenceFlights,
        ore_kg: w.oreKg,
        cooldown_ic_s: w.cooldownIcS,
        threat: w.hulls.length,
      },
    };
  });

  const doc: JsonValue = {
    schema: 5,
    brief: `${label} frontier raider encounter table (${arch}, ${raiders.length} escalating waves targeting ${sitePortId}) created via Content Studio Encounter Wizard.`,
    raiders,
  };

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "components",
      doc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions: [],
    summary: `Generated ${arch} frontier raider table ${label} (${repoPath}, ${raiders.length} waves, ${totalHulls} hulls).`,
  };
}

/**
 * Generate a standalone Station Cast & Lore Pool pack (`cast/<slug>.json`) with
 * 3 distinct station regulars (1 major + 2 minor), synced interface commands,
 * distinct personas/speech styles/fallbacks, and 1 subscribed multi-fact Lore Pool
 * scoring an advice score of 100% across all Cast Release Gate & Workspace Quality auditors.
 */
export function buildNewCastPackDraft(opts: {
  slug: string;
  label: string;
  archetype: CastPackArchetype;
  stationPackId?: string;
  primaryRoom?: string;
  secondaryRoom?: string;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "vesta_hub");
  const label = opts.label.trim() || "Vesta Hub";
  const arch: CastPackArchetype =
    opts.archetype === "trade_consortium" || opts.archetype === "frontier_garrison"
      ? opts.archetype
      : "station_operations";
  const stationPackId = opts.stationPackId?.trim() || "neighborhood.ceres_freeport";
  const primaryRoom = opts.primaryRoom?.trim() || "room.c04_concourse";
  const secondaryRoom = opts.secondaryRoom?.trim() || primaryRoom;

  const packId = `tacsim.cast.${slug}`;
  const repoPath = `cast/${slug}.json`;
  const loreTag = `hub_${slug}`;
  const loreEntryId = `lore.${slug}_briefing`;

  interface CastMemberSpec {
    suffix: string;
    name: string;
    tier: "major" | "minor";
    room: string;
    persona: string;
    background: string;
    speechStyle: string;
    goals: string[];
    knows: string[];
    doesNotKnow: string[];
    fallback: string[];
    interfaces: string[];
    commandRefs: string[];
  }

  let loreFacts: Array<{ tier: string; subject: string; fact: string }>;
  let members: CastMemberSpec[];

  if (arch === "trade_consortium") {
    loreFacts = [
      {
        tier: "public",
        subject: `${label} exchange ledger`,
        fact: `${label} posts verified commodity asks and bids along the main gallery every shift change.`,
      },
      {
        tier: "guarded",
        subject: `${label} credit reserve`,
        fact: `Consortium factors settle bulk ore lots in cleared credits once assay seals pass berth inspection.`,
      },
    ];
    members = [
      {
        suffix: "factor",
        name: `${label} Chief Factor`,
        tier: "major",
        room: primaryRoom,
        persona: `Seasoned commodity broker coordinating spot bids, charter ledgers, and exchange terms at ${label}.`,
        background: `Has balanced multi-port freight ledgers and consortium reserves across ${label} for years.`,
        speechStyle: "Measured, exact, and anchored in tonnage and credit spreads.",
        goals: ["Keep exchange quotes liquid and freight contracts settled cleanly."],
        knows: [`${label} spot commodity prices, consortium terms, and active trade lanes.`],
        doesNotKnow: ["Private competitor bids or off-ledger salvage deals."],
        fallback: [`Quotes for ${label} are posted live on the board; bring manifests to the counter.`],
        interfaces: ["quest", "help"],
        commandRefs: ["+quest", "+market"],
      },
      {
        suffix: "assayer",
        name: `${label} Ore Assayer`,
        tier: "minor",
        room: secondaryRoom,
        persona: `Methodical metallurgist testing belt ore purity, moisture content, and grade certificates at ${label}.`,
        background: `Runs spectrographic benches beside the cargo locks to stamp incoming alloy lots.`,
        speechStyle: "Dry, technical, and concise.",
        goals: ["Certify cargo purity accurately before settlement."],
        knows: [`${label} ore grading thresholds, smelter intakes, and sample queues.`],
        doesNotKnow: ["Long-range fleet movements outside the trade corridor."],
        fallback: ["Leave ore samples on the tray; purity stamps clear in order of arrival."],
        interfaces: ["help"],
        commandRefs: ["+market"],
      },
      {
        suffix: "clerk",
        name: `${label} Manifest Clerk`,
        tier: "minor",
        room: primaryRoom,
        persona: `Quick-minded customs and cooperative registry clerk logging incoming freight bills at ${label}.`,
        background: `Maintains cooperative member rolls and dockside bond clearances at ${label}.`,
        speechStyle: "Crisp, polite, and organized.",
        goals: ["Clear cooperative bills and berth chits without backlog."],
        knows: [`${label} cooperative enrollment rules, tariffs, and manifest filings.`],
        doesNotKnow: ["Unregistered cargo holds outside customs inspection."],
        fallback: ["Keep your manifest number handy and I can stamp your clearance right away."],
        interfaces: ["coop", "help"],
        commandRefs: ["+coop"],
      },
    ];
  } else if (arch === "frontier_garrison") {
    loreFacts = [
      {
        tier: "public",
        subject: `${label} watch standing orders`,
        fact: `${label} garrison pickets monitor approach vectors and publish corridor hazard advisories every watch.`,
      },
      {
        tier: "guarded",
        subject: `${label} escort response`,
        fact: `Armed patrol cutters deploy from ${label} whenever transponder squawks flag raider interdiction.`,
      },
    ];
    members = [
      {
        suffix: "commander",
        name: `${label} Watch Commander`,
        tier: "major",
        room: primaryRoom,
        persona: `Disciplined tactical watch officer directing perimeter pickets and convoy advisories from ${label}.`,
        background: `Has commanded frontier picket rotations and docking security at ${label} through several belt seasons.`,
        speechStyle: "Clipped, steady, and focused on bearings and threat windows.",
        goals: ["Keep approach corridors clear and coordinate escort readiness."],
        knows: [`${label} patrol schedules, raider sighting logs, and defensive readiness.`],
        doesNotKnow: ["Private merchant profit margins or civilian passenger itineraries."],
        fallback: [`Watch board at ${label} is current; report any unscheduled burns immediately.`],
        interfaces: ["quest", "help"],
        commandRefs: ["+quest", "+ship"],
      },
      {
        suffix: "warden",
        name: `${label} Patrol Warden`,
        tier: "minor",
        room: secondaryRoom,
        persona: `Alert dockside security warden inspecting hull transponders and ordnance locks at ${label}.`,
        background: `Handles lock-side safety checks and cutter turnaround briefs for ${label}.`,
        speechStyle: "Direct, vigilant, and plainspoken.",
        goals: ["Verify safe weapon locks and clean departure clearances."],
        knows: [`${label} airlock protocols, cutter refit bays, and berth safety codes.`],
        doesNotKnow: ["Encrypted high-command fleet dispatches."],
        fallback: ["Transponders stay active inside approach range; check the board for clearance slots."],
        interfaces: ["help"],
        commandRefs: ["+ship"],
      },
      {
        suffix: "liaison",
        name: `${label} Corridor Liaison`,
        tier: "minor",
        room: primaryRoom,
        persona: `Resourceful civil-defense coordinator linking merchant cooperatives with ${label} escort briefings.`,
        background: `Coordinates joint convoy registries and mutual-aid notices across ${label}.`,
        speechStyle: "Calm, practical, and reassuring.",
        goals: ["Enroll independent haulers into corridor watch advisories."],
        knows: [`${label} cooperative watch schedules, escort sign-ups, and shelter drills.`],
        doesNotKnow: ["Private syndicate drop points."],
        fallback: ["Log your hull on the cooperative watch slate before undocking into outer lanes."],
        interfaces: ["coop", "help"],
        commandRefs: ["+coop"],
      },
    ];
  } else {
    loreFacts = [
      {
        tier: "public",
        subject: `${label} berthing schedule`,
        fact: `${label} rotates freighter berths on a strict four-hour window with priority for water and fuel carriers.`,
      },
      {
        tier: "guarded",
        subject: `${label} deck maintenance`,
        fact: `Station crews inspect airlock seals and cargo gantry rails across ${label} prior to every heavy offload.`,
      },
    ];
    members = [
      {
        suffix: "dockmaster",
        name: `${label} Dockmaster`,
        tier: "major",
        room: primaryRoom,
        persona: `Calm, exacting berthing officer keeping freighter arrivals and airlock clearances orderly at ${label}.`,
        background: `Has overseen docking manifests, tug schedules, and berth traffic at ${label} for a decade.`,
        speechStyle: "Crisp, practical, and attentive to mass and clearance timings.",
        goals: ["Keep berths cycling smoothly and departure manifests accurate."],
        knows: [`${label} berth traffic, deck layout, and corridor arrival windows.`],
        doesNotKnow: ["Sealed military movement orders outside local traffic control."],
        fallback: [`Berth slate for ${label} is open on my console; state your hull and lock number.`],
        interfaces: ["quest", "help"],
        commandRefs: ["+quest", "+ship"],
      },
      {
        suffix: "dispatcher",
        name: `${label} Berth Dispatcher`,
        tier: "minor",
        room: secondaryRoom,
        persona: `Sharp-eyed cargo traffic coordinator routing freight carts and exchange deliveries around ${label}.`,
        background: `Tracks spot board movements and dock-to-exchange transfers throughout ${label}.`,
        speechStyle: "Brisk, numbers-focused, and matter-of-fact.",
        goals: ["Route cargo manifests cleanly between airlocks and trade floors."],
        knows: [`${label} cargo queues, exchange boards, and transfer delays.`],
        doesNotKnow: ["Private broker credit lines."],
        fallback: ["Check the live board for bay assignments; cargo bays clear in manifest order."],
        interfaces: ["help"],
        commandRefs: ["+market"],
      },
      {
        suffix: "quartermaster",
        name: `${label} Hull Quartermaster`,
        tier: "minor",
        room: primaryRoom,
        persona: `Dependable maintenance lead organizing spare gaskets, tool loans, and cooperative yard slots at ${label}.`,
        background: `Keeps repair lockers stocked and cooperative deck crews equipped at ${label}.`,
        speechStyle: "Grounded, steady, and plain.",
        goals: ["Keep station utilities pressurized and cooperative hulls serviced."],
        knows: [`${label} repair bay bookings, cooperative dues, and spare part inventories.`],
        doesNotKnow: ["Deep-belt exploration claims beyond registered charts."],
        fallback: ["Sign the yard log for spare seals or cooperative workshop time."],
        interfaces: ["coop", "help"],
        commandRefs: ["+coop"],
      },
    ];
  }

  const entries: Record<string, JsonValue> = {
    [loreEntryId]: {
      kind: "lore",
      def: {
        tag: loreTag,
        entries: loreFacts.map((f) => ({
          tier: f.tier,
          subject: f.subject,
          fact: f.fact,
        })),
      },
    },
  };

  for (const m of members) {
    entries[`npc.${slug}_${m.suffix}`] = {
      kind: "npc",
      def: {
        name: m.name,
        tier: m.tier,
        room_pack: stationPackId,
        room: m.room,
        tags: [loreTag],
        profile: {
          persona: m.persona,
          background: m.background,
          speech_style: m.speechStyle,
          goals: m.goals,
          knows: m.knows,
          does_not_know: m.doesNotKnow,
          fallback: m.fallback,
          interfaces: m.interfaces,
          command_refs: m.commandRefs,
        },
      },
    };
  }

  const doc: JsonValue = {
    manifest: {
      id: packId,
      version: 1,
      kind: "campaign_seed",
      digest: "0".repeat(64),
      // The server fills in the station that the cast stands in, at its live version.
      requires: [],
    },
    entries,
  };

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "npcs",
      doc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions: [],
    summary: `Generated ${arch} cast pack ${label} (${repoPath}, ${members.length} cast members, 1 lore pool).`,
  };
}

/**
 * Generate a standalone Region Biome & Locality pack (`atlas/region.<slug>.json`)
 * with valid extent geometry, surface relief metadata, canonical TacSim 2350 theme
 * prose guardrails, and 2 in-bounds localities scoring an advice score of 100% across Region
 * Biome Readiness and pre-stage workspace quality gates.
 */
export function buildNewRegionBiomeDraft(opts: {
  slug: string;
  label: string;
  archetype: RegionBiomeArchetype;
  body?: string;
  groundResolutionCm?: number;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "vesta_basin");
  const label = opts.label.trim() || "Vesta Basin";
  const arch: RegionBiomeArchetype =
    opts.archetype === "orbital_belt_cluster" || opts.archetype === "canyon_ice_shelf"
      ? opts.archetype
      : "regolith_crater_basin";
  const defaultBody =
    arch === "orbital_belt_cluster"
      ? "ceres"
      : arch === "canyon_ice_shelf"
        ? "europa"
        : "vesta";
  const body = opts.body?.trim() || defaultBody;
  const groundResolutionCm =
    opts.groundResolutionCm !== undefined && Number.isFinite(opts.groundResolutionCm)
      ? GROUND_RESOLUTIONS_CM.reduce((best, r) =>
          Math.abs(r - opts.groundResolutionCm!) < Math.abs(best - opts.groundResolutionCm!) ? r : best,
        )
      : 1000;

  const packId = `region.${slug}`;
  const repoPath = `atlas/region.${slug}.json`;

  const isOrbital = arch === "orbital_belt_cluster";
  const isIce = arch === "canyon_ice_shelf";
  const regionKind = isOrbital ? "orbital" : "surface";
  const extent: [[number, number], [number, number]] = isOrbital
    ? [
        [0, 0],
        [400, 400],
      ]
    : isIce
      ? [
          [0, 0],
          [1000, 600],
        ]
      : [
          [0, 0],
          [800, 800],
        ];
  const areaKm2 = isOrbital ? 0.16 : isIce ? 0.6 : 0.64;

  const background = isOrbital
    ? {
        surface: "rock",
        mix: [["regolith", 20], ["rubble", 15]],
        relief_cm: 90,
        relief_period_cm: 1000,
        seed: 2352,
      }
    : isIce
      ? {
          surface: "ice",
          mix: [["rock", 15], ["rubble", 10]],
          relief_cm: 240,
          relief_period_cm: 1500,
          seed: 2353,
        }
      : {
          surface: "regolith",
          mix: [["rock", 25], ["rubble", 10]],
          relief_cm: 180,
          relief_period_cm: 1200,
          seed: 2351,
        };

  const localities: Array<{
    id: string;
    name: string;
    kind: string;
    footprint: Array<[number, number]>;
  }> = isOrbital
    ? [
        {
          id: `locality.${slug}_anchor`,
          name: `${label} Orbital Anchor`,
          kind: "port",
          footprint: [
            [40, 40],
            [180, 40],
            [180, 180],
            [40, 180],
          ],
        },
        {
          id: `locality.${slug}_relay`,
          name: `${label} Comms Relay`,
          kind: "relay",
          footprint: [
            [220, 200],
            [360, 200],
            [360, 340],
            [220, 340],
          ],
        },
      ]
    : isIce
      ? [
          {
            id: `locality.${slug}_depot`,
            name: `${label} Melt Depot`,
            kind: "depot",
            footprint: [
              [100, 100],
              [380, 100],
              [380, 320],
              [100, 320],
            ],
          },
          {
            id: `locality.${slug}_outpost`,
            name: `${label} Ridge Outpost`,
            kind: "outpost",
            footprint: [
              [560, 240],
              [880, 240],
              [880, 500],
              [560, 500],
            ],
          },
        ]
      : [
          {
            id: `locality.${slug}_pad`,
            name: `${label} Landing Pad`,
            kind: "port",
            footprint: [
              [80, 80],
              [280, 80],
              [280, 260],
              [80, 260],
            ],
          },
          {
            id: `locality.${slug}_dig`,
            name: `${label} Ore Rim`,
            kind: "extraction",
            footprint: [
              [420, 380],
              [720, 380],
              [720, 680],
              [420, 680],
            ],
          },
        ];

  const entries: Record<string, JsonValue> = {
    [packId]: {
      kind: "region",
      def: {
        name: label,
        kind: regionKind,
        body,
        extent,
        datum_m: 0,
        ground_resolution_cm: groundResolutionCm,
        background,
        theme: {
          name: "TacSim 2350",
          banned: [...CANONICAL_2350_BANNED_TERMS],
          desc_length: "medium",
          pov_rules: CANONICAL_2350_POV_RULES,
        },
      },
    },
  };

  for (const loc of localities) {
    entries[loc.id] = {
      kind: "locality",
      def: {
        name: loc.name,
        kind: loc.kind,
        region: packId,
        footprint: loc.footprint,
      },
    };
  }

  const doc: JsonValue = {
    manifest: {
      id: packId,
      version: 1,
      kind: "region",
      digest: "0".repeat(64),
      requires: [],
    },
    entries,
  };

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "stations",
      doc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions: [],
    summary: `Generated ${arch} region biome ${label} (${repoPath}, ${localities.length} localities, ${areaKm2} km2).`,
  };
}

/**
 * Generate a complete, canonical-ABI, SHA-256-synced 3-file Tactical Mind Doctrine
 * triad (`minds/house/<slug>.manifest.json` + `<slug>.envelope.json` + `<slug>.rhai`)
 * across Core Class I (`skirmish_picket`, 1500 ops), Class II (`armored_vanguard`,
 * 3000 ops), and Class III (`command_overwatch`, 4500 ops) that scores an advice score of 100%
 * across Mind Suite Readiness, Triad Auditor, Fleet Matrix, and Wizard Quality Preview
 * (PR 261 / Engine #143).
 */
export function buildNewMindDoctrineDraft(opts: {
  slug: string;
  label: string;
  archetype: MindDoctrineArchetype;
  publisher?: string;
}): WizardResult {
  const slug = sanitizeSlug(opts.slug, "iron_picket");
  const label = opts.label.trim() || "Iron Picket";
  const publisher = sanitizeSlug(opts.publisher ?? "house", "house");
  const arch: MindDoctrineArchetype =
    opts.archetype === "armored_vanguard" || opts.archetype === "command_overwatch"
      ? opts.archetype
      : "skirmish_picket";

  // The studio checks a draft by its id alone, so each file's id is its repository path.
  const manifestPath = `minds/house/${slug}.manifest.json`;
  const envelopePath = `minds/house/${slug}.envelope.json`;
  const scriptPath = `minds/house/${slug}.rhai`;
  const contentId = `${publisher}.${slug}`;

  const declaredClass =
    arch === "command_overwatch" ? "III" : arch === "armored_vanguard" ? "II" : "I";
  const opsCeiling =
    arch === "command_overwatch" ? 4500 : arch === "armored_vanguard" ? 3000 : 1500;

  let scriptSource: string;
  let functions: string[];
  let memoryKeys: string[];
  let profiles: Array<{ name: string; behavior: string }>;
  let presets: Record<string, JsonValue>;
  let schema: JsonValue;

  if (arch === "command_overwatch") {
    functions = ["select_contact", "execute_fire", "think"];
    memoryKeys = ["phase", "salvos"];
    profiles = [
      { name: "Command", behavior: "Balanced long-range engagement with stealth emission control." },
      { name: "Overwatch", behavior: "Extended sensor watch and long stand-off firing discipline." },
      { name: "Reserve", behavior: "Conservative single-round defense at maximum stand-off." },
      { name: "Suppress", behavior: "High-cadence four-round salvos with active sensors." },
    ];
    scriptSource = [
      "fn select_contact(v, max_range) {",
      "    best_hostile(v, 1, 0, 0, health_permille(v), (), max_range * 100, (), ())",
      "}",
      "",
      "fn execute_fire(v, foe, max_range, stand_off, burst_cap) {",
      "    if v.lock != foe { lock(foe); }",
      "    let goal = stand_off_cell(v, foe, stand_off * 100);",
      "    if goal != () { goto(goal); }",
      "    let armed = 0;",
      "    for weapon in v.weapons {",
      "        if armed < min(burst_cap, slots()) && weapon.rounds > 0 && !would_overheat(v, weapon.id) {",
      "            arm(weapon.id, foe, v.odds_floor_permille, 15, 0, 0, max_range);",
      "            armed += 1;",
      "        }",
      "    }",
      "    this.salvos = armed;",
      "    trace(\"overwatch_fire\");",
      "}",
      "",
      "fn think(v, c) {",
      "    if v.power != \"online\" {",
      "        if v.power == \"off\" { startup(); }",
      "        return;",
      "    }",
      "    let max_range = c.get(\"engage_range_m\");",
      "    let foe = select_contact(v, max_range);",
      "    if foe != () {",
      "        emcon(!c.get(\"use_emcon\"));",
      "        this.phase = \"engage\";",
      "        this.execute_fire(v, foe, max_range, c.get(\"stand_off_m\"), c.get(\"burst_cap\"));",
      "        return;",
      "    }",
      "    emcon(false);",
      "    this.phase = \"overwatch\";",
      "    hold();",
      "}",
    ].join("\n");
    presets = {
      Command: { burst_cap: 2, engage_range_m: 1000, stand_off_m: 500, use_emcon: true },
      Overwatch: { burst_cap: 2, engage_range_m: 1400, stand_off_m: 700, use_emcon: true },
      Reserve: { burst_cap: 1, engage_range_m: 700, stand_off_m: 800, use_emcon: true },
      Suppress: { burst_cap: 4, engage_range_m: 1100, stand_off_m: 400, use_emcon: false },
    };
    schema = {
      sections: [
        {
          fields: [
            {
              id: "engage_range_m",
              label: "Engagement Range",
              widget: {
                default: 1000,
                help: "Maximum target distance to initiate lock and fire.",
                kind: "slider",
                max: 1600,
                min: 300,
                scale: 1,
                step: 50,
                unit: "m",
              },
            },
            {
              id: "stand_off_m",
              label: "Stand-Off Distance",
              widget: {
                default: 500,
                help: "Desired maneuvering distance from locked contact.",
                kind: "slider",
                max: 900,
                min: 150,
                scale: 1,
                step: 50,
                unit: "m",
              },
            },
          ],
          id: "helm",
          label: "Positioning & Range",
          station: "helm",
        },
        {
          fields: [
            {
              id: "burst_cap",
              label: "Salvo Burst Cap",
              widget: {
                default: 2,
                help: "Maximum rounds fired per thermal cycle.",
                kind: "slider",
                max: 4,
                min: 1,
                scale: 1,
                step: 1,
                unit: "rds",
              },
            },
            {
              id: "use_emcon",
              label: "Stealth Emission Control",
              widget: {
                default: true,
                help: "Suppress active emissions during engagement.",
                kind: "toggle",
              },
            },
          ],
          id: "weapons",
          label: "Fire Control & Sensors",
          station: "fire",
        },
      ],
    };
  } else if (arch === "armored_vanguard") {
    functions = ["engage_foe", "think"];
    memoryKeys = ["phase", "salvos"];
    profiles = [
      { name: "Assault", behavior: "Close-range three-round push against frontline armor." },
      { name: "Guard", behavior: "Single-round standoff defense holding ground." },
      { name: "Vanguard", behavior: "Balanced two-round maneuver drill at mid range." },
    ];
    scriptSource = [
      "fn engage_foe(v, foe, max_range, stand_off, burst_cap) {",
      "    if v.lock != foe { lock(foe); }",
      "    let goal = stand_off_cell(v, foe, stand_off * 100);",
      "    if goal != () { goto(goal); }",
      "    let armed = 0;",
      "    for weapon in v.weapons {",
      "        if armed < min(burst_cap, slots()) && weapon.rounds > 0 && !would_overheat(v, weapon.id) {",
      "            arm(weapon.id, foe, v.odds_floor_permille, 15, 0, 0, max_range);",
      "            armed += 1;",
      "        }",
      "    }",
      "    this.salvos = armed;",
      "    trace(\"vanguard_salvo\");",
      "}",
      "",
      "fn think(v, c) {",
      "    if v.power != \"online\" {",
      "        if v.power == \"off\" { startup(); }",
      "        return;",
      "    }",
      "    let max_range = c.get(\"engage_range_m\");",
      "    let foe = best_hostile(v, 1, 0, 0, health_permille(v), (), max_range * 100, (), ());",
      "    if foe != () {",
      "        this.phase = \"engage\";",
      "        this.engage_foe(v, foe, max_range, c.get(\"stand_off_m\"), c.get(\"burst_cap\"));",
      "        return;",
      "    }",
      "    this.phase = \"hold\";",
      "    hold();",
      "}",
    ].join("\n");
    presets = {
      Assault: { burst_cap: 3, engage_range_m: 900, stand_off_m: 200 },
      Guard: { burst_cap: 1, engage_range_m: 600, stand_off_m: 450 },
      Vanguard: { burst_cap: 2, engage_range_m: 750, stand_off_m: 300 },
    };
    schema = {
      sections: [
        {
          fields: [
            {
              id: "engage_range_m",
              label: "Engagement Range",
              widget: {
                default: 750,
                help: "Maximum hostile distance to initiate engagement.",
                kind: "slider",
                max: 1200,
                min: 200,
                scale: 1,
                step: 50,
                unit: "m",
              },
            },
            {
              id: "stand_off_m",
              label: "Stand-Off Distance",
              widget: {
                default: 300,
                help: "Preferred fighting separation from hostile hull.",
                kind: "slider",
                max: 700,
                min: 100,
                scale: 1,
                step: 50,
                unit: "m",
              },
            },
          ],
          id: "helm",
          label: "Positioning & Range",
          station: "helm",
        },
        {
          fields: [
            {
              id: "burst_cap",
              label: "Salvo Burst Cap",
              widget: {
                default: 2,
                help: "Maximum rounds fired per volley.",
                kind: "slider",
                max: 3,
                min: 1,
                scale: 1,
                step: 1,
                unit: "rds",
              },
            },
          ],
          id: "weapons",
          label: "Fire Control",
          station: "fire",
        },
      ],
    };
  } else {
    functions = ["pick_target", "think"];
    memoryKeys = ["phase"];
    profiles = [
      { name: "Picket", behavior: "Compact Class I perimeter watch with disciplined single-round fire." },
      { name: "Screen", behavior: "Wider screening reach with deeper stand-off margin." },
    ];
    scriptSource = [
      "fn pick_target(v, max_range) {",
      "    best_hostile(v, 1, 0, 0, health_permille(v), (), max_range * 100, (), ())",
      "}",
      "",
      "fn think(v, c) {",
      "    if v.power != \"online\" {",
      "        if v.power == \"off\" { startup(); }",
      "        return;",
      "    }",
      "    let max_range = c.get(\"engage_range_m\");",
      "    let stand_off = c.get(\"stand_off_m\");",
      "    let foe = pick_target(v, max_range);",
      "    if foe != () {",
      "        this.phase = \"engage\";",
      "        if v.lock != foe { lock(foe); }",
      "        let goal = stand_off_cell(v, foe, stand_off * 100);",
      "        if goal != () { goto(goal); }",
      "        for weapon in v.weapons {",
      "            if weapon.rounds > 0 && !would_overheat(v, weapon.id) {",
      "                arm(weapon.id, foe, v.odds_floor_permille, 15, 0, 0, max_range);",
      "                break;",
      "            }",
      "        }",
      "        trace(\"picket_fire\");",
      "        return;",
      "    }",
      "    this.phase = \"watch\";",
      "    hold();",
      "}",
    ].join("\n");
    presets = {
      Picket: { engage_range_m: 600, stand_off_m: 350 },
      Screen: { engage_range_m: 800, stand_off_m: 450 },
    };
    schema = {
      sections: [
        {
          fields: [
            {
              id: "engage_range_m",
              label: "Engagement Range",
              widget: {
                default: 600,
                help: "Maximum hostile distance to lock and engage.",
                kind: "slider",
                max: 1000,
                min: 200,
                scale: 1,
                step: 50,
                unit: "m",
              },
            },
            {
              id: "stand_off_m",
              label: "Stand-Off Distance",
              widget: {
                default: 350,
                help: "Desired maneuvering separation from locked target.",
                kind: "slider",
                max: 600,
                min: 100,
                scale: 1,
                step: 50,
                unit: "m",
              },
            },
          ],
          id: "helm",
          label: "Positioning & Range",
          station: "helm",
        },
      ],
    };
  }

  // The runtime envelope refuses an unknown or a missing field; the keys are in the server's order.
  const envelopeDoc: JsonValue = {
    declared_class: declaredClass,
    mind_abi: CANONICAL_MIND_ABI,
    presets,
    profiles: presets,
    rules: {},
    schema,
  };

  // The manifest pins the bytes of the exported file, which ends in a newline.
  scriptSource += "\n";
  const sourceBytes = new TextEncoder().encode(scriptSource).length;
  const sourceSha256 = sha256HexUtf8(scriptSource);
  const envelopeCanonicalText = JSON.stringify(envelopeDoc, null, 2) + "\n";
  const envelopeSha256 = sha256HexUtf8(envelopeCanonicalText);

  const manifestDoc: JsonValue = {
    name: label,
    content_id: contentId,
    content_version: 3,
    status: "unfiled_combat_content",
    declared_class: declaredClass,
    ops_ceiling: opsCeiling,
    mind_abi: CANONICAL_MIND_ABI,
    source_sha256: sourceSha256,
    source_bytes: sourceBytes,
    envelope_sha256: envelopeSha256,
    profiles,
    memory_keys: memoryKeys,
    functions,
    authoring_choices: `Provisional ${label} Class ${declaredClass} tactical doctrine defaults generated by Content Studio.`,
    authority: "Source, envelope, and manifest draft only; requires house review and filing prior to live distribution.",
  };

  const scriptDoc: JsonValue = {
    kind: "mind_script",
    repo_path: scriptPath,
    source: scriptSource,
  };

  return {
    primary: {
      id: manifestPath,
      repoPath: manifestPath,
      tab: "components",
      doc: manifestDoc,
      registrationSnippet: newPackRegistrationSnippet(manifestPath, manifestPath),
    },
    companions: [
      {
        id: envelopePath,
        repoPath: envelopePath,
        tab: "components",
        doc: envelopeDoc,
        registrationSnippet: newPackRegistrationSnippet(envelopePath, envelopePath),
      },
      {
        id: scriptPath,
        repoPath: scriptPath,
        tab: "components",
        doc: scriptDoc,
        registrationSnippet: newPackRegistrationSnippet(scriptPath, scriptPath),
      },
    ],
    summary: `Generated ${arch} mind doctrine triad ${label} (Class ${declaredClass}, ${opsCeiling} ops, ${profiles.length} presets, 3 files). Publish the envelope and the script before you check the manifest, which pins both.`,
  };
}

export interface WizardDraftQualityPreview {
  fileCount: number;
  auditedCount: number;
  rollup: WorkspaceQualityRollupReport;
  crossPack: WorkspaceCrossPackAuditReport;
  /** This client's own audits found no error. Only the server's Check says a pack is ready. */
  clientAuditsClean: boolean;
  summary: string;
}

/**
 * Evaluate a generated wizard draft bundle (primary + companions) against the
 * 31-domain Workspace Quality Rollup and Cross-Pack Staged Reference Auditor
 * before staging it into the workspace. The result is advice: these audits run in the client and
 * know less than the server's Check, which alone says whether a pack is ready.
 */
export function previewWizardDraftQuality(
  result: WizardResult,
  catalog?: CatalogData | null,
): WizardDraftQualityPreview {
  const previewFiles = [result.primary, ...result.companions].map((f) => ({
    id: f.id,
    repoPath: f.repoPath,
    baselineDoc: null,
    currentDoc: f.doc,
  }));
  const rollup = analyzeWorkspaceQualityRollup(previewFiles, catalog ?? null);
  const crossPack = auditWorkspaceCrossPackRefs(previewFiles, catalog ?? null);
  const clientAuditsClean = rollup.totalErrors === 0 && crossPack.brokenLinksCount === 0;
  return {
    fileCount: previewFiles.length,
    auditedCount: rollup.auditedFiles,
    rollup,
    crossPack,
    clientAuditsClean,
    summary: `Advice only, not checked by the server: Quality ${rollup.overallScore}% (${rollup.auditedFiles}/${previewFiles.length} audited, ${rollup.totalErrors} err, ${rollup.totalWarnings} warn) · Refs ${crossPack.consistencyScore}%`,
  };
}
