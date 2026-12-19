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
    }
}
