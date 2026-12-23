using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave QL: Slack Line Persistent Crew Directory.
    /// </summary>
    public sealed class TacSimWaveQLMiningTenureAndSlackLineCrewTests
    {
        private static TacSimTradeAndShipState BuildWaveQLTradeFixture(string venue = "ceres")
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
                    ""hull_class"": ""dray_p"",
                    ""docked"": true,
                    ""port"": ""{venue}""
                }}
            }}"));
            return trade;
        }

        [Test]
        public void SlackLineCrewDirectory_ListsThreePersistentCrewWithExactDutyScopes()
        {
            var atCeres = TacSimEconomyParsers.BuildSlackLineCrewDirectory(BuildWaveQLTradeFixture("ceres"));
            Assert.IsTrue(atCeres.AtCeresSlackLinePort);
            Assert.AreEqual("at_slack_line_port", atCeres.Status);
            Assert.AreEqual(3, atCeres.CrewCount);
            Assert.AreEqual(2, atCeres.MiningCapableCount);
            Assert.AreEqual(1, atCeres.CommanderCapableCount);
            Assert.AreEqual(1, atCeres.CombatEscortCount);

            var sana = atCeres.Crew.Find(c => c.Name == "Sana Okonkwo");
            Assert.IsNotNull(sana);
            Assert.AreEqual("detachment_commander", sana.MissionScope);

            var rook = atCeres.Crew.Find(c => c.Name == "Rook Adeyemi");
            Assert.IsNotNull(rook);
            Assert.IsFalse(rook.CanMine);
            Assert.IsTrue(rook.CanEscortCombat);

            Assert.AreEqual("+sortie/crew", atCeres.CheckSortieCrewCommand);
            Assert.AreEqual("+sortie/plans", atCeres.CheckSortiePlansCommand);
            Assert.AreEqual("+tv", atCeres.CheckTvCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveQLButtonsAndResetsState()
        {
            var root = new GameObject("WaveQLRoot");
            try
            {
                var trade = BuildWaveQLTradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestSlackLineCrew);
                Assert.AreEqual("at_slack_line_port", panels.LatestSlackLineCrew.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("slack_crew_offers", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("slack_crew_plans", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("slack_crew_tv", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+sortie/crew",
                        "+sortie/plans",
                        "+tv"
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestSlackLineCrew);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
