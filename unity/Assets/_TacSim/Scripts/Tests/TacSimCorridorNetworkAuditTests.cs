using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimCorridorNetworkAuditTests
    {
        private const string CorridorFixture = @"{
            ""manifest"": { ""id"": ""tacsim.lane.test"", ""version"": 1 },
            ""entries"": {
                ""ceres_freeport"": { ""kind"": ""location"", ""def"": { ""label"": ""Ceres"" } },
                ""stickney_yards"": { ""kind"": ""location"", ""def"": { ""label"": ""Stickney"" } },
                ""lost_rock"": { ""kind"": ""location"", ""def"": { ""label"": ""Lost Rock"" } },
                ""ceres_port"": {
                    ""kind"": ""port"",
                    ""def"": {
                        ""location"": ""ceres_freeport"",
                        ""venue"": ""ceres"",
                        ""orgs"": [ { ""id"": ""ex"", ""capital_major"": 250000 } ],
                        ""vendors"": [
                            { ""org"": ""ex"", ""asks"": [ { ""good"": ""propellant"", ""price_major"": 40 }, { ""good"": ""provisions"", ""price_major"": 10 } ], ""bids"": [] }
                        ],
                        ""routes"": { ""stickney"": [ ""ceres_stickney"" ] }
                    }
                },
                ""stickney_port"": {
                    ""kind"": ""port"",
                    ""def"": {
                        ""location"": ""stickney_yards"",
                        ""venue"": ""stickney"",
                        ""orgs"": [ { ""id"": ""kasei"", ""capital_major"": 40000 } ],
                        ""vendors"": [ { ""org"": ""ghost"", ""asks"": [], ""bids"": [] } ],
                        ""routes"": { ""ceres"": [ ""stickney_ceres"", ""missing_route"" ] }
                    }
                },
                ""lost_port"": {
                    ""kind"": ""port"",
                    ""def"": {
                        ""location"": ""lost_rock"",
                        ""venue"": ""lost"",
                        ""site"": { ""name"": ""Lost Site"" }
                    }
                },
                ""ceres_stickney"": {
                    ""kind"": ""route"",
                    ""def"": { ""from"": ""ceres_freeport"", ""to"": ""stickney_yards"", ""legs"": [ { ""to"": ""stickney_yards"", ""base_s"": 100000 } ], ""propellant"": 4 }
                },
                ""stickney_ceres"": {
                    ""kind"": ""route"",
                    ""def"": { ""from"": ""stickney_yards"", ""to"": ""ceres_freeport"", ""legs"": [ { ""to"": ""ceres_freeport"", ""base_s"": 160000 } ], ""propellant"": 8 }
                }
            }
        }";

        [Test]
        public void Audit_DetectsIsolatedPortMissingRouteAndAsymmetricPair_AndSymmetrizeRepairs()
        {
            var doc = JsonNode.Parse(CorridorFixture);
            var report = TacSimCorridorNetworkAuditModel.Audit(doc);

            Assert.That(report.PortCount, Is.EqualTo(3));
            Assert.That(report.ReachablePortCount, Is.EqualTo(2));
            Assert.That(report.StronglyConnected, Is.False);
            Assert.That(report.TotalCorridorCapitalCr, Is.EqualTo(290000L));
            Assert.That(report.AsymmetricPairs.Count, Is.EqualTo(1));
            Assert.That(report.Findings.Exists(f => f.Code == "ISOLATED_PORT"), Is.True);
            Assert.That(report.Findings.Exists(f => f.Code == "MISSING_PORT_ROUTE_REF"), Is.True);
            Assert.That(report.Findings.Exists(f => f.Code == "UNASSIGNED_VENDOR_ORG"), Is.True);
            Assert.That(report.Findings.Exists(f => f.Code == "THIN_PORT_CAPITAL"), Is.True);
            Assert.That(report.Findings.Exists(f => f.Code == "ASYMMETRIC_ROUTE_PAIR"), Is.True);

            var fixedDoc = TacSimCorridorNetworkAuditModel.SymmetrizeAsymmetricRoutes(doc, out int fixedCount);
            Assert.That(fixedCount, Is.EqualTo(1));
            var after = TacSimCorridorNetworkAuditModel.Audit(fixedDoc);
            Assert.That(after.AsymmetricPairs.Count, Is.EqualTo(0));
            Assert.That(fixedDoc["entries"]["ceres_stickney"]["def"]["legs"][0].Double("base_s", 0.0), Is.EqualTo(130000.0));
            Assert.That(fixedDoc["entries"]["stickney_ceres"]["def"]["legs"][0].Double("base_s", 0.0), Is.EqualTo(130000.0));
        }

        [Test]
        public void SymmetrizeMultiLegRoute_ProportionallyScalesAndFlagsSelfLoopAndZeroDuration()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.lane.multileg"", ""version"": 1 },
                ""entries"": {
                    ""a"": { ""kind"": ""location"", ""def"": { ""label"": ""A"" } },
                    ""b"": { ""kind"": ""location"", ""def"": { ""label"": ""B"" } },
                    ""p_a"": { ""kind"": ""port"", ""def"": { ""location"": ""a"", ""venue"": ""A"", ""workshop"": { ""multiplier_permille"": 1100 }, ""orgs"": [{ ""id"": ""o"", ""capital_major"": 200000 }], ""vendors"": [{ ""org"": ""o"", ""asks"": [{ ""good"": ""propellant"", ""price_major"": 40 }, { ""good"": ""provisions"", ""price_major"": 10 }], ""bids"": [] }] } },
                    ""p_b"": { ""kind"": ""port"", ""def"": { ""location"": ""b"", ""venue"": ""B"", ""orgs"": [{ ""id"": ""o"", ""capital_major"": 300000 }], ""vendors"": [{ ""org"": ""o"", ""asks"": [{ ""good"": ""propellant"", ""price_major"": 40 }, { ""good"": ""provisions"", ""price_major"": 10 }], ""bids"": [] }] } },
                    ""a_to_b"": { ""kind"": ""route"", ""def"": { ""from"": ""a"", ""to"": ""b"", ""legs"": [{ ""to"": ""m1"", ""base_s"": 50000 }, { ""to"": ""m2"", ""base_s"": 50000 }, { ""to"": ""b"", ""base_s"": 50000 }], ""propellant"": 4 } },
                    ""b_to_a"": { ""kind"": ""route"", ""def"": { ""from"": ""b"", ""to"": ""a"", ""legs"": [{ ""to"": ""a"", ""base_s"": 30000 }], ""propellant"": 4 } },
                    ""loop_zero"": { ""kind"": ""route"", ""def"": { ""from"": ""a"", ""to"": ""a"", ""legs"": [{ ""to"": ""a"", ""base_s"": 0 }] } }
                }
            }");

            var before = TacSimCorridorNetworkAuditModel.Audit(doc);
            Assert.That(before.Findings.Exists(f => f.Code == "SELF_LOOP_ROUTE"), Is.True);
            Assert.That(before.Findings.Exists(f => f.Code == "NON_POSITIVE_ROUTE_DURATION"), Is.True);
            Assert.That(before.Ports[0].PortId, Is.EqualTo("p_b")); // sorted descending by capital
            Assert.That(before.Ports[1].WorkshopMultiplierPermille, Is.EqualTo(1100));

            var sym = TacSimCorridorNetworkAuditModel.SymmetrizeAsymmetricRoutes(doc, out int fixedCount);
            Assert.That(fixedCount, Is.EqualTo(1));
            var after = TacSimCorridorNetworkAuditModel.Audit(sym);
            Assert.That(after.AsymmetricPairs.Count, Is.EqualTo(0));
            var legs = sym["entries"]["a_to_b"]["def"]["legs"].AsArray();
            long sum = 0;
            for (int i = 0; i < legs.Count; i++) sum += legs[i].Long("base_s", 0);
            Assert.That(sum, Is.EqualTo(90000L));

            // Flags UNASSIGNED_VENDOR_ORG when port orgs is empty and ignores 0s broken routes during fastest-pair selection
            var edgeDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.lane.edge"", ""version"": 1 },
                ""entries"": {
                    ""a"": { ""kind"": ""location"", ""def"": { ""label"": ""A"" } },
                    ""b"": { ""kind"": ""location"", ""def"": { ""label"": ""B"" } },
                    ""p_a"": { ""kind"": ""port"", ""def"": { ""location"": ""a"", ""venue"": ""A"", ""orgs"": [], ""vendors"": [{ ""org"": ""undeclared_org"", ""asks"": [{ ""good"": ""propellant"", ""price_major"": 40 }, { ""good"": ""provisions"", ""price_major"": 10 }], ""bids"": [] }] } },
                    ""p_b"": { ""kind"": ""port"", ""def"": { ""location"": ""b"", ""venue"": ""B"", ""orgs"": [{ ""id"": ""o"", ""capital_major"": 200000 }], ""vendors"": [{ ""org"": ""o"", ""asks"": [{ ""good"": ""propellant"", ""price_major"": 40 }, { ""good"": ""provisions"", ""price_major"": 10 }], ""bids"": [] }] } },
                    ""ab_ok"": { ""kind"": ""route"", ""def"": { ""from"": ""a"", ""to"": ""b"", ""legs"": [{ ""to"": ""b"", ""base_s"": 100000 }], ""propellant"": 4 } },
                    ""ab_zero"": { ""kind"": ""route"", ""def"": { ""from"": ""a"", ""to"": ""b"", ""legs"": [{ ""to"": ""b"", ""base_s"": 0 }], ""propellant"": 4 } },
                    ""ba_ok"": { ""kind"": ""route"", ""def"": { ""from"": ""b"", ""to"": ""a"", ""legs"": [{ ""to"": ""a"", ""base_s"": 100000 }], ""propellant"": 4 } }
                }
            }");
            var edgeRep = TacSimCorridorNetworkAuditModel.Audit(edgeDoc);
            Assert.That(edgeRep.Findings.Exists(f => f.Code == "UNASSIGNED_VENDOR_ORG" && f.EntryId == "p_a"), Is.True);
            Assert.That(edgeRep.AsymmetricPairs.Count, Is.EqualTo(0));
        }

        [Test]
        public void CorridorView_ServiceReadinessAndOneClickHealer_WorksEndToEnd()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.lane.view_heal"", ""version"": 1 },
                ""entries"": {
                    ""ceres_freeport"": { ""kind"": ""location"", ""def"": { ""label"": ""Ceres"", ""body"": ""ceres"" } },
                    ""vesta_station"": { ""kind"": ""location"", ""def"": { ""label"": ""Vesta"", ""body"": ""vesta"" } },
                    ""ceres_port"": {
                        ""kind"": ""port"",
                        ""def"": {
                            ""location"": ""ceres_freeport"", ""venue"": ""Ceres"",
                            ""orgs"": [{ ""id"": ""ex"", ""name"": ""Exchange"", ""capital_major"": 250000 }],
                            ""vendors"": [{ ""org"": ""ex"", ""asks"": [{ ""good"": ""propellant"", ""price_major"": 45 }, { ""good"": ""provisions"", ""price_major"": 12 }], ""bids"": [] }]
                        }
                    },
                    ""vesta_port"": {
                        ""kind"": ""port"",
                        ""def"": { ""location"": ""vesta_station"", ""venue"": ""Vesta"", ""orgs"": [], ""vendors"": [] }
                    },
                    ""ceres_vesta"": {
                        ""kind"": ""route"",
                        ""def"": { ""from"": ""ceres_freeport"", ""to"": ""vesta_station"", ""legs"": [{ ""to"": ""vesta_station"", ""base_s"": 50000 }], ""propellant"": 20 }
                    }
                }
            }");

            var go = new UnityEngine.GameObject("CorridorServiceHealTestRoot");
            try
            {
                JsonNode committed = null;
                var view = new TacSimCorridorView(go.transform, null, (next, _) => committed = next, _ => { }, () => { });
                view.Refresh(doc, "ceres_port", ContentStudioCatalog.Empty());
                Assert.IsNotNull(view.LastServiceReadiness);
                Assert.AreEqual(1, view.LastServiceReadiness.OneWayLegs.Count);
                Assert.AreEqual(1, view.LastServiceReadiness.ThinCapitalHubs.Count);
                Assert.That(view.TelemetryText, Does.Contain("Service Readiness:"));

                var res = view.TriggerHealCorridorServices();
                Assert.IsTrue(res.Healed);
                Assert.AreEqual(1, res.ReturnRoutesAdded);
                Assert.AreEqual(2, res.EssentialSuppliesAdded);
                Assert.AreEqual(1, res.HubsRecapitalized);
                Assert.AreEqual(100, res.ScoreAfter);
                Assert.IsNotNull(committed);

                view.Refresh(committed, "ceres_port", ContentStudioCatalog.Empty());
                Assert.AreEqual(100, view.LastServiceReadiness.ReadinessScore);
                Assert.AreEqual("A", view.LastServiceReadiness.ReadinessGrade);
                Assert.IsFalse(view.TriggerHealCorridorServices().Healed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
