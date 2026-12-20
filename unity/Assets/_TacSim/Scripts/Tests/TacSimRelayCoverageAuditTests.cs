using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimRelayCoverageAuditTests
    {
        private static List<StudioStationEntry> SampleStations()
        {
            var st = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 4 };
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c01_berth_gallery", Name = "Berth Gallery" });
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c03_arrivals", Name = "Arrivals" });
            st.Rooms.Add(new StudioRoomEntry { Id = "room.c15_maintenance", Name = "Maintenance Spine" });
            return new List<StudioStationEntry> { st };
        }

        [Test]
        public void FlagsDeadZonesOrphansAndDuplicatesThenSyncsTo100()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.relay.luna_ceres"", ""version"": 46, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""network"": {
                        ""kind"": ""relay_network"",
                        ""def"": {
                            ""operator_name"": ""Malapert Exchange"",
                            ""nodes"": {
                                ""ceres"": {
                                    ""label"": ""Ceres relay"",
                                    ""place"": { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c15_maintenance"" },
                                    ""coverage"": [
                                        { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c01_berth_gallery"" },
                                        { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c01_berth_gallery"" },
                                        { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.deleted_airlock"" }
                                    ]
                                }
                            },
                            ""pairs"": {}
                        }
                    }
                }
            }");

            var stations = SampleStations();
            var before = TacSimRelayCoverageAuditModel.Audit(doc["entries"]["network"]["def"], stations);
            Assert.AreEqual(1, before.OrphanRefCount);
            Assert.AreEqual(1, before.DuplicateRefCount);
            Assert.AreEqual(2, before.UncoveredRoomCount);
            Assert.Less(before.CoverageScore, 100);

            var synced = TacSimRelayCoverageAuditModel.SyncCoverage(doc, stations, out int fixedCount);
            Assert.GreaterOrEqual(fixedCount, 4);

            var after = TacSimRelayCoverageAuditModel.Audit(synced["entries"]["network"]["def"], stations);
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual(0, after.WarningCount);
            Assert.AreEqual(100, after.CoverageScore);
            Assert.AreEqual(100, after.Stations[0].CoveragePct);

            TacSimRelayCoverageAuditModel.SyncCoverage(synced, stations, out int noopCount);
            Assert.AreEqual(0, noopCount);
        }

        [Test]
        public void SortsAuditedStationCoverageRowsDeterministically()
        {
            var z = new StudioStationEntry { PackId = "neighborhood.zeta_port", Version = 1 };
            z.Rooms.Add(new StudioRoomEntry { Id = "room.z1", Name = "Z1" });
            var a = new StudioStationEntry { PackId = "neighborhood.alpha_port", Version = 1 };
            a.Rooms.Add(new StudioRoomEntry { Id = "room.a1", Name = "A1" });
            var def = JsonNode.Parse(@"{
                ""nodes"": {
                    ""z"": { ""place"": { ""pack"": ""neighborhood.zeta_port"", ""entry"": ""room.z1"" }, ""coverage"": [{ ""pack"": ""neighborhood.zeta_port"", ""entry"": ""room.z1"" }] },
                    ""a"": { ""place"": { ""pack"": ""neighborhood.alpha_port"", ""entry"": ""room.a1"" }, ""coverage"": [{ ""pack"": ""neighborhood.alpha_port"", ""entry"": ""room.a1"" }] }
                }
            }");
            var rep = TacSimRelayCoverageAuditModel.Audit(def, new List<StudioStationEntry> { z, a });
            Assert.AreEqual(2, rep.Stations.Count);
            Assert.AreEqual("neighborhood.alpha_port", rep.Stations[0].StationPackId);
            Assert.AreEqual("neighborhood.zeta_port", rep.Stations[1].StationPackId);
        }

        [Test]
        public void CorridorView_RelayCoverageReadinessAndHealer_WorksEndToEnd()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.relay.luna_ceres"", ""version"": 46, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""network"": {
                        ""kind"": ""relay_network"",
                        ""def"": {
                            ""operator_name"": ""Malapert Exchange"",
                            ""nodes"": {
                                ""ceres"": {
                                    ""label"": ""Ceres relay"",
                                    ""place"": { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.deleted_spine"" },
                                    ""coverage"": [
                                        { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c01_berth_gallery"" },
                                        { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.deleted_bay"" }
                                    ]
                                }
                            },
                            ""pairs"": {}
                        }
                    }
                }
            }");

            var cat = ContentStudioCatalog.Empty();
            var stations = SampleStations();
            for (int i = 0; i < stations.Count; i++) cat.Stations.Add(stations[i]);

            var host = new GameObject("RelayCoverageHealViewHost");
            JsonNode committedDoc = null;
            string committedMsg = null;
            try
            {
                var view = new TacSimCorridorView(
                    host.transform,
                    null,
                    (next, msg) =>
                    {
                        committedDoc = next;
                        committedMsg = msg;
                    },
                    null,
                    null);
                view.Refresh(doc, "network", cat);

                Assert.IsNotNull(view.LastRelayCoverageReadiness);
                Assert.IsTrue(view.LastRelayCoverageReadiness.NeedsHealing);
                CollectionAssert.AreEqual(new[] { "ceres" }, view.LastRelayCoverageReadiness.OrphanPlaceNodeIds);
                StringAssert.Contains("Coverage Readiness", view.TelemetryText);

                var res = view.TriggerHealRelayCoverage();
                Assert.IsTrue(res.Healed);
                Assert.AreEqual(1, res.OrphanPlacesRepaired);
                Assert.AreEqual(1, res.OrphansRemoved);
                Assert.AreEqual(1, res.HostPlacesAdded);
                Assert.AreEqual(1, res.DeadZonesFilled);
                Assert.IsNotNull(committedDoc);
                StringAssert.Contains("Healed relay network coverage", committedMsg);

                view.Refresh(committedDoc, "network", cat);
                Assert.IsFalse(view.LastRelayCoverageReadiness.NeedsHealing);
                Assert.AreEqual(100, view.LastRelayCoverageReadiness.ReadinessScore);
                Assert.AreEqual("A", view.LastRelayCoverageReadiness.ReadinessGrade);
                Assert.AreEqual("room.c15_maintenance", committedDoc["entries"]["network"]["def"]["nodes"]["ceres"]["place"].Str("entry", ""));

                var second = view.TriggerHealRelayCoverage();
                Assert.IsFalse(second.Healed);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
