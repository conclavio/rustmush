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
    /// <summary>The way to the Co-op yard and the refit there.</summary>
    public sealed partial class TacSimEditModeTests
    {
        [Test]
        public void ExchangeModal_GuidesStep5RefitHoldClearingAndWorksRefitHandoff()
        {
            var rootGo = new UnityEngine.GameObject("ExchangeStep5RefitClearingTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);

                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"",
                        ""title"": ""Refit the Dray for Surface Mining"",
                        ""next_room_entry"": ""room.c05_registry"",
                        ""checkpoints"": [{
                            ""id"": ""refit_dray_p"",
                            ""title"": ""Refit your Dray into a Dray-P prospector"",
                            ""instructions"": ""Empty cargo and provisions, then run +coop/refit prospector."",
                            ""checked"": false,
                            ""live_ready"": false
                        }]
                    }],
                    ""available"": [],
                    ""completed"": []
                }")));

                // 1. Stowed 2t metals + 8d provisions -> [REFIT PREP] banner, 2 matching bids sorted to top
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""listings"": [
                        { ""id"": 901, ""side"": ""bid"", ""good"": ""tacsim:silicates"", ""item"": ""Silicates"", ""vendor"": ""Ceres Works"", ""qty"": 20, ""unit_price_minor"": 1200, ""unit_price"": ""12 cr"", ""funded"": true },
                        { ""id"": 902, ""side"": ""bid"", ""good"": ""tacsim:provisions"", ""item"": ""Provisions"", ""vendor"": ""Co-op Chandlery"", ""qty"": 30, ""unit_price_minor"": 400, ""unit_price"": ""4 cr"", ""funded"": true },
                        { ""id"": 903, ""side"": ""bid"", ""good"": ""tacsim:metals"", ""item"": ""Metals"", ""vendor"": ""Ceres Exchange"", ""qty"": 25, ""unit_price_minor"": 900, ""unit_price"": ""9 cr"", ""funded"": true }
                    ],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 2000,
                            ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 15000,
                            ""tank_limit_kg"": 80000,
                            ""stores_days"": 8,
                            ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:metals"", ""label"": ""Metals"", ""qty"": 2 }]
                        }
                    }
                }"));
                hud.OpenTerminal(TacSim.UI.TradeTerminalTab.Exchange, view: TacSim.UI.TacSimTradeView.Wanted);
                hud.RefreshTradeTerminal();

                Assert.IsTrue(hud.IsExchangeQuestBannerVisible);
                StringAssert.Contains("empty the hold first · 2 t left", hud.ExchangeQuestBannerText);
                StringAssert.Contains("Refit the Dray for Surface Mining", hud.ExchangeQuestBannerText);
                Assert.AreEqual(1, hud.HighlightedQuestListingCount);
                Assert.AreEqual(903UL, hud.FirstExchangeListingIdSnapshot, "Matching cargo refit-clear bid must sort ahead of unrelated bids");
                Assert.AreEqual("Show what is aboard", hud.ExchangeSailJumpLabelSnapshot);

                // 2. Cargo cleared (provisions & propellant stay) -> [REFIT HOLD CLEAR], and a button that shows the Co-op's yard
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true,
                    ""venue"": ""ceres"",
                    ""listings"": [
                        { ""id"": 901, ""side"": ""bid"", ""good"": ""tacsim:silicates"", ""item"": ""Silicates"", ""vendor"": ""Ceres Works"", ""qty"": 20, ""unit_price_minor"": 1200, ""unit_price"": ""12 cr"", ""funded"": true }
                    ],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 0,
                            ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 15000,
                            ""tank_limit_kg"": 80000,
                            ""stores_days"": 8,
                            ""stores_limit_days"": 120,
                            ""items"": []
                        }
                    }
                }"));
                hud.RefreshTradeTerminal();

                Assert.IsTrue(hud.IsExchangeQuestBannerVisible);
                StringAssert.Contains("the hold is empty.", hud.ExchangeQuestBannerText);
                Assert.IsTrue(hud.IsExchangeSailJumpVisible);
                StringAssert.Contains("The Co-op's yard says whether it refits the ship now.", hud.ExchangeQuestBannerText);
                StringAssert.DoesNotContain("Ready for", hud.ExchangeQuestBannerText);
                Assert.AreEqual("Show the Co-op yard", hud.ExchangeSailJumpLabelSnapshot);
                hud.JumpFromExchangeToRefitYard();
                Assert.AreEqual(TacSim.UI.TradeTerminalTab.Industry, hud.ActiveTradeTab);
                Assert.AreEqual(TacSim.UI.TacSimEconomyParsers.IndustryCatalogCategory.Drydock, hud.EconomyPanels.SelectedIndustryCategory);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void IndustryAndRegistry_GuardStep5RefitWithClearHoldExchangeHandoff()
        {
            var rootGo = new UnityEngine.GameObject("Step5RefitClearHoldGuardTest");
            try
            {
                var hud = rootGo.AddComponent<TacSim.UI.TacSimHudController>();
                hud.BuildHud();
                hud.ShowLoginOverlay(false);
                var tradeState = new TacSimTradeAndShipState();
                hud.BindTradeState(tradeState);
                var emitted = new List<string>();
                hud.OnCommandSubmitted += c => emitted.Add(c);

                hud.OpenTradeAndSailingModal("CERES", openSailingTab: false);
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.Industry, autoQuery: false);

                // 1. Step 2 Refit with cargo & stores aboard -> [CLEAR HOLD FIRST] + CLEAR HOLD AT EXCHANGE switches to Exchange tab & emits +market/list
                tradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{
                    ""enabled"": true, ""venue"": ""ceres"", ""listings"": [],
                    ""ship"": {
                        ""hull_id"": ""#99"",
                        ""stowage"": {
                            ""cargo_kg"": 2000, ""cargo_limit_kg"": 100000,
                            ""tank_kg"": 12000, ""tank_limit_kg"": 80000,
                            ""stores_days"": 4, ""stores_limit_days"": 120,
                            ""items"": [{ ""good"": ""tacsim:metals"", ""label"": ""Metals"", ""qty"": 2 }]
                        }
                    }
                }"));
                hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector"",
                        ""title"": ""Refit the Dray for Surface Mining"",
                        ""next_room_entry"": ""room.c05_registry"",
                        ""checkpoints"": [{
                            ""id"": ""refit_dray_p"",
                            ""title"": ""Refit Dray into Dray-P"",
                            ""instructions"": ""Empty cargo & stores then +coop/refit prospector."",
                            ""checked"": false, ""live_ready"": false
                        }]
                    }],
                    ""available"": [], ""completed"": []
                }")));

                Assert.IsTrue(hud.EconomyPanels.IsIndustryQuestBannerVisible);
                StringAssert.Contains("[CLEAR HOLD FIRST]", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                StringAssert.Contains("[Step 2/8]", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                Assert.AreEqual("CLEAR HOLD AT EXCHANGE", hud.EconomyPanels.IndustryQuestButtonLabelForTests);
                Assert.IsTrue(hud.EconomyPanels.TriggerIndustryQuestActionForTests());
                Assert.AreEqual(TacSim.UI.TradeTerminalTab.Exchange, hud.ActiveTradeTab);
                Assert.IsFalse(emitted.Contains("+market/list"), "the board asks its feed");
                Assert.IsFalse(emitted.Contains("+coop/refit prospector"), "Must not emit refit while hold has cargo/stores");

                // Registry quick actions highlight [Q] Clear Hold (Exchange) while blocked
                hud.RefreshContextualQuickActions("room.c05_registry", isSeatedAtHelm: false);
                bool hasClearQ = false;
                bool hasRefitQ = false;
                for (int i = 0; i < hud.QuickActionSlotCount; i++)
                {
                    string lbl = hud.GetQuickActionLabelForTests(i);
                    if (lbl == "[!] Clear the hold") hasClearQ = true;
                    if (lbl == "[Q] Co-op yard") hasRefitQ = true;
                }
                Assert.IsTrue(hasClearQ, "Registry quick actions should badge [Q] Clear Hold (Exchange) while hold is non-empty");
                Assert.IsFalse(hasRefitQ, "Registry quick actions should not badge [Q] Refit Dray-P while hold is non-empty");

                // 2. Empty hold & stores (12t propellant OK) -> [HOLD CLEAR] + the way to the yard & [Q] Refit Dray-P
                emitted.Clear();
                hud.SwitchTradeTerminalTab(TacSim.UI.TradeTerminalTab.Industry, autoQuery: false);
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
                hud.RefreshTradeTerminal();
                StringAssert.Contains("[HOLD CLEAR]", hud.EconomyPanels.IndustryQuestBannerTextForTests);
                Assert.AreEqual("SHOW THE CO-OP YARD", hud.EconomyPanels.IndustryQuestButtonLabelForTests);
                Assert.IsTrue(hud.EconomyPanels.TriggerIndustryQuestActionForTests());
                Assert.IsFalse(emitted.Contains("+coop/refit prospector"));

                hud.RefreshContextualQuickActions("room.c05_registry", isSeatedAtHelm: false);
                bool readyRefitQ = false;
                for (int i = 0; i < hud.QuickActionSlotCount; i++)
                {
                    if (hud.GetQuickActionLabelForTests(i) == "[Q] Co-op yard")
                        readyRefitQ = true;
                }
                Assert.IsTrue(readyRefitQ, "Registry quick actions should badge [Q] Refit Dray-P once hold is clear");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
