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
    }
}
