using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimFleetBalanceTests
    {
        [Test]
        public void FleetBalance_OverlaysActiveDraftComputesClassPercentileDetectsAnomaliesAndExportsMarkdown()
        {
            var catalogUnits = new List<StudioUnitCatalogEntry>
            {
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", Label = "Line Tank", UnitClass = "armour", IsShip = false, TotalArmor = 1000, TotalInternals = 400, WeaponCount = 2, DryMassT = 45 },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.heavy_mk1", Label = "Heavy Tank", UnitClass = "armour", IsShip = false, TotalArmor = 1200, TotalInternals = 500, WeaponCount = 2, DryMassT = 65 },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", Label = "Dray Hauler", UnitClass = "hauler", IsShip = true, TotalArmor = 300, TotalInternals = 600, InteriorRoomCount = 7, DryMassT = 240 },
            };
            var draftDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.super_tank"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.unit.super_tank"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Super Tank Draft"",
                            ""class"": ""armour"",
                            ""sections"": [{ ""id"": ""hull"", ""internals"": 500, ""facets"": [{ ""id"": ""front"", ""armor"": 4000 }] }],
                            ""components"": []
                        }
                    }
                }
            }");
            var model = TacSimUnitDesignerModel.Parse(draftDoc);
            var report = TacSimFleetBalanceModel.BuildReport(catalogUnits, model);

            Assert.AreEqual(4, report.Rows.Count);
            Assert.IsNotNull(report.ActiveRow);
            Assert.AreEqual(100, report.ActiveArmorPercentile);
            Assert.GreaterOrEqual(report.ActiveRow.Anomalies.Count, 2);
            Assert.AreEqual("Internals", report.XLabel);
            Assert.AreEqual("Total Armor", report.YLabel);
            Assert.AreEqual(600.0, report.MaxX);
            Assert.AreEqual(4000.0, report.MaxY);
            Assert.That(report.ActiveRow.PlotX, Is.InRange(36.0, 304.0));
            Assert.AreEqual(16.0, report.ActiveRow.PlotY);

            var massReport = TacSimFleetBalanceModel.BuildReport(catalogUnits, model, "armor_vs_mass");
            Assert.AreEqual("Dry Mass (t)", massReport.XLabel);
            Assert.AreEqual(240.0, massReport.MaxX);

            var wpnReport = TacSimFleetBalanceModel.BuildReport(catalogUnits, model, "weapons_vs_armor");
            Assert.AreEqual("Weapon Hardpoints", wpnReport.XLabel);
            Assert.AreEqual(2.0, wpnReport.MaxX);

            string md = TacSimFleetBalanceModel.ExportMarkdownTable(report);
            Assert.IsTrue(md.Contains("Super Tank Draft (Draft)"));
            Assert.IsTrue(md.Contains("| Unit | Class |"));

            var rootGo = new GameObject("TestFleetBalanceView");
            try
            {
                var view = new TacSimUnitDesignerView(rootGo.transform, null, null);
                view.Refresh(draftDoc, catalogUnits);
                Assert.IsNotNull(view.LastFleetBalanceReport);
                Assert.AreEqual(4, view.LastFleetBalanceReport.Rows.Count);
                Assert.IsNotNull(view.LastFleetCoverage);
                Assert.AreEqual(2, view.LastFleetCoverage.CoveredRoleCount);
                Assert.AreEqual(6, view.LastFleetCoverage.TotalRoleCount);
                Assert.AreEqual(4, view.LastFleetCoverage.MissingWizardArchetypes.Count);
                Assert.AreEqual("corvette", view.LastFleetCoverage.MissingWizardArchetypes[0]);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }

            // Deterministic UnitId tie-break when EHP and label match
            var tied = TacSimFleetBalanceModel.BuildReport(new List<StudioUnitCatalogEntry>
            {
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.z_twin", Label = "Twin", UnitClass = "armour", TotalArmor = 100, TotalInternals = 100 },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.a_twin", Label = "Twin", UnitClass = "armour", TotalArmor = 100, TotalInternals = 100 },
            }, null);
            Assert.AreEqual("tacsim.unit.a_twin", tied.Rows[0].UnitId);
            Assert.AreEqual("tacsim.unit.z_twin", tied.Rows[1].UnitId);
        }
    }
}
