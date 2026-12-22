using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimShipInteriorAuditTests
    {
        private const string CorvetteJson = @"{
          ""manifest"": { ""id"": ""tacsim.pack.corvette"", ""version"": 3 },
          ""entries"": {
            ""tacsim.unit.corvette"": {
              ""kind"": ""unit"",
              ""def"": {
                ""label"": ""Corvette"",
                ""class"": ""capital"",
                ""logistics"": {
                  ""dry_mass_t"": 240,
                  ""berths"": 4,
                  ""occupant_allowance_kg"": 100,
                  ""payload_ceiling_kg"": 181000,
                  ""stowage"": {
                    ""cargo"": { ""limits"": { ""si.mass_kg"": 100000 } },
                    ""propellant"": { ""limits"": { ""si.mass_kg"": 80000 } },
                    ""provisions"": { ""limits"": { ""si.mass_kg"": 480 } }
                  }
                },
                ""interior"": {
                  ""space"": ""airlock"",
                  ""store"": ""stowage"",
                  ""berths_slot"": { ""id"": ""berths"", ""maximum_items"": 2 },
                  ""rooms"": [
                    { ""id"": ""airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"" },
                    { ""id"": ""bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"" },
                    { ""id"": ""engineering"", ""name"": ""Engineering"", ""kind"": ""walkable"" },
                    { ""id"": ""stowage"", ""name"": ""Stowage"", ""kind"": ""store"" }
                  ],
                  ""exits"": [{ ""from"": ""airlock"", ""to"": ""bridge"", ""names"": [""bridge""] }]
                }
              }
            }
          }
        }";

        [Test]
        public void Analyze_FlagsUnreachableRoomOneWayHatchBerthMismatchAndRepairsThem()
        {
            var doc = JsonNode.Parse(CorvetteJson);
            var rep = TacSimShipInteriorAuditModel.Analyze(doc);

            Assert.IsTrue(rep.HasInterior);
            Assert.AreEqual(3, rep.WalkableRoomCount);
            Assert.AreEqual(2, rep.ReachableWalkableCount);
            CollectionAssert.AreEqual(new[] { "engineering" }, rep.UnreachableRoomIds);
            Assert.AreEqual(1, rep.AsymmetricHatches.Count);
            Assert.IsFalse(rep.BerthsInSync);
            // 480 kg / (4 berths * 4 kg/day) = 30 days
            Assert.AreEqual(30.0, rep.CrewEnduranceDays.Value, 0.1);
            Assert.AreEqual(120.0, rep.PayloadMarginKg, 0.1);

            var fixed1 = TacSimShipInteriorAuditModel.RepairReturnHatch(doc, "airlock", "bridge");
            var fixed2 = TacSimShipInteriorAuditModel.RepairReturnHatch(fixed1, "engineering", "bridge");
            var fixed3 = TacSimShipInteriorAuditModel.RepairReturnHatch(fixed2, "bridge", "engineering");
            var fixed4 = TacSimShipInteriorAuditModel.SyncBerthSlotCapacity(fixed3);
            var clean = TacSimShipInteriorAuditModel.Analyze(fixed4);
            Assert.AreEqual(0, clean.UnreachableRoomIds.Count);
            Assert.AreEqual(0, clean.AsymmetricHatches.Count);
            Assert.IsTrue(clean.BerthsInSync);
            Assert.AreEqual(100, clean.ReadinessScore);
        }

        [Test]
        public void Analyze_PassesCanonicalBidirectionalExitsGaugesBaysAndHealsBrokenInterior()
        {
            var drayP = JsonNode.Parse(@"{
              ""manifest"": { ""id"": ""tacsim.pack.dray_p"", ""version"": 5 },
              ""entries"": {
                ""tacsim.unit.dray_p"": {
                  ""kind"": ""unit"",
                  ""def"": {
                    ""label"": ""Dray-P"",
                    ""class"": ""hauler"",
                    ""logistics"": {
                      ""dry_mass_t"": 240,
                      ""berths"": 2,
                      ""occupant_allowance_kg"": 100,
                      ""payload_ceiling_kg"": 181000,
                      ""stowage"": {
                        ""cargo"": { ""accepts"": [""stow.bulk"", ""stow.ore""], ""limits"": { ""si.mass_kg"": 86000 } },
                        ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 80000 } },
                        ""locker"": { ""accepts"": [""stow.provisions""], ""limits"": { ""si.mass_kg"": 480 } }
                      }
                    },
                    ""interior"": {
                      ""space"": ""airlock"",
                      ""store"": ""stowage"",
                      ""berths_slot"": { ""id"": ""berths"", ""maximum_items"": 2 },
                      ""rooms"": [
                        { ""id"": ""airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"" },
                        { ""id"": ""passage"", ""name"": ""Passage"", ""kind"": ""walkable"" },
                        { ""id"": ""bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"" },
                        { ""id"": ""stowage"", ""name"": ""Stowage"", ""kind"": ""store"" },
                        { ""id"": ""bay"", ""name"": ""Vehicle Bay"", ""kind"": ""bay"" }
                      ],
                      ""exits"": [
                        { ""from"": ""airlock"", ""to"": ""passage"", ""names"": [""Inner;in"", ""Airlock;al""] },
                        { ""from"": ""passage"", ""to"": ""bridge"", ""names"": [""Bridge;u"", ""Passage;d""] }
                      ],
                      ""gauges"": { ""cargo"": [""passage"", ""bridge""], ""locker"": [""passage""] },
                      ""bays"": [{ ""room"": ""bay"", ""slot"": { ""id"": ""rigs"", ""maximum_items"": 2 }, ""egress"": { ""label"": ""stern ramp"", ""x_cm"": 0, ""y_cm"": -3500, ""heading_mdeg"": 180000 } }]
                    }
                  }
                }
              }
            }");

            var rep = TacSimShipInteriorAuditModel.Analyze(drayP);
            Assert.AreEqual(0, rep.AsymmetricHatches.Count);
            Assert.AreEqual(0, rep.UnreachableRoomIds.Count);
            Assert.AreEqual(1, rep.BayRoomCount);
            // 480 kg / (2 berths * 4 kg/day) = 60 days
            Assert.AreEqual(60.0, rep.CrewEnduranceDays.Value, 0.1);
            Assert.AreEqual(0, rep.ErrorCount);
            Assert.AreEqual(0, rep.WarningCount);
            Assert.AreEqual(100, rep.ReadinessScore);

            var broken = JsonNode.Parse(@"{
              ""manifest"": { ""id"": ""tacsim.pack.broken"", ""version"": 1 },
              ""entries"": {
                ""tacsim.unit.broken"": {
                  ""kind"": ""unit"",
                  ""def"": {
                    ""label"": ""Broken"",
                    ""class"": ""hauler"",
                    ""logistics"": {
                      ""dry_mass_t"": 150, ""berths"": 4, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 100000,
                      ""stowage"": { ""cargo"": { ""limits"": { ""si.mass_kg"": 50000 } } }
                    },
                    ""interior"": {
                      ""space"": ""airlock"", ""store"": ""stowage"",
                      ""berths_slot"": { ""id"": ""berths"", ""maximum_items"": 2 },
                      ""rooms"": [
                        { ""id"": ""airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"" },
                        { ""id"": ""bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"" },
                        { ""id"": ""crew"", ""name"": ""Crew"", ""kind"": ""walkable"" },
                        { ""id"": ""stowage"", ""name"": ""Stowage"", ""kind"": ""store"" }
                      ],
                      ""exits"": [
                        { ""from"": ""airlock"", ""to"": ""bridge"", ""names"": [""Bridge;u""] },
                        { ""from"": ""bridge"", ""to"": ""airlock"", ""names"": [""Airlock;d""] },
                        { ""from"": ""bridge"", ""to"": ""stowage"", ""names"": [""Stow;s"", ""Back;b""] }
                      ],
                      ""gauges"": { ""cargo"": [""bridge"", ""stowage""], ""ghost"": [""bridge""] }
                    }
                  }
                }
              }
            }");

            var badRep = TacSimShipInteriorAuditModel.Analyze(broken);
            Assert.IsTrue(badRep.Findings.Exists(f => f.Contains("[DUPLICATE_EXIT_PAIR]")));
            Assert.IsTrue(badRep.Findings.Exists(f => f.Contains("[EXIT_TOUCHES_NON_WALKABLE]")));
            Assert.IsTrue(badRep.Findings.Exists(f => f.Contains("[GAUGE_UNKNOWN_STOWAGE]")));
            Assert.IsTrue(badRep.Findings.Exists(f => f.Contains("[GAUGE_NON_WALKABLE_ROOM]")));

            var healed = TacSimShipInteriorAuditModel.HealShipInterior(broken, out int fixedCount);
            Assert.AreEqual(3, fixedCount); // the berths, the two halves of one hatch, and its second name
            var mergedNames = healed["entries"]["tacsim.unit.broken"]["def"]["interior"]["exits"][0]["names"].AsArray();
            Assert.AreEqual("Bridge;u", mergedNames[0].AsString());
            Assert.AreEqual("Airlock;d", mergedNames[1].AsString());
            var cleanHealed = TacSimShipInteriorAuditModel.Analyze(healed);
            Assert.AreEqual(4, cleanHealed.ErrorCount); // the hatch to the store, the crew room and the two gauges

            // A lost airlock and an island of rooms are for the author.
            var island = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.island"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.unit.island"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Island"",
                            ""interior"": {
                                ""space"": ""missing_airlock"",
                                ""rooms"": [
                                    { ""id"": ""airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"" },
                                    { ""id"": ""aft_a"", ""name"": ""Aft A"", ""kind"": ""walkable"" },
                                    { ""id"": ""aft_b"", ""name"": ""Aft B"", ""kind"": ""walkable"" }
                                ],
                                ""exits"": [{ ""from"": ""aft_a"", ""to"": ""aft_b"", ""names"": [""Aft B"", ""Aft A""] }]
                            }
                        }
                    }
                }
            }");
            Assert.AreSame(island, TacSimShipInteriorAuditModel.HealShipInterior(island, out _));
            Assert.AreSame(island, TacSimShipInteriorAuditModel.HealInteriorFull(island, out _));
            Assert.IsFalse(TacSimShipInteriorAuditModel.AnalyzeResilience(island).NeedsHealing);

            // Two hatches between the same rooms stay when their names differ.
            var twins = drayP.Clone();
            var exits = twins["entries"]["tacsim.unit.dray_p"]["def"]["interior"]["exits"];
            exits.Add(JsonNode.Parse(@"{ ""from"": ""passage"", ""to"": ""airlock"", ""names"": [""Lock"", ""Ladder""] }"));
            Assert.AreSame(twins, TacSimShipInteriorAuditModel.HealShipInterior(twins, out _));
            exits[2]["names"] = JsonNode.Parse(@"[""Airlock;al"", ""Inner;in""]");
            Assert.AreEqual(drayP.ToJson(), TacSimShipInteriorAuditModel.HealShipInterior(twins, out _).ToJson());
        }

        [Test]
        public void UnitDesignerView_InteriorResilienceAndFullHealer_WorksEndToEnd()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.view_ship"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.unit.view_ship"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""View Hauler"",
                            ""class"": ""hauler"",
                            ""sections"": [{ ""id"": ""hull"", ""internals"": 300, ""facets"": [{ ""id"": ""front"", ""armor"": 100 }] }],
                            ""components"": [],
                            ""logistics"": {
                                ""dry_mass_t"": 200, ""berths"": 4, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 50000,
                                ""stowage"": { ""cargo"": { ""limits"": { ""si.mass_kg"": 60000 } } }
                            },
                            ""interior"": {
                                ""space"": ""airlock"", ""store"": ""bridge"",
                                ""berths_slot"": { ""id"": ""berths"", ""maximum_items"": 2 },
                                ""rooms"": [
                                    { ""id"": ""airlock"", ""name"": ""Airlock"", ""kind"": ""walkable"" },
                                    { ""id"": ""bridge"", ""name"": ""Bridge"", ""kind"": ""walkable"" },
                                    { ""id"": ""bay1"", ""name"": ""Bay 1"", ""kind"": ""bay"" }
                                ],
                                ""exits"": [{ ""from"": ""airlock"", ""to"": ""bridge"", ""names"": [""Bridge""] }],
                                ""bays"": [{ ""room"": ""bay1"", ""slot"": { ""id"": ""berths"", ""maximum_items"": 8 }, ""egress"": { ""x_cm"": 25000, ""y_cm"": 0, ""heading_mdeg"": -45000 } }]
                            }
                        }
                    }
                }
            }");

            var host = new GameObject("ShipInteriorFullHealHost");
            JsonNode committedDoc = null;
            string committedMsg = null;
            try
            {
                var view = new TacSimUnitDesignerView(
                    host.transform,
                    null,
                    (next, msg) =>
                    {
                        committedDoc = next;
                        committedMsg = msg;
                    });
                view.Refresh(doc, null);

                Assert.IsNotNull(view.LastInteriorResilience);
                Assert.IsTrue(view.LastInteriorResilience.NeedsHealing);
                Assert.IsTrue(view.LastInteriorResilience.PayloadOverCeiling);
                Assert.AreEqual(1, view.LastInteriorResilience.StoreRoomIssueCount);
                Assert.AreEqual(3, view.LastInteriorResilience.BayConfigIssueCount);
                StringAssert.Contains("max 1 hops", view.TelemetryText);

                var res = view.TriggerHealShipInteriorFull();
                Assert.IsTrue(res.Healed);
                Assert.IsTrue(res.PayloadCeilingRaised);
                Assert.AreEqual(4, res.BaysFixed);
                Assert.IsNotNull(committedDoc);
                StringAssert.Contains("Healed ship interior", committedMsg);

                view.Refresh(committedDoc, null);
                Assert.IsFalse(view.LastInteriorResilience.NeedsHealing);
                Assert.AreEqual(1, view.LastInteriorAudit.ErrorCount); // the store that is no store room

                var second = view.TriggerHealShipInteriorFull();
                Assert.IsFalse(second.Healed);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
