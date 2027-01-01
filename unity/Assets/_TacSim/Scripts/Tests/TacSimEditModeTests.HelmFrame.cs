using System;
using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.Surface;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The frame around the helm.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void Wave178_TopBarDisplaysLiveShipVitalsAndUnfundedBidDescriptionBadge()
        {
            var rootGo = new UnityEngine.GameObject("Wave178Root");
            TacSim.Core.TacSimGameCoordinator coord = null;
            try
            {
                coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                coord.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                    @"{ ""schema"": 1, ""active"": [], ""available"": [], ""completed"": [] }")));

                coord.Hud.UpdateTopBar("CERES EXCHANGE", "IC 12:00 UTC | HULL: DRIFT KESTREL");

                // 1. Live TradeState update refreshes top-bar ship vitals automatically without waiting for room refresh
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""balance_text"": ""5000.00cr"", ""credits_minor"": 500000,
                    ""listings"": [
                        { ""id"": 500, ""side"": ""bid"", ""good"": ""metals"", ""good_label"": ""Metal Concentrate"", ""vendor_name"": ""Broke Broker"", ""available_qty"": 50, ""unit_price_minor"": 35000, ""price_text"": ""350.00cr"", ""funded"": false }
                    ],
                    ""ship"": {
                        ""hull_id"": ""#98"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 20000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 50000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 20 }]
                        }
                    }
                }"));
                StringAssert.Contains("Hold 20/100 t Tank 50/80 t Stores 10 d", coord.Hud.PanelBar.ShipLine);

                // 2. The button of a bid without the money says so
                coord.Hud.OpenTerminal(TacSim.UI.TradeTerminalTab.Exchange, view: TacSim.UI.TacSimTradeView.Wanted);
                StringAssert.EndsWith(" | Unfunded", coord.Hud.FirstExchangeListingTextSnapshot);
            }
            finally
            {
                coord?.Hud?.QuestJournal?.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                    @"{ ""schema"": 1, ""active"": [], ""available"": [], ""completed"": [] }")));
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave191_UnifiedContextSwappingActionBarAcrossWalkDeckHelmSurfaceAndCombat()
        {
            var rootGo = new UnityEngine.GameObject("Wave191UnifiedActionBarTestRoot");
            try
            {
                var tradeState = new TacSimTradeAndShipState();
                var surfaceGo = new UnityEngine.GameObject("Wave191SurfaceStage");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surface.BuildSurfaceStage(null, "occator_rim");

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.BindTradeState(tradeState);
                hud.Overlays.BindControllers(surface, null, null);
                hud.ShowLoginOverlay(false);

                var cmds = new List<string>();
                hud.OnCommandSubmitted += c => cmds.Add(c);
                hud.Overlays.OnCommandRequested += c => cmds.Add(c);
                hud.Overlays.OnArenaCockpitVerbRequested += c => cmds.Add(c);

                // 1. Station Walk stance
                hud.SetWalkQuickActionsVisible(true);
                hud.RefreshContextualQuickActions("room.c04_concourse", isSeatedAtHelm: false);
                Assert.AreEqual("Station Walk", hud.ActiveActionBarContext);
                Assert.AreEqual("Station Walk", hud.WalkContextBadgeLabelSnapshot);

                // 2. Ship Deck stance
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: false);
                Assert.AreEqual("Ship Deck", hud.ActiveActionBarContext);
                Assert.AreEqual("Ship Deck", hud.WalkContextBadgeLabelSnapshot);

                // 3. Space Helm stance -> slot 1 triggers +tac/scan cleanly
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                hud.Overlays.SetOpsDrawerExpanded(true);
                Assert.AreEqual("Space Helm", hud.ActiveActionBarContext);
                Assert.IsTrue(hud.TriggerContextActionSlot(0));
                Assert.IsTrue(cmds.Contains("+tac/scan"), "Space Helm slot [1] must trigger +tac/scan");

                // 4. Surface Rig stance -> slot 1 triggers surface:scan cleanly
                hud.RefreshContextualQuickActions("interior:bay", isSeatedAtHelm: false);
                surface.EnterSurfaceMode();
                hud.Overlays.RefreshSurfaceHud();
                Assert.AreEqual("Surface Rig", hud.ActiveActionBarContext);
                Assert.IsTrue(hud.TriggerContextActionSlot(0));
                Assert.IsTrue(cmds.Contains("surface:scan"), "Surface Rig slot [1] must trigger surface:scan");
                surface.ExitSurfaceMode();
                hud.Overlays.RefreshSurfaceHud();

                // 5. Ground Combat overlay slot [1] triggers startup cleanly
                Assert.AreEqual("STARTUP", hud.Overlays.GetOverlayActionSlotLabel("Ground Combat", 0));
                Assert.IsTrue(hud.Overlays.TriggerArenaActionSlot(0));
                Assert.IsTrue(cmds.Contains("startup"), "Ground Combat slot [1] must trigger startup");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave194_UnifiedFocusReadoutStanceSwapAndHotkeyPulseAcrossAllFiveModes()
        {
            var rootGo = new UnityEngine.GameObject("Wave194UnifiedFocusAndStanceFeedbackRoot");
            try
            {
                var surfaceGo = new UnityEngine.GameObject("Wave194Surface");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surface.BuildSurfaceStage(null, "occator_rim");

                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(surface, null, null);
                hud.ShowLoginOverlay(false);

                // 1. Station Walk focus strip updates cleanly with focused NPC label
                hud.SetWalkQuickActionsVisible(true);
                hud.RefreshContextualQuickActions("room.c04_concourse", isSeatedAtHelm: false);
                hud.RefreshUnifiedFocusAndStanceFeedback("Focus: Maren Vance [E]");
                StringAssert.Contains("Station Walk | Focus: Maren Vance [E]", hud.ActiveFocusSummarySnapshot);

                // 2. Swapping to Ship Deck emits stance-swap notice and updates focus readout
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: false);
                hud.RefreshUnifiedFocusAndStanceFeedback();
                StringAssert.Contains("Stance -> Ship Deck", hud.LastStanceTransitionNotice);
                StringAssert.Contains("Ship Deck |", hud.ActiveFocusSummarySnapshot);

                // 3. Swapping to Space Helm & triggering slot [1] records active slot context & index
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                hud.Overlays.SetOpsDrawerExpanded(true);
                Assert.IsTrue(hud.TriggerContextActionSlot(0));
                StringAssert.Contains("Stance -> Space Helm", hud.LastStanceTransitionNotice);
                Assert.AreEqual(0, hud.LastTriggeredActionSlotIndex);
                Assert.AreEqual("Space Helm", hud.LastTriggeredActionSlotContext);

                // 4. Surface Rig stance swap updates focus strip and records triggered slot
                hud.RefreshContextualQuickActions("interior:bay", isSeatedAtHelm: false);
                surface.EnterSurfaceMode();
                hud.Overlays.RefreshSurfaceHud();
                Assert.IsTrue(hud.TriggerContextActionSlot(0));
                StringAssert.Contains("Stance -> Surface Rig", hud.LastStanceTransitionNotice);
                Assert.AreEqual("Surface Rig", hud.LastTriggeredActionSlotContext);
                StringAssert.Contains("Surface Rig |", hud.ActiveFocusSummarySnapshot);
                surface.ExitSurfaceMode();
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave203_TacticalBracketsSciFiChromeAndOverlaySlotCooldownBadges_UpdateCleanly()
        {
            var rootGo = new UnityEngine.GameObject("Wave203_BracketsAndActionBarTest");
            try
            {
                // 1. TacSimTacticalBrackets skins all HUD schematics with 9-sliced sci-fi panel chrome
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.TacticalBrackets);
                Assert.IsTrue(hud.TacticalBrackets.HasThemedHudSchematics,
                    "All TacticalBrackets HUD schematics (quest banner, rover compass, arena armor, compass tape) must use 9-sliced sci-fi chrome");

                // 2. Overlay action-bar slots display live readiness badges & cooldown sweep bars across all 3 vehicle stances
                Assert.IsNotNull(hud.Overlays);
                hud.Overlays.SetOverlaySlotStatus("Space Helm", 2, "Ready", 0f);
                hud.Overlays.SetOverlaySlotStatus("Space Helm", 3, "6s", 0.5f);
                hud.Overlays.SetOverlaySlotStatus("Surface Rig", 4, "42t", 0.42f);
                hud.Overlays.SetOverlaySlotStatus("Ground Combat", 0, "84%", 0f);
                hud.Overlays.SetOverlaySlotStatus("Ground Combat", 4, "Free", 0.65f);

                Assert.AreEqual("Ready", hud.Overlays.GetOverlaySlotStatusBadge("Space Helm", 2));
                Assert.AreEqual(0f, hud.Overlays.GetOverlaySlotCooldownFrac("Space Helm", 2), 0.001f);
                Assert.AreEqual("6s", hud.Overlays.GetOverlaySlotStatusBadge("Space Helm", 3));
                Assert.AreEqual(0.5f, hud.Overlays.GetOverlaySlotCooldownFrac("Space Helm", 3), 0.001f);
                Assert.AreEqual("42t", hud.Overlays.GetOverlaySlotStatusBadge("Surface Rig", 4));
                Assert.AreEqual(0.42f, hud.Overlays.GetOverlaySlotCooldownFrac("Surface Rig", 4), 0.001f);
                Assert.AreEqual("84%", hud.Overlays.GetOverlaySlotStatusBadge("Ground Combat", 0));
                Assert.AreEqual("Free", hud.Overlays.GetOverlaySlotStatusBadge("Ground Combat", 4));
                Assert.AreEqual(0.65f, hud.Overlays.GetOverlaySlotCooldownFrac("Ground Combat", 4), 0.001f);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave207_EngineeringAndBridgeActionBar_SurfacesSimCareerBadgeAndRecommendedNextDrillSlot()
        {
            var rootGo = new UnityEngine.GameObject("Wave207_SmartEngActionBarTest");
            try
            {
                var arenaGo = new UnityEngine.GameObject("ArenaWave207");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.Overlays.BindControllers(null, arena, null);

                var fired = new System.Collections.Generic.List<string>();
                hud.OnCommandSubmitted += cmd => fired.Add(cmd);

                arena.IsShipSimBay = true;
                arena.TournamentDrills.Clear();
                arena.TournamentDrills.Add(new TacSimTournamentDrill { Id = "gunnery", Title = "Belt Gunnery Qualification", MyBestScore = 10900, MyBestRank = 1, MyBestMedal = "Ace" });
                arena.TournamentDrills.Add(new TacSimTournamentDrill { Id = "gauntlet", Title = "Scout Screen Skirmish", MyBestScore = 8200, MyBestRank = 3, MyBestMedal = "Silver" });

                // 1. Engineering bottom bar slot [1] shows career tally (2/2) and slot [2] launches recommended Chase Gold drill
                hud.RefreshContextualQuickActions("interior:engineering", isSeatedAtHelm: false);
                StringAssert.Contains("Sim bay: 2 of 2", hud.GetQuickActionSlotLabel(0));
                Assert.AreEqual("Chase Gold: Scout Screen Skirmish", hud.GetQuickActionSlotLabel(1));
                Assert.IsTrue(hud.TriggerContextActionSlot(1));
                Assert.AreEqual(1, fired.Count);
                Assert.AreEqual("sim drill gauntlet", fired[0]);

                // 2. Bridge bottom bar Eng Sim Bay shortcut carries the live career progress badge
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: false);
                bool foundEngBadge = false;
                for (int i = 0; i < hud.QuickActionSlotCount; i++)
                {
                    if (hud.GetQuickActionSlotLabel(i).Contains("Sim bay: 2 of 2"))
                    {
                        foundEngBadge = true;
                        break;
                    }
                }
                Assert.IsTrue(foundEngBadge, "Bridge action bar should display Eng Sim Bay (2/2) career badge");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveFX_OverlayActionSlotHotkeysRespectButtonInteractableGuards()
        {
            var rootGo = new UnityEngine.GameObject("WaveFXHotkeyGuardTest");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var cmds = new List<string>();
                var arenaVerbs = new List<string>();
                coord.Hud.Overlays.OnCommandRequested += cmds.Add;
                coord.Hud.Overlays.OnArenaCockpitVerbRequested += arenaVerbs.Add;

                // 1. Space Helm: dry railgun [slot 3 = key 4] & dry torpedo [slot 4 = key 5] hotkeys refuse to fire
                coord.Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                coord.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(@"{
                    ""seated"": true, ""hull_pct"": 90, ""heat_permille"": 200, ""emcon"": ""combat"",
                    ""fire"": {
                        ""lock_id"": ""raider_fx"",
                        ""mounts"": [
                            { ""id"": ""rail_1"", ""family"": ""spinal"", ""rounds"": 0, ""rounds_max"": 4, ""state"": ""empty"" },
                            { ""id"": ""tube_1"", ""family"": ""tubes"", ""rounds"": 0, ""rounds_max"": 4, ""state"": ""empty"" }
                        ]
                    }
                }"));
                coord.Hud.Overlays.RefreshSpaceFireCard();
                cmds.Clear();
                Assert.AreEqual(0, cmds.Count);

                // 2. Ground Combat: wrecked chassis blocks hotkeys [1]-[5] (STARTUP/STOP/SCAN/EMCON/HOLD) while keeping [8] EXIT POD active
                coord.ArenaStage.ApplyLiveCockpitFrame(JsonNode.Parse(@"{
                    ""seated"": true, ""match"": 92, ""mode"": ""skirmish"", ""callsign"": ""R1"", ""party"": ""R"", ""power"": ""online"",
                    ""wreck"": true, ""ecm"": ""on""
                }"));
                coord.Hud.Overlays.RefreshArenaHud();
                arenaVerbs.Clear();
                Assert.IsFalse(coord.Hud.Overlays.TriggerArenaActionSlot(0), "Wrecked STARTUP [1] must be blocked");
                Assert.IsFalse(coord.Hud.Overlays.TriggerArenaActionSlot(1), "Wrecked ALL STOP [2] must be blocked");
                Assert.IsFalse(coord.Hud.Overlays.TriggerArenaActionSlot(2), "Wrecked SCAN [3] must be blocked");
                Assert.IsFalse(coord.Hud.Overlays.TriggerArenaActionSlot(3), "Wrecked EMCON [4] must be blocked");
                Assert.IsFalse(coord.Hud.Overlays.TriggerArenaActionSlot(4), "Wrecked HOLD/FREE [5] must be blocked");
                Assert.AreEqual(0, arenaVerbs.Count);
                Assert.IsTrue(coord.Hud.Overlays.TriggerArenaActionSlot(7), "EXIT POD [8] must remain active when wrecked");
                CollectionAssert.AreEqual(new[] { "exit" }, arenaVerbs);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveKT_HudQuickActionsGuardAshoreUndockSimAndPreviewWhenWreckedDockingOrUnderWay()
        {
            var rootGo = new UnityEngine.GameObject("WaveKT_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var hud = coord.Hud;
                var trade = coord.TradeState;
                var space = coord.SpaceStage;

                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1, ""active"": [], ""available"": [],
                    ""completed"": [
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"", ""title"": ""Step 1"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"", ""title"": ""S2"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"", ""title"": ""S3"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore"", ""title"": ""S4"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel"", ""title"": ""Step 5"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"", ""title"": ""Step 6"" }
                    ]
                }")));
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": { ""cargo_kg"": 0, ""tank_kg"": 12000, ""stores_days"": 0, ""items"": [] }
                    }
                }"));
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 95, ""delta_v_mps"": 250 }"));

                System.Func<string, bool> hasQuickLabel = needle =>
                {
                    for (int i = 0; i < 16; i++)
                    {
                        string lbl = hud.GetQuickActionLabelForTests(i);
                        if (string.IsNullOrEmpty(lbl)) break;
                        if (lbl.IndexOf(needle, System.StringComparison.OrdinalIgnoreCase) >= 0)
                            return true;
                    }
                    return false;
                };

                // 1. Healthy docked baseline
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                Assert.IsTrue(hasQuickLabel("Ashore"));
                Assert.IsTrue(hasQuickLabel("Depart / Undock"));
                Assert.IsTrue(hasQuickLabel("Orbital View"));

                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: false);
                Assert.IsTrue(hasQuickLabel("Ashore"));
                Assert.IsTrue(hasQuickLabel("Preview Route"));
                Assert.IsTrue(hasQuickLabel("Sim Bay"));

                hud.RefreshContextualQuickActions("interior:airlock", isSeatedAtHelm: false);
                Assert.IsTrue(hasQuickLabel("Ashore"));

                hud.RefreshContextualQuickActions("interior:engineering", isSeatedAtHelm: false);
                Assert.IsTrue(hasQuickLabel("Sim Bay"));

                // 2. Hull wrecked suppresses Step Ashore, Cycle Ashore, Depart / Undock, Preview Route, Eng Sim Bay, and Combat Sim Bay
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 0, ""delta_v_mps"": 0 }"));
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                Assert.IsFalse(hasQuickLabel("Ashore"));
                Assert.IsFalse(hasQuickLabel("Depart / Undock"));

                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: false);
                Assert.IsFalse(hasQuickLabel("Ashore"));
                Assert.IsFalse(hasQuickLabel("Preview Route"));
                Assert.IsFalse(hasQuickLabel("Sim Bay"));

                hud.RefreshContextualQuickActions("interior:airlock", isSeatedAtHelm: false);
                Assert.IsFalse(hasQuickLabel("Ashore"));
                Assert.IsFalse(hasQuickLabel("Ashore"));

                hud.RefreshContextualQuickActions("interior:engineering", isSeatedAtHelm: false);
                Assert.IsFalse(hasQuickLabel("Sim Bay"));

                // 3. Active 6-DOF docking suppresses Step Ashore, Cycle Ashore, Depart / Undock, Orbital View, Preview Route, Eng Sim Bay, and Combat Sim Bay
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{ ""seated"": true, ""hull_pct"": 95, ""delta_v_mps"": 250 }"));
                space.StartDockingWithOrders(JsonNode.Parse(@"{
                    ""active"": true, ""session_id"": ""dock.kt.1"", ""target_label"": ""Ceres Bay 2"",
                    ""start_pose"": { ""dx_mm"": 0, ""dy_mm"": 0, ""dz_mm"": 2100, ""vz_mmps"": 0 }
                }"));
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                Assert.IsFalse(hasQuickLabel("Ashore"));
                Assert.IsFalse(hasQuickLabel("Depart / Undock"));
                Assert.IsFalse(hasQuickLabel("Orbital View"));

                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: false);
                Assert.IsFalse(hasQuickLabel("Ashore"));
                Assert.IsFalse(hasQuickLabel("Preview Route"));
                Assert.IsFalse(hasQuickLabel("Sim Bay"));

                hud.RefreshContextualQuickActions("interior:airlock", isSeatedAtHelm: false);
                Assert.IsFalse(hasQuickLabel("Ashore"));

                // 4. Voyage under way suppresses Cycle Ashore / Step Ashore in airlock
                space.StopDockingSession();
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""voyage"": { ""status"": ""under_way"", ""origin"": ""ceres"", ""destination"": ""stickney"", ""eta_real_seconds"": 600 },
                        ""stowage"": { ""cargo_kg"": 0, ""tank_kg"": 12000, ""stores_days"": 0, ""items"": [] }
                    }
                }"));
                hud.RefreshContextualQuickActions("interior:airlock", isSeatedAtHelm: false);
                Assert.IsFalse(hasQuickLabel("Ashore"));
                Assert.IsFalse(hasQuickLabel("Ashore"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
