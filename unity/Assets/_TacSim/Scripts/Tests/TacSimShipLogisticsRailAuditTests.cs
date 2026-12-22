using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    public sealed class TacSimShipLogisticsRailAuditTests
    {
        [Test]
        public void ShippedDrayPassesRailAndClearsThreeGravityBodies()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.dray"", ""version"": 5 },
                ""entries"": {
                    ""tacsim.unit.dray"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Dray-class bulk hauler"",
                            ""class"": ""hauler"",
                            ""logistics"": {
                                ""dry_mass_t"": 240,
                                ""stowage"": {
                                    ""cargo"": { ""accepts"": [""stow.bulk""], ""limits"": { ""si.mass_kg"": 100000 } },
                                    ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 80000 } },
                                    ""provisions"": { ""accepts"": [""stow.provisions""], ""limits"": { ""si.mass_kg"": 480 } }
                                },
                                ""berths"": 2,
                                ""occupant_allowance_kg"": 100,
                                ""payload_ceiling_kg"": 181000,
                                ""drive"": {
                                    ""class"": ""coast_hauler"",
                                    ""law"": { ""flip"": { ""accel_mg"": 1000, ""exhaust_kms"": 26833, ""landing_accel_mg"": 50 } }
                                }
                            }
                        }
                    }
                }
            }");

            var rep = TacSimShipLogisticsRailAuditModel.Analyze(doc);
            Assert.IsTrue(rep.HasLogistics);
            Assert.IsTrue(rep.HasFlipDrive);
            Assert.AreEqual(180680L, rep.PayloadFloorKg);
            Assert.AreEqual(320L, rep.PayloadHeadroomKg);
            Assert.AreEqual(3, rep.ClearedBodyCount);
            Assert.AreEqual(60.0, rep.ProvisionsCrewDays ?? 0.0, 0.01);
            Assert.AreEqual(4, rep.Crossings.Count);
            Assert.AreEqual(0, rep.ErrorCount);
            Assert.AreEqual(0, rep.WarningCount);
            Assert.AreEqual(100, rep.RailHealthScore);

            TacSimShipLogisticsRailAuditModel.Repair(doc, out int noopCount);
            Assert.AreEqual(0, noopCount);
        }

        [Test]
        public void OverloadedShipIsFlaggedAndRepairedToRailCeiling()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.custom"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.unit.custom"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Overloaded Hauler"",
                            ""class"": ""hauler"",
                            ""logistics"": {
                                ""dry_mass_t"": 200,
                                ""stowage"": {
                                    ""cargo"": { ""accepts"": [""stow.bulk""], ""limits"": { ""si.mass_kg"": 150000 } },
                                    ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 80000 } },
                                    ""provisions"": { ""accepts"": [""stow.provisions""], ""limits"": { ""si.mass_kg"": 480 } }
                                },
                                ""berths"": 0,
                                ""occupant_allowance_kg"": 0,
                                ""payload_ceiling_kg"": 181000,
                                ""drive"": {
                                    ""class"": ""coast_hauler"",
                                    ""law"": { ""flip"": { ""accel_mg"": 0, ""exhaust_kms"": 0, ""landing_accel_mg"": 0 } }
                                }
                            }
                        }
                    }
                }
            }");

            var before = TacSimShipLogisticsRailAuditModel.Analyze(doc);
            Assert.GreaterOrEqual(before.ErrorCount, 4);

            var fixedDoc = TacSimShipLogisticsRailAuditModel.Repair(doc, out int fixedCount);
            Assert.GreaterOrEqual(fixedCount, 5);

            var after = TacSimShipLogisticsRailAuditModel.Analyze(fixedDoc);
            Assert.AreEqual(0, after.ErrorCount);
            Assert.GreaterOrEqual(after.PayloadCeilingKg, after.PayloadFloorKg);
            Assert.AreEqual(1, after.Berths);
            Assert.AreEqual(50, after.EffectiveLandingMg);
        }

        [Test]
        public void CustomBayKeysMatchedByAcceptsTagComputeProvisionsAndCrossings()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.custom_prospector"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.unit.custom_prospector"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Prospector Tender"",
                            ""class"": ""hauler"",
                            ""logistics"": {
                                ""dry_mass_t"": 120,
                                ""stowage"": {
                                    ""hopper"": { ""accepts"": [""stow.ore""], ""limits"": { ""si.mass_kg"": 12000 } },
                                    ""tank"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 40000 } },
                                    ""locker"": { ""accepts"": [""stow.provisions""], ""limits"": { ""si.mass_kg"": 240 } }
                                },
                                ""berths"": 2,
                                ""occupant_allowance_kg"": 100,
                                ""payload_ceiling_kg"": 53000,
                                ""drive"": {
                                    ""class"": ""coast_hauler"",
                                    ""law"": { ""flip"": { ""accel_mg"": 1000, ""exhaust_kms"": 26833, ""landing_accel_mg"": 50 } }
                                }
                            }
                        }
                    }
                }
            }");

            var rep = TacSimShipLogisticsRailAuditModel.Analyze(doc);
            Assert.AreEqual(30.0, rep.ProvisionsCrewDays ?? 0.0, 0.01);
            Assert.AreEqual(4, rep.Crossings.Count);
            Assert.IsTrue(rep.Crossings[0].WithinTank);
            Assert.AreEqual(0, rep.ErrorCount);

            // stow.general cargo bay mass counts toward loaded burn tonnes and omitted occupant_allowance_kg repairs cleanly
            var genDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.gen"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.unit.gen"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""General Freighter"",
                            ""class"": ""hauler"",
                            ""logistics"": {
                                ""dry_mass_t"": 120,
                                ""stowage"": {
                                    ""hold"": { ""accepts"": [""stow.general""], ""limits"": { ""si.mass_kg"": 50000 } },
                                    ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 40000 } }
                                },
                                ""berths"": 2,
                                ""payload_ceiling_kg"": 80000,
                                ""drive"": { ""class"": ""coast_hauler"", ""law"": { ""flip"": { ""accel_mg"": 1000, ""exhaust_kms"": 26833, ""landing_accel_mg"": 50 } } }
                            }
                        }
                    }
                }
            }");
            var fixedGen = TacSimShipLogisticsRailAuditModel.Repair(genDoc, out int genFixes);
            Assert.AreEqual(1, genFixes);
            var genRep = TacSimShipLogisticsRailAuditModel.Analyze(fixedGen);
            Assert.AreEqual(0, genRep.ErrorCount);
            Assert.AreEqual(91000L, genRep.PayloadCeilingKg);
            Assert.Greater(genRep.Crossings[0].BurnTonnes, 2.5);
        }

        [Test]
        public void UnitDesignerView_MissionEnvelopeAndAutoSizer_WorksEndToEnd()
        {
            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.courier_view"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.unit.courier_view"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Belt Courier"",
                            ""class"": ""hauler"",
                            ""sections"": [{ ""id"": ""hull"", ""facets"": [{ ""id"": ""front"", ""armor"": 40 }], ""internals"": 80 }],
                            ""components"": [],
                            ""logistics"": {
                                ""dry_mass_t"": 240,
                                ""stowage"": {
                                    ""cargo"": { ""accepts"": [""stow.bulk""], ""limits"": { ""si.mass_kg"": 100000, ""si.volume_l"": 100000 } },
                                    ""propellant"": { ""accepts"": [""stow.propellant""], ""limits"": { ""si.mass_kg"": 30000, ""si.volume_l"": 30000 } },
                                    ""provisions"": { ""accepts"": [""stow.provisions""], ""limits"": { ""si.mass_kg"": 60, ""si.volume_l"": 150 } }
                                },
                                ""berths"": 4,
                                ""occupant_allowance_kg"": 100,
                                ""payload_ceiling_kg"": 132000,
                                ""drive"": { ""class"": ""coast_hauler"", ""law"": { ""flip"": { ""accel_mg"": 500, ""exhaust_kms"": 15000, ""landing_accel_mg"": 50 } } }
                            }
                        }
                    }
                }
            }");

            var go = new UnityEngine.GameObject("ShipMissionEnvelopeTestRoot");
            try
            {
                JsonNode committed = null;
                var view = new TacSimUnitDesignerView(go.transform, null, (next, _) => committed = next);
                view.Refresh(doc, null);
                Assert.IsNotNull(view.LastMissionEnvelope);
                Assert.AreEqual(46, view.LastMissionEnvelope.EnduranceScore);
                Assert.AreEqual("D", view.LastMissionEnvelope.EnduranceGrade);
                Assert.That(view.TelemetryText, Does.Contain("Mission Envelope (inner_corridor): Grade D (46%)"));

                var res = view.TriggerAutoSizeForMission();
                Assert.IsTrue(res.Resized);
                Assert.AreEqual(55.0, res.NextPropellantT, 0.01);
                Assert.AreEqual(200, res.NextProvisionsKg);
                Assert.AreEqual(156000L, res.NextPayloadCeilingKg);
                Assert.IsNotNull(committed);

                view.Refresh(committed, null);
                Assert.AreEqual(100, view.LastMissionEnvelope.EnduranceScore);
                Assert.AreEqual("A", view.LastMissionEnvelope.EnduranceGrade);
                Assert.IsFalse(view.TriggerAutoSizeForMission().Resized);

                view.SetMissionProfile("deep_roundtrip");
                Assert.AreEqual(71, view.LastMissionEnvelope.EnduranceScore);
                var deepRes = view.TriggerAutoSizeForMission();
                Assert.IsTrue(deepRes.Resized);
                Assert.AreEqual(117.0, deepRes.NextPropellantT, 0.01);

                view.Refresh(committed, null);
                Assert.IsTrue(view.LastMultiLegMissionPlan.Feasible);
                Assert.That(view.TelemetryText, Does.Contain("Inner Belt Milk Run"));
                view.SetConvoyMissionConfig("mars_corridor_express", 100, true);
                Assert.AreEqual("mars_corridor_express", view.LastMultiLegMissionPlan.RouteId);
                Assert.AreEqual(4, view.LastMultiLegMissionPlan.Legs.Count);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void UnitDesignerView_FlightHeal_MendsOnlyWhatTheLoaderRefuses()
        {
            var broken = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.driveless_view"", ""version"": 1 },
                ""entries"": {
                    ""tacsim.unit.driveless_view"": {
                        ""kind"": ""unit"",
                        ""def"": {
                            ""label"": ""Driveless Barge"",
                            ""class"": ""hauler"",
                            ""sections"": [{ ""id"": ""hull"", ""facets"": [{ ""id"": ""front"", ""armor"": 40 }], ""internals"": 80 }],
                            ""components"": [],
                            ""logistics"": {
                                ""dry_mass_t"": 0,
                                ""berths"": 0,
                                ""occupant_allowance_kg"": 1500,
                                ""payload_ceiling_kg"": 30000,
                                ""stowage"": {
                                    ""cargo"": { ""accepts"": [""stow.bulk""], ""limits"": { ""si.mass_kg"": 40000 } }
                                }
                            }
                        }
                    }
                }
            }");

            var go = new UnityEngine.GameObject("ShipFlightReadinessTestRoot");
            try
            {
                JsonNode committed = null;
                var view = new TacSimUnitDesignerView(go.transform, null, (next, _) => committed = next);
                view.Refresh(broken, null);
                Assert.IsNotNull(view.LastFlightReadiness);
                Assert.IsTrue(view.LastFlightReadiness.DryMassInvalid);
                Assert.IsFalse(view.LastFlightReadiness.MissingDriveLaw);
                Assert.AreEqual("F", view.LastFlightReadiness.Grade);
                Assert.That(view.TelemetryText, Does.Contain("Flight Readiness (inner_corridor): Grade F"));

                var heal = view.TriggerHealShipFlightLogistics();
                Assert.IsTrue(heal.Changed);
                Assert.AreEqual(1, heal.RepairedDryMass);
                Assert.IsNotNull(committed);

                // A ship with no drive is legal, so the heal adds none.
                view.Refresh(committed, null);
                Assert.IsFalse(view.LastFlightReadiness.DryMassInvalid);
                Assert.AreEqual(0, view.LastFlightReadiness.TotalErrors);
                Assert.IsFalse(committed["entries"]["tacsim.unit.driveless_view"]["def"]["logistics"]["drive"].IsObject);
                Assert.IsFalse(view.TriggerHealShipFlightLogistics().Changed);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void DriveWithNoLawIsAFinding_AndACoastDriveIsAcceptedAsItIs()
        {
            JsonNode WithLaw(string law) => JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.coaster"", ""version"": 1 },
                ""entries"": { ""tacsim.unit.coaster"": { ""kind"": ""unit"", ""def"": { ""label"": ""Coaster"", ""class"": ""hauler"",
                    ""logistics"": { ""dry_mass_t"": 200, ""berths"": 2, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 50000,
                        ""stowage"": {}, ""drive"": { ""class"": ""coast_hauler"", ""law"": " + law + @" } } } } }
            }");
            var lawless = WithLaw("{}");
            Assert.IsTrue(TacSimShipLogisticsRailAuditModel.AnalyzeFlightReadiness(lawless).MissingDriveLaw);
            Assert.AreSame(lawless, TacSimShipLogisticsRailAuditModel.HealFlightLogistics(lawless).Doc);
            var coast = WithLaw(@"{ ""coast"": { ""transit_days"": 40 } }");
            var report = TacSimShipLogisticsRailAuditModel.AnalyzeFlightReadiness(coast);
            Assert.IsFalse(report.MissingDriveLaw);
            Assert.AreEqual(0, report.TotalErrors);
            Assert.AreSame(coast, TacSimShipLogisticsRailAuditModel.HealFlightLogistics(coast).Doc);
        }

        [Test]
        public void BerthsAreClampedTo16_AndTheInteriorsBerthSlotKeepsStep()
        {
            var ship = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.liner"", ""version"": 1 },
                ""entries"": { ""tacsim.unit.liner"": { ""kind"": ""unit"", ""def"": { ""label"": ""Liner"", ""class"": ""hauler"",
                    ""logistics"": { ""dry_mass_t"": 200, ""berths"": 40, ""occupant_allowance_kg"": 100, ""payload_ceiling_kg"": 50000, ""stowage"": {} },
                    ""interior"": { ""berths_slot"": { ""room"": ""bunks"", ""maximum_items"": 2 }, ""rooms"": [], ""exits"": [] } } } }
            }");
            Assert.IsTrue(TacSimShipLogisticsRailAuditModel.Analyze(ship).Findings.Exists(f => f.Code == "INVALID_BERTH_COUNT"));
            var def = TacSimShipLogisticsRailAuditModel.Repair(ship, out _)["entries"]["tacsim.unit.liner"]["def"];
            Assert.AreEqual(16, def["logistics"].Int("berths", 0));
            Assert.AreEqual(16, def["interior"]["berths_slot"].Int("maximum_items", 0));
            Assert.AreEqual("bunks", def["interior"]["berths_slot"].Str("room", string.Empty));
        }
    }
}
