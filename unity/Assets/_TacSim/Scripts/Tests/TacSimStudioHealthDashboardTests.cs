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
            ws.MarkChecked("tacsim.crew.ceres", "crew/ceres.json", null, string.Empty, new[] { "Missing required persona prompt" }, null, ws.RevisionOf("tacsim.crew.ceres"));

            var dash = TacSimStudioHealthDashboardModel.Build(catalog, ws);
            Assert.That(dash.Pillars.Count, Is.EqualTo(6));
            Assert.That(dash.EmptyDetailRoomCount, Is.EqualTo(1));
            Assert.That(dash.UncoveredLookUnits.Count, Is.EqualTo(1));
            Assert.That(dash.UncoveredLookUnits[0], Is.EqualTo("tacsim.unit.scout_mk1"));
            Assert.That(dash.TopPriorityPackId, Is.EqualTo("tacsim.crew.ceres"));
            Assert.That(dash.OverallScore, Is.LessThan(100));
            Assert.That(dash.FormatCompactDashboard(), Does.Contain("Executive Health:"));
        }

        [Test]
        public void ExecutiveDashboard_BreaksDownHubsRelayCompoundsAndSurfaceSites()
        {
            var rawCat = JsonNode.Parse(@"{
                ""stations"": [
                    { ""pack_id"": ""neighborhood.ceres_freeport"", ""name"": ""Ceres Freeport"", ""category"": ""station"", ""version"": 1, ""rooms"": [{ ""id"": ""room.c01"", ""name"": ""Gallery"", ""details"": [""glass""] }] },
                    { ""pack_id"": ""neighborhood.malapert_exchange"", ""name"": ""Malapert Exchange"", ""category"": ""relay_compound"", ""version"": 1, ""rooms"": [{ ""id"": ""room.counter"", ""name"": ""Counter"", ""details"": [""charter""] }] },
                    { ""pack_id"": ""neighborhood.freeport_commons"", ""name"": ""Freeport Commons"", ""category"": ""surface_site"", ""version"": 1, ""rooms"": [{ ""id"": ""room.pad"", ""name"": ""Pad"", ""details"": [""regolith""] }] }
                ]
            }");
            var catalog = ContentStudioCatalog.Parse(rawCat);
            Assert.That(catalog.Stations.Count, Is.EqualTo(3));
            Assert.That(catalog.Stations[1].Category, Is.EqualTo("relay_compound"));
            Assert.That(catalog.Stations[1].Name, Is.EqualTo("Malapert Exchange"));

            var dash = TacSimStudioHealthDashboardModel.Build(catalog, new ContentWorkspaceChangeSet());
            Assert.That(dash.TotalStations, Is.EqualTo(3));
            Assert.That(dash.StationHubCount, Is.EqualTo(1));
            Assert.That(dash.RelayCompoundCount, Is.EqualTo(1));
            Assert.That(dash.SurfaceSiteCount, Is.EqualTo(1));
            Assert.That(dash.Pillars[0].HeadlineMetric, Does.Contain("1 hubs"));
            Assert.That(dash.Pillars[0].HeadlineMetric, Does.Contain("1 relays"));
            Assert.That(dash.Pillars[0].HeadlineMetric, Does.Contain("1 sites"));
        }

        [Test]
        public void ExecutiveDashboard_ExcludesShipsFromGroundLookWarnings()
        {
            var catalog = ContentStudioCatalog.Empty();
            catalog.Units.Add(new StudioUnitCatalogEntry { PackId = "tacsim.pack.line_tank", UnitId = "tacsim.unit.line_tank", IsShip = false });
            catalog.Units.Add(new StudioUnitCatalogEntry { PackId = "tacsim.pack.dray", UnitId = "tacsim.unit.dray", IsShip = true });
            var look = new StudioLookCatalogEntry { Id = "line_tank" };
            look.Units.Add("tacsim.unit.line_tank");
            catalog.Looks.Add(look);

            var dash = TacSimStudioHealthDashboardModel.Build(catalog, new ContentWorkspaceChangeSet());
            Assert.AreEqual(1, dash.GroundUnitCount);
            Assert.AreEqual(1, dash.ShipCount);
            Assert.AreEqual(0, dash.UncoveredLookUnits.Count);
            var unitPillar = dash.Pillars.Find(p => p.Id == "units");
            Assert.AreEqual(100, unitPillar.Score);
            Assert.That(unitPillar.HeadlineMetric, Does.Contain("1 ground"));
            Assert.That(unitPillar.HeadlineMetric, Does.Contain("1 ships"));
        }

        [Test]
        public void ExecutiveDashboard_CountsSingularComponentPacksAndMatchesUrgencyTieBreaker()
        {
            var catalog = ContentStudioCatalog.Empty();
            catalog.Packs.Add(new StudioPackSummary { Id = "tacsim.weapon.cannon_105", Family = "component", RepoPath = "weapons/cannon_105.json" });
            catalog.Packs.Add(new StudioPackSummary { Id = "tacsim.sensor.ecm_mk1", Family = "component", RepoPath = "sensors/ecm_mk1.json" });

            var dash = TacSimStudioHealthDashboardModel.Build(catalog, new ContentWorkspaceChangeSet());
            var econ = dash.Pillars.Find(p => p.Id == "economy");
            Assert.IsNotNull(econ);
            Assert.That(econ.HeadlineMetric, Does.Contain("2 packs"));
            Assert.AreEqual("tacsim.weapon.cannon_105", econ.FocusPackId);
        }

        [Test]
        public void ExecutiveDashboard_FocusesStationWithMostEmptyDetailRooms()
        {
            var catalog = ContentStudioCatalog.Empty();
            var st1 = new StudioStationEntry { PackId = "neighborhood.first_one_empty", Version = 1 };
            st1.Rooms.Add(new StudioRoomEntry { Id = "r1", Name = "R1" });
            var r2 = new StudioRoomEntry { Id = "r2", Name = "R2" };
            r2.Details.Add("bench");
            st1.Rooms.Add(r2);
            catalog.Stations.Add(st1);

            var st2 = new StudioStationEntry { PackId = "neighborhood.second_three_empty", Version = 1 };
            st2.Rooms.Add(new StudioRoomEntry { Id = "s1", Name = "S1" });
            st2.Rooms.Add(new StudioRoomEntry { Id = "s2", Name = "S2" });
            st2.Rooms.Add(new StudioRoomEntry { Id = "s3", Name = "S3" });
            catalog.Stations.Add(st2);

            var dash = TacSimStudioHealthDashboardModel.Build(catalog, new ContentWorkspaceChangeSet());
            var stPillar = dash.Pillars.Find(p => p.Id == "stations");
            Assert.AreEqual("neighborhood.second_three_empty", stPillar.FocusPackId);
        }

        [Test]
        public void LiveCommandCenter_Surfaces31DomainBlockersAndFixesInOneClickIdempotently()
        {
            var ws = new ContentWorkspaceChangeSet();
            var brokenRegion = TacSim.Core.JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""region.test_belt"", ""kind"": ""atlas_region"", ""version"": 1, ""requires"": [] },
                ""entries"": {}
            }");
            ws.StageEdit("region.test_belt", "atlas/region.test_belt.json", null, brokenRegion, null);

            var before = TacSimStudioHealthDashboardModel.BuildLiveCommandCenter(ContentStudioCatalog.Empty(), ws);
            Assert.AreEqual(1, before.StagedPackCount);
            Assert.AreEqual(1, before.AuditedStagedCount);
            Assert.AreEqual("auto_healable", before.ReleaseVerdict);
            Assert.IsTrue(before.OneClickFixAvailable);
            Assert.AreEqual(1, before.LiveHotspots.Count);
            Assert.AreEqual("region", before.LiveHotspots[0].Domain);

            var fix1 = TacSimStudioHealthDashboardModel.ExecuteLiveOneClickFix(ContentStudioCatalog.Empty(), ws);
            Assert.IsTrue(fix1.Applied);
            Assert.AreEqual(1, fix1.UpdatedDocs.Count);
            Assert.AreEqual("A", fix1.AfterGrade);
            Assert.AreEqual(100, fix1.AfterScore);

            ws.StageEdit("region.test_belt", "atlas/region.test_belt.json", null, fix1.UpdatedDocs[0].NextDoc, null);
            var fix2 = TacSimStudioHealthDashboardModel.ExecuteLiveOneClickFix(ContentStudioCatalog.Empty(), ws);
            Assert.IsFalse(fix2.Applied);
        }

        [Test]
        public void AuthoringBacklogPlan_PrioritizesMissingScaffoldsAndClearsOnUnloadedCatalog()
        {
            var plan = TacSimStudioHealthDashboardModel.BuildAuthoringBacklogPlan(ContentStudioCatalog.Empty(), new ContentWorkspaceChangeSet());
            Assert.Greater(plan.TotalItems, 0);
            Assert.Greater(plan.WizardLaunchCount, 0);
            Assert.IsTrue(plan.Items.Exists(i => i.WizardDomain == "station"));
            Assert.IsTrue(plan.Items.Exists(i => i.WizardDomain == "corridor"));
            Assert.IsTrue(plan.Items.Exists(i => i.WizardDomain == "quest"));
            Assert.IsTrue(plan.Items.Exists(i => i.WizardDomain == "arena"));
            Assert.IsTrue(plan.Items.Exists(i => i.WizardDomain == "encounter"));
            Assert.That(plan.MarkdownPlan, Does.Contain("## Studio Authoring Backlog Plan"));

            var unloaded = TacSimStudioHealthDashboardModel.BuildAuthoringBacklogPlan(null, new ContentWorkspaceChangeSet());
            Assert.AreEqual(0, unloaded.TotalItems);
            Assert.AreEqual(100, unloaded.CoverageScore);
            Assert.AreEqual("A", unloaded.CoverageGrade);
        }

        [Test]
        public void CatalogDomainCoverage_TracksAll12WizardDomainsAndStagedDrafts()
        {
            var ws = new ContentWorkspaceChangeSet();
            ws.StageEdit("region.vesta_basin", "atlas/region.vesta_basin.json", null, TacSim.Core.JsonNode.Parse(@"{""manifest"":{""id"":""region.vesta_basin""},""entries"":{}}"), null);
            ws.StageEdit("tacsim.mind.iron_picket", "minds/house/iron_picket.manifest.json", null, TacSim.Core.JsonNode.Parse(@"{""name"":""Iron Picket""}"), null);

            var rep = TacSimStudioHealthDashboardModel.AuditCatalogDomainCoverage(ContentStudioCatalog.Empty(), ws);
            Assert.AreEqual(12, rep.TotalDomains);
            Assert.AreEqual(1, rep.CoveredDomainCount);
            Assert.AreEqual(1, rep.ThinDomainCount);
            Assert.AreEqual(10, rep.MissingDomainCount);
            Assert.AreEqual("station", rep.RecommendedNextWizardDomain);
            Assert.That(rep.MarkdownMatrix, Does.Contain("## 12-Domain Content Studio Catalog Coverage Matrix"));
        }
    }
}
