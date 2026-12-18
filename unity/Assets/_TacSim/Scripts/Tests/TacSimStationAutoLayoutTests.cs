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
            Assert.AreEqual(6, stamp.CreatedExitCount);
            Assert.IsNotEmpty(stamp.CreatedManifoldId);

            view.Refresh(latest, ContentStudioCatalog.Empty());
            string svg = view.ExportActiveDeckSvg();
            StringAssert.Contains("<svg", svg);
            StringAssert.Contains("Exchange Floor", svg);
            Object.DestroyImmediate(host);
        }
    }
}
