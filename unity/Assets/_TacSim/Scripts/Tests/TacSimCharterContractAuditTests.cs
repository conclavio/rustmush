using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimCharterContractAuditTests
    {
        [Test]
        public void CharterContractAudit_FlagsInvertedFareBandAndEmptyDuties_AndRepairs()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.passengers.broken"", ""version"": 1 },
                ""entries"": {
                    ""npc.nadia"": { ""kind"": ""npc"", ""def"": { ""name"": ""Nadia"", ""profile"": { ""command_refs"": [] } } },
                    ""passenger.nadia"": {
                        ""kind"": ""passenger"",
                        ""def"": { ""npc"": ""npc.nadia"", ""origin"": ""ceres"", ""destination"": ""ceres"", ""opening_fare_minor"": 60000, ""max_fare_minor"": 40000, ""funding_minor"": 30000 }
                    },
                    ""npc.ilya"": { ""kind"": ""npc"", ""def"": { ""name"": ""Ilya"", ""profile"": { ""command_refs"": [] } } },
                    ""crew.ilya"": { ""kind"": ""crew_offer"", ""def"": { ""npc"": ""npc.ilya"", ""terms"": { ""schema"": 1, ""port"": ""ceres"", ""duties"": [] } } }
                }
            }");

            var rep = TacSimCharterContractAuditModel.Audit(doc);
            Assert.That(rep.CrewCount, Is.EqualTo(1));
            Assert.That(rep.PassengerCount, Is.EqualTo(1));
            Assert.That(rep.Findings.Exists(f => f.Code == "SAME_ORIGIN_DESTINATION"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "INVERTED_FARE_BAND"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "UNFUNDED_MAX_FARE"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "EMPTY_CREW_DUTIES"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "MISSING_CHARTER_COMMAND"), Is.True);

            var fixedDoc = TacSimCharterContractAuditModel.Repair(doc, out int fixedCount);
            Assert.That(fixedCount, Is.GreaterThanOrEqualTo(5));
            var after = TacSimCharterContractAuditModel.Audit(fixedDoc);
            Assert.That(after.ErrorCount, Is.EqualTo(0));
            Assert.That(after.WarningCount, Is.EqualTo(0));
        }

        [Test]
        public void CharterContractAudit_HandlesTechnicianDutiesLegacyUnfundedFaresMissingPortsAndRoundingParity()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.charters.edge"", ""version"": 1 },
                ""entries"": {
                    ""npc.tech"": { ""kind"": ""npc"", ""def"": { ""name"": ""Tech"", ""profile"": { ""command_refs"": [""+sortie""] } } },
                    ""crew.tech"": { ""kind"": ""crew_offer"", ""def"": { ""npc"": ""npc.tech"", ""terms"": { ""schema"": 1, ""port"": ""ceres"", ""duties"": [""technician"", ""technician"", ""piracy""] } } },
                    ""npc.legacy"": { ""kind"": ""npc"", ""def"": { ""name"": ""Legacy"", ""profile"": { ""command_refs"": [""+passage""] } } },
                    ""passenger.legacy"": { ""kind"": ""passenger"", ""def"": { ""npc"": ""npc.legacy"", ""origin"": """", ""destination"": ""stickney"", ""fare_minor"": 40000, ""funding_minor"": 15060 } },
                    ""npc.nofare"": { ""kind"": ""npc"", ""def"": { ""name"": ""NoFare"", ""profile"": { ""command_refs"": [""+passage""] } } },
                    ""passenger.nofare"": { ""kind"": ""passenger"", ""def"": { ""npc"": ""npc.nofare"", ""origin"": ""ceres"", ""destination"": ""stickney"", ""funding_minor"": 10000 } }
                }
            }");

            var rep = TacSimCharterContractAuditModel.Audit(doc);
            Assert.That(rep.TechnicianDuties, Is.EqualTo(2));
            Assert.That(rep.TotalPassengerFundingCr, Is.EqualTo(251)); // 151 (rounded from 150.6) + 100
            Assert.That(rep.Findings.Exists(f => f.Code == "UNKNOWN_CREW_DUTY"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "DUPLICATE_CREW_DUTY"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "MISSING_CONTRACT_PORT"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "UNFUNDED_MAX_FARE"), Is.True);
            Assert.That(rep.Findings.Exists(f => f.Code == "INVERTED_FARE_BAND"), Is.True);

            var fixedDoc = TacSimCharterContractAuditModel.Repair(doc, out int fixedCount);
            Assert.That(fixedCount, Is.GreaterThanOrEqualTo(5));
            var after = TacSimCharterContractAuditModel.Audit(fixedDoc);
            Assert.That(after.ErrorCount, Is.EqualTo(0));
            Assert.That(after.WarningCount, Is.EqualTo(0));
            Assert.That(after.TechnicianDuties, Is.EqualTo(1));
            Assert.That(after.CrewContracts.Count, Is.EqualTo(1));
            Assert.That(after.PassengerContracts.Count, Is.EqualTo(2));

            // Same-pack prefixed NPC references resolve cleanly in both audit and repair
            var prefDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.cast.prefixed"", ""version"": 1 },
                ""entries"": {
                    ""npc.vera"": { ""kind"": ""npc"", ""def"": { ""name"": ""Vera"", ""profile"": { ""command_refs"": [] } } },
                    ""crew.vera"": { ""kind"": ""crew_offer"", ""def"": { ""npc"": ""tacsim.cast.prefixed.npc.vera"", ""terms"": { ""port"": ""ceres"", ""duties"": [""mining""] } } }
                }
            }");
            var prefRep = TacSimCharterContractAuditModel.Audit(prefDoc);
            Assert.That(prefRep.Findings.Exists(f => f.Code == "ORPHAN_CONTRACT_NPC"), Is.False);
            Assert.That(prefRep.Findings.Exists(f => f.Code == "MISSING_CHARTER_COMMAND"), Is.True);
            var prefFixed = TacSimCharterContractAuditModel.Repair(prefDoc, out int prefFixes);
            Assert.That(prefFixes, Is.EqualTo(1));
            Assert.That(TacSimCharterContractAuditModel.Audit(prefFixed).Findings.Count, Is.EqualTo(0));
        }

        [Test]
        public void QuestNpcView_CharterCoverageYieldAndSeeder_WorksEndToEnd()
        {
            var host = new GameObject("CharterCoverageHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimQuestNpcView(host.transform, null, (d, _) => committed = d, _ => { }, () => { });
                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.charters.ceres_mix"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""npc.ilya"": { ""kind"": ""npc"", ""def"": { ""name"": ""Ilya Mendes"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c10_slack_line"", ""tier"": ""minor"", ""profile"": { ""command_refs"": [""+sortie""] } } },
                        ""crew.ilya"": { ""kind"": ""crew_offer"", ""def"": { ""npc"": ""npc.ilya"", ""terms"": { ""schema"": 1, ""port"": ""ceres"", ""mission_scope"": ""subordinate_operator"", ""duties"": [""mining"", ""recovery""] } } },
                        ""npc.nadia"": { ""kind"": ""npc"", ""def"": { ""name"": ""Nadia Okafor"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c10_slack_line"", ""tier"": ""minor"", ""profile"": { ""command_refs"": [""+passage""] } } },
                        ""passenger.nadia"": { ""kind"": ""passenger"", ""def"": { ""npc"": ""npc.nadia"", ""origin"": ""ceres"", ""destination"": ""stickney"", ""opening_fare_minor"": 30000, ""max_fare_minor"": 50000, ""funding_minor"": 55000 } }
                    }
                }");

                view.Refresh(ContentStudioTab.Npcs, "tacsim.charters.ceres_mix", doc, "npc.ilya", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastCharterCoverageYield);
                Assert.AreEqual(70, view.LastCharterCoverageYield.CharterReadinessScore);
                Assert.AreEqual("C", view.LastCharterCoverageYield.ReadinessGrade);
                Assert.AreEqual(2, view.LastCharterCoverageYield.CoveredDutyCount);
                Assert.AreEqual(0, view.LastCharterCoverageYield.ReturnCoveragePct);

                Assert.AreEqual(3, view.TriggerSeedMissingCharterCoverage());
                Assert.IsNotNull(committed);
                view.Refresh(ContentStudioTab.Npcs, "tacsim.charters.ceres_mix", committed, "npc.ilya", ContentStudioCatalog.Empty());
                Assert.AreEqual(100, view.LastCharterCoverageYield.CharterReadinessScore);
                Assert.AreEqual("A", view.LastCharterCoverageYield.ReadinessGrade);
                Assert.AreEqual(4, view.LastCharterCoverageYield.CoveredDutyCount);
                Assert.AreEqual(100, view.LastCharterCoverageYield.ReturnCoveragePct);
                Assert.AreEqual(0, view.TriggerSeedMissingCharterCoverage());
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void QuestNpcView_CharterPackReadinessAndFullHealer_SynthesizesOrphansRebindsPortsExpandsFaresAndIsIdempotent()
        {
            var host = new GameObject("CharterFullHealHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimQuestNpcView(host.transform, null, (d, _) => committed = d, _ => { }, () => { });
                var cat = ContentStudioCatalog.Empty();
                cat.Ports.Add(new StudioPortEntry { Id = "ceres_port", Venue = "ceres", Location = "ceres_freeport" });
                cat.Ports.Add(new StudioPortEntry { Id = "stickney_port", Venue = "stickney", Location = "stickney_yards" });

                var doc = JsonNode.Parse(@"{
                    ""manifest"": { ""id"": ""tacsim.charters.full_heal"", ""version"": 1, ""kind"": ""campaign_seed"" },
                    ""entries"": {
                        ""crew.orphan"": {
                            ""kind"": ""crew_offer"",
                            ""def"": { ""npc"": ""npc.missing_driller"", ""terms"": { ""schema"": 1, ""port"": ""ghost_station"", ""duties"": [""mining""] } }
                        },
                        ""npc.nadia"": {
                            ""kind"": ""npc"",
                            ""def"": { ""name"": ""Nadia"", ""room_pack"": ""neighborhood.ceres_freeport"", ""room"": ""room.c10_slack_line"", ""tier"": ""minor"", ""profile"": { ""command_refs"": [""+passage""] } }
                        },
                        ""passenger.nadia"": {
                            ""kind"": ""passenger"",
                            ""def"": { ""npc"": ""npc.nadia"", ""origin"": ""ceres"", ""destination"": ""stickney_port"", ""opening_fare_minor"": 40000, ""max_fare_minor"": 40000, ""funding_minor"": 20000 }
                        }
                    }
                }");

                view.Refresh(ContentStudioTab.Npcs, "tacsim.charters.full_heal", doc, "npc.nadia", cat);
                Assert.IsNotNull(view.LastCharterPackReadiness);
                Assert.AreEqual(1, view.LastCharterPackReadiness.OrphanNpcCount);
                Assert.AreEqual(2, view.LastCharterPackReadiness.UnknownPortCount);
                Assert.AreEqual(1, view.LastCharterPackReadiness.FlatFareCount);
                Assert.IsFalse(view.LastCharterPackReadiness.ReadyForRelease);

                var res = view.TriggerHealCharterPackFull();
                Assert.IsNotNull(res);
                Assert.IsTrue(res.Changed);
                Assert.AreEqual(1, res.SynthesizedNpcCount);
                Assert.AreEqual(2, res.ReboundPortCount);
                // The server matches a port by its venue, so an entry id is unknown and is healed into one.
                Assert.AreEqual("ceres", committed["entries"]["crew.orphan"]["def"]["terms"].Str("port"));
                Assert.AreEqual("stickney", committed["entries"]["passenger.nadia"]["def"].Str("destination"));
                Assert.AreEqual(1, res.ExpandedFlatFareCount);
                Assert.AreEqual(100, res.AfterScore);
                Assert.AreEqual("A", res.AfterGrade);
                Assert.IsNotNull(committed);

                view.Refresh(ContentStudioTab.Npcs, "tacsim.charters.full_heal", committed, "npc.nadia", cat);
                Assert.IsTrue(view.LastCharterPackReadiness.ReadyForRelease);
                Assert.AreEqual(0, view.LastCharterPackReadiness.AutoFixableCount);
                Assert.IsFalse(TacSimCharterContractAuditModel.HealPackFull(committed, cat.Ports).Changed);
                Assert.IsNotNull(view.LastCatalogCharterPortfolio);
                Assert.AreEqual(1, view.LastCatalogCharterPortfolio.TotalCharterPacks);
                Assert.AreEqual(1, view.LastCatalogCharterPortfolio.ReadyPackCount);
                Assert.AreEqual(100, view.LastCatalogCharterPortfolio.ReturnSymmetryPct);
                Assert.AreEqual("A", view.LastCatalogCharterPortfolio.Grade);

                var emptyPort = TacSimCharterContractAuditModel.AuditCatalogCharterPortfolio(
                    new System.Collections.Generic.List<TacSimCharterContractAuditModel.StudioCharterPortfolioPackInput>(), cat.Ports);
                Assert.AreEqual(0, emptyPort.TotalCharterPacks);
                Assert.AreEqual(0, emptyPort.PortfolioScore);
                Assert.AreEqual("F", emptyPort.Grade);
                Assert.AreEqual(1, emptyPort.Findings.Count);
                Assert.AreEqual("EMPTY_CHARTER_PORTFOLIO", emptyPort.Findings[0].Code);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
