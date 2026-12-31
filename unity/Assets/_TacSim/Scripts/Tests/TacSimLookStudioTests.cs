using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimLookStudioTests
    {
        private const string TankLookJson = @"{
            ""units"": [""tacsim.unit.line_tank""],
            ""label"": ""Tracked tank"",
            ""short"": ""TK"",
            ""model"": ""mc.st.tank_lvl2"",
            ""size_cm"": [700, 250],
            ""weapons"": { ""cannon"": ""105"" },
            ""doll"": {
                ""view"": ""top"",
                ""rows"": [""..FF.."", "".LHHHR"", ""..BB..""],
                ""legend"": {
                    ""F"": { ""section"": ""hull"", ""facet"": ""front"" },
                    ""B"": { ""section"": ""hull"", ""facet"": ""rear"" },
                    ""L"": { ""section"": ""hull"", ""facet"": ""left"" },
                    ""R"": { ""section"": ""hull"", ""facet"": ""right"" },
                    ""H"": { ""section"": ""hull"" }
                }
            }
        }";

        [Test]
        public void LookModel_Parses_PaintsWithMirror_Resizes_PrunesAndValidates()
        {
            var doc = JsonNode.Parse(TankLookJson);
            var look = TacSimLookStudioModel.Parse(doc);
            Assert.IsNotNull(look);
            Assert.AreEqual("Tracked tank", look.Label);
            Assert.AreEqual(6, look.Doll.Width);
            Assert.AreEqual(3, look.Doll.Height);

            TacSimLookStudioModel.PaintCell(look.Doll, 0, 0, 'F', mirrorHorizontal: true);
            Assert.AreEqual("F.FF.F", look.Doll.Rows[0]);

            TacSimLookStudioModel.ResizeGrid(look.Doll, 8, 4);
            Assert.AreEqual(8, look.Doll.Width);
            Assert.AreEqual(4, look.Doll.Height);
            Assert.AreEqual("........", look.Doll.Rows[3]);

            // Add unused legend glyph and verify validator catches it, then prune it
            look.Doll.Legend.Add(new StudioDollLegendEntry { Glyph = 'Z', Section = "reactor" });
            var issues = TacSimLookStudioModel.Validate(look);
            Assert.GreaterOrEqual(issues.Count, 1);

            int removed = TacSimLookStudioModel.PruneUnusedLegend(look.Doll);
            Assert.AreEqual(1, removed);
            Assert.AreEqual(0, TacSimLookStudioModel.Validate(look).Count);

            var serialized = TacSimLookStudioModel.ApplyToDoc(doc, look);
            Assert.AreEqual("Tracked tank", serialized.Str("label", string.Empty));
        }

        [Test]
        public void Catalog_ParsesLooksAndModels_AndComputesCoverage()
        {
            var raw = JsonNode.Parse(@"{
                ""looks"": [{
                    ""id"": ""crates/mush-pixel/looks/tracked_tank.json"",
                    ""repo_path"": ""crates/mush-pixel/looks/tracked_tank.json"",
                    ""label"": ""Tracked tank"",
                    ""short"": ""TK"",
                    ""model"": ""mc.st.tank_lvl2"",
                    ""size_cm"": [700, 250],
                    ""units"": [""tacsim.unit.line_tank""],
                    ""has_doll"": true,
                    ""doll_view"": ""top"",
                    ""doll_size"": [24, 16]
                }],
                ""models"": [{
                    ""id"": ""mc.st.tank_lvl2"",
                    ""size_cm"": [700, 250],
                    ""asset_pack"": ""Tanks"",
                    ""bytes"": 1152240,
                    ""has_sheet"": true
                }],
                ""units"": [
                    { ""pack_id"": ""tacsim.pack.line_tank"", ""unit_id"": ""tacsim.unit.line_tank"", ""label"": ""Line tank"", ""is_ship"": false },
                    { ""pack_id"": ""tacsim.pack.custom"", ""unit_id"": ""tacsim.unit.custom"", ""label"": ""Custom"", ""is_ship"": false }
                ],
                ""packs"": [
                    { ""id"": ""crates/mush-pixel/looks/tracked_tank.json"", ""repo_path"": ""crates/mush-pixel/looks/tracked_tank.json"", ""family"": ""look"" }
                ]
            }");

            var cat = ContentStudioCatalog.Parse(raw);
            Assert.AreEqual(1, cat.Looks.Count);
            Assert.AreEqual(1, cat.Models.Count);
            Assert.AreEqual(1, cat.FilterPacksForTab(ContentStudioTab.Looks).Count);

            var cov = TacSimLookStudioModel.ComputeCoverage(cat);
            Assert.AreEqual(2, cov.Count);
            Assert.AreEqual("crates/mush-pixel/looks/tracked_tank.json", cov[0].CoveredByLookId);
            Assert.AreEqual(string.Empty, cov[1].CoveredByLookId);
        }

        [Test]
        public void LookStudioView_RendersPaperDollCells_AndMutatesOnPaintAndModelBind()
        {
            var rootGo = new GameObject("TestLookRoot");
            try
            {
                JsonNode lastMutated = null;
                var view = new TacSimLookStudioView(rootGo.transform, null, (doc, _) => lastMutated = doc);
                var cat = ContentStudioCatalog.Empty();
                cat.Models.Add(new StudioModelCatalogEntry
                {
                    Id = "mc.st.tank_laser",
                    SizeWidthCm = 720,
                    SizeHeightCm = 260,
                    AssetPack = "Tanks",
                    Bytes = 1166990,
                    HasSheet = true,
                });

                view.Refresh(JsonNode.Parse(TankLookJson), cat);
                Assert.AreEqual(18, view.RenderedCellCount);

                view.SetActiveBrush('F');
                view.PaintCellAt(0, 0);
                Assert.IsNotNull(lastMutated);
                Assert.AreEqual("F.FF.F", lastMutated["doll"]["rows"][0].AsString(string.Empty));

                view.AssignModel("mc.st.tank_laser", matchModelSize: true);
                Assert.AreEqual("mc.st.tank_laser", lastMutated.Str("model", string.Empty));
                Assert.AreEqual(720, lastMutated["size_cm"][0].AsInt(0));

                // Full Look authoring parity: metadata, ClearModel, ResizeDoll, legend add/remove, unit bindings, weapon badges
                view.UpdateLookMetadata(label: "Laser Vanguard", shortBadge: "LVG", sizeWidthCm: 740, sizeHeightCm: 280);
                Assert.AreEqual("Laser Vanguard", lastMutated.Str("label", string.Empty));
                Assert.AreEqual("LVG", lastMutated.Str("short", string.Empty));

                view.ClearModel();
                Assert.IsFalse(lastMutated.ContainsKey("model"));

                view.ResizeDoll(8, 4);
                Assert.AreEqual(8, view.CurrentLook.Doll.Width);
                Assert.AreEqual(4, view.CurrentLook.Doll.Height);

                Assert.IsTrue(view.AddLegendEntry('T', "turret", "front"));
                view.PaintCellAt(0, 0);
                Assert.AreEqual('T', view.CurrentLook.Doll.Rows[0][0]);
                Assert.IsTrue(view.RemoveLegendEntry('T'));
                Assert.AreEqual('.', view.CurrentLook.Doll.Rows[0][0]);

                Assert.IsTrue(view.AddBoundUnit("tacsim.unit.escort_tank"));
                Assert.AreEqual(2, view.CurrentLook.Units.Count);
                view.ToggleBoundUnit("tacsim.unit.escort_tank");
                Assert.AreEqual(1, view.CurrentLook.Units.Count);

                Assert.IsTrue(view.SetWeaponBadge("coax", "MG"));
                Assert.AreEqual("MG", lastMutated["weapons"].Str("coax", string.Empty));
                Assert.IsTrue(view.RemoveWeaponBadge("coax"));
                Assert.IsFalse(lastMutated["weapons"].ContainsKey("coax"));
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void LookStudioView_AuditsUnitSectionBindingAndSyncsDollAndWeaponsTo100()
        {
            var rawCatalog = JsonNode.Parse(@"{
                ""units"": [{
                    ""pack_id"": ""tacsim.pack.corvette"",
                    ""unit_id"": ""tacsim.unit.corvette"",
                    ""label"": ""Corvette"",
                    ""class"": ""capital"",
                    ""is_ship"": true,
                    ""section_count"": 3,
                    ""sections"": [""hull"", ""hold"", ""drive""],
                    ""section_facets"": { ""hull"": [""front"", ""left"", ""right"", ""rear"", ""top""], ""hold"": [""left"", ""right"", ""top""], ""drive"": [] },
                    ""weapon_count"": 1,
                    ""weapon_slots"": [""pd_laser""]
                }]
            }");
            var cat = ContentStudioCatalog.Parse(rawCatalog);
            Assert.AreEqual(3, cat.Units[0].Sections.Count);
            Assert.AreEqual(1, cat.Units[0].WeaponSlots.Count);

            var mismatched = JsonNode.Parse(@"{
                ""units"": [""tacsim.unit.corvette""],
                ""label"": ""Patrol Corvette"",
                ""short"": ""CV"",
                ""size_cm"": [6000, 1800],
                ""weapons"": {},
                ""doll"": {
                    ""view"": ""top"",
                    ""rows"": [""....HHHH...."", ""....TTTT....""],
                    ""legend"": {
                        ""H"": { ""section"": ""hull"", ""facet"": ""front"" },
                        ""T"": { ""section"": ""turret"" }
                    }
                }
            }");

            var rootGo = new GameObject("TestLookSyncRoot");
            try
            {
                JsonNode lastMutated = null;
                var view = new TacSimLookStudioView(rootGo.transform, null, (doc, _) => lastMutated = doc);
                view.Refresh(mismatched, cat);

                Assert.IsNotNull(view.LastUnitBindingAudit);
                Assert.Less(view.LastUnitBindingAudit.BindingScore, 100);
                Assert.GreaterOrEqual(view.LastUnitBindingAudit.OrphanLegendGlyphs.Count, 1);
                Assert.GreaterOrEqual(view.LastUnitBindingAudit.MissingSections.Count, 2);
                Assert.AreEqual(1, view.LastUnitBindingAudit.MissingWeaponSlots.Count);

                // The first press lists the changes, a redraw takes the list away, and the next pair applies.
                var sync = System.Array.Find(rootGo.GetComponentsInChildren<UnityEngine.UI.Button>(true),
                    b => b.GetComponentInChildren<UnityEngine.UI.Text>(true).text == "Sync Unit");
                sync.onClick.Invoke();
                Assert.IsNull(lastMutated);
                Assert.That(view.SummaryText, Does.Contain("pd_laser").And.Contain("Press again to apply."));
                view.Refresh(mismatched, cat);
                sync.onClick.Invoke();
                Assert.IsNull(lastMutated);
                sync.onClick.Invoke();
                Assert.IsNotNull(lastMutated);
                Assert.AreEqual(100, view.LastUnitBindingAudit.BindingScore);
                Assert.AreEqual(0, view.LastUnitBindingAudit.Findings.Count);
                Assert.AreEqual("LSR", lastMutated["weapons"].Str("pd_laser", string.Empty));
                Assert.AreEqual(0, TacSimLookStudioModel.Validate(view.CurrentLook).FindAll(i => i.IsError).Count);
            }
            finally
            {
                Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void LookStudioModel_FlagsAndPrunesOrphanWeaponBadgesInSync()
        {
            var look = TacSimLookStudioModel.Parse(JsonNode.Parse(@"{
                ""units"": [""tacsim.unit.line_tank_laser""],
                ""label"": ""Laser Tank"", ""short"": ""LT"", ""size_cm"": [700, 250],
                ""weapons"": { ""cannon"": ""105"", ""laser"": ""LSR"" },
                ""doll"": { ""view"": ""top"", ""rows"": [""HH""], ""legend"": { ""H"": { ""section"": ""hull"" } } }
            }"));
            var unit = new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank_laser", Label = "Laser Tank" };
            unit.Sections.Add("hull");
            unit.WeaponSlots.Add("laser");
            var catalogUnits = new[] { unit };

            var rep = TacSimLookStudioModel.AuditUnitBinding(look, catalogUnits);
            CollectionAssert.AreEqual(new[] { "cannon" }, rep.OrphanWeaponSlots);
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "ORPHAN_WEAPON_SHORT_LABEL" && f.IsError));

            int fixedCount = TacSimLookStudioModel.SyncLookToBoundUnits(look, catalogUnits);
            Assert.AreEqual(1, fixedCount);
            Assert.IsFalse(look.Weapons.ContainsKey("cannon"));
            Assert.AreEqual("LSR", look.Weapons["laser"]);
            Assert.AreEqual(0, TacSimLookStudioModel.AuditUnitBinding(look, catalogUnits).Findings.Count);
        }

        [Test]
        public void LookStudioModel_PadsRaggedDollRowsFlagsDuplicateLegendAndOmitsBlankWeaponsObj()
        {
            var look = new StudioUnitLookModel
            {
                Label = "Tank",
                Short = "TK",
                SizeWidthCm = 400,
                SizeHeightCm = 200,
                Doll = new StudioDollModel { View = "top", Width = 6, Height = 2 },
            };
            look.Units.Add("tacsim.unit.line_tank");
            look.Units.Add("tacsim.unit.line_tank");
            look.Units.Add("  ");
            look.Weapons["  "] = "BAD";
            look.Doll.Rows.Add("..FF..");
            look.Doll.Rows.Add("H");
            look.Doll.Legend.Add(new StudioDollLegendEntry { Glyph = 'F', Section = "hull", Facet = "front" });
            look.Doll.Legend.Add(new StudioDollLegendEntry { Glyph = 'H', Section = "hull" });
            look.Doll.Legend.Add(new StudioDollLegendEntry { Glyph = 'H', Section = "turret" });

            TacSimLookStudioModel.PaintCell(look.Doll, 5, 1, 'F', mirrorHorizontal: false);
            Assert.AreEqual("H....F", look.Doll.Rows[1]);

            var issues = TacSimLookStudioModel.Validate(look);
            Assert.IsTrue(issues.Exists(i => i.IsError && i.Message.Contains("blank unit id")));
            Assert.IsTrue(issues.Exists(i => !i.IsError && i.Message.Contains("Duplicate unit binding")));
            Assert.IsTrue(issues.Exists(i => i.IsError && i.Message.Contains("declared more than once")));
            Assert.IsTrue(issues.Exists(i => !i.IsError && i.Message.Contains("neither a baked model nor hand-drawn sprites")));

            var doc = TacSimLookStudioModel.ApplyToDoc(null, look);
            Assert.IsFalse(doc.ContainsKey("weapons"));
        }

        [Test]
        public void LookStudioModel_SyncTrimsPaddedUnitIdsAndWeaponKeysAndParseIgnoresNonStringWeapons()
        {
            var parsed = TacSimLookStudioModel.Parse(JsonNode.Parse(@"{
                ""units"": [""  tacsim.unit.line_tank  ""],
                ""label"": ""Tank"", ""short"": ""TK"", ""size_cm"": [700, 250],
                ""weapons"": { "" cannon "": ""105"", ""bad_num"": 42 },
                ""doll"": { ""view"": ""top"", ""rows"": [""HH""], ""legend"": { ""H"": { ""section"": ""hull"" } } }
            }"));
            Assert.IsFalse(parsed.Weapons.ContainsKey("bad_num"));

            var unit = new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", Label = "Line Tank" };
            unit.Sections.Add("hull");
            unit.WeaponSlots.Add("cannon");
            var catalogUnits = new[] { unit };

            int fixedCount = TacSimLookStudioModel.SyncLookToBoundUnits(parsed, catalogUnits);
            Assert.AreEqual(2, fixedCount);
            CollectionAssert.AreEqual(new[] { "tacsim.unit.line_tank" }, parsed.Units);
            Assert.AreEqual(1, parsed.Weapons.Count);
            Assert.AreEqual("105", parsed.Weapons["cannon"]);
            Assert.AreEqual(0, TacSimLookStudioModel.SyncLookToBoundUnits(parsed, catalogUnits));
        }

        [Test]
        public void LookStudioViewAndModels_SupportDollFloodFillShiftFlipAndEyedropperParity()
        {
            var rootGo = new GameObject("TestLookPainterTools");
            try
            {
                JsonNode latest = null;
                var view = new TacSimLookStudioView(rootGo.transform, null, (doc, _) => latest = doc);
                var doc = JsonNode.Parse(TankLookJson);
                view.Refresh(doc, ContentStudioCatalog.Empty());

                // Eyedropper samples 'H' at (2, 1) and switches tool back to paint
                view.SetActiveTool("eyedropper");
                Assert.AreEqual("eyedropper", view.ActiveTool);
                char picked = view.SampleDollGlyphAt(2, 1);
                Assert.AreEqual('H', picked);
                Assert.AreEqual('H', view.ActiveBrushGlyph);
                Assert.AreEqual("paint", view.ActiveTool);

                // Mirror-aware FloodFill from (0, 0) fills both top corners
                view.FloodFillDollAt(0, 0);
                Assert.AreEqual("HHFFHH", view.CurrentLook.Doll.Rows[0]);
                Assert.AreEqual("HLHHHR", view.CurrentLook.Doll.Rows[1]);

                // Shift right 1 and Flip horizontal
                view.ShiftDollGrid(1, 0);
                Assert.AreEqual(".HHFFH", view.CurrentLook.Doll.Rows[0]);
                view.FlipDollHorizontal();
                Assert.AreEqual("HFFHH.", view.CurrentLook.Doll.Rows[0]);
                Assert.IsNotNull(latest);

                // Sprite eyedropper samples pixel glyph cleanly
                view.CreateStarterSpriteSheet("vehicle", "cannon");
                view.PaintSpritePixel("front", "still", 0, 1, 1, 't');
                Assert.AreEqual('t', view.SampleSpriteGlyphAt("front", "still", 0, 1, 1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(rootGo);
            }
        }

        [Test]
        public void CatalogLookCoverage_AuditsConflictsViewMismatchesAndPlansLookScaffolds()
        {
            var cat = ContentStudioCatalog.Empty();
            cat.Models.Add(new StudioModelCatalogEntry { Id = "mc.tank.line", SizeWidthCm = 520, SizeHeightCm = 320, AssetPack = "Armor" });
            cat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.line_tank", Label = "Line Tank", UnitClass = "armour", IsShip = false });
            cat.Units.Add(new StudioUnitCatalogEntry { UnitId = "tacsim.unit.biped_mk1", Label = "Biped Mk1", UnitClass = "walker", IsShip = false });
            var lk = new StudioLookCatalogEntry
            {
                Id = "look.line_tank",
                RepoPath = "looks/line_tank.json",
                Label = "Line Tank",
                Short = "TNK",
                Model = "mc.tank.line",
                HasDoll = true,
                DollView = "top",
                HasSprites = true,
            };
            lk.Units.Add("tacsim.unit.line_tank");
            cat.Looks.Add(lk);

            var rep = TacSimLookStudioModel.AuditCatalogLookCoverage(cat);
            Assert.AreEqual(2, rep.GroundUnitCount);
            Assert.AreEqual(1, rep.CoveredGroundUnitCount);
            Assert.AreEqual(50, rep.CoveragePct);
            Assert.AreEqual(1, rep.ScaffoldTargets.Count);
            Assert.AreEqual("walker", rep.ScaffoldTargets[0].SpriteKind);
            Assert.AreEqual("upright", rep.ScaffoldTargets[0].RecommendedDollView);
            Assert.That(rep.MarkdownMatrix, Does.Contain("### Catalog Look & Sprite Coverage Matrix"));
        }
    }
}
