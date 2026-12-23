using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    public class TacSimStationReleaseGateTests
    {
        private static JsonNode MakeBrokenStationDoc()
        {
            return TacSimStationTestGround.Give(JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.broken_freeport"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""neighborhood"": {
                        ""kind"": ""neighborhood"",
                        ""def"": { ""name"": ""Broken Freeport"", ""region"": ""sol"", ""setting"": ""station"" }
                    },
                    ""site.hub"": {
                        ""kind"": ""site"",
                        ""def"": { ""name"": ""Broken Hub"", ""site_kind"": ""site.transit"", ""footprint"": [[0,0],[300,300]] }
                    },
                    ""structure.hub"": {
                        ""kind"": ""structure"",
                        ""def"": {
                            ""site"": ""site.hub"",
                            ""name"": ""Broken Hub"",
                            ""floors"": [
                                { ""index"": 0, ""name"": ""Freight Deck"", ""z_offset_m"": 0, ""height_m"": 4.5 },
                                { ""index"": 1, ""name"": ""Concourse Deck"", ""z_offset_m"": 4.5, ""height_m"": 4.5 }
                            ]
                        }
                    },
                    ""room.arrivals"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Arrivals Hall"",
                            ""short_desc"": ""Arrival hall."",
                            ""desc"": ""You see warp travelers crossing gravity plating."",
                            ""kind"": ""hangar_invalid"",
                            ""access"": ""lobby"",
                            ""surface"": { ""floor"": [""structure.hub"", 1] },
                            ""footprint"": { ""rect"": [[10, 10], [40, 35]] },
                            ""markers"": [""port.dock"", ""port.dock"", ""invalid.flag""],
                            ""details"": { ""   "": ""blank key"", ""plaque"": ""Too short"" }
                        }
                    },
                    ""room.overlap_shop"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Overlap Market"",
                            ""short_desc"": """",
                            ""desc"": ""Tiny."",
                            ""kind"": ""indoor"",
                            ""surface"": { ""floor"": [""structure.hub"", 1] },
                            ""footprint"": { ""rect"": [[25, 15], [55, 40]] },
                            ""details"": {}
                        }
                    },
                    ""room.orphan_bay"": {
                        ""kind"": ""room"",
                        ""def"": {
                            ""name"": ""Orphan Freight Bay"",
                            ""short_desc"": ""Freight bay."",
                            ""desc"": ""Heavy hydraulic loaders and pallet tracks line the lower freight bay floor."",
                            ""kind"": ""indoor"",
                            ""footprint"": { ""rect"": [[10, 60], [40, 85]] },
                            ""details"": {}
                        }
                    },
                    ""exit.one_way"": {
                        ""kind"": ""exit"",
                        ""def"": { ""from"": ""room.arrivals"", ""to"": ""room.overlap_shop"", ""names"": [""east""], ""portal"": { ""mode"": ""door"" } }
                    },
                    ""exit.self_loop"": {
                        ""kind"": ""exit"",
                        ""def"": { ""from"": ""room.arrivals"", ""to"": ""room.arrivals"", ""names"": [""spin""], ""portal"": { ""mode"": ""door"" } }
                    },
                    ""item.dangling_kiosk"": {
                        ""kind"": ""item"",
                        ""def"": { ""name"": ""Customs Kiosk"", ""desc"": ""A brass-framed customs manifold."", ""room"": ""room.ghost_chamber"" }
                    }
                }
            }"));
        }

        private static ContentStudioCatalog MakeBrokenPortCatalog()
        {
            return ContentStudioCatalog.Parse(JsonNode.Parse(@"{
                ""ports"": [{
                    ""id"": ""broken_freeport"",
                    ""venue"": ""Broken Freeport"",
                    ""location"": ""broken_freeport"",
                    ""area"": ""neighborhood.broken_freeport"",
                    ""gallery"": ""neighborhood.broken_freeport.room.berth_gallery"",
                    ""rooms"": {
                        ""arrivals"": ""neighborhood.broken_freeport.room.arrivals"",
                        ""exchange"": ""neighborhood.broken_freeport.room.exchange""
                    }
                }]
            }"));
        }

        [Test]
        public void AnalyzeAndHealBrokenStationMendsAllButTheWordsAndTheMissingRoomsIdempotently()
        {
            var doc = MakeBrokenStationDoc();
            var cat = MakeBrokenPortCatalog();

            var before = TacSimStationReleaseGateModel.AnalyzeReleaseGate(doc, cat);
            Assert.IsFalse(before.ReadyForRelease);
            Assert.GreaterOrEqual(before.ErrorCount, 5);

            var healed = TacSimStationReleaseGateModel.HealStationFull(doc, cat);
            Assert.IsTrue(healed.Healed);
            Assert.Greater(healed.LayoutSchemaFixes, 0);
            Assert.Greater(healed.WalkabilityFixes, 0);
            Assert.Greater(healed.DetailFixes, 0);
            // The arrivals hall uses banned terms, the market's description is short and it has no short description,
            // and the port names two rooms that are not here. All of that is the author's to write (B-055).
            var left = healed.ReportAfter.Findings.FindAll(f => f.Severity == "error");
            Assert.AreEqual(
                "DETAIL_READINESS_ERROR room.overlap_shop False, PORT_BINDING_ERROR room.berth_gallery False",
                string.Join(", ", left.Select(f => $"{f.Code} {f.FocusId} {f.AutoFixable}")));
            StringAssert.Contains("yours to add: room.berth_gallery, room.exchange.", left[1].Message);
            Assert.AreEqual(before.RoomCount, healed.ReportAfter.RoomCount);
            var arrivals = healed.Doc["entries"]["room.arrivals"]["def"];
            Assert.AreEqual("You see warp travelers crossing gravity plating.", arrivals.Str("desc", string.Empty));
            Assert.AreEqual("port.dock", arrivals["markers"][0].AsString(string.Empty));

            var market = healed.Doc["entries"]["room.overlap_shop"]["def"];
            Assert.AreEqual("Tiny.", market.Str("desc", string.Empty));
            string ProseOf(StudioStationReleaseGateReport report) => string.Join(", ",
                report.Findings.Where(f => f.Pillar == "prose").Select(f => $"{f.Code} {f.AutoFixable}"));
            // The server's Check only warns of a banned term, so it does not hold a station back here.
            Assert.AreEqual("PROSE_LINT_WARNING False", ProseOf(before));
            Assert.AreEqual("PROSE_LINT_WARNING False", ProseOf(healed.ReportAfter));

            var second = TacSimStationReleaseGateModel.HealStationFull(healed.Doc, cat);
            Assert.IsFalse(second.Healed);
            Assert.AreEqual(0, second.TotalActions);

            // The author adds the two rooms, each with its button. Then the heal marks the dock and joins the exchange.
            var withRooms = doc;
            foreach (var missing in TacSimStationPortBindingAuditModel.MissingPortRooms(before.PortAccess.Audit))
                withRooms = TacSimStationPortBindingAuditModel.AddPortRoom(withRooms, missing, 1, out _, out _);
            var joined = TacSimStationReleaseGateModel.HealStationFull(withRooms, cat);
            Assert.Greater(joined.PortAccessFixes, 0);
            Assert.IsFalse(joined.ReportAfter.Findings.Exists(f => f.Pillar == "port"));

            // A text over the server's limit is the one fault of the prose that has one right answer.
            market["desc"] = JsonNode.FromString(new string('a', 9000));
            Assert.AreEqual("PROSE_LINT_ERROR True, PROSE_LINT_WARNING False", ProseOf(TacSimStationReleaseGateModel.AnalyzeReleaseGate(healed.Doc, cat)));
            var cut = TacSimStationReleaseGateModel.HealStationFull(healed.Doc, cat);
            Assert.AreEqual(1, cut.ProseFixes);
            Assert.AreEqual(1, cut.TotalActions);
        }

        [Test]
        public void AStationWithNoRoomSaysSoAndLeavesTheFirstOneToTheAuthor()
        {
            var emptyDoc = TacSimStationTestGround.Give(JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.blank_outpost"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""neighborhood"": { ""kind"": ""neighborhood"", ""def"": { ""name"": ""Blank Outpost"", ""region"": ""sol"", ""setting"": ""station"" } },
                    ""structure.outpost"": { ""kind"": ""structure"", ""def"": { ""name"": ""Outpost Core"", ""floors"": [{ ""index"": 0, ""name"": ""Deck 0"", ""z_offset_m"": 0, ""height_m"": 4.5 }] } }
                }
            }"));

            var before = TacSimStationReleaseGateModel.AnalyzeReleaseGate(emptyDoc, null);
            Assert.AreEqual(0, before.RoomCount);
            Assert.AreEqual(0, before.ReadinessScore);
            Assert.IsFalse(before.ReadyForRelease);

            StringAssert.Contains("has no room", before.Findings[0].Message);
            StringAssert.Contains("Add Room", before.NextPriorityAction);
            Assert.AreEqual(0, before.AutoFixableCount);

            var healed = TacSimStationReleaseGateModel.HealStationFull(emptyDoc, null);
            Assert.IsFalse(healed.Healed);
            Assert.AreSame(emptyDoc, healed.Doc);
        }

        [Test]
        public void StationLayoutViewExposesReleaseGateAndTriggersFullHeal()
        {
            var host = new GameObject("StationReleaseGateViewTest");
            try
            {
                JsonNode committedDoc = null;
                string committedNote = string.Empty;
                var view = new TacSimStationLayoutView(
                    host.transform,
                    null,
                    (nextDoc, note) =>
                    {
                        committedDoc = nextDoc;
                        committedNote = note;
                    },
                    _ => { });

                var cat = MakeBrokenPortCatalog();
                view.Refresh(MakeBrokenStationDoc(), cat);
                Assert.IsNotNull(view.LastReleaseGateReport);
                Assert.IsFalse(view.LastReleaseGateReport.ReadyForRelease);

                var res = view.TriggerHealStationReleaseGateFull();
                Assert.IsTrue(res.Healed);
                Assert.IsNotNull(committedDoc);
                Assert.That(committedNote, Does.Contain("Healed station"));
                Assert.That(committedNote, Does.Match(@"advice score \d+% -> \d+%\.$"));

                view.Refresh(committedDoc, cat);
                Assert.AreEqual(2, view.LastReleaseGateReport.ErrorCount);
                // B-154: the scores are advice, with no letter and no claim that a station is ready.
                string shown = string.Join("\n", host.GetComponentsInChildren<Text>(true).Select(t => t.text));
                Assert.That(shown, Does.Contain("Station advice ("));
                Assert.That(shown, Does.Contain("Station portfolio: advice score "));
                Assert.That(shown, Does.Contain(TacSimGunCatalogModel.SuiteScopeNote)); // B-172
                Assert.That(shown, Does.Contain("Port Roles "));
                Assert.That(shown + view.LastCatalogStationPortfolio.MarkdownReport,
                    Does.Not.Match(@"(?i)\bGrade\b|ready for|release-ready|\b[A-F] \(\d+%|\b[A-F] \d+%|\([A-F]\)"));
                Assert.IsNotNull(view.LastCatalogStationPortfolio);
                Assert.AreEqual(1, view.LastCatalogStationPortfolio.StationPackCount);

                var emptyPort = TacSimStationReleaseGateModel.AuditCatalogStationPortfolioMatrix(
                    new System.Collections.Generic.List<TacSimStationReleaseGateModel.StudioStationPortfolioPackInput>(), null);
                Assert.AreEqual(0, emptyPort.PortfolioScore);
                Assert.AreEqual(1, emptyPort.Findings.Count);
                Assert.AreEqual("EMPTY_STATION_PORTFOLIO", emptyPort.Findings[0].Code);
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        /// <summary>B-172: a station or a cast that is not among the files is looked up in the catalog.</summary>
        [Test]
        public void StationPortfolio_LooksShippedStationsAndCastsUpInTheCatalog()
        {
            JsonNode Pack(string path) => TacSimStationTestGround.Shipped(path);
            var ceres = Pack("atlas/neighborhood.ceres_freeport.json");
            var stickneyCast = Pack("cast/stickney_yards.json");
            var live = TacSimStagedCatalogOverlayModel.BuildEffectiveCatalog(new[]
            {
                "atlas/neighborhood.ceres_freeport.json", "atlas/neighborhood.stickney_yards.json",
                "cast/ceres_freeport.json", "cast/stickney_yards.json",
            }.Select(path => new StagedContentFile { Id = Pack(path)["manifest"].Str("id", path), RepoPath = path, CurrentDoc = Pack(path) }).ToList()).Catalog;
            TacSimStationReleaseGateModel.StudioCatalogStationPortfolioMatrixReport Audit(ContentStudioCatalog catalog, params JsonNode[] docs) =>
                TacSimStationReleaseGateModel.AuditCatalogStationPortfolioMatrix(
                    docs.Select(d => new TacSimStationReleaseGateModel.StudioStationPortfolioPackInput { Doc = d }).ToList(), catalog);
            string Codes(TacSimStationReleaseGateModel.StudioCatalogStationPortfolioMatrixReport rep) => string.Join(" ", rep.Findings.Select(f => f.Code));

            // The cast stands in the shipped yards, and the shipped Ceres cast stands in the open Freeport.
            var both = Audit(live, ceres, stickneyCast);
            Assert.AreEqual(string.Empty, Codes(both));
            Assert.AreEqual(both.TotalNpcs, both.PlacedNpcCount);
            Assert.AreEqual(1, both.PopulatedHubCount);
            Assert.AreEqual(string.Empty, Codes(Audit(live, ceres)));
            Assert.AreEqual(string.Empty, Codes(Audit(live, stickneyCast)));

            // A station or a room that nobody has is still an error.
            var lost = stickneyCast.Clone();
            var npcs = lost["entries"].AsObject().Where(kv => kv.Value.Str("kind", string.Empty) == "npc").Select(kv => kv.Value["def"]).ToList();
            npcs[0]["room_pack"] = JsonNode.FromString("neighborhood.stickney_yrads");
            npcs[1]["room"] = JsonNode.FromString("room.gone");
            Assert.AreEqual("ORPHAN_NPC_ROOM_ID ORPHAN_NPC_STATION_PACK", Codes(Audit(live, ceres, lost)));

            // Without a catalog the yards may exist, so their cast is not checked.
            var offline = Audit(null, ceres, stickneyCast);
            Assert.AreEqual(0, offline.OrphanNpcCount);
            Assert.AreEqual(offline.TotalNpcs, offline.UncheckedNpcCount);
            StringAssert.Contains($"({offline.TotalNpcs} not checked)", offline.Summary);
        }

        [Test]
        public void B380_TheHealerKeepsAnExitToLimboOneWithThePacksOwnPrefixAndOneToARoomThatIsNotThere()
        {
            var doc = MakeBrokenStationDoc();
            doc["entries"]["room.overlap_shop"]["def"]["footprint"] = JsonNode.Parse("{ \"rect\": [[40, 15], [70, 40]] }");
            var kept = new Dictionary<string, string>
            {
                ["exit.limbo"] = "limbo",
                ["exit.prefixed"] = "neighborhood.broken_freeport.room.overlap_shop",
                ["exit.dangling"] = "room.ghost_chamber",
            };
            foreach (var kv in kept)
                doc["entries"][kv.Key] = JsonNode.Parse($@"{{""kind"":""exit"",""def"":{{""from"":""room.arrivals"",""to"":""{kv.Value}"",""names"":[""{kv.Key}"",""back""],""portal"":{{""mode"":""door""}}}}}}");
            List<string> Dangling(JsonNode d) =>
                TacSimStationLayoutModel.Validate(TacSimStationLayoutModel.ParseBlueprint(d)).FindAll(i => i.Code == "dangling_exit").ConvertAll(i => i.FocusId);
            CollectionAssert.AreEqual(new[] { "exit.dangling" }, Dangling(doc));

            var healed = TacSimStationReleaseGateModel.HealStationFull(doc, MakeBrokenPortCatalog());
            foreach (var kv in kept)
                Assert.AreEqual(kv.Value, healed.Doc["entries"][kv.Key]["def"].Str("to", string.Empty), kv.Key);
            CollectionAssert.AreEqual(new[] { "exit.dangling" }, Dangling(healed.Doc));
            Assert.AreEqual(0, healed.ReportAfter.AutoFixableCount);
        }
    }
}
