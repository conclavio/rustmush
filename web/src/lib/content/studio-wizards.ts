// One-Click Content Creation Wizards for Stations (+ companion Cast NPCs & optional
// Region Biome pack), Ships & Combat Units, Storefront Bundles, and Components/Recipes.
// Generates engine-valid JSON ready to edit visually, pass every Content Studio auditor
// at 100%, and stage into a source-tree PR.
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
  applySpriteSheetToDoc,
  buildStarterSpriteSheet,
  syncSpriteMuzzlesToUnits,
} from "./sprite-sheet-editor";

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
  const includeRegion = opts.includeRegionPack === true;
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
            mode: "lift",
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

  if (opts.includeRegionPack === true) {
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
  if (opts.includeRegionPack === true) companionLabels.push("Region Biome pack");

  return {
    primary: {
      id: packId,
      repoPath,
      tab: "stations",
      doc: stationDoc,
      registrationSnippet: newPackRegistrationSnippet(packId, repoPath),
    },
    companions,
    summary: `Generated ${deckCount}-deck ${opts.archetype} station ${stationName} (${repoPath})${companionLabels.length > 0 ? ` + ${companionLabels.join(" + ")}` : ""}.`,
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
      role: {
        kind: "sensor",
        sensor: sensorId,
      },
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

  const cleanedSlots = (opts.weaponSlots ?? [])
    .map((s) => s.trim())
    .filter((s) => s.length > 0);
  const weaponSlots = cleanedSlots.length > 0 ? cleanedSlots : ["primary_weapon"];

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
    const primarySlot = weaponSlots[0]?.trim() || "primary_weapon";
    const starterSheet = buildStarterSpriteSheet(spriteKind, primarySlot);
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
 * Generate a complete, network-symmetric, arbitrage-balanced Solar Corridor trade lane
 * (`lane/<slug>.json`) with two capitalized commercial hubs, essential fuel/provisions,
 * 2-way profitable trade spreads, symmetric bidirectional routes, and an optional
 * 16-block mining site.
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
 * zero cycles, and balanced choice groups scoring Grade A 100% across
 * `auditQuestPack`, `analyzeQuestPackCampaignReadiness`, and pre-stage gates.
 */
export function buildNewQuestPackDraft(opts: {
  slug: string;
  label: string;
  archetype: QuestPackArchetype;
  stationPackId?: string;
  roomEntry?: string;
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
  const giverNpc = opts.giverNpc?.trim() || "npc.petrossian";
  const giverNpcPack = opts.giverNpcPack?.trim() || stationPackId;
  const destination = opts.destination?.trim() || "ceres";
  const tradeOrigin = destination.toLowerCase() === "stickney" ? "ceres" : "stickney";

  const packId = `tacsim.quests.${slug}`;
  const repoPath = `quests/${slug}.json`;
  const requiresIds =
    giverNpcPack !== stationPackId ? [stationPackId, giverNpcPack] : [stationPackId];

  const entries: Record<string, JsonValue> = {};
  let briefProse = "";
  let questCount = 2;

  if (arch === "station_onboarding") {
    const q1 = `quest.${slug}_arrival`;
    const q2 = `quest.${slug}_credentials`;
    briefProse = `${label} offers a two-step station orientation: checking the concourse notice board and confirming cooperative enrollment.`;
    entries[q1] = {
      kind: "quest",
      def: {
        npc: giverNpc,
        npc_pack: giverNpcPack,
        prerequisite: "open",
        title: `${label}: Port Orientation`,
        introduction: `Welcome aboard for ${label}. Stop by the station notice board to review posted dock schedules, then check back in at the desk.`,
        destination,
        checkpoints: [
          {
            id: "check_board",
            title: "Inspect the posted dock notice board",
            room_pack: stationPackId,
            room_entry: roomEntry,
            detail: "notice_board",
            instructions: "Visit the station concourse, inspect the posted notice board, and report back to record your orientation.",
          },
        ],
        completion: "Orientation confirmed. You now know where port advisories and berthing notices are posted.",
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
        introduction: `Check the station manifest board for ${label} before choosing either the freight contract or the survey assignment.`,
        destination,
        checkpoints: [
          {
            id: "review_brief",
            title: "Review posted operations notice",
            room_pack: stationPackId,
            room_entry: roomEntry,
            detail: "notice_board",
            instructions: "Inspect the operations notice board at the exchange and return to pick your follow-up assignment.",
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
      requires: requiresIds.map((id) => ({ id, version: 1 })),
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

export interface WizardDraftQualityPreview {
  fileCount: number;
  auditedCount: number;
  rollup: WorkspaceQualityRollupReport;
  crossPack: WorkspaceCrossPackAuditReport;
  readyToStage: boolean;
  summary: string;
}

/**
 * Evaluate a generated wizard draft bundle (primary + companions) against the
 * 31-domain Workspace Quality Rollup and Cross-Pack Staged Reference Auditor
 * before staging it into the workspace.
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
  const readyToStage = rollup.totalErrors === 0 && crossPack.brokenLinksCount === 0;
  return {
    fileCount: previewFiles.length,
    auditedCount: rollup.auditedFiles,
    rollup,
    crossPack,
    readyToStage,
    summary: `Quality ${rollup.overallGrade} ${rollup.overallScore}% (${rollup.auditedFiles}/${previewFiles.length} audited, ${rollup.totalErrors} err, ${rollup.totalWarnings} warn) · Refs ${crossPack.grade} ${crossPack.consistencyScore}%`,
  };
}
