using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimStationPortBindingAuditTests
    {
        private static ContentStudioCatalog MakeCatalog()
        {
            var cat = new ContentStudioCatalog();
            var port = new StudioPortEntry
            {
                Id = "ceres_port",
                Venue = "Ceres Freeport",
                Location = "ceres_freeport",
                Area = "neighborhood.ceres_freeport",
                Gallery = "neighborhood.ceres_freeport.room.c01_berth_gallery",
            };
            port.Rooms["arrivals"] = "neighborhood.ceres_freeport.room.c03_arrivals";
            port.Rooms["exchange"] = "neighborhood.ceres_freeport.room.c07_exchange";
            port.Rooms["spine"] = "neighborhood.ceres_freeport.room.c15_maintenance";
            port.Vendors.Add("freeport_exchange");
            port.Vendors.Add("occator");
            cat.Ports.Add(port);
            return cat;
        }

        [Test]
        public void FlagsMissingDockMarkerAndMissingRoleRoomsThenRepairsTo100()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""structure.hub"": {
                        ""kind"": ""structure"",
                        ""def"": { ""floors"": [{ ""index"": 1, ""name"": ""Public Deck"", ""z_offset_m"": 6, ""height_m"": 4 }] }
                    },
                    ""room.c01_berth_gallery"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Berth Gallery"",
                            ""short_desc"": ""Gallery."",
                            ""desc"": ""Berth gallery."",
                            ""surface"": { ""floor"": [""structure.hub"", 1] },
                            ""footprint"": { ""rect"": [[0, 0], [20, 20]] }
                        }
                    },
                    ""room.c03_arrivals"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Arrivals"",
                            ""short_desc"": ""Arrivals."",
                            ""desc"": ""Arrivals."",
                            ""surface"": { ""floor"": [""structure.hub"", 1] },
                            ""footprint"": { ""rect"": [[25, 0], [45, 20]] }
                        }
                    },
                    ""exit.a"": {
                        ""kind"": ""exit"",
                        ""def"": { ""from"": ""room.c01_berth_gallery"", ""to"": ""room.c03_arrivals"", ""names"": [""In;in"", ""Out;out""] }
                    }
                }
            }");

            var bp = TacSimStationLayoutModel.ParseBlueprint(doc);
            var cat = MakeCatalog();
            var before = TacSimStationPortBindingAuditModel.Audit(bp, cat);
            Assert.AreEqual("ceres_port", before.MatchedPortId);
            Assert.AreEqual(2, before.VendorCount);
            Assert.IsFalse(before.GalleryHasDockMarker);
            Assert.AreEqual(2, before.MissingRoles);
            Assert.AreEqual(3, before.ErrorCount);

            var fixedDoc = TacSimStationPortBindingAuditModel.Repair(doc, bp, cat, out int fixedCount);
            Assert.AreEqual(3, fixedCount);

            var afterBp = TacSimStationLayoutModel.ParseBlueprint(fixedDoc);
            var after = TacSimStationPortBindingAuditModel.Audit(afterBp, cat);
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual(0, after.WarningCount);
            Assert.AreEqual(100, after.BindingScore);
            Assert.IsTrue(after.GalleryHasDockMarker);

            TacSimStationPortBindingAuditModel.Repair(fixedDoc, afterBp, cat, out int noopCount);
            Assert.AreEqual(0, noopCount);
        }
    }
}
