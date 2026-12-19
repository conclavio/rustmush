using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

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
    }
}
