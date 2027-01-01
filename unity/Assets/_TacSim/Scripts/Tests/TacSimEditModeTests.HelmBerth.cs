using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.Surface;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The helm on a pad and at a berth.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void OrbitalOpsBar_ShowsBetweenStepsNextGuidedDestinationAndStep6GroundChartAction()
        {
            var rootGo = new UnityEngine.GameObject("OrbitalOpsBarQuestTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSim.World.TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""ceres"" }"));

                string orbitalCmd = string.Empty;
                bool groundOpened = false;
                hud.Overlays.OnCommandRequested += c => orbitalCmd = c;
                hud.Overlays.OnOpenGroundChartRequested += () => groundOpened = true;
                hud.Overlays.SetHelmSeatedVisible(true);

                // Between Steps 6 & 7 at Ceres -> Orbital Ops Bar shows Stickney destination & 1-click +ship/plan stickney
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""completed"": [
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"", ""title"": ""S1"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"", ""title"": ""S2"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"", ""title"": ""S3"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore"", ""title"": ""S4"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel"", ""title"": ""S2"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"", ""title"": ""S3"" }
                    ],
                    ""active"": [],
                    ""available"": []
                }")));
                Assert.IsTrue(hud.Overlays.IsOrbitalQuestStripVisible);
                StringAssert.Contains("STICKNEY YARDS", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("PLAN: STICKNEY", hud.Overlays.OrbitalQuestButtonLabel);
                Assert.IsTrue(hud.Overlays.TriggerOrbitalQuestActionForTests());
                Assert.AreEqual("+ship/plan stickney", orbitalCmd);

                // Step 3 surface mining -> Orbital Ops Bar names the landing site
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""checkpoints"": [
                            { ""id"": ""scan_landing_site"", ""title"": ""Surface scan"", ""instructions"": ""+tv/1 scan go"", ""checked"": false, ""live_ready"": false },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""instructions"": ""+tv/1 mine go"", ""checked"": false, ""live_ready"": false }
                        ]
                    }],
                    ""available"": [],
                    ""completed"": []
                }")));
                Assert.IsTrue(hud.Overlays.IsOrbitalQuestStripVisible);
                StringAssert.Contains("FREEPORT COMMONS", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("PLAN: COMMONS", hud.Overlays.OrbitalQuestButtonLabel);
                Assert.IsTrue(hud.Overlays.TriggerOrbitalQuestActionForTests());
                Assert.AreEqual("+ship/plan commons", orbitalCmd);

                // On her way there is nowhere to sail, so it opens the ground chart.
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""ship"": { ""hull_id"": ""#99"", ""docked"": false, ""berth_state"": ""under_way"",
                    ""voyage"": { ""status"": ""under_way"", ""destination"": ""Freeport Commons"", ""eta_real_seconds"": 60 } } }"));
                hud.QuestJournal.ApplyQuestsPanel(hud.QuestJournal.LatestPanel);
                StringAssert.Contains("carbon_ore", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("GROUND [G]: CARBON", hud.Overlays.OrbitalQuestButtonLabel);
                Assert.IsTrue(hud.Overlays.TriggerOrbitalQuestActionForTests());
                Assert.IsTrue(groundOpened);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void SurfaceAndOrbitalOverlays_ShowLiveOreHoldAndStep6PostMineReturnPort()
        {
            var rootGo = new UnityEngine.GameObject("SurfaceOreHoldAndReturnTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();

                var surfGo = new UnityEngine.GameObject("SurfaceCtrlForOreTest");
                surfGo.transform.SetParent(rootGo.transform, false);
                var surface = surfGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surface.EnterSurfaceMode();
                hud.Overlays.BindControllers(surface, null, null);

                var tradeState = new TacSimTradeAndShipState();
                tradeState.CargoLots.Add(new TacSim.World.HoldCargoLot
                {
                    GoodId = "tacsim:carbon_ore",
                    Label = "Carbon Ore",
                    Quantity = 2
                });
                hud.BindTradeState(tradeState);

                // Step 3 mining done -> turn-in at Ceres Exchange (room.c07_exchange) with no explicit +ship/plan port in text
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""next_step"": ""Recover rig and report back to Rosalind at Ceres Exchange"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""checkpoints"": [
                            { ""id"": ""scan"", ""title"": ""Scan site"", ""instructions"": ""+tv/1 scan go"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""sound"", ""title"": ""Sound pocket"", ""instructions"": ""+tv/1 sound go"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""mine"", ""title"": ""Mine 1t carbon_ore"", ""instructions"": ""+tv/1 mine go"", ""checked"": true, ""live_ready"": true }
                        ]
                    }],
                    ""available"": [],
                    ""completed"": []
                }")));

                string readings = hud.Overlays.SurfaceReadingsTextForTests;
                StringAssert.Contains("[Step 4/8]", readings);
                StringAssert.Contains("Hold: 2t carbon ore", readings);
                Assert.IsTrue(hud.Overlays.IsSurfaceReturnPortButtonVisible, "Post-mine Step 3 must show RETURN: CERES button");
                Assert.AreEqual("RETURN: CERES", hud.Overlays.SurfaceReturnPortButtonLabel);

                string emitted = null;
                hud.Overlays.OnCommandRequested += cmd => emitted = cmd;
                Assert.IsTrue(hud.Overlays.TriggerSurfaceReturnPortForTests());
                Assert.AreEqual("+ship/plan ceres", emitted);

                // Orbital quest strip also transitions to Return: CERES FREEPORT [Step 4/8] once mine_done is true
                Assert.IsTrue(hud.Overlays.IsOrbitalQuestStripVisible);
                StringAssert.Contains("CERES FREEPORT", hud.Overlays.OrbitalQuestBannerSnapshot);
                StringAssert.Contains("[Step 4/8]", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("PLAN: CERES", hud.Overlays.OrbitalQuestButtonLabel);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void OrbitalQuestStrip_ShowsPreflightArrivedAndStep6RigRecoveryGuard()
        {
            var rootGo = new UnityEngine.GameObject("OrbitalQuestStripPreflightTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);
                string sentCmd = null;
                hud.Overlays.OnCommandRequested += c => sentCmd = c;

                // 1. Step 6 with 0t metals at Ceres -> [CHECK HOLD]; 5t metals -> [READY TO LEAVE]
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":""ceres"",""aboard_docked_port"":""ceres"",""listings"":[],""ship"":{""hull_id"":""#99"",""stowage"":{""cargo_kg"":0,""tank_kg"":10000,""stores_days"":12,""items"":[]}}}"));
                hud.QuestJournal.ObserveRigStatus(RigOut);
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"",
                        ""title"": ""Metals Down the Corridor"",
                        ""next_room_entry"": ""room.p07_receiving"",
                        ""checkpoints"": [{
                            ""id"": ""deliver_metals"",
                            ""title"": ""Buy 5t metals and deliver to Stickney Yards"",
                            ""instructions"": ""+ship/plan stickney and sell 5t metals."",
                            ""checked"": false,
                            ""live_ready"": false
                        }]
                    }],
                    ""available"": [],
                    ""completed"": []
                }")));
                Assert.IsTrue(hud.Overlays.IsOrbitalQuestStripVisible);
                StringAssert.Contains("[CARGO MISSING]", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("STEP ASHORE", hud.Overlays.OrbitalQuestButtonLabel);

                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":""ceres"",""aboard_docked_port"":""ceres"",""listings"":[],""ship"":{""hull_id"":""#99"",""stowage"":{""cargo_kg"":5000,""tank_kg"":10000,""stores_days"":12,""items"":[{""good"":""tacsim:metals"",""label"":""Metals"",""qty"":5}]}}}"));
                StringAssert.Contains("[READY TO LEAVE]", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("PLAN: STICKNEY", hud.Overlays.OrbitalQuestButtonLabel);
                Assert.IsTrue(hud.Overlays.TriggerOrbitalQuestActionForTests());
                Assert.AreEqual("+ship/plan stickney", sentCmd);

                // 2. Arrived & docked at Stickney Yards -> [QUEST ARRIVED] + LEAVE SHIP (+ship/leave)
                sentCmd = null;
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":""stickney"",""aboard_docked_port"":""stickney"",""listings"":[],""ship"":{""hull_id"":""#99"",""stowage"":{""cargo_kg"":5000,""tank_kg"":10000,""stores_days"":12,""items"":[{""good"":""tacsim:metals"",""label"":""Metals"",""qty"":5}]}}}"));
                StringAssert.Contains("[QUEST ARRIVED] At STICKNEY YARDS", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("LEAVE SHIP", hud.Overlays.OrbitalQuestButtonLabel);
                Assert.IsTrue(hud.Overlays.TriggerOrbitalQuestActionForTests());
                Assert.AreEqual("+ship/leave", sentCmd);

                // 3. Step 3 post-mine with 0t ore -> [RECOVER RIG FIRST] (+tv/1 recover go); 1t carbon_ore -> [ORE HOLD READY] (+ship/plan ceres)
                sentCmd = null;
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":""commons"",""aboard_docked_port"":"""",""listings"":[],""ship"":{""hull_id"":""#99"",""stowage"":{""cargo_kg"":0,""tank_kg"":10000,""stores_days"":12,""items"":[]}}}"));
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""checkpoints"": [
                            { ""id"": ""scan_landing_site"", ""title"": ""Scan"", ""instructions"": ""+tv/1 scan go"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""sound_mineral_pocket"", ""title"": ""Sound"", ""instructions"": ""+tv/1 sound go"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""instructions"": ""+tv/1 mine go"", ""checked"": true, ""live_ready"": true }
                        ]
                    }],
                    ""available"": [],
                    ""completed"": []
                }")));
                StringAssert.Contains("[RECOVER RIG FIRST]", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("RECOVER RIG", hud.Overlays.OrbitalQuestButtonLabel);
                Assert.Greater(hud.Overlays.OrbitalQuestAccentColorSnapshot.r, 0.90f, "Recover Rig orbital strip accent should be coral/crimson");
                Assert.Less(hud.Overlays.OrbitalQuestAccentColorSnapshot.g, 0.60f, "Recover Rig orbital strip accent should not be gold/green");
                Assert.Greater(hud.Overlays.OrbitalQuestButtonColorSnapshot.r, 0.60f, "Recover Rig orbital button should be crimson");
                Assert.IsTrue(hud.Overlays.TriggerOrbitalQuestActionForTests());
                Assert.AreEqual("+tv/1 recover go", sentCmd);

                sentCmd = null;
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":""commons"",""aboard_docked_port"":"""",""listings"":[],""ship"":{""hull_id"":""#99"",""stowage"":{""cargo_kg"":1000,""tank_kg"":10000,""stores_days"":12,""items"":[{""good"":""tacsim:carbon_ore"",""label"":""Carbon Ore"",""qty"":1}]}}}"));
                StringAssert.Contains("[ORE HOLD READY] Return: CERES FREEPORT", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("PLAN: CERES", hud.Overlays.OrbitalQuestButtonLabel);
                Assert.Greater(hud.Overlays.OrbitalQuestAccentColorSnapshot.g, 0.80f, "Ore Hold Ready orbital strip accent should be emerald");
                Assert.Greater(hud.Overlays.OrbitalQuestButtonColorSnapshot.g, 0.45f, "Ore Hold Ready orbital button should be emerald");
                Assert.IsTrue(hud.Overlays.TriggerOrbitalQuestActionForTests());
                Assert.AreEqual("+ship/plan ceres", sentCmd);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void AboardShipOriginRestock_RoutesToAirlockAndShowsOrbitalHudRestockHint()
        {
            var rootGo = new UnityEngine.GameObject("AboardOriginRestockRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);
                var sent = new List<string>();
                hud.Overlays.OnCommandRequested += cmd => sent.Add(cmd);

                // 1. Aboard ship docked at Ceres (ActiveVenue empty) with Step 4 ore stowed & 0d stores
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 1000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 0, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 1 }]
                        }
                    }
                }"));
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore"",
                        ""title"": ""Deliver Your Mined Ore to Market"",
                        ""next_room_entry"": ""room.p11_service"",
                        ""checkpoints"": [{
                            ""id"": ""sell_carbon_ore"",
                            ""title"": ""Sell 1t carbon_ore at Stickney Yards"",
                            ""instructions"": ""Stock provisions and propellant, check +ship/plan stickney, and +market/sell carbon_ore."",
                            ""room_entry"": ""room.p11_service"",
                            ""checked"": false, ""live_ready"": false
                        }]
                    }],
                    ""available"": [], ""completed"": []
                }")));

                // Docked at Ceres -> airlock; settled pad or unrelated Deimos port -> bridge
                Assert.IsTrue(hud.QuestJournal.TryGetActiveShipTargetCompartment("ceres", out string ceresComp, settledPad: false));
                Assert.AreEqual("airlock", ceresComp);
                Assert.IsTrue(hud.QuestJournal.TryGetActiveShipTargetCompartment("ceres", out string padComp, settledPad: true));
                Assert.AreEqual("bridge", padComp);
                Assert.IsTrue(hud.QuestJournal.TryGetActiveShipTargetCompartment("deimos", out string deimosComp, settledPad: false));
                Assert.AreEqual("bridge", deimosComp);

                // Orbital Quest Strip shows [CHECK HOLD] + Co-op Chandlery + STEP ASHORE (+ship/leave)
                Assert.IsTrue(hud.Overlays.IsOrbitalQuestStripVisible);
                StringAssert.Contains("[PROVISIONS SHORT]", hud.Overlays.OrbitalQuestBannerSnapshot);
                StringAssert.Contains("Restock provisions at Co-op Chandlery (+ship/leave)", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("STEP ASHORE", hud.Overlays.OrbitalQuestButtonLabel);
                Assert.IsTrue(hud.Overlays.TriggerOrbitalQuestActionForTests());
                Assert.AreEqual("+ship/leave", sent[sent.Count - 1]);

                // 2. Dry propellant (stores stocked) -> airlock & Exchange Hall
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 1000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 0, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 1 }]
                        }
                    }
                }"));
                Assert.IsTrue(hud.QuestJournal.TryGetActiveShipTargetCompartment("ceres", out string fuelComp, settledPad: false));
                Assert.AreEqual("airlock", fuelComp);
                StringAssert.Contains("Restock propellant at Exchange Hall (+ship/leave)", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("STEP ASHORE", hud.Overlays.OrbitalQuestButtonLabel);

                // 3. Provisions & propellant both stocked -> flips cleanly to bridge & PLAN: STICKNEY (+ship/plan stickney)
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 1000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 1 }]
                        }
                    }
                }"));
                Assert.IsTrue(hud.QuestJournal.TryGetActiveShipTargetCompartment("ceres", out string readyComp, settledPad: false));
                Assert.AreEqual("bridge", readyComp);
                StringAssert.Contains("[READY TO LEAVE]", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("PLAN: STICKNEY", hud.Overlays.OrbitalQuestButtonLabel);
                Assert.IsTrue(hud.Overlays.TriggerOrbitalQuestActionForTests());
                Assert.AreEqual("+ship/plan stickney", sent[sent.Count - 1]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Step6PreExpeditionRestock_GuidesStationExchangeGroundChartAirlockAndOrbitalHud()
        {
            var rootGo = new UnityEngine.GameObject("Step6PreExpeditionRestockRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud(); PassageFeed.Need("commons", 1, 10);
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);
                var sent = new List<string>();
                hud.GroundChart.OnCommandRequested += cmd => sent.Add(cmd);
                hud.Overlays.OnCommandRequested += cmd => sent.Add(cmd);

                // 1. Ashore at Ceres right after Step 2 refit (0d stores, 12t propellant)
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""listings"": [
                        { ""id"": 201, ""side"": ""ask"", ""good"": ""tacsim:metals"", ""item"": ""Metals"", ""vendor"": ""Freeport"", ""qty"": 20, ""unit_price_minor"": 2000, ""unit_price"": ""20 cr"", ""funded"": true },
                        { ""id"": 202, ""side"": ""ask"", ""good"": ""tacsim:provisions"", ""item"": ""Voyage Provisions"", ""vendor"": ""Co-op Chandlery"", ""qty"": 40, ""unit_price_minor"": 1000, ""unit_price"": ""10 cr"", ""funded"": true }
                    ],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 0, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""checkpoints"": [
                            { ""id"": ""scan_landing_site"", ""title"": ""Complete a surface scan at a Ceres landing site"", ""instructions"": ""Run +tv/1 scan go."", ""room_entry"": ""room.c07_exchange"", ""checked"": false, ""live_ready"": false },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""instructions"": ""Run +tv/1 mine go."", ""room_entry"": ""room.c07_exchange"", ""checked"": false, ""live_ready"": false }
                        ]
                    }],
                    ""available"": [], ""completed"": []
                }")));
                var active = hud.QuestJournal.GetTrackedActiveQuest();

                // Defers boarding, routes to Co-op Chandlery, suggests Stock Provisions (+market/list)
                Assert.IsFalse(hud.QuestJournal.NeedsSurfaceExpeditionBoarding());
                Assert.IsTrue(hud.QuestJournal.TryGetStowageObjectiveRoom(active, out string restockRoom));
                Assert.AreEqual("room.c08_chandlery", restockRoom);
                Assert.IsTrue(hud.QuestJournal.TryGetStowageAwareSuggestedCommand(active, out string sugLbl, out string sugCmd));
                Assert.AreEqual("Stock Provisions (+market/list)", sugLbl);
                Assert.AreEqual("+market/list", sugCmd);

                // Exchange modal shows [RESTOCK] banner, sorts Provisions ask first, ApplyQuestTradeQuantity sets 10
                hud.OpenTradeAndSailingModal("PORT EXCHANGE", openSailingTab: false);
                hud.RefreshTradeTerminal();
                Assert.IsTrue(hud.IsExchangeQuestBannerVisible);
                StringAssert.Contains("buy 10 crew-days of voyage provisions before the flight · 0 of 10 crew-days aboard", hud.ExchangeQuestBannerText);
                Assert.AreEqual(202UL, hud.FirstExchangeListingIdSnapshot);
                StringAssert.Contains("for the quest: 10 crew-days to buy for the flight", hud.FirstExchangeListingTextSnapshot);
                Assert.IsTrue(hud.ApplyQuestTradeQuantity());
                Assert.AreEqual(10, tradeState.SelectedTradeQuantity);

                // Ground Chart shows [CHECK HOLD] + RESTOCK PROVISIONS (+market/list)
                Assert.IsTrue(hud.GroundChart.HasQuestMiningBanner);
                StringAssert.Contains("[CHECK HOLD]", hud.GroundChart.QuestMiningBannerText);
                StringAssert.Contains("Restock provisions at Co-op Chandlery (+market/list)", hud.GroundChart.QuestMiningBannerText);
                Assert.AreEqual("RESTOCK PROVISIONS", hud.GroundChart.QuestBannerButtonLabelSnapshot);
                Assert.IsTrue(hud.GroundChart.TriggerQuestBannerAction());
                Assert.AreEqual("+market/list", sent[sent.Count - 1]);

                // 2. Aboard Dray-P docked at Ceres with 0d provisions -> Airlock, Ground Chart & Orbital HUD flip to STEP ASHORE (+ship/leave)
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 0, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                Assert.IsTrue(hud.QuestJournal.TryGetActiveShipTargetCompartment("ceres", out string airlockComp, settledPad: false));
                Assert.AreEqual("airlock", airlockComp);
                Assert.IsTrue(hud.QuestJournal.TryGetActiveShipTargetCompartment("ceres", out string padComp, settledPad: true));
                Assert.AreEqual("bay", padComp);
                Assert.AreEqual("STEP ASHORE", hud.GroundChart.QuestBannerButtonLabelSnapshot);
                Assert.IsTrue(hud.GroundChart.TriggerQuestBannerAction());
                Assert.AreEqual("+ship/leave", sent[sent.Count - 1]);
                StringAssert.Contains("[PROVISIONS SHORT]", hud.Overlays.OrbitalQuestBannerSnapshot);
                StringAssert.Contains("Restock provisions at Co-op Chandlery (+ship/leave)", hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("STEP ASHORE", hud.Overlays.OrbitalQuestButtonLabel);

                // 3. Provisions stocked -> flips cleanly back to Berth Gallery boarding, Bridge, [READY TO LEAVE] & CARBON WASH
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                Assert.IsTrue(hud.QuestJournal.NeedsSurfaceExpeditionBoarding());
                Assert.IsTrue(hud.QuestJournal.TryGetActiveShipTargetCompartment("ceres", out string bridgeComp, settledPad: false));
                Assert.AreEqual("bridge", bridgeComp);
                StringAssert.Contains("[READY TO LEAVE]", hud.GroundChart.QuestMiningBannerText);
                Assert.AreEqual("CARBON WASH", hud.GroundChart.QuestBannerButtonLabelSnapshot);
                Assert.AreEqual("PLAN: COMMONS", hud.Overlays.OrbitalQuestButtonLabel);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Step6PreExpeditionPreflightSummary_SurfacesOnTrackerSheetJournalPaletteAndOps()
        {
            var rootGo = new UnityEngine.GameObject("Step6PreflightSummaryAllPanelsRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);

                // 1. Ashore at Ceres with Step 3 pre-mine & 0d stores -> Restock provisions at Co-op Chandlery
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 0, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""checkpoints"": [{
                            ""id"": ""scan_landing_site"",
                            ""title"": ""Complete a surface scan at a Ceres landing site"",
                            ""instructions"": ""Run +tv/1 scan go."",
                            ""room_entry"": ""room.c07_exchange"",
                            ""checked"": false, ""live_ready"": false
                        }]
                    }],
                    ""available"": [], ""completed"": []
                }")));
                var active = hud.QuestJournal.GetTrackedActiveQuest();
                Assert.IsTrue(hud.QuestJournal.TryGetQuestPreflightReadinessSummary(active, out string drySummary, out bool dryReady));
                Assert.IsFalse(dryReady);
                StringAssert.Contains("[PROVISIONS SHORT]", drySummary);
                StringAssert.Contains("→ Freeport Commons", drySummary);
                StringAssert.Contains("Restock provisions at Co-op Chandlery", drySummary);

                hud.CharacterSheet.SetOpen(true);
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("Restock provisions at Co-op Chandlery", hud.CharacterSheet.PilotSummarySnapshot);

                // 2. Aboard ship docked at Ceres -> Step ashore (+ship/leave) → Co-op Chandlery
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 0, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                Assert.IsTrue(hud.QuestJournal.TryGetQuestPreflightReadinessSummary(active, out string aboardSummary, out bool aboardReady));
                Assert.IsFalse(aboardReady);
                StringAssert.Contains("Step ashore (+ship/leave) → Co-op Chandlery", aboardSummary);

                // 3. Settled on surface site (commons) -> suppresses pre-mine preflight warning
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""commons"", ""aboard_docked_port"": """", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 0, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                Assert.IsFalse(hud.QuestJournal.TryGetQuestPreflightReadinessSummary(active, out _, out _));

                // 4. Stocked at Ceres -> [READY TO LEAVE] → Freeport Commons
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""aboard_docked_port"": """", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                Assert.IsTrue(hud.QuestJournal.TryGetQuestPreflightReadinessSummary(active, out string okSummary, out bool okReady));
                Assert.IsTrue(okReady);
                StringAssert.Contains("[READY TO LEAVE] Fuel 12/1 t · Provisions 10/1 d → Freeport Commons", okSummary);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void DockedShipCompartmentQuickActions_GuardOriginRestockAndPreLandingSurfaceLaunch()
        {
            var rootGo = new UnityEngine.GameObject("DockedShipQuickActionGuardRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);
                var emitted = new System.Collections.Generic.List<string>();
                hud.OnCommandSubmitted += c => emitted.Add(c);

                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""checkpoints"": [{
                            ""id"": ""scan_landing_site"",
                            ""title"": ""Complete a surface scan at a Ceres landing site"",
                            ""instructions"": ""Run +tv/1 scan go."",
                            ""room_entry"": ""room.c07_exchange"",
                            ""checked"": false, ""live_ready"": false
                        }, {
                            ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""instructions"": ""Run +tv/1 mine go."", ""room_entry"": ""room.c07_exchange"",
                            ""checked"": false, ""live_ready"": false
                        }]
                    }],
                    ""available"": [], ""completed"": []
                }")));

                // 1. Docked at Ceres Freeport with 0d provisions -> bay, hold, bridge, airlock, and seated helm all surface [!] Step Ashore (Restock)
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 0, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                foreach (string comp in new[] { "interior:bay", "interior:hold", "interior:bridge", "interior:airlock" })
                {
                    hud.RefreshContextualQuickActions(comp, isSeatedAtHelm: false);
                    Assert.AreEqual("[!] Ashore: restock", hud.GetQuickActionLabelForTests(0), $"Expected Step Ashore lead in {comp}");
                }
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                Assert.AreEqual("[!] Ashore: restock", hud.GetQuickActionLabelForTests(1));

                // 2. Provisions stocked while still docked at Ceres -> bay flips reactively to [Q] Plan: Freeport Commons, hold to [Q] Sailing Plan
                hud.RefreshContextualQuickActions("interior:bay", isSeatedAtHelm: false);
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                hud.RefreshTradeTerminal();
                Assert.AreEqual("[Q] Plan: Freeport Commons", hud.GetQuickActionLabelForTests(0));
                tradeState.SelectedDestinationPort = "commons";
                tradeState.Passages.Arrive = "+8h";
                Assert.IsTrue(hud.TriggerQuickActionSlot(0));
                Assert.AreEqual("+ship/plan commons arrive=+8h", emitted[emitted.Count - 1]);
                tradeState.Passages.Arrive = null;
                hud.RefreshContextualQuickActions("interior:hold", isSeatedAtHelm: false);
                Assert.AreEqual("[Q] Sailing plan", hud.GetQuickActionLabelForTests(0));

                // 3. Settled on surface pad (aboard_docked_port cleared, venue commons) -> the bay has the next act of the rig
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""commons"", ""aboard_docked_port"": """", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 10000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 8, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                tradeState.StandAboard("#99", docked: true, settledPad: true, port: "commons_port");
                tradeState.Rigs.ReadRoom(new[] { (1, "bay") });
                hud.RefreshContextualQuickActions("interior:bay", isSeatedAtHelm: false);
                Assert.AreEqual("[Q] Launch and scan", hud.GetQuickActionLabelForTests(0));
                hud.RefreshContextualQuickActions("interior:hold", isSeatedAtHelm: false);
                bool foundQBay = false;
                for (int i = 0; i < hud.QuickActionSlotCount; i++)
                {
                    if (hud.GetQuickActionLabelForTests(i) == "Vehicle bay")
                        foundQBay = true;
                }
                Assert.IsTrue(foundQBay, "Expected Vehicle Bay once settled on surface pad");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void DockedShipCompartmentQuickActions_GuardStep5RefitOriginBuyAndArrival()
        {
            var rootGo = new UnityEngine.GameObject("DockedStepAshoreGuardsRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);
                var sent = new List<string>();
                hud.OnCommandSubmitted += cmd => sent.Add(cmd);

                // 1. Step 2 refit aboard docked Bridge at Ceres with 2t cargo -> [!] Step Ashore (Clear Hold)
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 2000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:metals"", ""label"": ""Metals"", ""qty"": 2 }]
                        }
                    }
                }"));
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"",
                        ""title"": ""Refit to a Dray-P Prospector"",
                        ""next_room_entry"": ""room.c05_registry"",
                        ""checkpoints"": [{
                            ""id"": ""refit_dray_prospector"",
                            ""title"": ""Refit hull to Dray-P Prospector"",
                            ""instructions"": ""Run +coop/refit prospector at Ceres Registry."",
                            ""room_entry"": ""room.c05_registry"",
                            ""checked"": false, ""live_ready"": false
                        }]
                    }],
                    ""available"": [], ""completed"": []
                }")));

                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: false);
                Assert.AreEqual("[!] Ashore: clear hold", hud.GetQuickActionLabelForTests(0));
                Assert.IsTrue(hud.TriggerQuickActionSlot(0));
                Assert.AreEqual("+ship/leave", sent[sent.Count - 1]);

                // 2. Empty cargo (10d provisions stay) -> RefreshTradeTerminal flips live to [Q] Step Ashore (Refit Dray-P)
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                hud.RefreshTradeTerminal();
                Assert.AreEqual("[Q] Ashore: refit", hud.GetQuickActionLabelForTests(0));

                // 3. Step 6 origin cargo procurement docked at Ceres with 0t metals -> [!] Step Ashore (Buy Cargo)
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"",
                        ""title"": ""Deliver Metals to Stickney Yards"",
                        ""next_room_entry"": ""room.p07_receiving"",
                        ""checkpoints"": [{
                            ""id"": ""buy_metals"",
                            ""title"": ""Buy 5t metals at Ceres Exchange and sell at Stickney Yards"",
                            ""instructions"": ""Use +market/buy metals and +ship/plan stickney."",
                            ""room_entry"": ""room.p07_receiving"",
                            ""checked"": false, ""live_ready"": false
                        }]
                    }],
                    ""available"": [], ""completed"": []
                }")));
                hud.RefreshContextualQuickActions("interior:hold", isSeatedAtHelm: false);
                Assert.AreEqual("[!] Ashore: buy cargo", hud.GetQuickActionLabelForTests(0));

                // 4. Arrived docked at Stickney Yards with 5t metals -> [Q] Step Ashore (+ship/leave) across airlock and seated helm
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""stickney"", ""aboard_docked_port"": ""stickney"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 5000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:metals"", ""label"": ""Metals"", ""qty"": 5 }]
                        }
                    }
                }"));
                hud.RefreshContextualQuickActions("interior:airlock", isSeatedAtHelm: false);
                Assert.AreEqual("[Q] Step ashore", hud.GetQuickActionLabelForTests(0));
                hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                Assert.AreEqual("[Q] Step ashore", hud.GetQuickActionLabelForTests(1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void OrbitalQuestStrip_GuardsDockedOriginMissingBuyCargoWithStepAshoreAction()
        {
            var rootGo = new UnityEngine.GameObject("OrbitalBuyCargoGuardRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var sent = new System.Collections.Generic.List<string>();
                coord.Hud.Overlays.OnCommandRequested += cmd => sent.Add(cmd);
                coord.Hud.Overlays.SetHelmSeatedVisible(true);

                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                coord.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"",
                        ""title"": ""Metals Down the Corridor"",
                        ""next_room_entry"": ""room.p07_receiving"",
                        ""checkpoints"": [{
                            ""id"": ""deliver_metals"",
                            ""title"": ""Buy 5 tonnes of metals at Ceres and deliver them to Stickney Yards"",
                            ""instructions"": ""Buy 5t metals then +ship/plan stickney and +market/sell."",
                            ""room_entry"": ""room.p07_receiving"",
                            ""checked"": false, ""live_ready"": false
                        }]
                    }],
                    ""available"": [], ""completed"": []
                }")));

                // 1. Docked at Ceres with 0t metals -> Orbital strip shows STEP ASHORE + Buy metals (+ship/leave)
                Assert.IsTrue(coord.Hud.Overlays.IsOrbitalQuestStripVisible);
                StringAssert.Contains("[CARGO MISSING]", coord.Hud.Overlays.OrbitalQuestBannerSnapshot);
                StringAssert.Contains("Buy metals at Exchange (+ship/leave)", coord.Hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("STEP ASHORE", coord.Hud.Overlays.OrbitalQuestButtonLabel);
                Assert.IsTrue(coord.Hud.Overlays.TriggerOrbitalQuestActionForTests());
                Assert.IsTrue(sent.Count > 0 && sent[sent.Count - 1] == "+ship/leave");

                // 2. Load 5t metals -> flips to [READY TO LEAVE] + PLAN: STICKNEY (+ship/plan stickney)
                sent.Clear();
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""aboard_docked_port"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 5000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:metals"", ""label"": ""Metals"", ""qty"": 5 }]
                        }
                    }
                }"));
                coord.Hud.Overlays.SetHelmSeatedVisible(true);
                StringAssert.Contains("[READY TO LEAVE]", coord.Hud.Overlays.OrbitalQuestBannerSnapshot);
                Assert.AreEqual("PLAN: STICKNEY", coord.Hud.Overlays.OrbitalQuestButtonLabel);
                Assert.IsTrue(coord.Hud.Overlays.TriggerOrbitalQuestActionForTests());
                Assert.IsTrue(sent.Count > 0 && sent[sent.Count - 1] == "+ship/plan stickney");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave159_NewPlayerExperience_OneClickVendorBuyDeclutteredBridgeAndDepartureCruise()
        {
            var rootGo = new UnityEngine.GameObject("Wave159NpeRoot");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var sent = new System.Collections.Generic.List<string>();
                coord.OnCommandDispatched += cmd => sent.Add(cmd);

                // 1. Atomic 1-click buy command settles in a single command (no +market/accept)
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""venue_label"": ""Ceres Freeport Exchange"",
                    ""credits_minor"": 2500000,
                    ""credits_text"": ""25000.00cr"",
                    ""listings"": [
                        { ""id"": 42, ""side"": ""ask"", ""good"": ""tacsim:propellant"", ""item"": ""Propellant"", ""vendor"": ""Occator Water & Propellant"", ""venue"": ""ceres"", ""qty"": 200, ""unit"": ""t"", ""unit_price_minor"": 4000, ""unit_price_text"": ""40.00cr"" },
                        { ""id"": 43, ""side"": ""ask"", ""good"": ""tacsim:metals"", ""item"": ""Metals"", ""vendor"": ""Vesta Refining Desk"", ""venue"": ""ceres"", ""qty"": 200, ""unit"": ""t"", ""unit_price_minor"": 20000, ""unit_price_text"": ""200.00cr"" }
                    ],
                    ""ship"": {
                        ""hull_id"": ""#77"",
                        ""hull_name"": ""Drift Kestrel"",
                        ""docked"": true,
                        ""port"": ""ceres"",
                        ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""tank_kg"": 0, ""tank_limit_kg"": 80000, ""stores_days"": 0, ""stores_limit_days"": 120, ""items"": [] }
                    }
                }"));
                string atomicCmd = coord.TradeState.FormatOneClickAtomicBuyCommand(42, 70, 4000);
                Assert.AreEqual("+market/buy #42=70 go max=280000", atomicCmd);

                // 2. Decluttered Bridge HUD when seated & docked: mining/tactical rows hidden, PLAN & DEPART primary buttons visible, [E] interact banner suppressed
                coord.Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: false, unscaledTimeS: 10f);
                Assert.IsFalse(coord.Hud.Overlays.IsOpsDrawerExpanded, "Ops/Tactical drawer must start collapsed when unarmed/docked");
                Assert.IsTrue(coord.Hud.IsHelmPrimaryFlightMode, "Primary flight row (PLAN + DEPART) must be visible by default");
                Assert.IsTrue(coord.Hud.IsHelmDepartPrimaryVisible, "DEPART button must be visible when docked");
                Assert.IsFalse(coord.Hud.IsHelmTransitProgressVisible, "Transit progress bar must stay hidden while docked");

                var dummyInteractGo = new UnityEngine.GameObject("DummyHelmInteract");
                dummyInteractGo.transform.SetParent(rootGo.transform);
                var wi = dummyInteractGo.AddComponent<WorldInteractable>();
                wi.promptTitle = "Take Bridge Helm & Orbital Console";
                coord.Hud.SetFocusedInteractable(wi);
                var bannerTr = coord.Hud.transform.Find("TacSimCanvas/GameplayHud/InteractBanner");
                if (bannerTr != null)
                    Assert.IsFalse(bannerTr.gameObject.activeSelf, "[E] Take Bridge Helm banner must stay hidden while seated at helm");

                // Expanding OPS / TAC reveals advanced controls; collapsing restores primary flight row
                coord.Hud.Overlays.ToggleOpsDrawer();
                coord.Hud.SyncHelmBarMode();
                Assert.IsTrue(coord.Hud.Overlays.IsOpsDrawerExpanded);
                Assert.IsFalse(coord.Hud.IsHelmPrimaryFlightMode);
                coord.Hud.Overlays.ToggleOpsDrawer();
                coord.Hud.SyncHelmBarMode();
                Assert.IsTrue(coord.Hud.IsHelmPrimaryFlightMode);

                // 3. Live ticking real-time countdown & progress bar during transit
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": {
                        ""hull_id"": ""#77"",
                        ""hull_name"": ""Drift Kestrel"",
                        ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage"": {
                            ""status"": ""under_way"",
                            ""origin"": ""Ceres Freeport"",
                            ""destination"": ""Stickney Yards"",
                            ""leg"": 1,
                            ""legs"": 2,
                            ""eta_ic_days"": ""14.2"",
                            ""eta_utc"": ""18:30 UTC today"",
                            ""eta_real_seconds"": 3725,
                            ""progress_permille"": 420,
                            ""summary"": ""→ Stickney Yards (leg 1/2) · ETA 14.2d (~18:30 UTC today)""
                        }
                    }
                }"));
                float t0 = coord.TradeState.VoyageCapturedAtUnscaledTime;
                Assert.AreEqual("Ceres Freeport", coord.TradeState.VoyageOrigin);
                Assert.AreEqual(3725L, coord.TradeState.VoyageEtaRealSeconds);
                Assert.AreEqual(420, coord.TradeState.VoyageProgressPermille);
                StringAssert.EndsWith("arrives in 01:02:05", TacSimVoyageStrip.Line(coord.TradeState, t0));
                StringAssert.EndsWith("arrives in 01:01:55", TacSimVoyageStrip.Line(coord.TradeState, t0 + 10f));

                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: true, unscaledTimeS: t0);
                Assert.IsTrue(coord.Hud.IsHelmTransitProgressVisible, "Transit progress bar must show when under way");
                Assert.IsFalse(coord.Hud.IsHelmDepartPrimaryVisible, "DEPART button must hide when already under way");
                StringAssert.Contains("Stickney Yards", coord.Hud.HelmPrimarySummarySnapshot);
                StringAssert.Contains("42%", coord.Hud.HelmPrimarySummarySnapshot);
                StringAssert.Contains("01:02:05", coord.Hud.HelmPrimarySummarySnapshot);

                // 4. Station Departure Cinematic -> clears line of sight -> Orbital Cruise Mode -> Arrival reset
                string clearedDest = null;
                coord.SpaceStage.OnStationClearedLineOfSight += d => clearedDest = d;
                coord.SpaceStage.BeginStationDepartureSequence("Ceres Freeport", "Stickney Yards");
                Assert.IsTrue(coord.SpaceStage.IsDepartureSequenceActive);
                Assert.IsTrue(coord.SpaceStage.IsInOrbitalCruiseMode);
                Assert.IsTrue(coord.SpaceStage.DepartureStationVisible);
                float initialStationZ = coord.SpaceStage.DepartureStationOffsetZ;
                Assert.Greater(initialStationZ, -30f);

                coord.SpaceStage.StepDepartureAndCruise(5.0f);
                Assert.IsTrue(coord.SpaceStage.IsDepartureSequenceActive);
                Assert.Less(coord.SpaceStage.DepartureStationOffsetZ, initialStationZ - 40f, "Station must recede aft during departure");

                coord.SpaceStage.StepDepartureAndCruise(6.0f);
                Assert.IsFalse(coord.SpaceStage.IsDepartureSequenceActive, "Departure phase must finish once station clears line of sight");
                Assert.IsTrue(coord.SpaceStage.DepartureStationVisible, "The station shrinks away, and does not vanish");
                Assert.IsTrue(coord.SpaceStage.IsInOrbitalCruiseMode, "Ship must remain in living orbital cruise mode after clearing station");
                Assert.AreEqual("Stickney Yards", clearedDest);

                coord.SpaceStage.SetOrbitalTransitCruise(false, string.Empty, 0f);
                Assert.IsFalse(coord.SpaceStage.IsInOrbitalCruiseMode);
                Assert.AreEqual(0, sent.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave160_DirectOneClickVendorSellAndLiveRouteFuelPreflight()
        {
            PassageFeed.Need("stickney", 51, 19, 1_226_880);
            var rootGo = new UnityEngine.GameObject("Wave160Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var sent = new System.Collections.Generic.List<string>();
                coord.OnCommandDispatched += cmd => sent.Add(cmd);

                // 1. Live sky.chart route fuel & stores preflight check on docked Bridge Flight Deck
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#88"",
                        ""hull_name"": ""Drift Kestrel"",
                        ""docked"": true,
                        ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 60000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:metals"", ""label"": ""Metal Concentrate"", ""qty"": 60 }]
                        }
                    },
                    ""listings"": [
                        { ""id"": 91, ""side"": ""bid"", ""good"": ""tacsim:metals"", ""item"": ""Metal Concentrate"", ""vendor"": ""Kasei Metals"", ""venue"": ""stickney"", ""qty"": 4000, ""unit"": ""t"", ""unit_price_minor"": 28000, ""unit_price_text"": ""280.00cr"" }
                    ]
                }"));
                coord.TradeState.SelectedDestinationPort = "stickney";

                var chartFrame = TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""vantage"": { ""port"": ""Ceres Freeport"", ""body"": ""ceres"" },
                    ""bodies"": [
                        { ""id"": ""ceres"", ""label"": ""Ceres"", ""x_au"": 2.7, ""y_au"": 0, ""here"": true },
                        { ""id"": ""mars"", ""label"": ""Mars"", ""x_au"": 1.5, ""y_au"": 0.4, ""here"": false }
                    ],
                    ""routes"": [
                        {
                            ""to"": ""Stickney Yards"",
                            ""venue"": ""stickney"",
                            ""body"": ""mars"",
                            ""loaded"": { ""total_s"": 1226880, ""burn_t"": 51.0, ""crew_days"": 19.0 },
                            ""legs"": []
                        }
                    ]
                }"));
                coord.Hud.SolarMap.ApplyChartFrame(chartFrame);
                coord.Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: false, unscaledTimeS: 5f);

                Assert.IsTrue(coord.Hud.IsHelmPreflightLowFuelWarning, "12t fuel vs 51t route burn must trigger low-fuel warning");
                StringAssert.Contains("Fuel 12/51 t (39 t short)", coord.Hud.HelmPrimarySummarySnapshot);
                StringAssert.Contains("Provisions 10/19 d (9 d short)", coord.Hud.HelmPrimarySummarySnapshot);

                // Top up fuel & stores to full Step 5 load -> warning clears and shows READY
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": {
                        ""hull_id"": ""#88"",
                        ""hull_name"": ""Drift Kestrel"",
                        ""docked"": true,
                        ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 60000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 70000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 30, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:metals"", ""label"": ""Metal Concentrate"", ""qty"": 60 }]
                        }
                    }
                }"));
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: false, unscaledTimeS: 6f);
                Assert.IsFalse(coord.Hud.IsHelmPreflightLowFuelWarning, "70t fuel & 30d stores must satisfy 51t / 19d route");
                StringAssert.Contains("[READY TO LEAVE]", coord.Hud.HelmPrimarySummarySnapshot);

                // 2. One-click sell settles directly without a redundant confirmation modal
                var bidRow = coord.TradeState.Listings.Find(r => r.ListingId == 91);
                Assert.IsNotNull(bidRow);
                coord.Hud.OnMarketSellRequested += (r, q, all) => { }; // ensure event exists
                var sellMethod = typeof(TacSim.Core.TacSimGameCoordinator).GetMethod(
                    "HandleMarketSellRequested",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                Assert.IsNotNull(sellMethod);
                sellMethod.Invoke(coord, new object[] { bidRow, 60, false });
                CollectionAssert.Contains(sent, "+market/sell 91=60");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave166_DockedHandoffAndAirlockToBridge()
        {
            var rootGo = new UnityEngine.GameObject("Wave166Root");
            try
            {
                var coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                var sent = new System.Collections.Generic.List<string>();
                coord.OnCommandDispatched += cmd => sent.Add(cmd);

                // 1. Post-transit under_way -> docked transition activates RecentArrivalPort & STEP ASHORE handoff strip
                coord.TradeState.StandAboard("#77", docked: false, settledPad: false, port: string.Empty);
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": {
                        ""hull_id"": ""#77"", ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage"": { ""status"": ""under_way"", ""destination"": ""Stickney Yards"", ""leg"": 1, ""legs"": 2, ""eta_ic_days"": ""6.0"", ""progress_permille"": 500 }
                    }
                }"));
                Assert.IsTrue(coord.TradeState.HasActiveVoyage);
                Assert.AreEqual(string.Empty, coord.TradeState.RecentArrivalPort);

                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": { ""hull_id"": ""#77"", ""docked"": true, ""port"": ""stickney"", ""voyage"": null }
                }"));
                Assert.IsFalse(coord.TradeState.HasActiveVoyage);
                Assert.AreEqual("Stickney Yards", coord.TradeState.RecentArrivalPort);

                coord.Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: false, unscaledTimeS: 20f);
                Assert.IsTrue(coord.Hud.IsHelmArrivalHandoffVisible, "Docked arrival handoff must show STEP ASHORE primary button");
                StringAssert.Contains("Docked at Stickney Yards", coord.Hud.HelmPrimarySummarySnapshot);

                // Stepping ashore (+ship/leave) clears RecentArrivalPort and hides handoff button
                coord.ExecutePlayerCommand("+ship/leave");
                Assert.AreEqual(string.Empty, coord.TradeState.RecentArrivalPort);
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: false, unscaledTimeS: 21f);
                Assert.IsFalse(coord.Hud.IsHelmArrivalHandoffVisible);

                // 2. Standing in interior:airlock offers 1-click Go to Bridge, which plots the way there
                sent.Clear();
                coord.ShipInterior.BuildInterior(null, "tacsim.unit.dray");
                coord.Hud.RefreshContextualQuickActions("interior:airlock", isSeatedAtHelm: false);
                UnityEngine.UI.Button goBridgeBtn = null;
                foreach (var btn in coord.Hud.GetComponentsInChildren<UnityEngine.UI.Button>(true))
                {
                    if (!btn.gameObject.activeInHierarchy) continue;
                    var txt = btn.GetComponentInChildren<UnityEngine.UI.Text>(true)?.text ?? string.Empty;
                    if (txt == "Go to bridge") { goBridgeBtn = btn; break; }
                }
                Assert.IsNotNull(goBridgeBtn, "interior:airlock quick bar must include 1-click Go to Bridge");
                coord.ExecutePlayerCommand("action:goto_bridge");
                Assert.AreEqual("bridge", coord.Wayfinder.TargetId);
                Assert.IsEmpty(sent, "TacSimFootWalkTests walks it");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave173_SailingCargoPayoutPreviewAndAboardResupplyHandoff()
        {
            PassageFeed.Need("stickney", 50, 5, 356_451);
            var rootGo = new UnityEngine.GameObject("Wave173Root");
            TacSim.Core.TacSimGameCoordinator coord = null;
            try
            {
                coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                coord.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                    @"{ ""schema"": 1, ""active"": [], ""available"": [], ""completed"": [] }")));

                var emitted = new List<string>();
                coord.Hud.OnCommandSubmitted += emitted.Add;

                // 1. Live sky.chart route Ceres -> Stickney (50t burn, 5d stores)
                coord.Hud.SolarMap.ApplyChartFrame(TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""sky.chart"", ""shape"": ""chart"", ""version"": 1 },
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""ceres"" },
                        ""scale"": { ""kind"": ""log"", ""au_max"": 10.0, ""r0_au"": 0.3 },
                        ""bodies"": [],
                        ""routes"": [
                            {
                                ""to"": ""Stickney Yards"",
                                ""venue"": ""stickney"",
                                ""body"": ""phobos"",
                                ""legs"": [{ ""from"": ""ceres"", ""to"": ""phobos"" }],
                                ""full"": { ""burn_t"": 50, ""crew_days"": 5, ""total_s"": 356451 },
                                ""loaded"": { ""burn_t"": 50, ""crew_days"": 5, ""total_s"": 356451 }
                            }
                        ]
                    }
                }")));

                // 2. Carrying 30t Metals + 10t Water Ice, but low fuel (20/50t) aboard ship ->
                //    Sailing Plan shows Cargo Payout (~10400cr at Stickney Yards), Docked Helm Bar shows RESUPPLY ASHORE
                //    without toggling Wave 166's arrival handoff button!
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""balance_text"": ""5000.00cr"",
                    ""credits_minor"": 500000,
                    ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#91"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 40000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 48000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 20000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""metal concentrate"", ""qty"": 30 },
                                { ""good"": ""volatiles"", ""label"": ""water ice"", ""qty"": 10 }
                            ]
                        }
                    }
                }"));
                Assert.IsTrue(coord.TradeState.TryEstimateDestinationCargoPayout("stickney", out var payout));
                Assert.AreEqual("Stickney Yards", payout.DestinationLabel);
                Assert.AreEqual(1040000L, payout.EstimatedGrossMinor);
                Assert.AreEqual("30t Metals + 10t Water Ice", payout.ItemSummary);

                // Ceres payout returns false when holding outbound metals/ice
                Assert.IsFalse(coord.TradeState.TryEstimateDestinationCargoPayout("ceres", out _));

                coord.TradeState.SelectedDestinationPort = "stickney";
                coord.Hud.OpenTradeAndSailingModal("SAILING PLAN", openSailingTab: true);
                StringAssert.Contains("Your cargo there about 10,400 cr before fuel", coord.Hud.SailingOutputSnapshot);

                coord.Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: false, unscaledTimeS: 5f);
                Assert.IsTrue(coord.Hud.IsHelmPreflightLowFuelWarning);
                Assert.IsTrue(coord.Hud.IsHelmResupplyAshoreVisible, "Docked low-fuel helm bar must show RESUPPLY ASHORE button");
                Assert.IsFalse(coord.Hud.IsHelmArrivalHandoffVisible, "Wave 166 arrival handoff button must stay distinct and hidden");
                coord.Hud.TriggerHelmResupplyAshoreForTests();
                CollectionAssert.AreEqual(new[] { "+ship/leave" }, emitted);

                // 3. Once fueled (55/50t), RESUPPLY ASHORE hides and READY summary includes Cargo ~10400cr
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""balance_text"": ""5000.00cr"",
                    ""credits_minor"": 500000,
                    ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#91"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 40000, ""cargo_limit_kg"": 100000,
                            ""cargo_l"": 48000, ""cargo_limit_l"": 120000,
                            ""tank_kg"": 55000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""metal concentrate"", ""qty"": 30 },
                                { ""good"": ""volatiles"", ""label"": ""water ice"", ""qty"": 10 }
                            ]
                        }
                    }
                }"));
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: false, unscaledTimeS: 6f);
                Assert.IsFalse(coord.Hud.IsHelmResupplyAshoreVisible);
                StringAssert.Contains("[READY TO LEAVE] Fuel 55/50 t", coord.Hud.HelmPrimarySummarySnapshot);
                StringAssert.DoesNotContain("#66EEAA", coord.Hud.HelmPrimarySummarySnapshot);
                StringAssert.Contains("Cargo ~10400cr", coord.Hud.HelmPrimarySummarySnapshot);
            }
            finally
            {
                coord?.Hud?.QuestJournal?.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                    @"{ ""schema"": 1, ""active"": [], ""available"": [], ""completed"": [] }")));
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave176_BridgeFlightDeckRealEtaEmptyHoldDepartTintAndArrivalPayday()
        {
            PassageFeed.Need("stickney", 50, 5, 356_451);
            var rootGo = new UnityEngine.GameObject("Wave176Root");
            TacSim.Core.TacSimGameCoordinator coord = null;
            try
            {
                coord = rootGo.AddComponent<TacSim.Core.TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                coord.Hud.ShowLoginOverlay(false);
                coord.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                    @"{ ""schema"": 1, ""active"": [], ""available"": [], ""completed"": [] }")));

                coord.Hud.SolarMap.ApplyChartFrame(TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{
                    ""schema"": { ""id"": ""sky.chart"", ""shape"": ""chart"", ""version"": 1 },
                    ""chart"": {
                        ""vantage"": { ""body"": ""ceres"", ""port"": ""ceres"" },
                        ""scale"": { ""kind"": ""log"", ""au_max"": 10.0, ""r0_au"": 0.3 },
                        ""bodies"": [],
                        ""routes"": [
                            {
                                ""to"": ""Stickney Yards"",
                                ""venue"": ""stickney"",
                                ""body"": ""phobos"",
                                ""legs"": [{ ""from"": ""ceres"", ""to"": ""phobos"" }],
                                ""full"": { ""burn_t"": 50, ""crew_days"": 5, ""total_s"": 356451 },
                                ""loaded"": { ""burn_t"": 50, ""crew_days"": 5, ""total_s"": 356451 }
                            }
                        ]
                    }
                }")));
                coord.TradeState.SelectedDestinationPort = "stickney";

                // 1. Low fuel -> amber Depart button warning & "[FUEL SHORT] -> STICKNEY"
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#96"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""tank_kg"": 20000, ""tank_limit_kg"": 80000, ""stores_days"": 10, ""stores_limit_days"": 120, ""items"": [] }
                    }
                }"));
                coord.Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: false, unscaledTimeS: 5f);
                Assert.AreEqual("[FUEL SHORT] -> STICKNEY", coord.Hud.HelmDepartPrimaryLabelSnapshot);
                Assert.Greater(coord.Hud.HelmDepartPrimaryColorSnapshot.r, coord.Hud.HelmDepartPrimaryColorSnapshot.g,
                    "Low-fuel Depart button must tint warm amber instead of emerald green");

                // 2. Fueled with empty hold -> emerald Depart button, real wall-clock ETA (~4h 08m real), and no warning
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#96"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": { ""cargo_kg"": 0, ""cargo_limit_kg"": 100000, ""tank_kg"": 55000, ""tank_limit_kg"": 80000, ""stores_days"": 10, ""stores_limit_days"": 120, ""items"": [] }
                    }
                }"));
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: false, unscaledTimeS: 6f);
                Assert.AreEqual("DEPART -> STICKNEY", coord.Hud.HelmDepartPrimaryLabelSnapshot);
                Assert.Greater(coord.Hud.HelmDepartPrimaryColorSnapshot.g, coord.Hud.HelmDepartPrimaryColorSnapshot.r,
                    "A Depart button with no known shortage must not warn");
                StringAssert.Contains("4.1 IC days, ~4h 08m real", coord.Hud.HelmPrimarySummarySnapshot);

                // 3. Arriving at Stickney carrying 30t Metals + 10t Water Ice -> Arrival handoff shows Sell payout summary
                coord.TradeState.StandAboard("#96", docked: false, settledPad: false, port: string.Empty);
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": {
                        ""hull_id"": ""#96"", ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage"": { ""status"": ""under_way"", ""destination"": ""Stickney Yards"", ""leg"": 1, ""legs"": 1, ""eta_ic_days"": ""4.1"", ""progress_permille"": 650 }
                    }
                }"));
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""ship"": {
                        ""hull_id"": ""#96"", ""docked"": true, ""port"": ""stickney"", ""voyage"": null,
                        ""stowage"": {
                            ""cargo_kg"": 40000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 10000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 5, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""metal concentrate"", ""qty"": 30 },
                                { ""good"": ""volatiles"", ""label"": ""water ice"", ""qty"": 10 }
                            ]
                        }
                    }
                }"));
                coord.Hud.UpdateVoyageTransitBar(coord.TradeState, isOrbitalCamera: false, unscaledTimeS: 10f);
                Assert.IsTrue(coord.Hud.IsHelmArrivalHandoffVisible);
                StringAssert.Contains("Docked at Stickney Yards", coord.Hud.HelmPrimarySummarySnapshot);
                StringAssert.Contains("Sell 30t Metals + 10t Water Ice (~10400cr) ashore", coord.Hud.HelmPrimarySummarySnapshot);
            }
            finally
            {
                coord?.Hud?.QuestJournal?.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                    @"{ ""schema"": 1, ""active"": [], ""available"": [], ""completed"": [] }")));
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
