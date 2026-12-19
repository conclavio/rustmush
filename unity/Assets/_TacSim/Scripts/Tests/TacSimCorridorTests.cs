using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimCorridorTests
    {
        private static JsonNode BuildSampleLaneDoc()
        {
            return JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""tacsim.lane.ceres_phobos"", ""version"": 55 },
                ""entries"": {
                    ""ceres_port"": {
                        ""kind"": ""port"",
                        ""def"": {
                            ""location"": ""ceres_freeport"",
                            ""venue"": ""ceres"",
                            ""vendors"": [
                                { ""org"": ""org.ex"", ""asks"": [{ ""good"": ""metals"", ""price_major"": 100 }], ""bids"": [] }
                            ]
                        }
                    },
                    ""stickney_port"": {
                        ""kind"": ""port"",
                        ""def"": {
                            ""location"": ""stickney_yards"",
                            ""venue"": ""stickney"",
                            ""vendors"": [
                                { ""org"": ""org.yd"", ""asks"": [], ""bids"": [{ ""good"": ""metals"", ""price_major"": 180, ""intake"": 100 }] }
                            ]
                        }
                    },
                    ""commons_port"": {
                        ""kind"": ""port"",
                        ""def"": {
                            ""location"": ""freeport_commons"",
                            ""venue"": ""commons"",
                            ""site"": {
                                ""name"": ""Freeport Commons"",
                                ""tenure"": { ""default"": ""commons"" },
                                ""blocks"": { ""A"": { ""worked_permille"": 400 } }
                            }
                        }
                    },
                    ""ceres_stickney"": {
                        ""kind"": ""route"",
                        ""def"": {
                            ""from"": ""ceres_freeport"",
                            ""to"": ""stickney_yards"",
                            ""legs"": [{ ""to"": ""stickney_yards"", ""base_s"": 864000, ""hazard"": 4 }]
                        }
                    }
                }
            }");
        }

        [Test]
        public void CorridorModel_ComputesMapArbitrageAndCyclesClaimBlocks()
        {
            var doc = BuildSampleLaneDoc();
            var map = TacSimCorridorArbitrageModel.BuildCorridorMapSummary(doc);
            Assert.AreEqual(3, map.Ports.Count);
            Assert.AreEqual(1, map.Routes.Count);
            Assert.AreEqual(10.0, map.Routes[0].DurationDays, 0.1);

            var goods = new List<StudioGoodEntry>
            {
                new StudioGoodEntry { Id = "metals", Label = "Metal concentrate", Stowage = "stow.bulk", ReferenceMajor = 120.0 }
            };
            goods[0].Measures["si.mass_kg"] = 1000.0;
            goods[0].Measures["si.volume_l"] = 400.0;

            var arb = TacSimCorridorArbitrageModel.ComputeCorridorArbitrage(doc, goods);
            Assert.AreEqual(1, arb.Count);
            Assert.AreEqual(8000, arb[0].FullHoldProfitCr);
            Assert.AreEqual(800, arb[0].ProfitPerDayCr);
            Assert.IsFalse(arb[0].IsSamePortLoop);

            var blocks = TacSimCorridorArbitrageModel.ExtractClaimBlocks(doc["entries"]["commons_port"]["def"]);
            Assert.AreEqual(16, blocks.Count);
            Assert.AreEqual(40, blocks[0].WorkedPct);
            Assert.AreEqual("commons", blocks[0].Tenure);

            var cycled = TacSimCorridorArbitrageModel.CycleClaimBlockTenure(doc, "commons_port", "A");
            Assert.AreEqual("held", cycled["entries"]["commons_port"]["def"]["site"]["blocks"]["A"].Str("tenure"));

            // Deterministic tie-breaking by intake & MaxInterdiction parity
            var tieDoc = JsonNode.Parse(@"{
                ""entries"": {
                    ""p1"": { ""kind"": ""port"", ""def"": { ""venue"": ""P1"", ""vendors"": [{ ""asks"": [{ ""good"": ""metals"", ""price_major"": 100 }], ""bids"": [{ ""good"": ""metals"", ""price_major"": 150, ""intake"": 20 }] }] } },
                    ""p2"": { ""kind"": ""port"", ""def"": { ""venue"": ""P2"", ""vendors"": [{ ""asks"": [], ""bids"": [{ ""good"": ""metals"", ""price_major"": 150, ""intake"": 90 }] }] } },
                    ""r1"": { ""kind"": ""route"", ""def"": { ""from"": ""p1"", ""to"": ""p2"", ""legs"": [{ ""to"": ""p2"", ""base_s"": 86400, ""hazard"": 2, ""interdiction"": 5 }] } }
                }
            }");
            var tieArb = TacSimCorridorArbitrageModel.ComputeCorridorArbitrage(tieDoc, goods);
            Assert.AreEqual("p2", tieArb[0].SellPortId);
            Assert.AreEqual(90, tieArb[0].BidIntake);
            var tieMap = TacSimCorridorArbitrageModel.BuildCorridorMapSummary(tieDoc);
            Assert.AreEqual(5, tieMap.Routes[0].MaxInterdiction);
        }

        [Test]
        public void ContentStudioModal_MountsCorridorViewSwitchesModesAndCyclesClaimTenure()
        {
            var go = new GameObject("TestCorridorModal");
            var modal = go.AddComponent<TacSimContentStudioModal>();
            modal.BuildStudioUi();

            using (var ws = new MushWsClient())
            {
                modal.BindClient(ws);
                modal.SetStudioOpen(true);
                Assert.IsTrue(ws.TryDequeueOutbound(out string catWire));
                ulong catId = JsonNode.Parse(catWire)["d"].ULong("id");

                ws.InjectSyntheticEnvelope(new MushEnvelope
                {
                    Seq = 1,
                    EventType = "invoke_result",
                    Data = JsonNode.Parse($@"{{
                        ""id"": {catId},
                        ""result"": {{
                            ""service"": ""content_studio"",
                            ""result"": {{
                                ""status"": ""catalog"",
                                ""catalog"": {{
                                    ""goods"": [
                                        {{ ""id"": ""metals"", ""label"": ""Metal concentrate"", ""stowage"": ""stow.bulk"", ""reference_major"": 120, ""measures"": {{ ""si.mass_kg"": 1000, ""si.volume_l"": 400 }} }}
                                    ],
                                    ""packs"": [
                                        {{ ""id"": ""tacsim.lane.ceres_phobos"", ""repo_path"": ""lane/ceres_phobos.json"", ""family"": ""corridor"", ""kind"": ""campaign_seed"", ""version"": 55, ""entry_count"": 4 }}
                                    ]
                                }}
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                modal.SelectTab(ContentStudioTab.Corridor);
                Assert.IsTrue(ws.TryDequeueOutbound(out string readWire));
                ulong readId = JsonNode.Parse(readWire)["d"].ULong("id");

                ws.InjectSyntheticEnvelope(new MushEnvelope
                {
                    Seq = 2,
                    EventType = "invoke_result",
                    Data = JsonNode.Parse($@"{{
                        ""id"": {readId},
                        ""result"": {{
                            ""service"": ""content_studio"",
                            ""result"": {{
                                ""status"": ""document"",
                                ""id"": ""tacsim.lane.ceres_phobos"",
                                ""repo_path"": ""lane/ceres_phobos.json"",
                                ""latched_version"": 55,
                                ""retired"": false,
                                ""content"": {BuildSampleLaneDoc().ToJson()}
                            }}
                        }}
                    }}")
                });
                ws.PumpMainThread();

                Assert.IsNotNull(modal.CorridorView);
                Assert.IsTrue(modal.CorridorView.Root.activeSelf);
                Assert.AreEqual(3, modal.CorridorView.ActiveTileCount);

                modal.CorridorView.SetMode(CorridorVisualMode.Arbitrage);
                Assert.That(modal.CorridorView.TelemetryText, Does.Contain("8000 cr"));

                modal.CorridorView.SetMode(CorridorVisualMode.Claims);
                Assert.AreEqual(16, modal.CorridorView.ActiveTileCount);

                modal.CorridorView.CycleClaimBlock("A");
                Assert.AreEqual("held", modal.ActiveDocument["entries"]["commons_port"]["def"]["site"]["blocks"]["A"].Str("tenure"));
                Assert.AreEqual(1, modal.Workspace.Count);
            }

            UnityEngine.Object.DestroyImmediate(go);
        }
    }
}
