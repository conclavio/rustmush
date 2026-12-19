using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStationWalkabilityTests
    {
        private const string SampleStationJson = @"{
            ""manifest"": { ""id"": ""neighborhood.test_hub"", ""version"": 1, ""kind"": ""campaign_seed"" },
            ""entries"": {
                ""struct.main"": {
                    ""kind"": ""structure"",
                    ""def"": {
                        ""name"": ""Test Hub"",
                        ""floors"": [
                            { ""index"": 0, ""name"": ""Berth"", ""z_offset_m"": 0, ""height_m"": 4 },
                            { ""index"": 1, ""name"": ""Upper"", ""z_offset_m"": 4, ""height_m"": 4 }
                        ]
                    }
                },
                ""room.berth"": {
                    ""kind"": ""room"",
                    ""def"": { ""name"": ""Berth Gallery"", ""surface"": { ""floor"": [""struct.main"", 0] }, ""markers"": [""port.dock""], ""footprint"": { ""rect"": [[0, 0], [20, 20]] } }
                },
                ""room.concourse"": {
                    ""kind"": ""room"",
                    ""def"": { ""name"": ""Concourse"", ""surface"": { ""floor"": [""struct.main"", 0] }, ""footprint"": { ""rect"": [[15, 0], [35, 20]] } }
                },
                ""room.trap"": {
                    ""kind"": ""room"",
                    ""def"": { ""name"": ""One-Way Airlock"", ""surface"": { ""floor"": [""struct.main"", 1] }, ""footprint"": { ""rect"": [[0, 0], [20, 20]] } }
                },
                ""room.island"": {
                    ""kind"": ""room"",
                    ""def"": { ""name"": ""Sealed Vault"", ""surface"": { ""floor"": [""struct.main"", 1] }, ""footprint"": { ""rect"": [[30, 0], [50, 20]] } }
                },
                ""exit.berth_to_concourse"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.berth"", ""to"": ""room.concourse"", ""names"": [""east""] } },
                ""exit.concourse_to_berth"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.concourse"", ""to"": ""room.berth"", ""names"": [""west""] } },
                ""exit.concourse_to_trap"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.concourse"", ""to"": ""room.trap"", ""names"": [""up""] } }
            }
        }";

        [Test]
        public void WalkabilityModel_DetectsTrapsIslandsOverlapsAndFindsShortestCrossDeckPath()
        {
            var doc = JsonNode.Parse(SampleStationJson);
            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var report = TacSimStationWalkabilityModel.Analyze(bp);

            Assert.AreEqual("room.berth", report.StartRoomId);
            Assert.AreEqual(3, report.ReachableCount);
            Assert.Contains("room.island", report.UnreachableRoomIds);
            Assert.Contains("room.trap", report.OneWayTrapRoomIds);
            Assert.AreEqual(1, report.AsymmetricExits.Count);
            Assert.AreEqual("down", report.AsymmetricExits[0].SuggestedReturnName);
            Assert.AreEqual(1, report.OverlappingPairs.Count);
            Assert.AreEqual(100.0, report.OverlappingPairs[0].OverlapAreaSqM);
            Assert.Less(report.WalkabilityScore, 100);

            var path = TacSimStationWalkabilityModel.FindShortestPath(bp, "room.berth", "room.trap");
            Assert.IsTrue(path.Found);
            Assert.AreEqual(3, path.RoomIds.Count);
            Assert.IsTrue(path.Steps[1].CrossDeck);

            var fixedDoc = TacSimStationWalkabilityModel.RepairMissingReturnExit(doc, "room.concourse", "room.trap", out string exitId);
            Assert.IsFalse(string.IsNullOrEmpty(exitId));
            var fixedReport = TacSimStationWalkabilityModel.Analyze(TacSimStationLayoutModel.ParseBlueprint(fixedDoc));
            Assert.AreEqual(0, fixedReport.OneWayTrapRoomIds.Count);
            Assert.AreEqual(0, fixedReport.AsymmetricExits.Count);

            // One-click whole-station walkability healer resolves traps, isolated islands, and overlaps to 100%
            var healedDoc = TacSimStationWalkabilityModel.RepairAllWalkabilityIssues(doc, out int healCount);
            Assert.GreaterOrEqual(healCount, 4);
            var healedReport = TacSimStationWalkabilityModel.Analyze(TacSimStationLayoutModel.ParseBlueprint(healedDoc));
            Assert.AreEqual(100, healedReport.WalkabilityScore);
            Assert.AreEqual(0, healedReport.UnreachableRoomIds.Count);
            Assert.AreEqual(0, healedReport.OneWayTrapRoomIds.Count);
            Assert.AreEqual(0, healedReport.AsymmetricExits.Count);
            Assert.AreEqual(0, healedReport.OverlappingPairs.Count);
        }

        [Test]
        public void StationLayoutView_PopulatesWalkabilityReportAndRepairsOneWayExit()
        {
            var rootGo = new GameObject("TestWalkView");
            try
            {
                JsonNode committed = null;
                var view = new TacSimStationLayoutView(rootGo.transform, null, (doc, _) => committed = doc, null);
                view.Refresh(JsonNode.Parse(SampleStationJson), ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastWalkabilityReport);
                Assert.AreEqual(1, view.LastWalkabilityReport.AsymmetricExits.Count);

                Assert.IsTrue(view.TriggerRepairFirstOneWayExit());
                Assert.IsNotNull(committed);

                int healed = view.TriggerRepairAllWalkability();
                Assert.GreaterOrEqual(healed, 4);
                var afterHeal = TacSimStationWalkabilityModel.Analyze(TacSimStationLayoutModel.ParseBlueprint(committed));
                Assert.AreEqual(100, afterHeal.WalkabilityScore);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }
    }
}
