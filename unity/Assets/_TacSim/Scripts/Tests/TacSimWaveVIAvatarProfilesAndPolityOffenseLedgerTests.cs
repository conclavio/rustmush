using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// Wave VI (PR 196): Server-Synced 3D Avatar Profiles + Actor-by-Polity Offense Ledger.
    /// </summary>
    public sealed class TacSimWaveVIAvatarProfilesAndPolityOffenseLedgerTests
    {
        private static TacSimTradeAndShipState BuildWaveVITradeFixture(string venue = "ceres")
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
        public void ServerSyncedAvatarProfilesAdvisor_ReportsSixArchetypesSpecCapRoomCapAndAmbientIsolation()
        {
            var avt = TacSimEconomyParsers.BuildServerSyncedAvatarProfilesRulesAdvisor(BuildWaveVITradeFixture());
            Assert.AreEqual("server_synced_avatar_profiles_rules_ready", avt.Status);
            Assert.AreEqual("tacsim.avatar", avt.AvatarFeedId);
            Assert.AreEqual(6, avt.PlayableArchetypesCount);
            Assert.AreEqual(160, avt.MaxAvatarSpecBytes);
            Assert.AreEqual(48, avt.MaxRoomAvatarsPerKeyframe);
            Assert.AreEqual(1, avt.SchemaVersion);
            Assert.IsTrue(avt.KeepsRoomAmbientInsideTwoKibBudget);
            Assert.AreEqual(3, avt.Rules.Count);
            Assert.AreEqual("+quest", avt.CheckQuestCommand);
            Assert.AreEqual("+ship", avt.CheckShipCommand);
            Assert.AreEqual("+coop", avt.CheckCoopCommand);
        }

        [Test]
        public void PolityOffenseLedgerAdvisor_ReportsSixtyFourRowsThreeOffendersSevenKindsAndEvidenceModes()
        {
            var ofn = TacSimEconomyParsers.BuildPolityOffenseLedgerRulesAdvisor(BuildWaveVITradeFixture());
            Assert.AreEqual("polity_offense_ledger_rules_ready", ofn.Status);
            Assert.AreEqual(64, ofn.MaxOffenseRowsPerRecord);
            Assert.AreEqual(3, ofn.OffenderKindsCount);
            Assert.AreEqual(7, ofn.ClosedOffenseKindsCount);
            Assert.AreEqual(3, ofn.ProofKindsCount);
            Assert.AreEqual(3, ofn.EvidenceVariantsCount);
            Assert.IsTrue(ofn.AccountOffenderHoldsNoMoneyPrincipal);
            Assert.AreEqual(3, ofn.Rules.Count);
            Assert.AreEqual("+salvage", ofn.CheckSalvageCommand);
            Assert.AreEqual("+credit", ofn.CheckCreditCommand);
            Assert.AreEqual("+ship", ofn.CheckShipCommand);
        }

        [Test]
        public void EconomyPanels_WiresWaveVIButtonsAndResetsState()
        {
            var root = new GameObject("WaveVIRoot");
            try
            {
                var trade = BuildWaveVITradeFixture("ceres");
                var hud = root.AddComponent<TacSimHudController>();
                var emitted = new List<string>();
                hud.OnCommandSubmitted += cmd => emitted.Add(cmd);
                hud.BuildHud();
                hud.BindTradeState(trade);

                var panels = hud.EconomyPanels;
                panels.SetProfitAdvisorOpen(true);

                Assert.IsNotNull(panels.LatestServerSyncedAvatarProfilesRules);
                Assert.AreEqual("server_synced_avatar_profiles_rules_ready", panels.LatestServerSyncedAvatarProfilesRules.Status);
                Assert.IsNotNull(panels.LatestPolityOffenseLedgerRules);
                Assert.AreEqual("polity_offense_ledger_rules_ready", panels.LatestPolityOffenseLedgerRules.Status);

                emitted.Clear();
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("avt_prf_quest", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("avt_prf_ship", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("avt_prf_coop", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ofn_led_salvage", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ofn_led_credit", string.Empty));
                Assert.IsTrue(panels.TriggerProfitAdvisorActionForTests("ofn_led_ship", string.Empty));

                CollectionAssert.AreEqual(
                    new[]
                    {
                        "+quest",
                        "+ship",
                        "+coop",
                        "+salvage",
                        "+credit",
                        "+ship",
                    },
                    emitted);

                panels.ResetSessionState();
                Assert.IsNull(panels.LatestServerSyncedAvatarProfilesRules);
                Assert.IsNull(panels.LatestPolityOffenseLedgerRules);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
