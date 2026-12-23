using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimCharterContractAuditTests
    {
        [Test]
        public void CharterContractAudit_FlagsInvertedFareBandAndEmptyDuties()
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

            // Same-pack prefixed NPC references resolve cleanly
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

            // B-350: the game has no `+crew`, so an NPC whose only command it is cannot tell a captain how to hire.
            JsonNode Knows(string command) => JsonNode.Parse(prefDoc.ToJson().Replace("\"command_refs\":[]", "\"command_refs\":[\"" + command + "\"]"));
            Assert.That(TacSimCharterContractAuditModel.Audit(Knows("+crew")).Findings.Exists(f => f.Code == "MISSING_CHARTER_COMMAND"), Is.True);
            Assert.That(TacSimCharterContractAuditModel.Audit(Knows("+sortie")).Findings.Exists(f => f.Code == "MISSING_CHARTER_COMMAND"), Is.False);
        }

        [Test]
        public void QuestNpcView_ShowsTheCharterCoverage()
        {
            var host = new GameObject("CharterCoverageHost");
            try
            {
                var view = new TacSimQuestNpcView(host.transform, null, (_, __) => { }, _ => { }, () => { });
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
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void QuestNpcView_FindsOrphanNpcsUnknownPortsAndFlatFares()
        {
            var host = new GameObject("CharterFullHealHost");
            try
            {
                var view = new TacSimQuestNpcView(host.transform, null, (_, __) => { }, _ => { }, () => { });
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

                Assert.IsNotNull(view.LastCatalogCharterPortfolio);
                Assert.AreEqual(1, view.LastCatalogCharterPortfolio.TotalCharterPacks);
                StringAssert.Contains(view.LastCatalogCharterPortfolio.Summary + TacSimGunCatalogModel.SuiteScopeNote, view.TelemetryText);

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

        // B-191: a contract names a port by its venue, which the game looks up.
        [Test]
        public void CharterContractAudit_AsksForTheVenueWhenAContractNamesAPortByItsEntryId()
        {
            var ports = new[]
            {
                new StudioPortEntry { Id = "ceres_port", Venue = "ceres", Location = "ceres" },
                new StudioPortEntry { Id = "stickney_port", Venue = "stickney", Location = "phobos" },
            };
            JsonNode Charters(string port, string destination) => JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.charters.venues"", ""version"": 1, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""npc.solo"": { ""kind"": ""npc"", ""def"": { ""name"": ""Solo"", ""profile"": { ""command_refs"": [""+passage"", ""+sortie""] } } },
                    ""crew.solo"": { ""kind"": ""crew_offer"", ""def"": { ""npc"": ""npc.solo"", ""terms"": { ""schema"": 1, ""port"": ""PORT"", ""duties"": [""mining""] } } },
                    ""passenger.solo"": { ""kind"": ""passenger"", ""def"": { ""npc"": ""npc.solo"", ""origin"": ""ceres"", ""destination"": ""DEST"", ""opening_fare_minor"": 30000, ""max_fare_minor"": 50000, ""funding_minor"": 55000 } }
                }
            }".Replace("PORT", port).Replace("DEST", destination));

            Assert.AreEqual(0, TacSimCharterContractAuditModel.Audit(Charters("ceres", "stickney"), ports).Findings.Count);
            CollectionAssert.AreEqual(
                new[]
                {
                    "Crew contract 'crew.solo' port 'ceres_port' is not a venue; the game looks for 'ceres'.",
                    "Passenger 'passenger.solo' destination 'phobos' is not a venue; the game looks for 'stickney'.",
                },
                TacSimCharterContractAuditModel.Audit(Charters("ceres_port", "phobos"), ports).Findings.ConvertAll(f => f.Message));
        }
    }
}
