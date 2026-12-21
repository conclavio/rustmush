using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimHardwareAndRelayTests
    {
        [Test]
        public void HardwareGovernanceModelAndView_AnalyzeTiersMarginsAndRecipes()
        {
            var catalog = ContentStudioCatalog.Empty();
            catalog.Goods.Add(new StudioGoodEntry { Id = "instrument_boards", Label = "Instrument Boards", ReferenceMajor = 500 });
            catalog.Goods.Add(new StudioGoodEntry { Id = "strategic_ore", Label = "Strategic Ore", ReferenceMajor = 200 });

            var doc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.governed_hardware"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {
                    ""tacsim.hardware.catalogue"": {
                        ""kind"": ""hardware_catalogue"",
                        ""def"": {
                            ""tank"": ""tacsim.unit.line_tank"",
                            ""scale"": 2,
                            ""tank_minor"": 10000000,
                            ""core_minor"": [300000, 800000, 2500000],
                            ""integration_permille"": 100,
                            ""fitting_minor"": 10000,
                            ""ungovern_minor"": 10000,
                            ""monthly_dies"": [64, 16, 4],
                            ""die_chain"": [
                                [{ ""good"": ""instrument_boards"", ""units"": 1 }, { ""good"": ""strategic_ore"", ""units"": 1 }],
                                [{ ""good"": ""instrument_boards"", ""units"": 2 }, { ""good"": ""strategic_ore"", ""units"": 1 }],
                                [{ ""good"": ""instrument_boards"", ""units"": 4 }, { ""good"": ""strategic_ore"", ""units"": 2 }]
                            ]
                        }
                    },
                    ""core_integrate"": {
                        ""kind"": ""hardware_recipe"",
                        ""def"": { ""label"": ""Certified integration"", ""process"": ""integrate"", ""work_units"": [24, 48, 96] }
                    }
                }
            }");

            var report = TacSimHardwareRelayModel.AnalyzeGovernedHardware(doc["entries"]["tacsim.hardware.catalogue"]["def"], catalog.Goods);
            Assert.AreEqual(100000.0, report.TankPriceCr, 0.01);
            Assert.AreEqual(3, report.Tiers.Count);
            Assert.AreEqual(700.0, report.Tiers[0].MaterialCostCr, 0.01);
            Assert.AreEqual(2300.0, report.Tiers[0].GrossMarginCr, 0.01);
            Assert.AreEqual(0, report.Warnings.Count);

            var bumped = TacSimHardwareRelayModel.UpdateHardwareClassTuple(doc, "tacsim.hardware.catalogue", "monthly_dies", 2, 8);
            Assert.AreEqual(8, bumped["entries"]["tacsim.hardware.catalogue"]["def"]["monthly_dies"][2].AsInt(0));

            var host = new GameObject("Host");
            var view = new TacSimComponentStudioView(host.transform, null, (_, __) => { });
            view.Refresh(doc, "tacsim.hardware.catalogue", catalog);
            Assert.IsNotNull(view.LastHardwareReport);
            Assert.AreEqual(3, view.ActiveBarCount);

            view.Refresh(doc, "core_integrate", catalog);
            Assert.IsNotNull(view.LastHardwareRecipeReport);
            Assert.AreEqual(4.0, view.LastHardwareRecipeReport.ScaleClass3, 0.01);
            Object.DestroyImmediate(host);
        }

        [Test]
        public void RelayNetworkModelAndCorridorView_AnalyzeBandwidthAndHubSpof()
        {
            var relayDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.relay.luna_ceres"", ""version"": 46, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""network"": {
                        ""kind"": ""relay_network"",
                        ""def"": {
                            ""operator_name"": ""Malapert Exchange"",
                            ""nodes"": {
                                ""malapert"": {
                                    ""label"": ""Malapert Hub"",
                                    ""place"": { ""pack"": ""neighborhood.malapert_exchange"", ""entry"": ""room.relay"" },
                                    ""coverage"": [{ ""pack"": ""neighborhood.aitken_highport"", ""entry"": ""room.l01"" }]
                                },
                                ""ceres"": {
                                    ""label"": ""Ceres Endpoint"",
                                    ""place"": { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c15"" },
                                    ""coverage"": [{ ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c01"" }]
                                },
                                ""phobos"": {
                                    ""label"": ""Phobos Endpoint"",
                                    ""place"": { ""pack"": ""neighborhood.phobos_exchange"", ""entry"": ""room.relay"" },
                                    ""coverage"": [{ ""pack"": ""neighborhood.phobos_exchange"", ""entry"": ""room.relay"" }]
                                }
                            },
                            ""pairs"": {
                                ""luna_ceres"": { ""capacity_units_per_ic_second"": 8, ""class_policy"": ""exchange"", ""halves"": [{ ""node"": ""malapert"" }, { ""node"": ""ceres"" }] },
                                ""luna_phobos"": { ""capacity_units_per_ic_second"": 6, ""class_policy"": ""priority"", ""halves"": [{ ""node"": ""malapert"" }, { ""node"": ""phobos"" }] }
                            }
                        }
                    }
                }
            }");

            var host = new GameObject("HostRelay");
            var view = new TacSimCorridorView(host.transform, null, (_, __) => { }, _ => { }, () => { });
            view.Refresh(relayDoc, "network", ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastRelayReport);
            Assert.AreEqual(14.0, view.LastRelayReport.TotalBandwidth, 0.01);
            Assert.AreEqual("malapert", view.LastRelayReport.SinglePointOfFailureNode);
            Assert.AreEqual(3, view.ActiveTileCount);
            StringAssert.Contains("Total Capacity: 14 u/s", view.TelemetryText);
            Object.DestroyImmediate(host);
        }

        [Test]
        public void MutateDieChainRepairHardwareAndDetectRelaySelfLoopsAndMultiSpof()
        {
            var goods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "instrument_boards", ReferenceMajor = 500.0 },
                new StudioGoodEntry { Id = "strategic_ore", ReferenceMajor = 200.0 },
            };
            var brokenHw = JsonNode.Parse(@"{
                ""entries"": {
                    ""tacsim.hardware.catalogue"": {
                        ""kind"": ""hardware_catalogue"",
                        ""def"": {
                            ""scale"": 2,
                            ""tank_minor"": 10000000,
                            ""core_minor"": [50000, 40000, 30000],
                            ""integration_permille"": 1500,
                            ""monthly_dies"": [0, 8, 16],
                            ""die_chain"": [
                                [{ ""good"": ""instrument_boards"", ""units"": 1 }, { ""good"": ""instrument_boards"", ""units"": 1 }],
                                [{ ""good"": ""instrument_boards"", ""units"": 2 }],
                                [{ ""good"": ""instrument_boards"", ""units"": 4 }]
                            ]
                        }
                    },
                    ""core_refit"": {
                        ""kind"": ""hardware_recipe"",
                        ""def"": { ""label"": ""Refit"", ""process"": ""refit"", ""work_units"": [4, 2, 0] }
                    }
                }
            }");

            // MutateDieChainLine rejects duplicate good and disallowed tacsim.electronics (B-121)
            Assert.AreSame(brokenHw, TacSimHardwareRelayModel.MutateDieChainLine(brokenHw, "tacsim.hardware.catalogue", 0, "add", -1, "instrument_boards", 1));
            Assert.AreSame(brokenHw, TacSimHardwareRelayModel.MutateDieChainLine(brokenHw, "tacsim.hardware.catalogue", 0, "add", -1, "tacsim.electronics", 1));
            var badRep = TacSimHardwareRelayModel.AnalyzeGovernedHardware(brokenHw["entries"]["tacsim.hardware.catalogue"]["def"], goods);
            Assert.GreaterOrEqual(badRep.Warnings.Count, 4);

            var fixedCat = TacSimHardwareRelayModel.RepairGovernedHardware(brokenHw, "tacsim.hardware.catalogue", goods, out int c1);
            Assert.GreaterOrEqual(c1, 4);
            var postCat = TacSimHardwareRelayModel.AnalyzeGovernedHardware(fixedCat["entries"]["tacsim.hardware.catalogue"]["def"], goods);
            Assert.AreEqual(0, postCat.Warnings.Count);

            var fixedRec = TacSimHardwareRelayModel.RepairGovernedHardware(fixedCat, "core_refit", goods, out int c2);
            Assert.AreEqual(1, c2);
            var postRec = TacSimHardwareRelayModel.AnalyzeHardwareRecipe(fixedRec["entries"]["core_refit"]["def"]);
            Assert.AreEqual(0, postRec.Warnings.Count);

            var chainDef = JsonNode.Parse(@"{
                ""operator_name"": ""Chain Net"",
                ""nodes"": { ""a"": {}, ""b"": {}, ""c"": {}, ""d"": {} },
                ""pairs"": {
                    ""ab"": { ""capacity_units_per_ic_second"": 4, ""halves"": [{ ""node"": ""a"" }, { ""node"": ""b"" }] },
                    ""bc"": { ""capacity_units_per_ic_second"": 4, ""halves"": [{ ""node"": ""b"" }, { ""node"": ""c"" }] },
                    ""cd"": { ""capacity_units_per_ic_second"": 4, ""halves"": [{ ""node"": ""c"" }, { ""node"": ""d"" }] },
                    ""self_a"": { ""capacity_units_per_ic_second"": 4, ""halves"": [{ ""node"": ""a"" }, { ""node"": ""a"" }] }
                }
            }");
            var chainRep = TacSimHardwareRelayModel.AnalyzeRelayNetwork(chainDef);
            CollectionAssert.AreEqual(new[] { "b", "c" }, chainRep.ArticulationNodes);
            Assert.IsTrue(chainRep.Warnings.Exists(w => w.Contains("loops node")));
            Assert.AreEqual(1, chainRep.Nodes.Find(n => n.Id == "a").Degree);
            Assert.AreEqual(12.0, chainRep.TotalBandwidth, 0.01);

            var badFeesHw = JsonNode.Parse(@"{
                ""entries"": {
                    ""tacsim.hardware.catalogue"": {
                        ""kind"": ""hardware_catalogue"",
                        ""def"": {
                            ""scale"": 2,
                            ""tank_minor"": 0,
                            ""fitting_minor"": -500,
                            ""ungovern_minor"": -100,
                            ""core_minor"": [300000, 800000, 2500000],
                            ""integration_permille"": 100,
                            ""monthly_dies"": [64, 16, 4],
                            ""die_chain"": [[{ ""good"": ""instrument_boards"", ""units"": 0 }, { ""good"": """", ""units"": 2 }]]
                        }
                    }
                }
            }");
            var feeBadRep = TacSimHardwareRelayModel.AnalyzeGovernedHardware(badFeesHw["entries"]["tacsim.hardware.catalogue"]["def"], goods);
            Assert.IsTrue(feeBadRep.Warnings.Exists(w => w.Contains("tank_minor")));
            Assert.IsTrue(feeBadRep.Warnings.Exists(w => w.Contains("negative")));
            Assert.IsTrue(feeBadRep.Warnings.Exists(w => w.Contains("non-positive units")));

            var feeFixed = TacSimHardwareRelayModel.RepairGovernedHardware(badFeesHw, "tacsim.hardware.catalogue", goods, out int feeFixes);
            Assert.GreaterOrEqual(feeFixes, 4);
            var feePostRep = TacSimHardwareRelayModel.AnalyzeGovernedHardware(feeFixed["entries"]["tacsim.hardware.catalogue"]["def"], goods);
            Assert.AreEqual(0, feePostRep.Warnings.Count);
            Assert.AreEqual(100000.0, feePostRep.TankPriceCr, 0.01);

            // Duplicate pair between a and b must NOT inflate node degree or falsely flag a hub
            var dupPairDef = JsonNode.Parse(@"{
                ""operator_name"": ""Dup Pair Net"",
                ""nodes"": { ""a"": {}, ""b"": {} },
                ""pairs"": {
                    ""p1"": { ""capacity_units_per_ic_second"": 5, ""halves"": [{ ""node"": ""a"" }, { ""node"": ""b"" }] },
                    ""p2"": { ""capacity_units_per_ic_second"": 7, ""halves"": [{ ""node"": ""b"" }, { ""node"": ""a"" }] }
                }
            }");
            var dupRep = TacSimHardwareRelayModel.AnalyzeRelayNetwork(dupPairDef);
            Assert.AreEqual(1, dupRep.Nodes.Find(n => n.Id == "a").Degree);
            Assert.IsFalse(dupRep.Nodes.Find(n => n.Id == "a").IsHub);
            Assert.AreEqual(12.0, dupRep.TotalBandwidth, 0.01);
            Assert.IsTrue(dupRep.Warnings.Exists(w => w.Contains("duplicates existing link")));

            // Engine bounds: integration_permille 1..999, hardware_recipe work_units <= 167, relay capacity <= 1_000_000 and unique half ids
            var permZero = TacSimHardwareRelayModel.AnalyzeGovernedHardware(
                JsonNode.Parse(@"{""scale"":2,""tank_minor"":10000000,""fitting_minor"":10000,""ungovern_minor"":10000,""core_minor"":[300000,800000,2500000],""integration_permille"":0,""monthly_dies"":[64,16,4],""die_chain"":[[],[],[]]}"),
                goods);
            Assert.IsTrue(permZero.Warnings.Exists(w => w.Contains("1..999")));

            var recOver = TacSimHardwareRelayModel.AnalyzeHardwareRecipe(
                JsonNode.Parse(@"{""label"":""Weekly overflow"",""process"":""integrate"",""work_units"":[24,48,200]}"));
            Assert.IsTrue(recOver.Warnings.Exists(w => w.Contains("167")));

            var relayOver = TacSimHardwareRelayModel.AnalyzeRelayNetwork(
                JsonNode.Parse(@"{""operator_name"":""Test"",""nodes"":{""a"":{""label"":""A"",""coverage"":[]},""b"":{""label"":""B"",""coverage"":[]}},""pairs"":{""p1"":{""capacity_units_per_ic_second"":2000000,""halves"":[{""id"":""dup_half"",""node"":""a""},{""id"":""dup_half"",""node"":""b""}]}}}"));
            Assert.IsTrue(relayOver.Warnings.Exists(w => w.Contains("reuses half identity")));
            Assert.IsTrue(relayOver.Warnings.Exists(w => w.Contains("1000000")));
        }

        [Test]
        public void AnalyzePackReadinessAndHealPack_SynthesizesEmptyPackAndDeduplicatesExtraRecipes()
        {
            var goods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "instrument_boards", ReferenceMajor = 500 },
                new StudioGoodEntry { Id = "strategic_ore", ReferenceMajor = 200 },
            };
            var emptyDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.governed_hardware"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {}
            }");
            var emptyReady = TacSimHardwareRelayModel.AnalyzePackReadiness(emptyDoc, goods);
            Assert.AreEqual(4, emptyReady.TotalErrors);
            Assert.IsFalse(emptyReady.ReadyForRelease);

            var healedEmpty = TacSimHardwareRelayModel.HealPack(emptyDoc, goods);
            Assert.IsTrue(healedEmpty.Changed);
            Assert.AreEqual(1, healedEmpty.SynthesizedCatalogue);
            Assert.AreEqual(3, healedEmpty.SynthesizedRecipes);
            Assert.AreEqual(100, healedEmpty.AfterReadiness.ReadinessScore);
            Assert.AreEqual("A", healedEmpty.AfterReadiness.Grade);
            Assert.IsTrue(healedEmpty.AfterReadiness.ReadyForRelease);
            Assert.IsFalse(TacSimHardwareRelayModel.HealPack(healedEmpty.Doc, goods).Changed);

            // Duplicate 4th recipe is pruned cleanly
            var dupDoc = healedEmpty.Doc.Clone();
            dupDoc["entries"]["core_integrate_extra"] = JsonNode.Parse(@"{
                ""kind"": ""hardware_recipe"",
                ""def"": { ""format"": 1, ""label"": ""Extra"", ""process"": ""integrate"", ""work_units"": [12, 24, 48] }
            }");
            var dupReady = TacSimHardwareRelayModel.AnalyzePackReadiness(dupDoc, goods);
            Assert.AreEqual(1, dupReady.DuplicateProcesses.Count);
            Assert.AreEqual("integrate", dupReady.DuplicateProcesses[0]);

            var healedDup = TacSimHardwareRelayModel.HealPack(dupDoc, goods);
            Assert.AreEqual(1, healedDup.RepairedRecipes);
            Assert.AreEqual(3, healedDup.AfterReadiness.RecipeCount);
            Assert.AreEqual(100, healedDup.AfterReadiness.ReadinessScore);
            Assert.IsFalse(TacSimHardwareRelayModel.HealPack(healedDup.Doc, goods).Changed);
        }

        [Test]
        public void AuditCatalogRelayHardwareEcosystem_PopulatesComponentAndCorridorViewsAndGuardsEmpty()
        {
            var goods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "instrument_boards", ReferenceMajor = 500 },
                new StudioGoodEntry { Id = "strategic_ore", ReferenceMajor = 200 },
            };
            var emptyDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.pack.governed_hardware"", ""version"": 1, ""kind"": ""rules_definition"" },
                ""entries"": {}
            }");
            var healedHw = TacSimHardwareRelayModel.HealPack(emptyDoc, goods).Doc;

            var relayDoc = JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.relay.demo"", ""version"": 2, ""kind"": ""campaign_seed"" },
                ""entries"": {
                    ""network"": {
                        ""kind"": ""relay_network"",
                        ""def"": {
                            ""operator_name"": ""Demo Exchange"",
                            ""nodes"": {
                                ""malapert"": { ""label"": ""Malapert"", ""place"": { ""pack"": ""neighborhood.malapert_exchange"", ""entry"": ""room.relay"" }, ""coverage"": [] },
                                ""ceres"": { ""label"": ""Ceres"", ""place"": { ""pack"": ""neighborhood.ceres_freeport"", ""entry"": ""room.c15_maintenance"" }, ""coverage"": [] }
                            },
                            ""pairs"": {
                                ""mc"": { ""capacity_units_per_ic_second"": 8, ""class_policy"": ""exchange"", ""halves"": [{ ""id"": ""mc.m"", ""node"": ""malapert"" }, { ""id"": ""mc.c"", ""node"": ""ceres"" }] }
                            }
                        }
                    }
                }
            }");

            Assert.AreEqual("governed_hardware", TacSimHardwareRelayModel.ClassifyRelayHardwarePackRole(healedHw));
            Assert.AreEqual("relay_network", TacSimHardwareRelayModel.ClassifyRelayHardwarePackRole(relayDoc));
            Assert.IsFalse(TacSimHardwareRelayModel.IsRelayHardwareEcosystemPackDoc(emptyDoc));

            var host = new GameObject("HostEcoViews");
            try
            {
                var cat = ContentStudioCatalog.Empty();
                cat.Goods.AddRange(goods);

                var compView = new TacSimComponentStudioView(host.transform, null, (_, __) => { });
                compView.Refresh(healedHw, "tacsim.hardware.catalogue", cat);
                Assert.IsNotNull(compView.LastCatalogRelayHardwareEcosystem);
                Assert.AreEqual(1, compView.LastCatalogRelayHardwareEcosystem.GovernedHardwareCount);
                Assert.AreEqual(100, compView.LastCatalogRelayHardwareEcosystem.EcosystemScore);
                Assert.AreEqual("A", compView.LastCatalogRelayHardwareEcosystem.Grade);

                var corView = new TacSimCorridorView(host.transform, null, (_, __) => { }, _ => { }, () => { });
                corView.Refresh(relayDoc, "network", cat);
                Assert.IsNotNull(corView.LastCatalogRelayHardwareEcosystem);
                Assert.AreEqual(1, corView.LastCatalogRelayHardwareEcosystem.RelayNetworkCount);
                Assert.AreEqual(2, corView.LastCatalogRelayHardwareEcosystem.ActiveRelayNodeCount);
                Assert.AreEqual(8, corView.LastCatalogRelayHardwareEcosystem.ActiveTotalBandwidth);

                var emptyEco = TacSimHardwareRelayModel.AuditCatalogRelayHardwareEcosystem(
                    new List<TacSimHardwareRelayModel.StudioRelayHardwareEcosystemPackInput>(), goods);
                Assert.AreEqual(0, emptyEco.TotalEcosystemPacks);
                Assert.AreEqual(0, emptyEco.EcosystemScore);
                Assert.AreEqual("F", emptyEco.Grade);
                Assert.AreEqual(1, emptyEco.Findings.Count);
                Assert.AreEqual("EMPTY_INFRASTRUCTURE_ECOSYSTEM", emptyEco.Findings[0].Code);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }
    }
}
