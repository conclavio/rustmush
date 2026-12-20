using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave RJ: Space Combat Bubble, Derelict Window & 4-Mount Arsenal + Port Law, Private-Sale Whistleblower & Polity Quarantine.
    /// </summary>
    public sealed class TacSimWaveRJSpaceBubbleAndLawSecurityTests
    {
        private static TacSimTradeAndShipState BuildWaveRJTradeFixture(string venue = "ceres")
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true,
                ""venue"": ""{venue}"",
                ""credits_minor"": 500000,
                ""balance_text"": ""5,000.00cr"",
                ""listings"": [],
                ""ship"": {{
                    ""hull_id"": ""#12"",
                    ""hull_name"": ""Salt Moth"",
                    ""hull_class"": ""corvette"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void SpaceBubbleAndWeaponsRulesAdvisor_ReportsDerelictWindowAndFourMountCounterplay()
        {
            var space = TacSimEconomyParsers.BuildSpaceBubbleAndWeaponsRulesAdvisor(BuildWaveRJTradeFixture());
            Assert.AreEqual("space_bubble_rules_ready", space.Status);
            Assert.AreEqual(100000, space.BubbleHalfExtentKm);
            Assert.AreEqual(250, space.MaxSubstepMs);
            Assert.AreEqual(48, space.DerelictLifeSupportHours);
            Assert.AreEqual(3, space.SectionCount);
            Assert.AreEqual(5, space.FacetBandCount);
            Assert.AreEqual(4, space.MountFamilyCount);
            Assert.IsFalse(space.ShipsPermadeathOnDisable);
            Assert.IsFalse(space.PdcStopsSpinalSlugs);
            Assert.IsTrue(space.LaserSupportsDefenseMode);
            Assert.AreEqual(3, space.Rules.Count);
            Assert.AreEqual("+ship", space.CheckShipCommand);
            Assert.AreEqual("+bay ship", space.CheckBayCommand);
            Assert.AreEqual("+chart", space.CheckChartCommand);
        }

        [Test]
        public void PortLawAndSecurityJurisdictionAdvisor_ReportsWhistleblowerBountyAndPolityGeography()
        {
            var law = TacSimEconomyParsers.BuildPortLawAndSecurityJurisdictionAdvisor(BuildWaveRJTradeFixture());
            Assert.AreEqual("port_law_jurisdiction_ready", law.Status);
            Assert.AreEqual(16, law.MaxReceiptsPerParty);
            Assert.AreEqual(24, law.ReportWindowIcHours);
            Assert.AreEqual(200, law.ReporterFineSharePermille);
            Assert.AreEqual(64, law.MaxOffenseRowsPerPolity);
            Assert.AreEqual(256, law.MaxMirroredClaims);
            Assert.IsTrue(law.PrivateOffersBypassPublicBoardGate);
            Assert.IsTrue(law.OffenseBindsOnlyAtProvingPolity);
            Assert.IsTrue(law.ReporterIdentityProtected);
            Assert.IsTrue(law.ReportingBuyerHandsOverGoods);
            Assert.AreEqual(3, law.Rules.Count);
            Assert.AreEqual("+market", law.CheckMarketCommand);
            Assert.AreEqual("+salvage", law.CheckSalvageCommand);
            Assert.AreEqual("+survey", law.CheckSurveyCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveRJButtonsAndResetsState()
        {
            var root = new GameObject("WaveRJRoot");
            try
            {
                var trade = BuildWaveRJTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSpaceBubbleWeapons);
                Assert.AreEqual("space_bubble_rules_ready", panels.LatestSpaceBubbleWeapons.Status);
                Assert.IsNotNull(panels.LatestPortLawSecurity);
                Assert.AreEqual("port_law_jurisdiction_ready", panels.LatestPortLawSecurity.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_bubble_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_bubble_bay", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("space_bubble_chart", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("law_security_market", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("law_security_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("law_security_survey", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+ship",
                        "+bay ship",
                        "+chart",
                        "+market",
                        "+salvage",
                        "+survey"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSpaceBubbleWeapons);
                Assert.IsNull(panels.LatestPortLawSecurity);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
