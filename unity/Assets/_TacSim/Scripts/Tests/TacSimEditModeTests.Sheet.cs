using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The character sheet with five tabs. The pages of the dossier take its place, and these go with it.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void LiveSheetVitalsAndUnitChassis_DecodesSchemaGuardsVitalsRevisionsAndRendersUnit()
        {
            // 1. Query::Sheet wire encoding
            string sheetReq = MushProtocol.BuildSheetQueryCommand(9UL);
            var parsedReq = JsonNode.Parse(sheetReq);
            Assert.AreEqual("req", parsedReq.Str("t"));
            Assert.AreEqual(9UL, parsedReq["d"].ULong("id", 0));
            Assert.AreEqual("sheet", parsedReq["d"]["q"].Str("t"));

            using (var ws = new MushWsClient())
            {
                ulong qid = ws.SendSheetQuery();
                Assert.Greater(qid, 0UL);
                Assert.IsTrue(ws.TryDequeueOutbound(out string rawOut));
                StringAssert.Contains("\"sheet\"", rawOut);
            }

            var rootGo = new UnityEngine.GameObject("Wave4PR4_SheetVitalsUnitTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.CharacterSheet);

                // 2. Schema-driven character sheet (`*.sheet`) with dots, track, enum, map, & hidden staff_only field
                bool sheetOk = hud.CharacterSheet.ApplySheetPanel(JsonNode.Parse(@"{
                    ""target"": ""#12"",
                    ""approved"": { ""state"": ""approved"", ""approved"": true },
                    ""schema"": {
                        ""ruleset"": ""demo_ruleset"", ""version"": 2,
                        ""sections"": [
                            {
                                ""id"": ""core"", ""label"": ""Attributes"", ""layout"": ""grid"",
                                ""fields"": [
                                    { ""id"": ""str"", ""label"": ""Strength"", ""ty"": { ""kind"": ""dots"", ""min"": 1, ""max"": 5 }, ""default"": 1 },
                                    { ""id"": ""role"", ""label"": ""Role"", ""ty"": { ""kind"": ""enum"", ""options"": [""pilot"", ""medic""] }, ""default"": ""pilot"" },
                                    { ""id"": ""secret"", ""label"": ""Staff Note"", ""staff_only"": true, ""ty"": { ""kind"": ""text"", ""max_len"": 80 }, ""default"": """" }
                                ]
                            },
                            {
                                ""id"": ""health"", ""label"": ""Tracks"", ""layout"": ""tracks"",
                                ""fields"": [
                                    {
                                        ""id"": ""wound"", ""label"": ""Condition"",
                                        ""ty"": { ""kind"": ""track"", ""size"": { ""fixed"": 4 }, ""levels"": [ { ""id"": ""bruised"", ""label"": ""Bruised"", ""penalty"": 0 }, { ""id"": ""hurt"", ""label"": ""Hurt"", ""penalty"": -1 } ] },
                                        ""default"": []
                                    }
                                ]
                            },
                            {
                                ""id"": ""powers"", ""label"": ""Specialties"", ""layout"": ""map"",
                                ""fields"": [
                                    { ""id"": ""specs"", ""label"": ""Specialties"", ""ty"": { ""kind"": ""map"", ""value"": { ""kind"": ""dots"", ""min"": 0, ""max"": 5 } }, ""default"": {} }
                                ]
                            }
                        ]
                    },
                    ""data"": {
                        ""str"": 4,
                        ""role"": ""pilot"",
                        ""wound"": [""lethal"", ""bashing"", null, null],
                        ""specs"": { ""Gunnery"": 3, ""Astrogation"": 2 }
                    }
                }"));
                Assert.IsTrue(sheetOk);
                Assert.IsNotNull(hud.CharacterSheet.LiveSheet);
                Assert.IsTrue(hud.CharacterSheet.LiveSheet.Approved);
                hud.CharacterSheet.SelectTab(TacSim.UI.CharacterSheetTab.RulesetAndUnit);
                StringAssert.Contains("DEMO_RULESET v2", hud.CharacterSheet.RulesetSheetSnapshot);
                StringAssert.Contains("●●●●○ 4/5", hud.CharacterSheet.RulesetSheetSnapshot);
                StringAssert.Contains("[X][/][ ][ ] Hurt (-1)", hud.CharacterSheet.RulesetSheetSnapshot);
                StringAssert.Contains("Astrogation", hud.CharacterSheet.RulesetSheetSnapshot);
                StringAssert.DoesNotContain("Staff Note", hud.CharacterSheet.RulesetSheetSnapshot, "Unset staff_only fields stripped by server must stay hidden");

                // 3. Monotonic `*.vitals` store: stale revision ignored, revision 0 & subject change & null clear honored
                Assert.IsTrue(hud.CharacterSheet.ApplyVitalsPanel("tactics.vitals", JsonNode.Parse(@"{
                    ""subject"": { ""id"": ""#50"", ""name"": ""Ceres Dray"" }, ""revision"": 5,
                    ""vitals"": [
                        { ""id"": ""heat"", ""label"": ""Thermal"", ""role"": ""pool"", ""state"": ""warn"", ""value"": { ""kind"": ""bounded"", ""current"": 65, ""min"": 0, ""max"": 100 } },
                        { ""id"": ""hull"", ""label"": ""Hull"", ""role"": ""dominant"", ""state"": ""ok"", ""value"": { ""kind"": ""text"", ""text"": ""Nominal"" } }
                    ]
                }")));
                Assert.AreEqual(1, hud.CharacterSheet.LiveVitals.GroupCount);
                StringAssert.Contains("Thermal", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("65/100 (65%)", hud.CharacterSheet.UnitChassisSnapshot);

                // Stale lower revision for same subject MUST be rejected
                Assert.IsFalse(hud.CharacterSheet.ApplyVitalsPanel("tactics.vitals", JsonNode.Parse(@"{
                    ""subject"": { ""id"": ""#50"", ""name"": ""Ceres Dray"" }, ""revision"": 3,
                    ""vitals"": []
                }")));
                // Watermark reset allows next frame after reconnect/world restart
                hud.CharacterSheet.ResetVitalsWatermarks();
                Assert.IsTrue(hud.CharacterSheet.ApplyVitalsPanel("tactics.vitals", JsonNode.Parse(@"{
                    ""subject"": { ""id"": ""#50"", ""name"": ""Ceres Dray"" }, ""revision"": 1,
                    ""vitals"": [
                        { ""id"": ""heat"", ""label"": ""Thermal"", ""role"": ""pool"", ""state"": ""ok"", ""value"": { ""kind"": ""bounded"", ""current"": 10, ""min"": 0, ""max"": 100 } }
                    ]
                }")));
                // Null payload clears group cleanly
                Assert.IsTrue(hud.CharacterSheet.ApplyVitalsPanel("tactics.vitals", JsonNode.Null));
                Assert.AreEqual(0, hud.CharacterSheet.LiveVitals.GroupCount);

                // 4. Tactical Unit Chassis (`tactics.unit`) keyframe
                Assert.IsTrue(hud.CharacterSheet.ApplyUnitChassisPanel(JsonNode.Parse(@"{
                    ""object"": { ""id"": ""#77"", ""name"": ""Line Tank R1"" },
                    ""schema"": ""tacsim:unit:line_tank@1#abc"", ""revision"": 12, ""state"": ""warn"", ""record"": ""HELD"",
                    ""mobility"": { ""mode"": ""tracked"", ""switching"": null, ""modes"": [] },
                    ""cells"": [
                        { ""addr"": ""unit/heat"", ""label"": ""Heat"", ""current"": 340, ""min"": 0, ""max"": 1000, ""state"": ""ok"" },
                        { ""addr"": ""facet/hull/front"", ""label"": ""Front"", ""current"": 72, ""min"": 0, ""max"": 100, ""state"": ""warn"" }
                    ],
                    ""sections"": [
                        { ""id"": ""hull"", ""condition"": ""scarred"", ""state"": ""warn"", ""facets"": [ { ""id"": ""front"", ""cells"": [""facet/hull/front""] } ], ""slots"": [] }
                    ],
                    ""components"": [
                        { ""id"": ""main_gun"", ""definition"": ""railgun"", ""install"": ""turret"", ""condition"": ""operational"", ""state"": ""ok"", ""asset"": false }
                    ],
                    ""capabilities"": [ { ""id"": ""direct_fire"", ""source"": ""main_gun"" } ],
                    ""truncated"": false
                }")));
                Assert.IsNotNull(hud.CharacterSheet.LiveUnitChassis);
                StringAssert.Contains("Line Tank R1", hud.CharacterSheet.UnitChassisSnapshot);
                StringAssert.Contains("scarred", hud.CharacterSheet.UnitChassisSnapshot);
                StringAssert.Contains("front:72/100", hud.CharacterSheet.UnitChassisSnapshot);
                StringAssert.Contains("direct_fire", hud.CharacterSheet.UnitChassisSnapshot);

                hud.CharacterSheet.ResetSessionState();
                Assert.IsNull(hud.CharacterSheet.LiveSheet);
                Assert.IsNull(hud.CharacterSheet.LiveUnitChassis);
                Assert.AreEqual(0, hud.CharacterSheet.LiveVitals.GroupCount);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void CharacterSheetPilotTab_ShowsGuidedTourProgressRoadmapAndNextOfferBetweenSteps()
        {
            var rootGo = new UnityEngine.GameObject("CharacterSheetGuidedRoadmapTestRoot");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();

                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""room_id"": ""#40"",
                    ""room_name"": ""Stickney Concourse"",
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
                hud.CharacterSheet.RefreshContents();

                string summary = hud.CharacterSheet.PilotSummarySnapshot;
                StringAssert.Contains("TOUR [#######-] 7/8", summary);
                StringAssert.Contains("[✓] 1. Co-op Charter", summary);
                StringAssert.Contains("[○] 8. Return Load", summary);
                StringAssert.Contains("NEXT GUIDED (8/8):", summary);
                StringAssert.Contains("Jonas Achterberg-Nkemelu (Receiving Counter)", summary);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void CharacterSheet_ShowsStepBadgeSecondaryTurnInAndGuidedOfferPriority()
        {
            var rootGo = new UnityEngine.GameObject("SheetQuestPriorityTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();

                // 1. Active Step 6/8 tracked quest + secondary ready turn-in + 2 room offers
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""completed"": [{ ""key"": ""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"", ""title"": ""First Papers"" }],
                    ""active"": [
                        {
                            ""key"": ""tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel"",
                            ""title"": ""Stock the Locker"",
                            ""next_step"": ""Buy 10 provisions at Chandlery"",
                            ""can_finish_now"": false,
                            ""checkpoints"": [{ ""id"": ""buy_prov"", ""title"": ""Buy 10 provisions"", ""checked"": false, ""live_ready"": false }]
                        },
                        {
                            ""key"": ""quest.side_ready"",
                            ""title"": ""Dockside Ledger Check"",
                            ""can_finish_now"": true,
                            ""ready_to_finish"": true
                        }
                    ],
                    ""available"": [
                        { ""key"": ""quest.side_offer"", ""title"": ""Barge Sweeping"", ""category"": ""optional"", ""giver_name"": ""Dock Clerk"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"", ""title"": ""Metals Haul"", ""category"": ""guided"", ""giver_name"": ""Ilse"" }
                    ]
                }")));
                hud.CharacterSheet.SetOpen(true);
                string activeSnap = hud.CharacterSheet.PilotSummarySnapshot;
                StringAssert.Contains("[Step 6/8]", activeSnap);
                StringAssert.Contains("[?] READY HERE:", activeSnap);
                StringAssert.Contains("Dockside Ledger Check", activeSnap);
                StringAssert.Contains("[!] 2 OFFERS HERE", activeSnap);

                // 2. Idle with side offer first & guided Step 7/8 second -> prioritizes guided offer with (+1 more) & [Step 7/8]
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""completed"": [{ ""key"": ""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"", ""title"": ""First Papers"" }],
                    ""active"": [],
                    ""available"": [
                        { ""key"": ""quest.side_offer"", ""title"": ""Barge Sweeping"", ""category"": ""optional"", ""giver_name"": ""Dock Clerk"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"", ""title"": ""Metals Haul"", ""category"": ""guided"", ""giver_name"": ""Ilse"" }
                    ]
                }")));
                hud.CharacterSheet.RefreshContents();
                string idleSnap = hud.CharacterSheet.PilotSummarySnapshot;
                StringAssert.Contains("Metals Haul", idleSnap);
                StringAssert.Contains("(+1 more)", idleSnap);
                StringAssert.Contains("[Step 7/8]", idleSnap);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void CharacterSheet_SurfacesHoldPreflightReadinessAndMasteryJobsHint()
        {
            var rootGo = new UnityEngine.GameObject("CharacterSheetPreflightAndMasteryTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);

                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 2000,
                            ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000,
                            ""tank_limit_kg"": 80000,
                            ""stores_days"": 0,
                            ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:carbon_ore"", ""label"": ""Carbon Ore"", ""qty"": 2 }]
                        }
                    }
                }"));

                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore"",
                        ""title"": ""Deliver Your Mined Ore to Market"",
                        ""next_step"": ""Restock fuel and provisions, then sail to Stickney Yards."",
                        ""checkpoints"": [{
                            ""id"": ""sell_carbon_ore"",
                            ""title"": ""Sell 1t carbon_ore at Stickney Yards"",
                            ""instructions"": ""Fly to Stickney Yards (+ship/plan stickney) and +market/sell carbon_ore."",
                            ""checked"": false,
                            ""live_ready"": false
                        }]
                    }],
                    ""available"": [],
                    ""completed"": []
                }")));
                hud.CharacterSheet.SetOpen(true);
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("[HOLD READY] CARBON ORE: 2/1 u", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("[PROVISIONS SHORT] Fuel 12/1 t · Provisions 0/1 d (1 d short) → Stickney Yards", hud.CharacterSheet.PilotSummarySnapshot);

                // All 7 steps complete -> Corridor Captain Pilot tab includes Jobs Board: +market/jobs
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [],
                    ""available"": [],
                    ""completed"": [
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"", ""title"": ""S1"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel"", ""title"": ""S2"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"", ""title"": ""S3"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_04_return_haul"", ""title"": ""S4"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"", ""title"": ""S5"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"", ""title"": ""S6"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore"", ""title"": ""S7"" }
                    ]
                }")));
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("CORRIDOR CAPTAIN (8/8)", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("+market/jobs", hud.CharacterSheet.PilotSummarySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void CharacterSheetPilotTab_ShowsStowageAwareNextCmdCargoPreflightAndStep6RigRecovery()
        {
            var rootGo = new UnityEngine.GameObject("SheetNextCmdPreflightTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);
                hud.CharacterSheet.SetOpen(true);

                // 1. Step 6 with fuel & stores OK but 0/5 metals -> [CARGO MISSING] | metals 0/5! + NEXT CMD: Buy Cargo (+market/list)
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""listings"": [],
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
                hud.QuestJournal.ObserveRigStatus(RigOut);
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""completed"": [
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"", ""title"": ""S1"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"", ""title"": ""S2"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"", ""title"": ""S3"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore"", ""title"": ""S4"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel"", ""title"": ""S2"" }
                    ],
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"",
                        ""title"": ""Metals Down the Corridor"",
                        ""next_step"": ""Buy 5t metals at Ceres Exchange and deliver to Stickney Yards"",
                        ""checkpoints"": [{
                            ""id"": ""deliver_metals"",
                            ""title"": ""Buy and deliver 5t metals to Stickney Yards"",
                            ""instructions"": ""Buy 5t metals (+market/buy metals 5) then sail to Stickney Yards (+ship/plan stickney) and sell."",
                            ""checked"": false, ""live_ready"": false
                        }]
                    }],
                    ""available"": []
                }")));
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("[CARGO MISSING] ✗ metals 0/5 → Stickney Yards", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("NEXT CMD:</b></color> Buy Cargo (+market/list)", hud.CharacterSheet.PilotSummarySnapshot);

                // 2. Step 6 with 5t metals loaded -> [READY TO LEAVE] + NEXT CMD: Plan Stickney Yards (+ship/plan stickney)
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 5000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 10000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:metals"", ""label"": ""Metals"", ""qty"": 5 }]
                        }
                    }
                }"));
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("[READY TO LEAVE] Fuel 10/1 t · Provisions 10/1 d → Stickney Yards", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("NEXT CMD:</b></color> Plan Stickney Yards (+ship/plan stickney)", hud.CharacterSheet.PilotSummarySnapshot);

                // 3. Step 3 post-mine with 0t ore stowed -> [RECOVER RIG FIRST] + NEXT CMD: Recover Rig (+tv/1 recover go)
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""listings"": [],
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
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""completed"": [
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"", ""title"": ""S1"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"", ""title"": ""S5"" }
                    ],
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Prospect the Surface"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""next_step"": ""Recover rig and return carbon_ore to Ceres Exchange"",
                        ""checkpoints"": [
                            { ""id"": ""buy_license"", ""title"": ""License"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""lease_rig"", ""title"": ""Lease"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""scan_site"", ""title"": ""Scan"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""sound_pocket"", ""title"": ""Sound"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""return_exchange"", ""title"": ""Return to Ceres Exchange"", ""checked"": false, ""live_ready"": false }
                        ]
                    }],
                    ""available"": []
                }")));
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("[RECOVER RIG FIRST] CARBON ORE: 0/1 t (run +tv/1 recover go)", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("NEXT CMD:</b></color> Recover Rig (+tv/1 recover go)", hud.CharacterSheet.PilotSummarySnapshot);

                // 4. Step 3 after rig recovery (1t carbon_ore stowed) -> [ORE HOLD READY] + NEXT CMD: Plan Ceres Freeport
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""listings"": [],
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
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("[ORE HOLD READY] CARBON ORE: 1/1 t", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("NEXT CMD:</b></color> Plan Ceres Freeport (+ship/plan ceres)", hud.CharacterSheet.PilotSummarySnapshot);

                // 5. Tracked quest ready to turn in here -> [?] READY TO TURN IN HERE
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel"",
                        ""title"": ""Stock the Locker and Tanks"",
                        ""ready_to_finish"": true,
                        ""can_finish_now"": true,
                        ""finish_cmd"": ""+quest/finish #18=tok"",
                        ""checkpoints"": []
                    }],
                    ""available"": [],
                    ""completed"": []
                }")));
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("[?] READY TO TURN IN HERE", hud.CharacterSheet.PilotSummarySnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void CharacterSheet_ShowsQuestHoldReadinessRigRecoveryAlertAndBetweenStepsOffPortSail()
        {
            var rootGo = new UnityEngine.GameObject("CharacterSheetQuestHoldAndSailTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);

                var tradeState = new TacSimTradeAndShipState();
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
                hud.BindTradeState(tradeState); tradeState.PickTrip("stickney");
                hud.CharacterSheet.SetOpen(true);

                // 1. Step 3 post-mine with 0t carbon_ore -> coral #FF7766 [RECOVER RIG FIRST] on BOTH Pilot and Ship & Cargo tabs, no premature [READY TO LEAVE]
                hud.QuestJournal.ObserveRigStatus(RigOut);
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""next_step"": ""Recover rig and return to Ceres Exchange"",
                        ""checkpoints"": [
                            { ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""checked"": true, ""live_ready"": true },
                            { ""id"": ""return_exchange"", ""title"": ""Return to Ceres Freeport"", ""instructions"": ""+ship/plan ceres"", ""room_entry"": ""room.c07_exchange"", ""checked"": false, ""live_ready"": false }
                        ]
                    }],
                    ""available"": [], ""completed"": []
                }")));
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("[RECOVER RIG FIRST]", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("#FF7766", hud.CharacterSheet.PilotSummarySnapshot);
                Assert.IsFalse(hud.CharacterSheet.PilotSummarySnapshot.Contains("[READY TO LEAVE]"));
                StringAssert.Contains("QUEST LOGISTICS [Step 4/8]", hud.CharacterSheet.ShipOrdersSnapshot);
                StringAssert.Contains("[RECOVER RIG FIRST]", hud.CharacterSheet.ShipOrdersSnapshot);
                StringAssert.Contains("#FF7766", hud.CharacterSheet.ShipOrdersSnapshot);

                // 1b. After rig recovery (1t carbon_ore stowed) -> emerald #55EE99 [ORE HOLD READY] + [READY TO LEAVE] on Ship & Cargo tab
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""listings"": [],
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
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("[ORE HOLD READY]", hud.CharacterSheet.ShipOrdersSnapshot);
                StringAssert.Contains("[READY TO LEAVE]", hud.CharacterSheet.ShipOrdersSnapshot);

                // 2. Between steps at an off-port venue (Step 6 done, at Ceres while Step 7 giver Jonas is at Stickney) -> Sail cue on BOTH Pilot and Ship & Cargo tabs
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1, ""active"": [], ""available"": [],
                    ""completed"": [
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll"", ""title"": ""1"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"", ""title"": ""S2"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"", ""title"": ""S3"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_07_sell_mined_ore"", ""title"": ""S4"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel"", ""title"": ""2"" },
                        { ""key"": ""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"", ""title"": ""3"" }
                    ]
                }")));
                hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("+ship/plan stickney", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("Stickney Yards", hud.CharacterSheet.PilotSummarySnapshot);
                StringAssert.Contains("NEXT GUIDED (8/8)", hud.CharacterSheet.ShipOrdersSnapshot);
                StringAssert.Contains("+ship/plan stickney", hud.CharacterSheet.ShipOrdersSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void CharacterSheet_GuardsPrematureStep6ReadyTurnInUntilOreStowed()
        {
            var rootGo = new UnityEngine.GameObject("CharacterSheetStep6GuardTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);
                hud.CharacterSheet.BindQuestJournal(hud.QuestJournal);

                // 1. Step 3 active with ReadyToFinish=true while 0t ore stowed
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""listings"": [],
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
                hud.QuestJournal.ObserveRigStatus(RigOut);
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""turn_in_name"": ""Rosalind Qureshi-Mbeki"",
                        ""next_room_entry"": ""room.c07_exchange"",
                        ""next_step"": ""Recover rig and return to Ceres Exchange"",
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
                hud.CharacterSheet.RefreshContents();

                string blocked = hud.CharacterSheet.PilotSummarySnapshot;
                StringAssert.Contains("<color=#FF7766>[RECOVER RIG FIRST]</color>", blocked);
                StringAssert.Contains("<color=#FF7766><b>NEXT CMD:</b></color> Recover Rig (+tv/1 recover go)", blocked);
                StringAssert.Contains("[▸] 4. Surface Mining", blocked);
                Assert.IsFalse(blocked.Contains("[?] 4. Surface Mining"), "Roadmap must not show [?] before rig recovery:\n" + blocked);
                Assert.IsFalse(blocked.Contains(" [READY]"), "Must suppress premature [READY]:\n" + blocked);
                Assert.IsFalse(blocked.Contains("[?] READY TO TURN IN HERE"), "Must suppress premature turn-in banner:\n" + blocked);
                Assert.IsFalse(blocked.Contains("[READY TO LEAVE]"), "Must suppress premature [READY TO LEAVE]:\n" + blocked);

                // 2. Rig recovered (1t carbon_ore stowed) -> [READY], [?] 4. Surface Mining, and [?] READY TO TURN IN HERE
                // The rig is home and the player stands with the quest giver.
                hud.QuestJournal.LatestPanel.Active[0].CanFinishNow = true;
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
                hud.CharacterSheet.RefreshContents();

                string ready = hud.CharacterSheet.PilotSummarySnapshot;
                StringAssert.Contains(" [READY]", ready);
                StringAssert.Contains("[?] 4. Surface Mining", ready);
                StringAssert.Contains("[?] READY TO TURN IN HERE", ready);
                Assert.IsFalse(ready.Contains("[RECOVER RIG FIRST]"), "Must clear [RECOVER RIG FIRST] once ore stowed:\n" + ready);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void Wave187_CharacterSheetLiveCorridorReadinessAndVoyageEtaWithoutQuest()
        {
            PassageFeed.Need("stickney", 50, 5, 356_451);
            var rootGo = new UnityEngine.GameObject("Wave187Root");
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
                                ""full"": { ""burn_t"": 45, ""crew_days"": 5, ""total_s"": 356451 },
                                ""loaded"": { ""burn_t"": 50, ""crew_days"": 5, ""total_s"": 356451 }
                            }
                        ]
                    }
                }")));
                coord.TradeState.SelectedDestinationPort = "stickney";

                // 1. Sandbox captain (no quest) with low fuel (10/50t) & low stores (2/5d) + 30t Metals/10t Water Ice ->
                //    Ship & Cargo tab shows Corridor Readiness -> Stickney Yards with exact deficits, real ETA, & Cargo ~10400cr
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#107"", ""hull_name"": ""Drift Kestrel"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 40000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 10000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 2, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 30 },
                                { ""good"": ""water_ice"", ""label"": ""Water Ice"", ""qty"": 10 }
                            ]
                        }
                    }
                }"));
                coord.Hud.CharacterSheet.SetOpen(true);
                coord.Hud.CharacterSheet.SelectTab(TacSim.UI.CharacterSheetTab.ShipCargo);
                StringAssert.Contains("Corridor Readiness:", coord.Hud.CharacterSheet.ShipOrdersSnapshot);
                StringAssert.Contains("[FUEL AND PROVISIONS SHORT] Fuel 10/50 t (40 t short)", coord.Hud.CharacterSheet.ShipOrdersSnapshot);
                StringAssert.Contains("Provisions 2/5 d (3 d short) → Stickney Yards", coord.Hud.CharacterSheet.ShipOrdersSnapshot);
                StringAssert.Contains("4.1 IC days, ~4h 08m real", coord.Hud.CharacterSheet.ShipOrdersSnapshot);
                StringAssert.Contains("Cargo ~10400cr", coord.Hud.CharacterSheet.ShipOrdersSnapshot);

                // 2. Fueled & stocked -> [READY TO LEAVE] -> Stickney Yards
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"",
                    ""ship"": {
                        ""hull_id"": ""#107"", ""hull_name"": ""Drift Kestrel"", ""docked"": true, ""port"": ""ceres"",
                        ""stowage"": {
                            ""cargo_kg"": 40000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 55000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 10, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 30 },
                                { ""good"": ""water_ice"", ""label"": ""Water Ice"", ""qty"": 10 }
                            ]
                        }
                    }
                }"));
                coord.Hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("[READY TO LEAVE] Fuel 55/50 t · Provisions 10/5 d → Stickney Yards", coord.Hud.CharacterSheet.ShipOrdersSnapshot);

                // 3. Under Way -> Voyage Under Way with hauling manifest payday
                coord.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": """",
                    ""ship"": {
                        ""hull_id"": ""#107"", ""hull_name"": ""Drift Kestrel"", ""docked"": false, ""berth_state"": ""under_way"",
                        ""voyage"": {
                            ""status"": ""under_way"", ""origin"": ""Ceres Freeport"", ""destination"": ""Stickney Yards"",
                            ""leg"": 1, ""legs"": 1, ""eta_ic_days"": ""4.1"", ""eta_real_s"": 14852, ""progress_permille"": 350, ""summary"": ""Under way""
                        },
                        ""stowage"": {
                            ""cargo_kg"": 40000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 40000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 9, ""stores_limit_days"": 120,
                            ""items"": [
                                { ""good"": ""metals"", ""label"": ""Metals"", ""qty"": 30 },
                                { ""good"": ""water_ice"", ""label"": ""Water Ice"", ""qty"": 10 }
                            ]
                        }
                    }
                }"));
                coord.Hud.CharacterSheet.RefreshContents();
                StringAssert.Contains("Under way for Stickney Yards · leg 1 of 1", coord.Hud.CharacterSheet.ShipOrdersSnapshot);
                StringAssert.Contains("Hauling 30t Metals + 10t Water Ice (~10400cr)", coord.Hud.CharacterSheet.ShipOrdersSnapshot);
            }
            finally
            {
                coord?.Hud?.QuestJournal?.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                    @"{ ""schema"": 1, ""active"": [], ""available"": [], ""completed"": [] }")));
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void WaveN_CharacterSheetCustomizer_SavesSyncedProfileAndSupportsAstraAndCeleste()
        {
            var rootGo = new UnityEngine.GameObject("CustomizerSheetTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.CharacterSheet.SetOpen(true);

                TacSim.Core.TacSimAvatarProfile saved = null;
                hud.CharacterSheet.OnAvatarProfileSaved += p => saved = p;

                hud.CharacterSheet.ApplyAvatarChoice(TacSim.Core.PlayerAvatarPreset.StellarGirlCeleste, notify: true);
                Assert.AreEqual(TacSim.Core.PlayerAvatarPreset.StellarGirlCeleste, hud.CharacterSheet.SelectedAvatar);

                hud.CharacterSheet.CycleHair(1);
                hud.CharacterSheet.SetHairColor(8);
                hud.CharacterSheet.ToggleGear(TacSim.Core.AvatarGearFlags.OuterLayer);
                hud.CharacterSheet.SetPrimarySuitHex("9c2b34");
                Assert.IsTrue(hud.CharacterSheet.HasUnsavedAvatarChanges);
                Assert.AreEqual(("PREVIEW ONLY. Press SAVE to keep this look.", true), hud.CharacterSheet.AvatarSaveSnapshot);

                hud.CharacterSheet.SaveAndSyncCurrentAvatar();
                Assert.AreEqual(("SAVING...", true), hud.CharacterSheet.AvatarSaveSnapshot, "the server can refuse it");
                hud.CharacterSheet.AdoptServerAvatar(saved, saved.ToWireSpec());
                Assert.AreEqual(("SAVED. This is the look others see.", false), hud.CharacterSheet.AvatarSaveSnapshot);
                Assert.IsNotNull(saved);
                Assert.AreEqual(TacSim.Core.PlayerAvatarPreset.StellarGirlCeleste, saved.Archetype);
                Assert.AreEqual(1, saved.Hair);
                Assert.AreEqual(8, saved.HairColor);
                Assert.AreEqual(5, saved.Outfit);
                Assert.AreEqual("9c2b34", saved.PrimaryHex);
                Assert.IsFalse(hud.CharacterSheet.HasUnsavedAvatarChanges);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void TacticalHudAndSheet_CharacterSheetTabsAndAvatarSwap()
        {
            var rootGo = new UnityEngine.GameObject("TacticalHudAndSheetTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                Assert.IsNotNull(hud.CharacterSheet, "BuildHud must wire [C] Character/Ship Sheet modal");
                var spaceGo = new UnityEngine.GameObject("SpaceTest");
                spaceGo.transform.SetParent(rootGo.transform, false);
                var space = spaceGo.AddComponent<TacSim.Space.SpaceFlightController>();
                space.BuildSpaceStage(null);
                space.ApplyHolotankFeed(JsonNode.Parse(@"{
                    ""own"": { ""id"": ""own1"", ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
                    ""contacts"": [{ ""id"": ""V1"", ""label"": ""Vanguard"", ""x_km"": 12, ""y_km"": 4, ""z_km"": 0, ""iff"": ""hostile"" }],
                    ""rocks"": [{ ""id"": ""A"", ""x_km"": -5, ""y_km"": 2, ""z_km"": 0 }]
                }"));
                space.ApplyCockpitWithOrders(JsonNode.Parse(@"{
                    ""throttle_permille"": 500,
                    ""emcon"": ""ghost"",
                    ""fire"": {
                        ""lock"": { ""ship_id"": ""V1"", ""label"": ""Vanguard"", ""range_m"": 12600, ""facet"": ""left"" },
                        ""mounts"": [{ ""id"": ""L1"", ""family"": ""laser"", ""state"": ""ready"", ""damage_at_lock"": 42 }]
                    }
                }"));

                var surfaceGo = new UnityEngine.GameObject("SurfaceTest");
                surfaceGo.transform.SetParent(rootGo.transform, false);
                var surface = surfaceGo.AddComponent<TacSim.Surface.SurfaceMiningController>();
                surface.BuildSurfaceStage(null, "occator_rim");
                surface.EnterSurfaceMode();

                var arenaGo = new UnityEngine.GameObject("ArenaTest");
                arenaGo.transform.SetParent(rootGo.transform, false);
                var arena = arenaGo.AddComponent<TacSim.Arena.OocArenaController>();
                arena.BuildArenaTerrain(null, null);
                arena.State.Callsign = "R1";
                arena.State.ArmorFrontPct = 82;
                arena.State.ArmorLeftPct = 44;
                arena.State.ArmorRearPct = 20;
                arena.State.Heat = 650;
                arena.State.HeatMax = 1000;
                arena.State.LockedDesignator = "B1";
                arena.State.LockHitPercent = 73;
                arena.State.Contacts.Add(new TacSim.Arena.ArenaContactState
                {
                    Designator = "B1",
                    ClassLabel = "line_tank",
                    Party = "B",
                    Friendly = false,
                    CellX = 12,
                    CellY = 14,
                    RangeM = 480f
                });

                var trade = new TacSim.World.TacSimTradeAndShipState();

                // Character/Ship Sheet tabs, live avatar swap event, live mount readout & ESC close
                hud.CharacterSheet.BindSources(trade, space, surface, arena);
                hud.CharacterSheet.SetPilotContext("Captain Vance", "Ceres Freeport", "Phoenix", TacSim.Core.TacSimActiveStage.ShipHelmSeated);
                hud.CharacterSheet.SetOpen(true);
                Assert.IsTrue(hud.CharacterSheet.IsOpen);
                Assert.IsTrue(hud.IsModalOpen, "Open CharacterSheet must report IsModalOpen=true");
                StringAssert.Contains("Captain Vance", hud.CharacterSheet.PilotSummarySnapshot);

                TacSim.Core.PlayerAvatarPreset? swapped = null;
                hud.CharacterSheet.OnAvatarPresetSelected += p => swapped = p;
                hud.CharacterSheet.ApplyAvatarChoice(TacSim.Core.PlayerAvatarPreset.CyberpunkStreetFighterMale, notify: true);
                Assert.AreEqual(TacSim.Core.PlayerAvatarPreset.CyberpunkStreetFighterMale, swapped);

                hud.CharacterSheet.SelectTab(TacSim.UI.CharacterSheetTab.SpaceFit);
                Assert.AreEqual(TacSim.UI.CharacterSheetTab.SpaceFit, hud.CharacterSheet.ActiveTab);
                StringAssert.Contains("L1", hud.CharacterSheet.SpaceMountsSnapshot);
                StringAssert.Contains("READY", hud.CharacterSheet.SpaceMountsSnapshot);

                Assert.IsTrue(hud.TryCloseTopmostModal(), "ESC must close CharacterSheet modal");
                Assert.IsFalse(hud.CharacterSheet.IsOpen);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void ReviewPR5_B54_UnsavedDraftRevert()
        {
            var rootGo = new UnityEngine.GameObject("ReviewPR5_Avatars_Root");
            try
            {
                // B-54: Closing CharacterSheet with an unsaved draft reverts preview back to committed profile
                var sheet = rootGo.AddComponent<TacSim.UI.TacSimCharacterSheet>();
                sheet.BuildModal(rootGo.transform, null);
                var committed = TacSimAvatarProfile.CreateDefault(PlayerAvatarPreset.StellarGirlAstra);
                committed.HairColor = 1;
                committed.PrimaryHex = "336699";
                sheet.SetAvatarProfile(committed, markSynced: true);
                string committedWire = committed.ToWireSpec();

                TacSimAvatarProfile lastPreviewed = null;
                sheet.OnAvatarProfilePreviewed += p => lastPreviewed = p;
                sheet.SetOpen(true);
                sheet.SetHairColor(4);
                sheet.SetPrimarySuitHex("FF5522");
                Assert.AreNotEqual(committedWire, sheet.CurrentAvatarProfile.ToWireSpec());
                Assert.AreNotEqual(committedWire, lastPreviewed?.ToWireSpec());

                sheet.SetOpen(false);
                Assert.AreEqual(committedWire, sheet.CurrentAvatarProfile.ToWireSpec(),
                    "B-54: Closing sheet without saving must revert draft to committed avatar");
                Assert.AreEqual(committedWire, lastPreviewed?.ToWireSpec(),
                    "B-54: Closing sheet without saving must re-preview committed avatar on 3D character");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
