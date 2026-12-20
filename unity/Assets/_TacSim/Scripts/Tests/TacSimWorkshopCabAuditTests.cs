using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimWorkshopCabAuditTests
    {
        [Test]
        public void WorkshopTariffAudit_FlagsCeilingOvershoot_AndClampsCleanly()
        {
            var doc = JsonNode.Parse(@"{
                ""version"": 1,
                ""tariff"": {
                    ""cost_per_structural_point_repair"": 100,
                    ""duration_ic_per_structural_point_repair"": 36,
                    ""base_cost_reconstruct_section"": 80000,
                    ""base_duration_ic_reconstruct_section"": 28800,
                    ""cost_repair_component"": 20000,
                    ""duration_ic_repair_component"": 7200,
                    ""labor_cost_replace_component"": 50000,
                    ""duration_ic_replace_component"": 14400,
                    ""cost_per_ammo_round"": 25,
                    ""duration_ic_rearm_component"": 1800,
                    ""min_multiplier_permille"": 500,
                    ""max_multiplier_permille"": 2500
                }
            }");

            var rep = TacSimWorkshopCabAuditModel.AuditWorkshopTariff(doc);
            Assert.That(rep.ExceedsBayCeiling, Is.True);
            Assert.That(rep.RefitMaxCr, Is.EqualTo(1250.0));
            Assert.That(rep.Estimates.Count, Is.EqualTo(3));
            Assert.That(rep.Findings.Exists(f => f.Code == "EXCEEDS_BAY_CEILING"), Is.True);

            var clamped = TacSimWorkshopCabAuditModel.ClampTariffToBayCeiling(doc, out int fixedCount);
            Assert.That(fixedCount, Is.EqualTo(1));
            var after = TacSimWorkshopCabAuditModel.AuditWorkshopTariff(clamped);
            Assert.That(after.ExceedsBayCeiling, Is.False);
            Assert.That(after.MaxMultPermille, Is.EqualTo(2000L));
        }

        [Test]
        public void CabTemplateAudit_DetectsDuplicateUnderPayloadAndUncovered_AndRepairs()
        {
            var doc = JsonNode.Parse(@"{
                ""version"": 1,
                ""templates"": {
                    ""armour_cab"": {
                        ""applies"": [""tacsim.unit.line_tank"", ""tacsim.unit.biped_mk1""],
                        ""logistics"": { ""berths"": 2, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 150 },
                        ""interior"": { ""space"": ""cab"", ""store"": ""locker"", ""rooms"": [{ ""id"": ""cab"" }, { ""id"": ""locker"" }] }
                    },
                    ""walker_cab"": {
                        ""applies"": [""tacsim.unit.biped_mk1""],
                        ""logistics"": { ""berths"": 1, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 220 },
                        ""interior"": { ""space"": ""cab"", ""store"": ""locker"", ""rooms"": [{ ""id"": ""cab"" }, { ""id"": ""locker"" }] }
                    }
                }
            }");
            var units = new List<StudioUnitCatalogEntry>
            {
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", IsShip = false },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk1", IsShip = false },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.heavy_mk1", IsShip = false },
                new StudioUnitCatalogEntry { UnitId = "tacsim.unit.dray", IsShip = true }
            };

            var rep = TacSimWorkshopCabAuditModel.AuditCabTemplates(doc, units);
            Assert.That(rep.DuplicateUnits.Count, Is.EqualTo(1));
            Assert.That(rep.UncoveredGroundUnits.Count, Is.EqualTo(1));
            Assert.That(rep.Findings.Exists(f => f.Code == "DUPLICATE_UNIT_ASSIGNMENT"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "PAYLOAD_UNDER_OCCUPANT"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "UNCOVERED_GROUND_UNIT"), Is.True);

            var repaired = TacSimWorkshopCabAuditModel.RepairCabTemplateConflicts(doc, out int fixedCount);
            Assert.That(fixedCount, Is.EqualTo(2));
            var after = TacSimWorkshopCabAuditModel.AuditCabTemplates(repaired, units);
            Assert.That(after.ErrorCount, Is.EqualTo(0));
            Assert.That(after.DuplicateUnits.Count, Is.EqualTo(0));

            // Repairs non-positive tariff rate fields and invalid cab interior room anchors
            var zeroRateDoc = JsonNode.Parse(@"{
                ""version"": 1,
                ""tariff"": {
                    ""cost_per_structural_point_repair"": 0, ""duration_ic_per_structural_point_repair"": 36,
                    ""base_cost_reconstruct_section"": 80000, ""base_duration_ic_reconstruct_section"": 28800,
                    ""cost_repair_component"": -5, ""duration_ic_repair_component"": 7200,
                    ""labor_cost_replace_component"": 40000, ""duration_ic_replace_component"": 14400,
                    ""cost_per_ammo_round"": 0, ""duration_ic_rearm_component"": 1800,
                    ""min_multiplier_permille"": 500, ""max_multiplier_permille"": 2000
                }
            }");
            var fixedRate = TacSimWorkshopCabAuditModel.ClampTariffToBayCeiling(zeroRateDoc, out int rateFixes);
            Assert.That(rateFixes, Is.EqualTo(3));
            Assert.That(TacSimWorkshopCabAuditModel.AuditWorkshopTariff(fixedRate).ErrorCount, Is.EqualTo(0));

            var badAnchorDoc = JsonNode.Parse(@"{
                ""version"": 1,
                ""templates"": {
                    ""armour_cab"": {
                        ""applies"": [""tacsim.unit.scout_mk1""],
                        ""logistics"": { ""berths"": 1, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 220 },
                        ""interior"": { ""space"": ""ghost_cab"", ""store"": ""ghost_store"", ""rooms"": [{ ""id"": ""cockpit"" }] }
                    }
                }
            }");
            Assert.That(TacSimWorkshopCabAuditModel.AuditCabTemplates(badAnchorDoc).Findings.Exists(f => f.Code == "MISSING_INTERIOR_ANCHORS"), Is.True);
            var fixedAnchor = TacSimWorkshopCabAuditModel.RepairCabTemplateConflicts(badAnchorDoc, out int anchorFixes);
            Assert.That(anchorFixes, Is.EqualTo(2));
            Assert.That(TacSimWorkshopCabAuditModel.AuditCabTemplates(fixedAnchor).Findings.Count, Is.EqualTo(0));
        }

        [Test]
        public void WorkshopTariffDivCeilAndUpperBoundsAndCanonicalCabClasses()
        {
            var divCeilDoc = JsonNode.Parse(@"{
                ""version"": 1,
                ""tariff"": {
                    ""cost_per_structural_point_repair"": 100,
                    ""duration_ic_per_structural_point_repair"": 36,
                    ""base_cost_reconstruct_section"": 2000000000,
                    ""base_duration_ic_reconstruct_section"": 3000000,
                    ""cost_repair_component"": 20000,
                    ""duration_ic_repair_component"": 7200,
                    ""labor_cost_replace_component"": 99010,
                    ""duration_ic_replace_component"": 14400,
                    ""cost_per_ammo_round"": 25,
                    ""duration_ic_rearm_component"": 1800,
                    ""min_multiplier_permille"": 500,
                    ""max_multiplier_permille"": 1010
                }
            }");
            var rep = TacSimWorkshopCabAuditModel.AuditWorkshopTariff(divCeilDoc);
            Assert.That(rep.ExceedsBayCeiling, Is.True);
            Assert.That(rep.RefitMaxCr, Is.EqualTo(1000.01));
            Assert.That(rep.Findings.FindAll(f => f.Code == "RATE_EXCEEDS_LOADER_MAX").Count, Is.EqualTo(2));

            var clamped = TacSimWorkshopCabAuditModel.ClampTariffToBayCeiling(divCeilDoc, out _);
            Assert.That(TacSimWorkshopCabAuditModel.AuditWorkshopTariff(clamped).ErrorCount, Is.EqualTo(0));

            var badCab = JsonNode.Parse(@"{
                ""version"": 2,
                ""templates"": {
                    ""custom_cab"": {
                        ""applies"": [""tacsim.unit.line_tank""],
                        ""logistics"": { ""berths"": 1, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 220 },
                        ""interior"": { ""space"": ""cab"", ""store"": ""locker"", ""rooms"": [{ ""id"": ""cab"" }, { ""id"": ""locker"" }] }
                    }
                }
            }");
            var cabRep = TacSimWorkshopCabAuditModel.AuditCabTemplates(badCab);
            Assert.That(cabRep.Findings.Exists(f => f.Code == "INVALID_TEMPLATE_VERSION"), Is.True);
            Assert.That(cabRep.Findings.Exists(f => f.Code == "UNKNOWN_TEMPLATE_CLASS"), Is.True);
        }

        [Test]
        public void ComponentStudioView_WorkshopAndCabReadinessHealers_WorkEndToEnd()
        {
            var rootGo = new UnityEngine.GameObject("WorkshopCabViewTestRoot");
            try
            {
                JsonNode committed = null;
                string statusMsg = null;
                var view = new TacSimComponentStudioView(rootGo.transform, null, (doc, msg) =>
                {
                    committed = doc;
                    statusMsg = msg;
                });

                var catalog = new ContentStudioCatalog();
                catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", UnitClass = "vehicle", IsShip = false });
                catalog.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk1", UnitClass = "walker", IsShip = false });

                var brokenTariff = JsonNode.Parse(@"{
                    ""version"": 2,
                    ""tariff"": {
                        ""cost_per_structural_point_repair"": 100, ""duration_ic_per_structural_point_repair"": 36,
                        ""base_cost_reconstruct_section"": 80000, ""base_duration_ic_reconstruct_section"": 28800,
                        ""cost_repair_component"": 0, ""duration_ic_repair_component"": 7200,
                        ""labor_cost_replace_component"": 50000, ""duration_ic_replace_component"": 14400,
                        ""cost_per_ammo_round"": 25, ""min_multiplier_permille"": 1200, ""max_multiplier_permille"": 2500
                    }
                }");
                view.Refresh(brokenTariff, "", catalog);
                Assert.IsNotNull(view.LastWorkshopReadiness);
                Assert.AreEqual("F", view.LastWorkshopReadiness.Grade);

                var tRes = view.TriggerHealWorkshopTariffCompliance();
                Assert.IsNotNull(tRes);
                Assert.IsTrue(tRes.Changed);
                Assert.IsNotNull(committed);
                StringAssert.Contains("Grade A", statusMsg);
                view.Refresh(committed, "", catalog);
                Assert.AreEqual(100, view.LastWorkshopReadiness.ReadinessScore);
                Assert.IsFalse(view.TriggerHealWorkshopTariffCompliance().Changed);

                committed = null;
                var brokenCab = JsonNode.Parse(@"{
                    ""version"": 2,
                    ""templates"": {
                        ""custom_cab"": {
                            ""applies"": [""tacsim.unit.line_tank""],
                            ""logistics"": { ""berths"": 1, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 220 },
                            ""interior"": { ""space"": ""cab"", ""store"": ""locker"", ""rooms"": [] }
                        }
                    }
                }");
                view.Refresh(brokenCab, "custom_cab", catalog);
                Assert.IsNotNull(view.LastCabTemplatesReadiness);
                Assert.AreEqual("F", view.LastCabTemplatesReadiness.Grade);
                Assert.AreEqual(50, view.LastCabTemplatesReadiness.FleetCoveragePct);

                var cRes = view.TriggerHealCabTemplatesFull();
                Assert.IsNotNull(cRes);
                Assert.IsTrue(cRes.Changed);
                Assert.AreEqual(2, cRes.TemplatesSynthesized);
                Assert.IsNotNull(committed);
                StringAssert.Contains("Grade A", statusMsg);
                view.Refresh(committed, "armour_cab", catalog);
                Assert.AreEqual(100, view.LastCabTemplatesReadiness.ReadinessScore);
                Assert.AreEqual(100, view.LastCabTemplatesReadiness.FleetCoveragePct);
                Assert.IsFalse(view.TriggerHealCabTemplatesFull().Changed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }
    }
}
