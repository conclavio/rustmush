using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimStudioHealthDashboardTests
    {
        [Test]
        public void ExecutiveDashboard_ComputesSixPillarsAndPicksTopPriorityPack()
        {
            var catalog = ContentStudioCatalog.Empty();
            var station = new StudioStationEntry { PackId = "neighborhood.ceres_freeport", Version = 1 };
            station.Rooms.Add(new StudioRoomEntry { Id = "c01", Name = "Gallery" });
            catalog.Stations.Add(station);

            catalog.Units.Add(new StudioUnitCatalogEntry { PackId = "tacsim.unit.line_tank", UnitId = "tacsim.unit.line_tank" });
            catalog.Units.Add(new StudioUnitCatalogEntry { PackId = "tacsim.unit.scout_mk1", UnitId = "tacsim.unit.scout_mk1" });
            var look = new StudioLookCatalogEntry { Id = "line_tank" };
            look.Units.Add("tacsim.unit.line_tank");
            catalog.Looks.Add(look);

            catalog.Goods.Add(new StudioGoodEntry { Id = "broken_good", ReferenceMajor = 0.0 });

            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("tacsim.crew.ceres", "crew/ceres.json", JsonNode.Parse("{}"), JsonNode.Parse("{}"));
            ws.MarkChecked("tacsim.crew.ceres", "crew/ceres.json", null, string.Empty, new[] { "Missing required persona prompt" });

            var dash = TacSimStudioHealthDashboardModel.Build(catalog, ws);
            Assert.That(dash.Pillars.Count, Is.EqualTo(6));
            Assert.That(dash.EmptyDetailRoomCount, Is.EqualTo(1));
            Assert.That(dash.UncoveredLookUnits.Count, Is.EqualTo(1));
            Assert.That(dash.UncoveredLookUnits[0], Is.EqualTo("tacsim.unit.scout_mk1"));
            Assert.That(dash.TopPriorityPackId, Is.EqualTo("tacsim.crew.ceres"));
            Assert.That(dash.OverallScore, Is.LessThan(100));
            Assert.That(dash.FormatCompactDashboard(), Does.Contain("Executive Health:"));
        }
    }
}
