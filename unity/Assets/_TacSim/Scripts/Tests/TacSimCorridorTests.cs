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
                Assert.AreEqual(0, modal.Workspace.Count, "a block waits for its holder");
                modal.CorridorView.PickClaimHolder("org.ex");
                Assert.AreEqual("held", modal.ActiveDocument["entries"]["commons_port"]["def"]["site"]["blocks"]["A"].Str("tenure"));
                Assert.AreEqual(1, modal.Workspace.Count);

                // Select ceres_port and exercise collision-free org/vendor/ask/bid/mill CRUD via CorridorView
                modal.SelectEntry("ceres_port");
                modal.CorridorView.TriggerAddPortOrg();
                Assert.AreEqual("org_1", modal.ActiveDocument["entries"]["ceres_port"]["def"]["orgs"][0].Str("id"));
                modal.CorridorView.TriggerDuplicatePortOrg(0);
                Assert.AreEqual("org_1_copy", modal.ActiveDocument["entries"]["ceres_port"]["def"]["orgs"][1].Str("id"));
                modal.CorridorView.TriggerRemovePortOrg(0);
                Assert.AreEqual(1, modal.ActiveDocument["entries"]["ceres_port"]["def"]["orgs"].Count);

                modal.CorridorView.TriggerDuplicatePortVendor(0);
                Assert.AreEqual("org.ex_copy", modal.ActiveDocument["entries"]["ceres_port"]["def"]["vendors"][1].Str("org"));
                modal.CorridorView.TriggerAddVendorBid(0, "metal_ore", 55.0, 120);
                Assert.AreEqual(1, modal.ActiveDocument["entries"]["ceres_port"]["def"]["vendors"][0]["bids"].Count);
                modal.CorridorView.TriggerRemoveVendorBid(0, 0);
                Assert.AreEqual(0, modal.ActiveDocument["entries"]["ceres_port"]["def"]["vendors"][0]["bids"].Count);
                modal.CorridorView.TriggerAddVendorMill(0, "metal_ore", "metals");
                Assert.AreEqual(1, modal.ActiveDocument["entries"]["ceres_port"]["def"]["vendors"][0]["mill"].Count);
                modal.CorridorView.TriggerRemoveVendorMill(0, 0);
                Assert.AreEqual(0, modal.ActiveDocument["entries"]["ceres_port"]["def"]["vendors"][0]["mill"].Count);
                modal.CorridorView.TriggerRemoveVendorAsk(0, 0);
                Assert.AreEqual(0, modal.ActiveDocument["entries"]["ceres_port"]["def"]["vendors"][0]["asks"].Count);
                modal.CorridorView.TriggerRemovePortVendor(1);
                Assert.AreEqual(1, modal.ActiveDocument["entries"]["ceres_port"]["def"]["vendors"].Count);
            }

            UnityEngine.Object.DestroyImmediate(go);
        }

        private static JsonNode BlockOf(JsonNode doc, string id) =>
            doc["entries"]["occator"]["def"]["site"]["blocks"][id];

        /// <summary>53a, B-207: the click obeys the loader's rules for a site block.</summary>
        [Test]
        public void CorridorView_AClaimBlockIsHeldByAnOrgAndAPaperKeepsItOpen()
        {
            var host = new GameObject("ClaimBlockHost");
            try
            {
                JsonNode doc = JsonNode.Parse(@"{ ""entries"": { ""occator"": { ""kind"": ""port"", ""def"": {
                    ""orgs"": [{ ""id"": ""pallas"" }, { ""id"": ""coop"" }],
                    ""site"": { ""name"": ""Occator"", ""tenure"": { ""default"": ""open"" }, ""blocks"": {
                        ""A"": { ""tenure"": ""held"", ""holder"": ""coop"", ""prospectivity"": 1 },
                        ""B"": { ""paper"": { ""issuer"": ""pallas"", ""contract"": ""outer"" } } } } } } } }");
                TacSimCorridorView view = null;
                int commits = 0;
                view = new TacSimCorridorView(host.transform, null, (next, _) =>
                {
                    commits++;
                    doc = next;
                    view.Refresh(doc, "occator", ContentStudioCatalog.Empty());
                }, _ => { }, () => { });
                view.Refresh(doc, "occator", ContentStudioCatalog.Empty());
                view.SetMode(CorridorVisualMode.Claims);

                view.CycleClaimBlock("A");
                Assert.AreEqual("open", BlockOf(doc, "A").Str("tenure"));
                Assert.IsFalse(BlockOf(doc, "A").ContainsKey("holder"));
                Assert.AreEqual(1, BlockOf(doc, "A").Int("prospectivity"));

                view.CycleClaimBlock("B");
                Assert.AreEqual(1, commits, "a filed paper keeps its block open");
                Assert.IsTrue(BlockOf(doc, "B").ContainsKey("paper"));

                view.CycleClaimBlock("C");
                Assert.AreEqual("commons", BlockOf(doc, "C").Str("tenure"));
                view.CycleClaimBlock("C");
                Assert.AreEqual(2, commits, "the view asks who holds it");
                Assert.AreEqual(3, view.ActiveTileCount, "two orgs and Cancel");
                view.PickClaimHolder(string.Empty);
                Assert.AreEqual(16, view.ActiveTileCount);
                Assert.AreEqual("commons", BlockOf(doc, "C").Str("tenure"));
                view.CycleClaimBlock("C");
                view.PickClaimHolder("pallas");
                Assert.AreEqual("held", BlockOf(doc, "C").Str("tenure"));
                Assert.AreEqual("pallas", BlockOf(doc, "C").Str("holder"));
                TacSimCorridorArbitrageModel.SetClaimBlockTenure(doc, "occator", "D", "held", null, out string refusal);
                Assert.IsNotNull(refusal, "no holder, no hold");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        /// <summary>53a, B-207: YardDef::check refuses a yard block that the yard's org does not hold.</summary>
        [Test]
        public void CorridorView_AYardKeepsTheBlocksThatItWorks()
        {
            var host = new GameObject("YardBlockHost");
            try
            {
                JsonNode doc = TacSimEncounterStudioTests.Shipped("lane", "ceres_phobos.json");
                int commits = 0;
                var view = new TacSimCorridorView(host.transform, null, (_, __) => commits++, _ => { }, () => { });
                view.Refresh(doc, "occator_port", ContentStudioCatalog.Empty());
                view.SetMode(CorridorVisualMode.Claims);
                view.CycleClaimBlock("F");
                view.CycleClaimBlock("G");
                Assert.AreEqual(0, commits);
                view.CycleClaimBlock("J");
                Assert.AreEqual(1, commits, "occator holds J, but no yard works it");

                Assert.AreSame(doc, TacSimCorridorArbitrageModel.SetClaimBlockTenure(
                    doc, "occator_port", "F", "held", "pallas_syndicate", out string refusal));
                Assert.AreEqual("Block F stays held by occator: its yard works it.", refusal);
                TacSimCorridorArbitrageModel.SetClaimBlockTenure(doc, "occator_port", "F", "held", "occator", out refusal);
                Assert.IsNull(refusal);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void CorridorModel_PortOrgAndVendorIdsSkipCollisionsMatchWebParity()
        {
            var portDef = JsonNode.Parse(@"{
                ""area"": ""neighborhood.ceres_freeport"",
                ""orgs"": [
                    { ""id"": ""org_1"", ""name"": ""Exchange"" },
                    { ""id"": ""org_3"", ""name"": ""Guild"" }
                ],
                ""vendors"": [
                    { ""org"": ""new_vendor"" },
                    { ""org"": ""new_vendor_2"" }
                ]
            }");

            var withOrg = TacSimContentStudioModel.AddPortOrg(portDef);
            Assert.AreEqual("org_2", withOrg["orgs"][2].Str("id"));

            var withVendor = TacSimContentStudioModel.AddPortVendor(portDef, "ceres_port");
            Assert.AreEqual("new_vendor_3", withVendor["vendors"][2].Str("org"));
            Assert.AreEqual("ceres_port.clerk", withVendor["vendors"][2].Str("agent"));

            // Out-of-range removals preserve original node reference
            Assert.AreSame(portDef, TacSimContentStudioModel.RemovePortOrg(portDef, 99));
            Assert.AreSame(portDef, TacSimContentStudioModel.RemovePortVendor(portDef, -1));
            Assert.AreSame(portDef, TacSimContentStudioModel.RemoveVendorAsk(portDef, 0, 0));
            Assert.AreSame(portDef, TacSimContentStudioModel.RemoveVendorBid(portDef, 0, 0));
            Assert.AreSame(portDef, TacSimContentStudioModel.RemoveVendorMill(portDef, 0, 0));
        }

        [Test]
        public void CorridorArbitrageStability_AuditsTheShippedCorridorAndShowsIt()
        {
            var repoRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.IO.Directory.GetCurrentDirectory(), "..", ".."));
            string lanePath = System.IO.Path.Combine(repoRoot, "crates", "tacsim", "content", "lane", "ceres_phobos.json");
            if (!System.IO.File.Exists(lanePath))
            {
                repoRoot = System.IO.Path.GetFullPath(System.IO.Path.Combine(System.AppContext.BaseDirectory, "..", "..", "..", "..", ".."));
                lanePath = System.IO.Path.Combine(repoRoot, "crates", "tacsim", "content", "lane", "ceres_phobos.json");
            }
            Assert.IsTrue(System.IO.File.Exists(lanePath), $"Expected shipped corridor file at {lanePath}");
            var shippedDoc = JsonNode.Parse(System.IO.File.ReadAllText(lanePath));

            var before = TacSimCorridorArbitrageModel.AuditArbitrageStability(shippedDoc);
            Assert.AreEqual(1, before.IntraPortLoopCount);
            Assert.IsFalse(before.Ready);

            // Verify TacSimCorridorView wiring
            var go = new GameObject("CorridorArbitrageStabilityHost");
            var view = new TacSimCorridorView(go.transform, null, (next, msg) => { }, id => { }, () => { });
            view.Refresh(shippedDoc, "ceres_port", new ContentStudioCatalog());
            view.SetMode(CorridorVisualMode.Arbitrage);
            Assert.IsNotNull(view.LastArbitrageStability);
            Assert.AreEqual(1, view.LastArbitrageStability.IntraPortLoopCount);
            UnityEngine.Object.DestroyImmediate(go);
        }

        // B-184: Titan sells water cheaply, but no route joins Titan to Stickney.
        [Test]
        public void CorridorArbitrage_ComparesABidOnlyWithAsksAtPortsARouteJoinsToIt()
        {
            JsonNode Lane(bool joined) => JsonNode.Parse(@"{ ""entries"": {
                ""titan"": { ""kind"": ""port"", ""def"": { ""location"": ""titan_loc"", ""vendors"": [{ ""asks"": [{ ""good"": ""volatiles"", ""price_major"": 40 }], ""bids"": [] }] } },
                ""ceres"": { ""kind"": ""port"", ""def"": { ""location"": ""ceres_loc"", ""vendors"": [{ ""asks"": [{ ""good"": ""volatiles"", ""price_major"": 100 }], ""bids"": [] }] } },
                ""stickney"": { ""kind"": ""port"", ""def"": { ""location"": ""stickney_loc"", ""vendors"": [{ ""asks"": [], ""bids"": [{ ""good"": ""volatiles"", ""price_major"": 200, ""intake"": 10 }] }] } },
                ""ceres_stickney"": { ""kind"": ""route"", ""def"": { ""from"": ""ceres_loc"", ""to"": ""stickney_loc"", ""legs"": [{ ""to"": ""stickney_loc"", ""base_s"": 86400 }] } }"
                + (joined ? @", ""titan_stickney"": { ""kind"": ""route"", ""def"": { ""from"": ""titan_loc"", ""to"": ""stickney_loc"", ""legs"": [{ ""to"": ""stickney_loc"", ""base_s"": 86400 }] } }" : string.Empty)
                + "} }");

            var goods = new List<StudioGoodEntry>();
            var apart = TacSimCorridorArbitrageModel.ComputeCorridorArbitrage(Lane(false), goods)[0];
            Assert.AreEqual("ceres", apart.BuyPortId);
            Assert.AreEqual("stickney", apart.SellPortId);
            Assert.AreEqual(100, apart.MarginPct, 0.01);
            Assert.AreEqual(0, TacSimCorridorArbitrageModel.AuditArbitrageStability(Lane(false)).RunawaySpreadCount);
            Assert.AreEqual("titan", TacSimCorridorArbitrageModel.ComputeCorridorArbitrage(Lane(true), goods)[0].BuyPortId);
            Assert.AreEqual(1, TacSimCorridorArbitrageModel.AuditArbitrageStability(Lane(true)).RunawaySpreadCount);

            // Nothing joins the only two ports that trade: the row shows no route, and it is not a finding.
            var alone = Lane(false);
            alone["entries"].RemoveKey("ceres");
            Assert.IsFalse(TacSimCorridorArbitrageModel.ComputeCorridorArbitrage(alone, goods)[0].RouteDays.HasValue);
            Assert.AreEqual(0, TacSimCorridorArbitrageModel.AuditArbitrageStability(alone).RunawaySpreadCount);
        }
    }
}
