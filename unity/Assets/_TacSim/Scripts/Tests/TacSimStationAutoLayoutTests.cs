using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStationAutoLayoutTests
    {
        [Test]
        public void StationAutoLayoutAndView_ResolvesOverlapsStampsWingAndExportsSvg()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.auto"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""struct.main"": { ""kind"": ""structure"", ""def"": { ""name"": ""Auto Station"", ""floors"": [{ ""index"": 0, ""name"": ""Main"", ""z_offset_m"": 0 }] } },
                    ""room.a"": { ""kind"": ""room"", ""def"": { ""name"": ""Room A"", ""kind"": ""indoor"", ""short_desc"": ""A"", ""desc"": ""Steel concourse bay."", ""surface"": { ""floor"": [""struct.main"", 0] }, ""footprint"": { ""rect"": [[0, 0], [20, 15]] } } },
                    ""room.b"": { ""kind"": ""room"", ""def"": { ""name"": ""Room B"", ""kind"": ""indoor"", ""short_desc"": ""B"", ""desc"": ""Adjacent bulkhead hall."", ""surface"": { ""floor"": [""struct.main"", 0] }, ""footprint"": { ""rect"": [[5, 5], [25, 20]] } } }
                }
            }");

            var host = new GameObject("HostAuto");
            JsonNode latest = doc;
            var view = new TacSimStationLayoutView(host.transform, null, (next, _) => latest = next, _ => { });
            view.Refresh(doc, ContentStudioCatalog.Empty(), "room.a");
            Assert.AreEqual(1, view.LastWalkabilityReport.OverlappingPairs.Count);

            int moved = view.TriggerAutoArrangeActiveDeck();
            Assert.Greater(moved, 0);
            view.Refresh(latest, ContentStudioCatalog.Empty(), "room.a");
            Assert.AreEqual(0, view.LastWalkabilityReport.OverlappingPairs.Count);

            var stamp = view.TriggerStampWing("market_wing");
            Assert.IsNotNull(stamp);
            Assert.AreEqual(3, stamp.CreatedRoomIds.Count);
            Assert.AreEqual(3, stamp.CreatedExitCount);
            Assert.IsNotEmpty(stamp.CreatedManifoldId);
            var stampIssues = TacSimStationLayoutModel.Validate(TacSimStationLayoutModel.ParseBlueprint(stamp.Doc));
            Assert.IsFalse(stampIssues.Exists(i => i.IsError), "Stamped wing must have zero schema/portal errors");

            view.Refresh(latest, ContentStudioCatalog.Empty());
            string svg = view.ExportActiveDeckSvg();
            StringAssert.Contains("<svg", svg);
            StringAssert.Contains("<line", svg);
            StringAssert.Contains("Exchange Floor", svg);
            StringAssert.Contains("25x20m", svg);

            // Hab quarters & dock airlock parity (markers, restricted access, examine details, 1 exit per edge)
            var hab = TacSimStationAutoLayoutModel.StampWingTemplate(doc, 0, "hab_quarters", "room.a");
            Assert.AreEqual(3, hab.CreatedRoomIds.Count);
            Assert.AreEqual(3, hab.CreatedExitCount);
            var habBp = TacSimStationLayoutModel.ParseBlueprint(hab.Doc);
            Assert.IsTrue(habBp.Rooms.Exists(r => r.Name == "Crew Cabins" && r.Details.Count >= 2));

            var dock = TacSimStationAutoLayoutModel.StampWingTemplate(doc, 0, "dock_airlock", "room.a");
            var dockBp = TacSimStationLayoutModel.ParseBlueprint(dock.Doc);
            Assert.IsTrue(dockBp.Rooms.Exists(r => r.Name == "Berth Gantry" && r.Markers.Contains("port.dock") && r.Details.Count >= 2));
            Assert.IsTrue(dockBp.Rooms.Exists(r => r.Name == "Dockmaster Office" && r.Access == "restricted"));
            var dockIssues = TacSimStationLayoutModel.Validate(dockBp);
            Assert.IsFalse(dockIssues.Exists(i => i.IsError), "Stamped dock_airlock wing must have zero schema/portal errors");

            // Pack-prefixed exit room refs render SVG exit lines cleanly
            var qualifiedDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.ceres_freeport"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""struct.main"": { ""kind"": ""structure"", ""def"": { ""name"": ""Ceres"", ""floors"": [{ ""index"": 0, ""name"": ""Main"", ""z_offset_m"": 0 }] } },
                    ""room.a"": { ""kind"": ""room"", ""def"": { ""name"": ""Alpha"", ""surface"": { ""floor"": [""struct.main"", 0] }, ""footprint"": { ""rect"": [[0, 0], [20, 15]] } } },
                    ""room.b"": { ""kind"": ""room"", ""def"": { ""name"": ""Beta"", ""surface"": { ""floor"": [""struct.main"", 0] }, ""footprint"": { ""rect"": [[25, 0], [45, 15]] } } },
                    ""exit.ab"": { ""kind"": ""exit"", ""def"": { ""from"": ""neighborhood.ceres_freeport.room.a"", ""to"": ""neighborhood.ceres_freeport.room.b"", ""names"": [""East;e"", ""West;w""] } }
                }
            }");
            string qSvg = TacSimStationAutoLayoutModel.RenderDeckBlueprintSvg(TacSimStationLayoutModel.ParseBlueprint(qualifiedDoc), 0);
            StringAssert.Contains("<line ", qSvg);

            Object.DestroyImmediate(host);
        }
    }
}
