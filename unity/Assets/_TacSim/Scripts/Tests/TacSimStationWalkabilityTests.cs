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

        [Test]
        public void WalkabilityModel_TreatsCanonicalTwoNameExitsAsBidirectionalWithReversePaths()
        {
            var atlasDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 1, ""name"": ""Public"", ""z_offset_m"": 6, ""height_m"": 4 }] } },
                    ""room.c01_berth"": { ""kind"": ""room"", ""def"": { ""name"": ""Berth Gallery"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[0, 0], [20, 20]] } } },
                    ""room.c02_arrivals"": { ""kind"": ""room"", ""def"": { ""name"": ""Arrivals"", ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[20, 0], [40, 20]] } } },
                    ""room.c03_exchange"": { ""kind"": ""room"", ""def"": { ""name"": ""Exchange Hall"", ""surface"": { ""floor"": [""structure.hub"", 1] }, ""footprint"": { ""rect"": [[40, 0], [60, 20]] } } },
                    ""exit.c01_c02"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.c01_berth"", ""to"": ""room.c02_arrivals"", ""names"": [""Arrivals <E>;e;east"", ""Berth <W>;w;west""] } },
                    ""exit.c02_c03"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.c02_arrivals"", ""to"": ""room.c03_exchange"", ""names"": [""Exchange <E>;e;east"", ""Arrivals <W>;w;west""] } }
                }
            }");

            var bp = TacSimStationLayoutModel.ParseBlueprint(atlasDoc);
            var report = TacSimStationWalkabilityModel.Analyze(bp);
            Assert.AreEqual(100, report.WalkabilityScore);
            Assert.AreEqual(0, report.AsymmetricExits.Count);
            Assert.AreEqual(0, report.OneWayTrapRoomIds.Count);
            Assert.AreEqual(0, report.UnreachableRoomIds.Count);

            var backPath = TacSimStationWalkabilityModel.FindShortestPath(bp, "room.c03_exchange", "room.c01_berth");
            Assert.IsTrue(backPath.Found);
            CollectionAssert.AreEqual(new[] { "room.c03_exchange", "room.c02_arrivals", "room.c01_berth" }, backPath.RoomIds);
            Assert.IsTrue(backPath.Steps[0].ExitName.Contains("Arrivals"));

            // Parses mush-atlas <TAG>;alias direction names and bridges a 2-room island with one single exit
            var islandDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.island"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""struct.main"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 0, ""name"": ""Main"", ""z_offset_m"": 0, ""height_m"": 4 }] } },
                    ""room.berth"": { ""kind"": ""room"", ""def"": { ""name"": ""Berth"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""struct.main"", 0] }, ""footprint"": { ""rect"": [[0, 0], [20, 20]] } } },
                    ""room.trap"": { ""kind"": ""room"", ""def"": { ""name"": ""North Wing"", ""surface"": { ""floor"": [""struct.main"", 0] }, ""footprint"": { ""rect"": [[25, 0], [45, 20]] } } },
                    ""room.iso_a"": { ""kind"": ""room"", ""def"": { ""name"": ""Iso A"", ""surface"": { ""floor"": [""struct.main"", 0] }, ""footprint"": { ""rect"": [[50, 0], [70, 20]] } } },
                    ""room.iso_b"": { ""kind"": ""room"", ""def"": { ""name"": ""Iso B"", ""surface"": { ""floor"": [""struct.main"", 0] }, ""footprint"": { ""rect"": [[75, 0], [95, 20]] } } },
                    ""exit.berth_to_trap"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.berth"", ""to"": ""room.trap"", ""names"": [""North <N>;n;north""] } },
                    ""exit.iso_pair"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.iso_a"", ""to"": ""room.iso_b"", ""names"": [""East;e"", ""West;w""] } }
                }
            }");
            var isoBefore = TacSimStationWalkabilityModel.Analyze(TacSimStationLayoutModel.ParseBlueprint(islandDoc));
            Assert.AreEqual("south", isoBefore.AsymmetricExits[0].SuggestedReturnName);
            var isoHealed = TacSimStationWalkabilityModel.RepairAllWalkabilityIssues(islandDoc, out int isoFixes);
            Assert.AreEqual(2, isoFixes);
            Assert.AreEqual(100, TacSimStationWalkabilityModel.Analyze(TacSimStationLayoutModel.ParseBlueprint(isoHealed)).WalkabilityScore);

            // B-73: Locked exits are excluded from public reachability, restricted rooms are not flagged unreachable,
            // and RepairMissingReturnExit upgrades 1-name exits in-place without adding duplicate exit entries.
            var lockedDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.locked"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 0, ""name"": ""Deck"", ""z_offset_m"": 0, ""height_m"": 4 }] } },
                    ""room.dock"": { ""kind"": ""room"", ""def"": { ""name"": ""Dock"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[0, 0], [20, 20]] } } },
                    ""room.vault"": { ""kind"": ""room"", ""def"": { ""name"": ""Staff Vault"", ""access"": ""restricted"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[20, 0], [40, 20]] } } },
                    ""room.hall"": { ""kind"": ""room"", ""def"": { ""name"": ""Public Hall"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[0, 20], [20, 40]] } } },
                    ""exit.staff"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.dock"", ""to"": ""room.vault"", ""lock"": ""staff"", ""names"": [""Vault <E>;e"", ""Dock <W>;w""] } },
                    ""exit.oneway"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.dock"", ""to"": ""room.hall"", ""names"": [""North <N>;n""] } }
                }
            }");
            var lockedBp = TacSimStationLayoutModel.ParseBlueprint(lockedDoc);
            var lockedRep = TacSimStationWalkabilityModel.Analyze(lockedBp);
            Assert.AreEqual(0, lockedRep.UnreachableRoomIds.Count);
            Assert.IsFalse(TacSimStationWalkabilityModel.FindShortestPath(lockedBp, "room.dock", "room.vault").Found);
            Assert.IsTrue(TacSimStationWalkabilityModel.FindShortestPath(lockedBp, "room.dock", "room.vault", includeLocked: true).Found);

            // Already-bidirectional exit -> no-op
            var noop = TacSimStationWalkabilityModel.RepairMissingReturnExit(lockedDoc, "room.dock", "room.vault", out _);
            Assert.AreSame(lockedDoc, noop);

            // 1-name exit -> upgraded in-place to 2 names (no extra exit entry created)
            var upgraded = TacSimStationWalkabilityModel.RepairMissingReturnExit(lockedDoc, "room.dock", "room.hall", out string upgradedId, "south");
            Assert.AreEqual("exit.oneway", upgradedId);
            Assert.AreEqual(2, TacSimStationLayoutModel.ParseBlueprint(upgraded).Exits.Count);
            Assert.AreEqual("south", upgraded["entries"]["exit.oneway"]["def"]["names"][1].AsString(string.Empty));
        }

        [Test]
        public void StationLayoutView_StructuralResilienceAndBypassLinker_WorksEndToEnd()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.resilience_view"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""name"": ""Hub"", ""floors"": [{ ""index"": 0, ""name"": ""Main"", ""z_offset_m"": 0, ""height_m"": 4 }] } },
                    ""room.dock"": { ""kind"": ""room"", ""def"": { ""name"": ""Dock"", ""markers"": [""port.dock""], ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[0, 0], [10, 10]] } } },
                    ""room.mid"": { ""kind"": ""room"", ""def"": { ""name"": ""Mid Concourse"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[20, 0], [30, 10]] } } },
                    ""room.wing"": { ""kind"": ""room"", ""def"": { ""name"": ""East Wing"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[40, 0], [50, 10]] } } },
                    ""exit.e1"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.dock"", ""to"": ""room.mid"", ""names"": [""east"", ""west""] } },
                    ""exit.e2"": { ""kind"": ""exit"", ""def"": { ""from"": ""room.mid"", ""to"": ""room.wing"", ""names"": [""east"", ""west""] } }
                }
            }");

            var go = new UnityEngine.GameObject("StationResilienceTestRoot");
            try
            {
                JsonNode committed = null;
                string commitMsg = string.Empty;
                var view = new TacSimStationLayoutView(
                    go.transform,
                    null,
                    (next, msg) => { committed = next; commitMsg = msg; },
                    _ => { });

                view.Refresh(doc, ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastStructuralResilience);
                Assert.AreEqual(1, view.LastStructuralResilience.ArticulationPoints.Count);
                Assert.AreEqual("room.mid", view.LastStructuralResilience.ArticulationPoints[0].RoomId);
                Assert.AreEqual(2, view.LastStructuralResilience.BridgeCorridors.Count);

                string exitId = view.TriggerLinkRedundantBypassCorridor();
                Assert.IsFalse(string.IsNullOrEmpty(exitId));
                Assert.IsNotNull(committed);
                Assert.That(commitMsg, Does.Contain("Linked bypass corridor"));

                view.Refresh(committed, ContentStudioCatalog.Empty());
                Assert.AreEqual(0, view.LastStructuralResilience.ArticulationPoints.Count);
                Assert.AreEqual(0, view.LastStructuralResilience.BridgeCorridors.Count);
                Assert.AreEqual(100.0, view.LastStructuralResilience.RedundancyPct, 0.01);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
