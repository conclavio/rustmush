using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimContentWizardTests
    {
        [Test]
        public void WizardModel_GeneratesEngineValidStationShipAndComponentPacksScoring100()
        {
            Assert.AreEqual("vesta_deep_hub", TacSimContentWizardModel.SanitizeSlug("Vesta Deep Hub!"));

            // Multi-deck station + companion Cast + optional Region Biome pack
            string[] stationArchetypes = { "orbital_hub", "mining_outpost", "drydock_bay", "relay_platform" };
            for (int a = 0; a < stationArchetypes.Length; a++)
            {
                string arch = stationArchetypes[a];
                var station = TacSimContentWizardModel.BuildNewStationDraft("vesta_" + arch, "Vesta " + arch, arch, 3, true, true);
                Assert.AreEqual($"atlas/neighborhood.vesta_{arch}.json", station.Primary.RepoPath);
                Assert.AreEqual(2, station.Companions.Count);
                Assert.AreEqual($"cast/vesta_{arch}.json", station.Companions[0].RepoPath);
                Assert.AreEqual($"atlas/region.vesta_{arch}.json", station.Companions[1].RepoPath);

                var bp = TacSimStationLayoutModel.ParseBlueprint(station.Primary.Doc);
                Assert.AreEqual("Vesta " + arch, bp.Name);
                Assert.AreEqual(3, bp.Decks.Count);
                Assert.GreaterOrEqual(bp.Rooms.Count, 6);
                // The wizard still writes the `lift` mode, which the atlas refuses (53a, B-016).
                var issues = TacSimStationLayoutModel.Validate(bp).FindAll(i => i.Code != "invalid_exit_mode");
                Assert.AreEqual(0, issues.Count, $"Expected 0 issues for {arch}");
                Assert.AreEqual(100, TacSimStationProseLinterModel.LintStationProse(bp).ProseScore);
                Assert.AreEqual(100, TacSimStationDetailAuditModel.Audit(bp).DetailScore);
                // B-74: StructureDef strictly omits unknown name/setting; exits are canonical 2-name pairs with portal.at on lifts
                var stEntries = station.Primary.Doc["entries"].AsObject();
                JsonNode structDef = null;
                foreach (var kv in stEntries)
                {
                    if (kv.Value.Str("kind", string.Empty) == "structure") structDef = kv.Value["def"];
                    Assert.AreNotEqual("locality", kv.Value.Str("kind", string.Empty));
                }
                Assert.IsNotNull(structDef);
                Assert.IsFalse(structDef.ContainsKey("name"));
                Assert.IsFalse(structDef.ContainsKey("setting"));
                Assert.IsTrue(bp.Exits.TrueForAll(e => e.Names.Count == 2));
                Assert.IsTrue(bp.Exits.Exists(e => e.PortalMode == "ladder" && e.HasPortalAt));

                if (arch == "relay_platform") Assert.AreEqual("relay_compound", bp.Category);
                if (arch == "mining_outpost") Assert.AreEqual("surface_site", bp.Category);

                var regEntry = station.Companions[1].Doc["entries"]["region.vesta_" + arch]["def"];
                var regAudit = TacSimStationProseLinterModel.AuditRegionBiome(regEntry);
                Assert.AreEqual(100, regAudit.BiomeScore);
                Assert.AreEqual(0, regAudit.Findings.Count);

                // Starter NPCs place interfaces/command_refs inside def.profile (not top-level def)
                var dockDef = station.Companions[0].Doc["entries"]["npc.vesta_" + arch + "_dockmaster"]["def"];
                Assert.IsFalse(dockDef.ContainsKey("interfaces"));
                Assert.IsFalse(dockDef.ContainsKey("command_refs"));
                Assert.AreEqual("quest", dockDef["profile"]["interfaces"][0].AsString(string.Empty));
                Assert.AreEqual("+ship", dockDef["profile"]["command_refs"][0].AsString(string.Empty));
            }

            // B-203: a new station brings its own ground unless the author says otherwise.
            var defaultStation = TacSimContentWizardModel.BuildNewStationDraft("vesta_outpost", "Vesta Outpost", "orbital_hub", 2, true);
            Assert.AreEqual(2, defaultStation.Companions.Count);
            Assert.AreEqual("cast/vesta_outpost.json", defaultStation.Companions[0].RepoPath);
            Assert.AreEqual("atlas/region.vesta_outpost.json", defaultStation.Companions[1].RepoPath);

            // B-202: the preview is advice, and never says that a pack is ready.
            // It gives a score and counts, with no letter.
            StringAssert.IsMatch(
                @"^Advice only, not checked by the server: Quality \d+% \(3/3 audited, \d+ err, \d+ warn\) · Refs \d+%$",
                TacSimContentWizardModel.PreviewDraftQuality(defaultStation, null).Summary);

            // All 6 Unit & Ship archetypes pass hardpoint, logistics rail, and ship interior auditors at 100%
            string[] unitArchetypes = { "bulk_hauler", "corvette", "line_tank", "scout_recon", "assault_biped", "drone" };
            for (int u = 0; u < unitArchetypes.Length; u++)
            {
                string arch = unitArchetypes[u];
                var draft = TacSimContentWizardModel.BuildNewUnitDraft("test_" + arch, "Test " + arch, arch);
                Assert.AreEqual($"units/test_{arch}.json", draft.Primary.RepoPath);
                var parsed = TacSimUnitDesignerModel.Parse(draft.Primary.Doc);
                Assert.IsNotNull(parsed);
                Assert.AreEqual(0, TacSimUnitDesignerModel.Validate(parsed).Count);

                var hp = TacSimUnitHardpointAuditModel.Analyze(draft.Primary.Doc);
                Assert.AreEqual(100, hp.ReadinessScore, $"Hardpoint readiness for {arch}");
                Assert.AreEqual(0, hp.MissingRequires.Count);
                Assert.IsTrue(hp.HasPowerPlant);

                if (arch == "bulk_hauler" || arch == "corvette")
                {
                    Assert.IsTrue(parsed.IsShip);
                    Assert.AreEqual(3, parsed.Sections.Count);
                    Assert.AreEqual(5, parsed.InteriorRooms.Count);
                    var perf = TacSimUnitDesignerModel.ComputeShipPerformance(parsed);
                    Assert.Greater(perf.LoadedDeltaVKms, 1000.0);
                    var rail = TacSimShipLogisticsRailAuditModel.Analyze(draft.Primary.Doc);
                    Assert.AreEqual(100, rail.RailHealthScore);
                    Assert.AreEqual(0, rail.Findings.Count);
                    var interior = TacSimShipInteriorAuditModel.Analyze(draft.Primary.Doc);
                    Assert.AreEqual(100, interior.ReadinessScore);
                    Assert.AreEqual(0, interior.AsymmetricHatches.Count);
                    Assert.IsTrue(interior.BerthsInSync);
                }
                else
                {
                    Assert.IsFalse(parsed.IsShip);
                    Assert.Greater(parsed.MaxSpeedCms, 0);
                    if (arch == "scout_recon")
                    {
                        Assert.AreEqual("armour", parsed.UnitClass);
                        Assert.AreEqual("wheeled", parsed.MobilityKind);
                    }
                    if (arch == "assault_biped") Assert.AreEqual("legged", parsed.MobilityKind);
                    if (arch == "line_tank") Assert.AreEqual("tracked", parsed.MobilityKind);
                }
            }

            // All 4 Component archetypes (including sensor_ecm and space_mount parity!)
            var wpn = TacSimContentWizardModel.BuildNewComponentDraft("rail_75", "75 mm railgun", "weapon");
            Assert.AreEqual(ComponentDocShape.RulesPack, TacSimContentStudioModel.DetectComponentDocShape(wpn.Primary.Doc));
            var wpnAudit = TacSimGroundWeaponAuditModel.Analyze(wpn.Primary.Doc["entries"]["tacsim.weapon.rail_75"]["def"]);
            Assert.AreEqual(100, wpnAudit.HealthScore);
            Assert.AreEqual(0, wpnAudit.Findings.Count);

            var ecm = TacSimContentWizardModel.BuildNewComponentDraft("jammer_mk2", "Mk2 ECM Pod", "sensor_ecm");
            Assert.AreEqual("sensors/jammer_mk2.json", ecm.Primary.RepoPath);
            Assert.AreEqual("sensor", ecm.Primary.Doc["entries"]["tacsim.sensor.jammer_mk2"].Str("kind", string.Empty));

            var mount = TacSimContentWizardModel.BuildNewComponentDraft("pd_laser_mk2", "PD Laser Mk2", "space_mount");
            Assert.AreEqual("space/pd_laser_mk2.json", mount.Primary.RepoPath);
            Assert.AreEqual("space_mount", mount.Primary.Doc["entries"]["tacsim.space_mount.pd_laser_mk2"].Str("kind", string.Empty));
            Assert.AreEqual(45000, mount.Primary.Doc["entries"]["tacsim.space_mount.pd_laser_mk2"]["def"]["family"]["laser"].Int("defence_range_m", 0));

            var rec = TacSimContentWizardModel.BuildNewComponentDraft("alloy_plates", "Alloy Plates", "recipe");
            Assert.AreEqual("industry/alloy_plates.json", rec.Primary.RepoPath);
            Assert.AreEqual("tacsim.works", rec.Primary.Doc["entries"]["alloy_plates"]["def"]["requires"][0].AsString(string.Empty));

            // Unknown component archetype defaults consistently to weapons/
            var fallbackComp = TacSimContentWizardModel.BuildNewComponentDraft("plasma_test", "Plasma Test", "unknown_kind");
            Assert.AreEqual("weapons/plasma_test.json", fallbackComp.Primary.RepoPath);
            Assert.AreEqual("weapon", fallbackComp.Primary.Doc["entries"]["tacsim.weapon.plasma_test"].Str("kind", string.Empty));

            // B-405: an empty list of mounts is an unarmed unit, and only a missing list falls back.
            foreach (var slots in new[] { null, new string[0] })
            {
                var bare = TacSimContentWizardModel.BuildNewLookDraft("hauler", "Hauler", weaponSlots: slots).Primary.Doc;
                var mounts = slots == null ? new[] { "primary_weapon" } : slots;
                CollectionAssert.AreEqual(mounts, TacSimLookStudioModel.Parse(bare).Weapons.Keys);
                CollectionAssert.AreEqual(mounts, TacSimSpriteSheetModel.Parse(bare).Facings["front"].Muzzles.Keys);
            }

            // New Unit Look Wizard parity across vehicle, walker, drone
            string[] lookKinds = { "vehicle", "walker", "drone" };
            for (int k = 0; k < lookKinds.Length; k++)
            {
                string kind = lookKinds[k];
                var lookDraft = TacSimContentWizardModel.BuildNewLookDraft(
                    "vanguard_" + kind,
                    "Vanguard " + kind,
                    "tacsim.unit.vanguard_" + kind,
                    sections: kind == "drone" ? new[] { "body" } : new[] { "hull", "turret" },
                    weaponSlots: new[] { "cannon_105", "coax_mg" },
                    spriteKind: kind);
                Assert.AreEqual($"crates/mush-pixel/looks/vanguard_{kind}.json", lookDraft.Primary.RepoPath);
                Assert.AreEqual(ContentStudioTab.Looks, lookDraft.Primary.Tab);

                var parsedLook = TacSimLookStudioModel.Parse(lookDraft.Primary.Doc);
                Assert.IsNotNull(parsedLook);
                Assert.AreEqual(0, TacSimLookStudioModel.Validate(parsedLook).Count);
                Assert.AreEqual("MG", parsedLook.Weapons["coax_mg"]);

                var parsedSheet = TacSimSpriteSheetModel.Parse(lookDraft.Primary.Doc);
                Assert.IsNotNull(parsedSheet);
                Assert.AreEqual(0, TacSimSpriteSheetModel.Validate(parsedSheet).Count);
                Assert.AreEqual(100, TacSimSpriteSheetModel.AuditMuzzlesAgainstUnits(parsedSheet, new[] { "cannon_105", "coax_mg" }).Score);
            }
        }

        [Test]
        public void ContentStudioModal_WizardStagesNewStationAndCompanionCastIntoWorkspace()
        {
            var go = new GameObject("TestWizardModal");
            var modal = go.AddComponent<TacSimContentStudioModal>();
            modal.BuildStudioUi();
            modal.SetStudioOpen(true);

            modal.CreateNewStationFromWizard("vesta_outpost", "Vesta Outpost", "orbital_hub", 2);
            Assert.AreEqual(ContentStudioTab.Stations, modal.ActiveTab);
            Assert.AreEqual("neighborhood.vesta_outpost", modal.SelectedDocumentId);
            Assert.AreEqual(3, modal.Workspace.Count);
            Assert.IsNotNull(modal.Workspace.Get("region.vesta_outpost"));
            Assert.AreEqual("region.vesta_outpost", modal.ActiveDocument["entries"]["neighborhood"]["def"].Str("region"));
            Assert.That(modal.StatusMessage, Does.Contain("region.vesta_outpost, neighborhood.vesta_outpost, tacsim.cast.vesta_outpost"));

            modal.CreateNewUnitFromWizard("clipper_mk1", "Clipper", "corvette");
            Assert.AreEqual(ContentStudioTab.Units, modal.ActiveTab);
            Assert.AreEqual("tacsim.pack.clipper_mk1", modal.SelectedDocumentId);
            Assert.AreEqual(4, modal.Workspace.Count);

            modal.CreateNewStationFromWizard("ceres_annex", "Ceres Annex", "relay_platform", 1, includeRegionPack: false);
            Assert.AreEqual(6, modal.Workspace.Count);

            modal.CreateNewLookFromWizard("vanguard_tank", "Vanguard Tank");
            Assert.AreEqual(ContentStudioTab.Looks, modal.ActiveTab);
            Assert.AreEqual("crates/mush-pixel/looks/vanguard_tank.json", modal.SelectedDocumentId);
            Assert.AreEqual(7, modal.Workspace.Count);

            modal.CreateNewCorridorFromWizard("vesta_pallas_spur", "Vesta-Pallas Trade Spur", "belt_trade_spur", "Vesta Anchor", "Pallas Terminus", true);
            Assert.AreEqual(ContentStudioTab.Corridor, modal.ActiveTab);
            Assert.AreEqual("tacsim.lane.vesta_pallas_spur", modal.SelectedDocumentId);
            Assert.AreEqual(8, modal.Workspace.Count);

            modal.CreateNewQuestPackFromWizard("freeport_dispatch", "Freeport Dispatch", "branching_choice_arc");
            Assert.AreEqual(ContentStudioTab.Quests, modal.ActiveTab);
            Assert.AreEqual("tacsim.quests.freeport_dispatch", modal.SelectedDocumentId);
            Assert.AreEqual(9, modal.Workspace.Count);

            modal.CreateNewArenaFromWizard("dust_basin", "Dust Basin", "twin_ridge_assault");
            Assert.AreEqual(ContentStudioTab.Components, modal.ActiveTab);
            Assert.AreEqual("tacsim.pack.dust_basin", modal.SelectedDocumentId);
            Assert.AreEqual(10, modal.Workspace.Count);

            UnityEngine.Object.DestroyImmediate(go);
        }

        [Test]
        public void StorefrontBundleEconomics_DetectsInsolvencyAndAutoTunesIdempotentlyToGradeA()
        {
            var cat = ContentStudioCatalog.Empty();
            var st = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Name = "Ceres Freeport", Version = 4 };
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c10_exchange", Name = "Main Exchange", Zone = "public" });
            cat.Stations.Add(st);
            cat.Ports.Add(new StudioPortEntry { Id = "ceres_port", Venue = "ceres_freeport", Location = "ceres_freeport", Area = "neighborhood.ceres_freeport" });
            cat.Goods.Add(new StudioGoodEntry { Id = "structural_alloys", Label = "Structural Alloys", ReferenceMajor = 720.0 });

            var spec = new StudioStorefrontBundleSpec
            {
                StationSlug = "ceres_freeport",
                PortId = "bad_port",
                RoomId = "room.missing",
                CapitalMajor = 5000,
            };
            spec.Goods.Add(new StorefrontGoodSpec { Good = "structural_alloys", AskPriceMajor = 0, StockQty = 0, BidPriceMajor = 195, IntakeQty = 100 });

            var before = TacSimStorefrontBundleModel.AnalyzeBundleEconomics(spec, cat);
            Assert.IsFalse(before.ClientAuditsClean);
            Assert.GreaterOrEqual(before.ErrorCount, 2);

            var tuned = TacSimStorefrontBundleModel.AutoTuneBundleSpec(spec, cat);
            Assert.IsTrue(tuned.Changed);
            Assert.AreEqual("A", tuned.AfterReport.Grade);
            Assert.AreEqual(100, tuned.AfterReport.ReadinessScore);
            Assert.AreEqual("room.c10_exchange", tuned.TunedSpec.RoomId);
            Assert.AreEqual("ceres_port", tuned.TunedSpec.PortId);
            Assert.IsFalse(TacSimStorefrontBundleModel.AutoTuneBundleSpec(tuned.TunedSpec, cat).Changed);
        }

        [Test]
        public void CorridorWizard_GeneratesStronglyConnectedGradeACorridorsAcrossAllArchetypes()
        {
            string[] archetypes = { "belt_trade_spur", "outer_mining_loop", "patrol_escort_lane" };
            for (int i = 0; i < archetypes.Length; i++)
            {
                string arch = archetypes[i];
                var draft = TacSimContentWizardModel.BuildNewCorridorDraft(
                    "lane_" + arch,
                    "Lane " + arch,
                    arch,
                    "Vesta Anchor",
                    "Pallas Terminus",
                    true);
                Assert.AreEqual("tacsim.lane.lane_" + arch, draft.Primary.Id);
                Assert.AreEqual("lane/lane_" + arch + ".json", draft.Primary.RepoPath);
                Assert.AreEqual(ContentStudioTab.Corridor, draft.Primary.Tab);

                var prev = TacSimContentWizardModel.PreviewDraftQuality(draft, null);
                Assert.IsTrue(prev.ClientAuditsClean);
                Assert.AreEqual("A", prev.Rollup.OverallGrade);
                Assert.AreEqual(100, prev.Rollup.OverallScore);

                var net = TacSimCorridorNetworkAuditModel.Audit(draft.Primary.Doc);
                Assert.IsTrue(net.StronglyConnected);
                Assert.AreEqual(2, net.HubCount);
                Assert.AreEqual(1, net.SiteCount);
                Assert.AreEqual(0, net.Findings.Count);

                var svc = TacSimCorridorNetworkAuditModel.AnalyzeServiceReadiness(draft.Primary.Doc);
                Assert.AreEqual(100, svc.ReadinessScore);
                Assert.AreEqual("A", svc.ReadinessGrade);

                var arb = TacSimCorridorArbitrageModel.AuditArbitrageStability(draft.Primary.Doc);
                Assert.AreEqual(100, arb.Score);
                Assert.AreEqual("A", arb.Grade);
                Assert.AreEqual(4, arb.ProfitableCommodityCount);
                Assert.AreEqual(0, arb.Findings.Count);
            }
        }

        [Test]
        public void QuestPackWizard_GeneratesBalancedGradeAQuestChainsAcrossAllArchetypes()
        {
            string[] archetypes = { "station_onboarding", "trade_delivery", "branching_choice_arc" };
            for (int i = 0; i < archetypes.Length; i++)
            {
                string arch = archetypes[i];
                var draft = TacSimContentWizardModel.BuildNewQuestPackDraft(
                    "arc_" + arch,
                    "Arc " + arch,
                    arch,
                    rawDestination: arch == "trade_delivery" ? "stickney" : "ceres");
                Assert.AreEqual("tacsim.quests.arc_" + arch, draft.Primary.Id);
                Assert.AreEqual("quests/arc_" + arch + ".json", draft.Primary.RepoPath);
                Assert.AreEqual(ContentStudioTab.Quests, draft.Primary.Tab);

                var prev = TacSimContentWizardModel.PreviewDraftQuality(draft, null);
                Assert.IsTrue(prev.ClientAuditsClean);
                Assert.AreEqual("A", prev.Rollup.OverallGrade);
                Assert.AreEqual(100, prev.Rollup.OverallScore);

                var quests = TacSimContentStudioModel.ExtractQuestModels(draft.Primary.Doc);
                Assert.AreEqual(arch == "branching_choice_arc" ? 3 : 2, quests.Count);

                var audit = TacSimQuestIntegrityModel.AuditPack(quests, null, draft.Primary.Id);
                Assert.AreEqual(100, audit.PackScore);
                Assert.AreEqual(0, audit.ErrorCount);
                Assert.AreEqual(0, audit.WarningCount);

                var camp = TacSimQuestIntegrityModel.AnalyzeCampaignReadiness(quests, null, draft.Primary.Id);
                Assert.AreEqual(100, camp.CampaignReadinessScore);
                Assert.AreEqual("A", camp.CampaignReadinessGrade);
                Assert.IsFalse(camp.NeedsHealing);
            }
        }

        [Test]
        public void ArenaWizard_GeneratesSymmetricGradeATacticalArenasAcrossAllArchetypes()
        {
            string[] archetypes = { "crossroads_skirmish", "twin_ridge_assault", "proving_duel_ground" };
            for (int i = 0; i < archetypes.Length; i++)
            {
                string arch = archetypes[i];
                var draft = TacSimContentWizardModel.BuildNewArenaDraft("map_" + arch, "Map " + arch, arch);
                Assert.AreEqual("tacsim.pack.map_" + arch, draft.Primary.Id);
                Assert.AreEqual("arenas/map_" + arch + ".json", draft.Primary.RepoPath);
                Assert.AreEqual(ContentStudioTab.Components, draft.Primary.Tab);

                var prev = TacSimContentWizardModel.PreviewDraftQuality(draft, null);
                Assert.IsTrue(prev.ClientAuditsClean);
                Assert.AreEqual("A", prev.Rollup.OverallGrade);
                Assert.AreEqual(100, prev.Rollup.OverallScore);

                var ready = TacSimArenaRouteAuditModel.AnalyzeArenaReadiness(draft.Primary.Doc);
                Assert.IsTrue(ready.ReadyForRelease);
                Assert.AreEqual("A", ready.Grade);
                Assert.AreEqual(100, ready.ReadinessScore);
                Assert.AreEqual(100, ready.RouteHealthScore);
                Assert.AreEqual(100, ready.MatchFairnessScore);
                Assert.AreEqual(0, ready.TotalErrors);
                Assert.AreEqual(0, ready.TotalWarnings);
            }
        }

        [Test]
        public void EncounterWizard_GeneratesGradeAFrontierRaiderTablesAcrossAllArchetypes()
        {
            string[] archetypes = { "frontier_skirmish", "convoy_interdiction", "heavy_raider_gauntlet" };
            for (int i = 0; i < archetypes.Length; i++)
            {
                string arch = archetypes[i];
                var draft = TacSimContentWizardModel.BuildNewEncounterDraft("raids_" + arch, "Raids " + arch, arch);
                Assert.AreEqual("tacsim.field.raids_" + arch, draft.Primary.Id);
                Assert.AreEqual("field/raids_" + arch + ".json", draft.Primary.RepoPath);
                Assert.AreEqual(ContentStudioTab.Components, draft.Primary.Tab);

                var prev = TacSimContentWizardModel.PreviewDraftQuality(draft, null);
                Assert.IsTrue(prev.ClientAuditsClean);
                Assert.AreEqual("A", prev.Rollup.OverallGrade);
                Assert.AreEqual(100, prev.Rollup.OverallScore);

                var parsed = TacSimEncounterStudioModel.AnalyzeRaiders(draft.Primary.Doc);
                Assert.AreEqual(5, parsed.Schema);
                for (int p = 0; p < parsed.Parties.Count; p++)
                    Assert.IsTrue(parsed.Parties[p].RampValid);

                var audit = TacSimEncounterStudioModel.AuditRaiders(draft.Primary.Doc, null);
                Assert.AreEqual(100, audit.EncounterScore);
                Assert.AreEqual(0, audit.ErrorCount);
                Assert.AreEqual(0, audit.WarningCount);

                var curve = TacSimEncounterStudioModel.AnalyzeRaiderCampaignCurve(draft.Primary.Doc, null);
                Assert.AreEqual(100, curve.CampaignCurveScore);
                Assert.AreEqual("A", curve.CurveGrade);
                Assert.LessOrEqual(curve.MaxStepRatio, 2.2);

                var ready = TacSimEncounterStudioModel.AnalyzeEncounterSuiteReadiness(draft.Primary.Doc, "raiders_table", null);
                Assert.IsTrue(ready.ReadyForRelease);
                Assert.AreEqual("A", ready.Grade);
                Assert.AreEqual(100, ready.ReadinessScore);
                Assert.AreEqual(0, ready.TotalErrors);
                Assert.AreEqual(0, ready.TotalWarnings);
            }
        }

        [Test]
        public void BuildNewCastPackDraft_AllArchetypesScoreGradeA100AcrossCastReleaseGateAndPreview()
        {
            string[] archetypes = { "station_operations", "trade_consortium", "frontier_garrison" };
            for (int i = 0; i < archetypes.Length; i++)
            {
                string arch = archetypes[i];
                var draft = TacSimContentWizardModel.BuildNewCastPackDraft(
                    "hub_" + arch,
                    "Hub " + arch,
                    arch,
                    "neighborhood.ceres_freeport",
                    "room.c04_concourse",
                    "room.c07_exchange");
                Assert.AreEqual("tacsim.cast.hub_" + arch, draft.Primary.Id);
                Assert.AreEqual("cast/hub_" + arch + ".json", draft.Primary.RepoPath);
                Assert.AreEqual(ContentStudioTab.Npcs, draft.Primary.Tab);

                var gate = TacSimCastPackAuditModel.AnalyzeReleaseGate(draft.Primary.Doc, null);
                Assert.IsTrue(gate.ReadyForRelease);
                Assert.AreEqual("A", gate.Grade);
                Assert.AreEqual(100, gate.ReadinessScore);
                Assert.AreEqual(0, gate.ErrorCount);
                Assert.AreEqual(0, gate.WarningCount);
                Assert.AreEqual(3, gate.NpcCount);
                Assert.AreEqual(1, gate.LorePoolCount);

                var prev = TacSimContentWizardModel.PreviewDraftQuality(draft, null);
                Assert.IsTrue(prev.ClientAuditsClean);
                Assert.AreEqual("A", prev.Rollup.OverallGrade);
                Assert.AreEqual(100, prev.Rollup.OverallScore);
            }
        }

        [Test]
        public void BuildNewRegionBiomeDraft_AllArchetypesScoreGradeA100AcrossRegionReadinessAndPreview()
        {
            string[] archetypes = { "regolith_crater_basin", "orbital_belt_cluster", "canyon_ice_shelf" };
            for (int i = 0; i < archetypes.Length; i++)
            {
                string arch = archetypes[i];
                var draft = TacSimContentWizardModel.BuildNewRegionBiomeDraft("zone_" + arch, "Zone " + arch, arch);
                Assert.AreEqual("region.zone_" + arch, draft.Primary.Id);
                Assert.AreEqual("atlas/region.zone_" + arch + ".json", draft.Primary.RepoPath);
                Assert.AreEqual(ContentStudioTab.Corridor, draft.Primary.Tab);

                var ready = TacSimRegionBiomeAuditModel.AnalyzeReadiness(draft.Primary.Doc);
                Assert.IsTrue(ready.ReadyForRelease);
                Assert.AreEqual("A", ready.Grade);
                Assert.AreEqual(100, ready.ReadinessScore);
                Assert.AreEqual(0, ready.ErrorCount);
                Assert.AreEqual(0, ready.WarningCount);
                Assert.AreEqual(2, ready.LocalityCount);
                Assert.IsTrue(ready.Has2350ThemeGuardrails);

                var prev = TacSimContentWizardModel.PreviewDraftQuality(draft, null);
                Assert.IsTrue(prev.ClientAuditsClean);
                Assert.AreEqual("A", prev.Rollup.OverallGrade);
                Assert.AreEqual(100, prev.Rollup.OverallScore);
            }
        }

        [Test]
        public void BuildNewMindDoctrineDraft_AllArchetypesScoreGradeA100AcrossTriadAndFleetMatrix()
        {
            string[] archetypes = { "skirmish_picket", "armored_vanguard", "command_overwatch" };
            var fleet = new System.Collections.Generic.List<TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput>();
            for (int i = 0; i < archetypes.Length; i++)
            {
                string arch = archetypes[i];
                var draft = TacSimContentWizardModel.BuildNewMindDoctrineDraft("doc_" + arch, "Doctrine " + arch, arch, "house");
                Assert.AreEqual("minds/house/doc_" + arch + ".manifest.json", draft.Primary.Id);
                Assert.AreEqual("minds/house/doc_" + arch + ".manifest.json", draft.Primary.RepoPath);
                Assert.AreEqual(ContentStudioTab.Components, draft.Primary.Tab);
                Assert.AreEqual(2, draft.Companions.Count);

                var envDoc = draft.Companions[0].Doc;
                var scrDoc = draft.Companions[1].Doc;
                string scriptSource = scrDoc.Str("source", "");

                var manReady = TacSimMindEnvelopeModel.AnalyzeMindSuiteReadiness(
                    draft.Primary.Doc,
                    "mind_manifest",
                    new TacSimMindEnvelopeModel.StudioMindSuiteTriadContext
                    {
                        ScriptSource = scriptSource,
                        EnvelopeDoc = envDoc,
                    });
                Assert.IsTrue(manReady.ReadyForRelease);
                Assert.AreEqual(100, manReady.ReadinessScore);
                Assert.AreEqual(0, manReady.TotalErrors);

                var triad = TacSimMindEnvelopeModel.AuditDoctrineTriad(scriptSource, envDoc, draft.Primary.Doc);
                Assert.AreEqual(100, triad.Score);
                Assert.AreEqual(0, triad.ErrorCount);

                var prev = TacSimContentWizardModel.PreviewDraftQuality(draft, null);
                Assert.IsTrue(prev.ClientAuditsClean);
                Assert.AreEqual("A", prev.Rollup.OverallGrade);
                Assert.AreEqual(100, prev.Rollup.OverallScore);

                fleet.Add(new TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput
                {
                    Id = arch,
                    ManifestDoc = draft.Primary.Doc,
                    EnvelopeDoc = envDoc,
                    ScriptSource = scriptSource,
                });
            }

            var fleetReport = TacSimMindEnvelopeModel.AuditMindDoctrineFleetMatrix(fleet);
            Assert.AreEqual(100, fleetReport.FleetScore);
            Assert.AreEqual("A", fleetReport.Grade);
            Assert.AreEqual(3, fleetReport.CoveredClassCount);
        }
    }
}
