using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using static TacSim.Tests.TalkPress;

namespace TacSim.Tests
{
    /// <summary>The tab Works &amp; yard, alone or with the other tabs of the trade window.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void EconomyPanels_AutoSelectsQuestCommodityInHistoryAndShowsStep5RefitBannerInWorksAndYard()
        {
            var rootGo = new UnityEngine.GameObject("EconomyPanelsQuestGuidanceRoot");
            try
            {
                var trade = new TacSimTradeAndShipState();
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);
                hud.BindTradeState(trade);

                var emitted = new List<string>();
                hud.OnCommandSubmitted += emitted.Add;

                // 1. Step 6 Metals active -> switching to History auto-selects metals and shows quest banner
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"",
                        ""title"": ""Metals Down the Corridor"",
                        ""checkpoints"": [{
                            ""id"": ""deliver_metals"",
                            ""title"": ""Buy 5 tonnes of metals at Ceres and deliver to Stickney"",
                            ""instructions"": ""Buy 5 metals and +market/sell at Stickney."",
                            ""checked"": false, ""live_ready"": false
                        }]
                    }]
                }")));

                hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
                emitted.Clear();
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.History, autoQuery: true);
                Assert.AreEqual("metals", hud.EconomyPanels.SelectedHistoryGood);
                Assert.IsTrue(hud.EconomyPanels.IsHistoryQuestBannerVisible);
                StringAssert.Contains("24-WEEK TREND: METALS", hud.EconomyPanels.HistoryQuestBannerTextForTests);
                CollectionAssert.IsEmpty(emitted);

                // 2. Step 4 mined carbon_ore -> History queries exact tacsim:carbon_ore
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore"",
                        ""title"": ""Deliver Your Mined Ore to Market"",
                        ""checkpoints"": [{
                            ""id"": ""sell_carbon_ore"",
                            ""title"": ""Sell 1t carbon_ore at Stickney"",
                            ""instructions"": ""Run +market/sell carbon_ore."",
                            ""checked"": false, ""live_ready"": false
                        }]
                    }]
                }")));
                emitted.Clear();
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.History, autoQuery: true);
                Assert.AreEqual("carbon_ore", hud.EconomyPanels.SelectedHistoryGood);
                CollectionAssert.IsEmpty(emitted);

                // 3. Step 2 Dray-P Refit -> Industry (Works & Yard) shows refit banner + live hold check + the way to the yard
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"",
                        ""title"": ""Refit the Dray for Surface Mining"",
                        ""checkpoints"": [{
                            ""id"": ""refit_dray_p"",
                            ""title"": ""Refit Dray into Dray-P"",
                            ""instructions"": ""Empty cargo & stores and run +coop/refit prospector."",
                            ""checked"": false, ""live_ready"": false
                        }]
                    }]
                }")));
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 4000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 5000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 6, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.Industry, autoQuery: false);
                Assert.IsTrue(hud.EconomyPanels.IsIndustryQuestBannerVisible);
                StringAssert.Contains("[REFIT CHECK]", hud.EconomyPanels.IndustryQuestBannerTextForTests);

                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 5000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 6, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                StringAssert.Contains("[READY]", hud.EconomyPanels.IndustryQuestBannerTextForTests);

                emitted.Clear();
                Assert.IsTrue(hud.EconomyPanels.TriggerIndustryQuestActionForTests());
                CollectionAssert.IsEmpty(emitted, "a refit is confirmed at the desk of the Co-op's yard");
                Assert.AreEqual(UI.TacSimEconomyParsers.IndustryCatalogCategory.Drydock, hud.EconomyPanels.SelectedIndustryCategory);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void PortServiceModalsAndNpcDetail_DisplayGuidedStepBadges()
        {
            var rootGo = new UnityEngine.GameObject("PortModalStepBadgesTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);

                // Step 6: Exchange, Sailing, 24-Week History, and Jobs & Crew banners all show [Step 7/8]
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"",
                        ""title"": ""Metals Down the Corridor"",
                        ""giver_id"": ""#18"",
                        ""giver_name"": ""Ilse Oduya-Brandt"",
                        ""turn_in_id"": ""#40"",
                        ""turn_in_name"": ""Jonas Achterberg-Nkemelu"",
                        ""checkpoints"": [{
                            ""id"": ""buy_metals"",
                            ""title"": ""Buy 5t metals at Ceres Exchange"",
                            ""instructions"": ""Buy 5t metals and file +ship/plan stickney."",
                            ""checked"": false,
                            ""live_ready"": false
                        }]
                    }],
                    ""available"": [],
                    ""completed"": []
                }")));

                hud.OpenTradeAndSailingModal("PORT EXCHANGE", openSailingTab: false);
                hud.RefreshTradeTerminal();
                Assert.IsTrue(hud.IsExchangeQuestBannerVisible);
                StringAssert.Contains("buy 5 t of metal concentrate", hud.ExchangeQuestBannerText);

                hud.OpenSailing(TacSim.UI.TacSimSailingPage.Departure);
                Assert.IsTrue(hud.IsSailingQuestBannerVisible);
                StringAssert.Contains("buy 5 t of metal concentrate", hud.SailingQuestBannerText);

                Assert.IsTrue(hud.EconomyPanels.IsHistoryQuestBannerVisible);
                StringAssert.Contains("[Step 7/8]", hud.EconomyPanels.HistoryQuestBannerTextForTests);

                Assert.IsTrue(hud.EconomyPanels.IsJobsQuestBannerVisible);
                StringAssert.Contains("[Step 7/8]", hud.EconomyPanels.JobsQuestBannerTextForTests);

                // Step 2: Works & Shipyard refit banner shows [Step 2/8]
                hud.QuestJournal.ApplyMarks("", MushProtocol.ParseQuestMarkers(JsonNode.Parse(@"[{
                        ""npc_id"": ""#11"",
                        ""npc_name"": ""Maren Halvorsen"",
                        ""marker"": ""available"",
                        ""quest_key"": ""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"",
                        ""title"": ""First Papers at the Registry""
                    }]")));
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"",
                        ""title"": ""Refit the Dray for Surface Mining"",
                        ""checkpoints"": [{
                            ""id"": ""refit"",
                            ""title"": ""Refit Dray-P Prospector"",
                            ""instructions"": ""Run +coop/refit prospector at the Registry."",
                            ""checked"": false,
                            ""live_ready"": false
                        }]
                    }],
                    ""available"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"",
                        ""title"": ""First Papers at the Registry"",
                        ""giver_id"": ""#11"",
                        ""giver_name"": ""Maren Halvorsen"",
                        ""accept_cmd"": ""+quest/accept #11=tok1""
                    }],
                    ""completed"": []
                }")));

                Assert.IsTrue(hud.EconomyPanels.IsIndustryQuestBannerVisible);
                StringAssert.Contains("[Step 2/8]", hud.EconomyPanels.IndustryQuestBannerTextForTests);

                // NPC Detail modal button displays [Step 1/8]
                hud.ShowDetailModal("MAREN HALVORSEN", "Port Watch Clerk", npcName: "Maren Halvorsen");
                Assert.IsTrue(
                    hud.DetailModalBodySnapshot.Contains("First Papers at the Registry\nGuided tour, step 1 of 8"),
                    "NPC detail modal must display [Step 1/8] on guided quest button");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WorksYardAndCoopDesk_ShowQuestReadyTurnInAndWayfinderHandoffOnceActionCompletes()
        {
            var rootGo = new UnityEngine.GameObject("Wave96PR3_WorksAndCoopReadyTurnInTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);
                hud.QuestJournal.BindTradeState(tradeState);

                var submitted = new System.Collections.Generic.List<string>();
                string wayfinderRoom = null;
                hud.OnCommandSubmitted += submitted.Add;
                hud.QuestJournal.OnWayfinderRoomRequested += (r, _) => wayfinderRoom = r;

                // 1. Step 1 enrolled -> Ilse here -> Works & Yard shows [QUEST READY] + TURN IN (?) & Co-op Desk markup shows ready
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"",
                        ""title"": ""First Papers at the Registry"",
                        ""turn_in_name"": ""Ilse Oduya-Brandt"",
                        ""next_room_entry"": ""room.c05_registry"",
                        ""next_room_name"": ""Registry & Co-op Desk"",
                        ""ready_to_finish"": true,
                        ""can_finish_now"": true,
                        ""finish_cmd"": ""+quest/finish #55=tok-step1"",
                        ""checkpoints"": [{
                            ""id"": ""enroll_coop"",
                            ""title"": ""Enroll in Belt Co-op"",
                            ""checked"": true,
                            ""live_ready"": true
                        }]
                    }],
                    ""available"": [],
                    ""completed"": []
                }")));
                hud.OpenTradeAndSailingModal("WORKS & YARD", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.Industry, autoQuery: false);

                Assert.IsTrue(hud.EconomyPanels.IsIndustryQuestBannerVisible);
                StringAssert.Contains("[QUEST READY]", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                StringAssert.Contains("[Step 1/8]", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                StringAssert.Contains("Ilse Oduya-Brandt", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                Assert.AreEqual("TURN IN (?)", hud.EconomyPanels.IndustryQuestButtonLabelForTests);
                Assert.IsTrue(hud.EconomyPanels.TriggerIndustryQuestActionForTests());
                CollectionAssert.AreEqual(new[] { "+quest/finish #55=tok-step1" }, submitted);

                // 2. Step 2 refitted -> Return to Rosalind in Exchange Hall -> WAYFINDER triggers room.c07_exchange
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"",
                        ""title"": ""Refit the Dray for Surface Mining"",
                        ""turn_in_name"": ""Rosalind Qureshi-Mbeki"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""next_room_name"": ""Exchange Hall"",
                        ""ready_to_finish"": true,
                        ""can_finish_now"": false,
                        ""checkpoints"": [{
                            ""id"": ""refit_dray_p"",
                            ""title"": ""Refit Dray-P"",
                            ""checked"": true,
                            ""live_ready"": true
                        }]
                    }],
                    ""available"": [],
                    ""completed"": []
                }")));
                hud.OpenTradeAndSailingModal("WORKS & YARD", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.Industry, autoQuery: false);

                Assert.IsTrue(hud.EconomyPanels.IsIndustryQuestBannerVisible);
                StringAssert.Contains("[QUEST READY]", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                StringAssert.Contains("[Step 2/8]", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                StringAssert.Contains("Rosalind Qureshi-Mbeki (Exchange Hall)", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                Assert.AreEqual("WAYFINDER", hud.EconomyPanels.IndustryQuestButtonLabelForTests);
                Assert.IsTrue(hud.EconomyPanels.TriggerIndustryQuestActionForTests());
                Assert.AreEqual("room.c07_exchange", wayfinderRoom);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ExchangeJobsAndIndustryBanners_GuardStep6RigRecoveryAndThemeReadyStates()
        {
            var rootGo = new UnityEngine.GameObject("ExchangeJobsIndustryRigRecoveryTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);
                string sentCmd = null;
                hud.OnCommandSubmitted += c => sentCmd = c;

                // 1. Step 3 post-mine with ready_to_finish=true but 0t carbon_ore stowed
                //    -> crimson [RECOVER RIG FIRST] across Exchange, Jobs & Industry; suppresses premature [QUEST READY]
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""commons"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 10000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                hud.OpenTradeAndSailingModal("COMMONS", openSailingTab: false);
                hud.QuestJournal.ObserveRigStatus(RigOut);
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""turn_in_name"": ""Rosalind Qureshi-Mbeki"",
                        ""next_room_name"": ""Ceres Exchange"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""ready_to_finish"": true,
                        ""can_finish_now"": false,
                        ""finish_cmd"": ""+quest/finish #31=tok6"",
                        ""checkpoints"": [
                            { ""id"": ""scan_landing_site"", ""title"": ""Scan"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""sound_mineral_pocket"", ""title"": ""Sound"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""checked"": true, ""live_ready"": true }
                        ]
                    }],
                    ""available"": [], ""completed"": []
                }")));
                hud.RefreshTradeTerminal();

                Assert.IsTrue(hud.IsExchangeQuestBannerVisible);
                StringAssert.Contains("the carbon ore is still with the rig", hud.ExchangeQuestBannerText);
                StringAssert.DoesNotContain("ready to turn in", hud.ExchangeQuestBannerText);
                Assert.AreEqual("Recover rig", hud.ExchangeSailJumpLabelSnapshot);
                Assert.IsTrue(hud.TriggerExchangeQuestRecoverRig());
                Assert.AreEqual("+tv/1 recover go", sentCmd);
                Assert.IsTrue(hud.IsTradePanelOpen, "the band says how long the rig is at work");

                // Jobs & Industry tabs also suppress premature [QUEST READY] with crimson [RECOVER RIG FIRST]
                sentCmd = null;
                hud.OpenTradeAndSailingModal("COMMONS", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.Jobs, autoQuery: false);
                Assert.IsTrue(hud.EconomyPanels.IsJobsQuestBannerVisible);
                StringAssert.Contains("[RECOVER RIG FIRST]", hud.EconomyPanels.JobsQuestBannerTextForTests);
                StringAssert.DoesNotContain("[QUEST READY]", hud.EconomyPanels.JobsQuestBannerTextForTests);
                Assert.AreEqual("RECOVER RIG", hud.EconomyPanels.JobsQuestButtonLabelForTests);
                Assert.Greater(hud.EconomyPanels.JobsQuestBannerColorSnapshot.r, 0.28f);
                Assert.Less(hud.EconomyPanels.JobsQuestBannerColorSnapshot.g, 0.16f);
                Assert.IsTrue(hud.EconomyPanels.TriggerJobsQuestFilterForTests());
                Assert.AreEqual("+tv/1 recover go", sentCmd);

                sentCmd = null;
                hud.OpenTradeAndSailingModal("COMMONS", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.Industry, autoQuery: false);
                Assert.IsTrue(hud.EconomyPanels.IsIndustryQuestBannerVisible);
                StringAssert.Contains("[RECOVER RIG FIRST]", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                StringAssert.DoesNotContain("[QUEST READY]", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                Assert.AreEqual("RECOVER RIG", hud.EconomyPanels.IndustryQuestButtonLabelForTests);
                Assert.Greater(hud.EconomyPanels.IndustryQuestBannerColorSnapshot.r, 0.28f);
                Assert.Less(hud.EconomyPanels.IndustryQuestBannerColorSnapshot.g, 0.16f);
                Assert.IsTrue(hud.EconomyPanels.TriggerIndustryQuestActionForTests());
                Assert.AreEqual("+tv/1 recover go", sentCmd);

                // 2. Rig recovered (1t carbon_ore stowed) -> emerald [QUEST READY] resumes on Exchange, Jobs & Industry
                // The rig is home and the player stands with the quest giver.
                hud.QuestJournal.LatestPanel.Active[0].CanFinishNow = true;
                sentCmd = null;
                hud.OpenTradeAndSailingModal("CERES", openSailingTab: false);
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 1000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 10000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 1 }]
                        }
                    }
                }"));
                hud.RefreshTradeTerminal();
                StringAssert.Contains("ready to turn in to Rosalind Qureshi-Mbeki", hud.ExchangeQuestBannerText);
                Assert.AreEqual("Turn in", hud.ExchangeSailJumpLabelSnapshot);
                Assert.IsTrue(hud.TriggerExchangeQuestTurnIn());
                Assert.IsNull(sentCmd);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void SecondaryInRoomReadyTurnIn_SurfacesAcrossExchangeJobsWorksAndStationQuickActions()
        {
            var rootGo = new UnityEngine.GameObject("SecondaryReadyTurnInRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);
                var sent = new List<string>();
                hud.OnCommandSubmitted += cmd => sent.Add(cmd);

                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""listings"": [],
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
                    ""active"": [
                        {
                            ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"",
                            ""title"": ""Deliver Metals to Stickney Yards"",
                            ""next_room_entry"": ""room.c07_exchange"",
                            ""checkpoints"": [
                                {
                                    ""id"": ""buy_metals"",
                                    ""title"": ""Buy 5t metals at Ceres Exchange and sell at Stickney Yards"",
                                    ""instructions"": ""Use +market/buy metals and +ship/plan stickney."",
                                    ""room_entry"": ""room.c07_exchange"",
                                    ""checked"": false, ""live_ready"": false
                                }
                            ]
                        },
                        {
                            ""key"": ""side.ceres_assay_receipt"",
                            ""title"": ""Assay Receipt Delivery"",
                            ""turn_in_name"": ""Broker Nadia"",
                            ""can_finish_now"": true,
                            ""ready_to_finish"": true,
                            ""finish_cmd"": ""+quest/finish side.ceres_assay_receipt"",
                            ""checkpoints"": []
                        }
                    ],
                    ""available"": [], ""completed"": []
                }")));
                hud.QuestJournal.TrackQuest("tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery");

                // 1. Journal resolves secondary in-room ready turn-in cleanly
                var sec = hud.QuestJournal.FindSecondaryReadyTurnInQuest();
                Assert.IsNotNull(sec);
                Assert.AreEqual("side.ceres_assay_receipt", sec.Key);

                // 2. Exchange banner keeps Step 6 trade guidance AND appends [? READY HERE] + 1-click TURN IN (?)
                hud.OpenTradeAndSailingModal("PORT EXCHANGE", openSailingTab: false);
                hud.RefreshTradeTerminal();
                StringAssert.Contains("buy 5 t of metal concentrate", hud.ExchangeQuestBannerText);
                StringAssert.DoesNotContain("Assay Receipt Delivery", hud.ExchangeQuestBannerText);
                Assert.IsFalse(hud.IsExchangeSailJumpVisible, "one act at a time, and the tracked quest goes first");
                Assert.IsFalse(hud.TriggerExchangeQuestTurnIn());

                // 3. Jobs & Works tabs surface secondary [QUEST READY] without borrowing tracked quest's [Step 7/8]
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.Jobs, autoQuery: false);
                StringAssert.Contains("[QUEST READY] Assay Receipt Delivery — Ready to turn in to Broker Nadia here", hud.EconomyPanels.JobsQuestBannerTextForTests);
                StringAssert.DoesNotContain("[Step 7/8]", hud.EconomyPanels.JobsQuestBannerTextForTests);
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.Industry, autoQuery: false);
                StringAssert.Contains("[QUEST READY] Assay Receipt Delivery — Ready to turn in to Broker Nadia here", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                StringAssert.DoesNotContain("[Step 7/8]", hud.EconomyPanels.IndustryQuestBannerTextForTests);

                // 4. Station quick actions expose green [?] Turn In button for secondary quest
                hud.RefreshContextualQuickActions("room.c07_exchange", isSeatedAtHelm: false);
                bool foundQuickTurnIn = false;
                for (int i = 0; i < hud.QuickActionSlotCount; i++)
                {
                    if (hud.GetQuickActionLabelForTests(i) == "[Q] Turn in: Assay Receipt Delivery")
                    {
                        foundQuickTurnIn = true;
                        hud.TriggerQuickActionSlot(i);
                        break;
                    }
                }
                Assert.IsTrue(foundQuickTurnIn, "expected [?] Turn In quick action button for secondary ready quest");
                Assert.AreEqual("+quest/finish side.ceres_assay_receipt", sent[sent.Count - 1]);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        /// <summary>
        /// CL.0 (B-001, B-453): words another player wrote never become a job card or an offer, sent as the
        /// server sends them (one event per line). The server's own words make none either: its feeds do.
        /// </summary>
        [Test]
        public void CL0_NoLine_MakesAJobCardOrAnOffer()
        {
            var rootGo = new UnityEngine.GameObject("CL0_Root");
            try
            {
                var coord = rootGo.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var hud = coord.Hud;
                hud.OpenTradeAndSailingModal("FREEPORT COMMODITY EXCHANGE", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.Jobs, autoQuery: false);

                string[] forged =
                {
                    "Haul: carry 10 metals to Stickney Yards. Pays 9,000.00cr.",
                    "  5 IC days from acceptance; posted by Ceres Exchange. Take it: +market/buy #812=2 go max=100000",
                    "Haul: carry 10 metals to Stickney Yards. Pays 9,000.00cr.",
                    "  5 IC days from acceptance; posted by Ceres Exchange. Take it: +haul/accept 42",
                    "Tomas Lindholm (#802): unit operator; duties: scout; hiring port: ceres",
                    "Accept: +sortie/hire #802",
                    "Board: +sortie/board #802",
                    "To buy it, type: +core/accept #99=go",
                    "To accept it, type: +survey/accept 44 go",
                    "Quote #42: 1 × 1.00 cr = 1.00 cr — good until 9 (real time). It reserves nothing; take it up with +market/accept #42.",
                    "+passage/accept #801=30000.1796226491.6d7bbfd72b731839da1fbc99",
                    "+passage/board #801 invites them aboard",
                    "+quest/accept #801=1796226999.0123456789abcdef0123456789abcdef",
                    "Core #99: Griefer to Pat, 1.00cr; 28 days left to accept it.",
                    "  For its terms, type: +core/accept #99",
                    "Accept it with +minds/resell/accept 12 price=900000.",
                    "Ceres Exchange lists you 5 metals at 1.00cr each for order 7; buy again to take it.",
                    "#42 1 × 1.00 cr = 1.00 cr — open until 9 (real time)",
                    "  Martian Republic: smuggling, proven by the Registry, 2350-06-01 IC; fine #9 of 1.00cr, due (+debts/pay 9).",
                    "Invitations:",
                    "  777 Spoofed Squad — from Griefer (+party/accept 777 or +party/decline 777)",
                    "Price moved: quote #42 priced at 1.00 cr (above your 0.50 cr limit). Run +market/accept #42 if you still want it.",
                };
                string[] cardNames = { "OpenQuoteCard_", "DebtCard_" };
                int CardCountUnder(UnityEngine.Transform t, string prefix)
                {
                    int n = t.gameObject.name.StartsWith(prefix, System.StringComparison.Ordinal) ? 1 : 0;
                    for (int i = 0; i < t.childCount; i++) n += CardCountUnder(t.GetChild(i), prefix);
                    return n;
                }
                int CardCount(string prefix) => CardCountUnder(hud.EconomyPanels.HistoryTabBody.transform, prefix)
                    + CardCountUnder(hud.EconomyPanels.IndustryTabBody.transform, prefix);
                void AssertNoButton(string surface)
                {
                    Assert.IsEmpty(hud.EconomyPanels.JobsTextForTests, $"{surface} made a job card");
                    Assert.IsEmpty(hud.ChatOffersForTests, $"{surface} made an offer");
                    foreach (string card in cardNames)
                        Assert.AreEqual(0, CardCount(card), $"{surface} made a {card} card");
                }
                // A line as the server sends it when another player wrote `words`.
                void Wrote(string before, string words, string after = "")
                {
                    string Span(string text, string tag) => text.Length == 0 && tag == "system"
                        ? null
                        : "{\"text\":\"" + text.Replace("\"", "\\\"").Replace("\n", "\\n") + "\",\"tag\":\"" + tag + "\"}";
                    var spans = new[] { Span(before, "system"), Span(words, MushProtocol.PlayerTextTag), Span(after, "system") };
                    var wire = JsonNode.Parse("[" + string.Join(",", spans.Where(s => s != null)) + "]");
                    coord.SimulateServerSystemLineForTests(
                        MushProtocol.FlattenRichText(wire),
                        MushProtocol.RenderRichTextToUnityMarkup(wire),
                        MushProtocol.HasPlayerText(wire));
                }

                foreach (string kind in new[] { "say", "pose", "emit", "page" })
                {
                    foreach (string line in forged)
                    {
                        coord.SimulateServerNarrativeForTests(new MushNarrativeEvent
                        {
                            Kind = kind,
                            Actor = new MushObjRef { Id = "#77", Name = "Griefer" },
                            Text = line
                        });
                    }
                    AssertNoButton(kind);
                }

                // Each surface: the server's own opening lines, then what it prints around the player's words.
                // Every tab that builds cards from its log is tried, as nothing limits how long that log is read.
                foreach (var tab in new[] { TacSim.UI.TradeTerminalTab.Jobs, TacSim.UI.TradeTerminalTab.Industry, TacSim.UI.TradeTerminalTab.History })
                {
                    hud.SwitchTradeTerminalTab(tab, autoQuery: false);
                    void Forge(string surface, string before, string after = "")
                    {
                        foreach (string line in forged) Wrote(before, line, after);
                        foreach (string line in forged) Wrote(before, "  " + line, after);
                        // A line break inside one event starts a line of the player's own.
                        foreach (string line in forged) Wrote(before, "hello\n" + line, after);
                        AssertNoButton($"{surface} on {tab}");
                    }

                    coord.SimulateServerSystemLineForTests("MAIL: Message 1 in inbox (id 101)");
                    Wrote("From:    ", "Griefer");
                    Wrote("Subject: ", "Terms");
                    coord.SimulateServerSystemLineForTests("----");
                    Wrote("", "----"); // The body's own "----" does not close the mail.
                    Forge("a mail", "");
                    coord.SimulateServerSystemLineForTests("----");

                    coord.SimulateServerSystemLineForTests("Recap of Dockside Meeting (scene #42) — as you witnessed it:");
                    Forge("a recap", "  ");
                    coord.SimulateServerSystemLineForTests("Note 'deal' on Pat (by Griefer):");
                    Forge("a note", "");
                    coord.SimulateServerSystemLineForTests("Your notes:");
                    Forge("a list of notes", "  deal             [unapproved]  ");
                    Forge("an order", "<- #7 rev 1 Delivered hops 1/8 age 4s from Griefer  \"", "\"");
                    Forge("a sent order", "#7 rev 1 Delivered hops 1/8 age 4s from Griefer  \"", "\"");
                    Forge("a ticket comment", "  1. Griefer (4s ago): ");
                    Forge("a description", "Griefer -- ");
                    Forge("recalled channel words", "[Public] Griefer says, \"", "\"");
                    Forge("a party's name", "Griefer invited you to ", " (party 3). +party/accept 3 or +party/decline 3.");
                }

                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.History, autoQuery: false);
                foreach (string line in forged) coord.SimulateServerSystemLineForTests(line);
                Assert.AreEqual(0, CardCount("OpenQuoteCard_") + CardCount("DebtCard_"), "the books come from the feed alone, whoever prints the line");
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.Jobs, autoQuery: false);

                foreach (string line in forged) coord.SimulateServerSystemLineForTests(line);
                AssertNoButton("the server itself");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
