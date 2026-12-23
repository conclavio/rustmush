using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimSpriteSheetTests
    {
        [Test]
        public void SpriteSheetModel_StarterRoundTripsPaintsUpgradesAndValidates()
        {
            var sheet = TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon_105");
            Assert.AreEqual(0, TacSimSpriteSheetModel.Validate(sheet).Count);

            TacSimSpriteSheetModel.PaintPixel(sheet, "front", "still", 0, 2, 1, 'g', true);
            Assert.AreEqual('g', sheet.Facings["front"].Still[1][2]);
            Assert.AreEqual('g', sheet.Facings["front"].Still[1][13]);

            TacSimSpriteSheetModel.SetAnchor(sheet, 9, 12);
            Assert.AreEqual(new StudioPixelCoord(9, 12), sheet.Anchor);

            TacSimSpriteSheetModel.SetMuzzle(sheet, "right", "coax", 14, 5);
            Assert.AreEqual(new StudioPixelCoord(14, 5), sheet.Facings["right"].Muzzles["coax"]);

            Assert.IsTrue(TacSimSpriteSheetModel.AddMovingFrame(sheet, "front"));
            Assert.AreEqual(3, sheet.Facings["front"].Moving.Count);
            Assert.IsTrue(TacSimSpriteSheetModel.RemoveMovingFrame(sheet, "front", 2));
            Assert.AreEqual(2, sheet.Facings["front"].Moving.Count);
            Assert.IsFalse(TacSimSpriteSheetModel.RemoveMovingFrame(sheet, "front", 0));

            var leftMirror = TacSimSpriteSheetModel.ResolvePlaybackFrame(sheet, "left", "still", 0);
            Assert.IsNotNull(leftMirror);
            Assert.IsTrue(leftMirror.Mirrored);

            TacSimSpriteSheetModel.UpgradeToEightFacings(sheet);
            Assert.AreEqual(8, sheet.Facings.Count);
            Assert.AreEqual(0, TacSimSpriteSheetModel.Validate(sheet).Count);

            var lookDoc = JsonNode.Parse("{\"units\":[\"tacsim.unit.line_tank\"],\"label\":\"Line Tank\",\"short\":\"TNK\",\"size_cm\":[620,260]}");
            var saved = TacSimSpriteSheetModel.ApplyToDoc(lookDoc, sheet);
            var parsed = TacSimSpriteSheetModel.Parse(saved);
            Assert.IsNotNull(parsed);
            Assert.AreEqual(8, parsed.Facings.Count);
            Assert.AreEqual(0, TacSimSpriteSheetModel.Validate(parsed).Count);
        }

        [Test]
        public void LookStudioView_CreatesSpriteSheetUpgradesAndStepsAnimation()
        {
            var host = new GameObject("Host");
            JsonNode mutated = null;
            var view = new TacSimLookStudioView(host.transform, null, (doc, _) => mutated = doc);
            var lookDoc = JsonNode.Parse("{\"units\":[\"tacsim.unit.line_tank\"],\"label\":\"Line Tank\",\"short\":\"TNK\",\"size_cm\":[620,260]}");
            view.Refresh(lookDoc, new ContentStudioCatalog());

            view.CreateStarterSpriteSheet("walker", "autocannon");
            Assert.IsNotNull(view.CurrentSheet);
            Assert.IsNotNull(mutated);
            Assert.IsTrue(mutated["sprites"].IsObject);

            view.UpgradeSpritesToEightFacings();
            Assert.AreEqual(8, view.CurrentSheet.Facings.Count);

            var frame = view.StepSpriteAnimation("front", "moving");
            Assert.IsNotNull(frame);
            Assert.AreEqual(14, frame.Rows.Count);
            StringAssert.Contains("Sprites: 16x14 | Facings: 8", view.SummaryText);

            // Facing mirror, frame CRUD, muzzle placement/removal, resize, and ClearSpriteSheet on LookStudioView
            view.SetSpriteMuzzle("right", "autocannon", 14, 5);
            Assert.IsTrue(view.MirrorSpriteFacing("right", "left"));
            Assert.AreEqual(1, view.CurrentSheet.Facings["left"].Muzzles["autocannon"].X);
            Assert.AreEqual(5, view.CurrentSheet.Facings["left"].Muzzles["autocannon"].Y);
            Assert.IsTrue(view.RemoveSpriteMuzzle("left", "autocannon"));
            Assert.IsFalse(view.CurrentSheet.Facings["left"].Muzzles.ContainsKey("autocannon"));

            Assert.IsTrue(view.AddSpriteMovingFrame("front"));
            Assert.AreEqual(3, view.CurrentSheet.Facings["front"].Moving.Count);
            Assert.IsTrue(view.RemoveSpriteMovingFrame("front", 2));
            Assert.AreEqual(2, view.CurrentSheet.Facings["front"].Moving.Count);

            view.ResizeSpriteSheet(18, 16);
            Assert.AreEqual(18, view.CurrentSheet.Width);
            Assert.AreEqual(16, view.CurrentSheet.Height);

            view.ClearSpriteSheet();
            Assert.IsNull(view.CurrentSheet);
            Assert.IsFalse(mutated.ContainsKey("sprites"));

            Object.DestroyImmediate(host);
        }

        [Test]
        public void SpriteSheet_DroneGhostFloodFillTransformAutoRepairAndMuzzleSyncWork()
        {
            var drone = TacSimSpriteSheetModel.BuildStarterSheet("drone", "pulse");
            Assert.AreEqual(0, TacSimSpriteSheetModel.Validate(drone).Count);
            Assert.AreEqual(new StudioPixelCoord(8, 10), drone.Anchor);

            // B-148: every starter archetype puts its anchor on an opaque pixel at (ax, ay) or (ax, ay - 1) on every still and wreck
            foreach (string kind in new[] { "vehicle", "walker", "drone" })
            {
                var st = TacSimSpriteSheetModel.BuildStarterSheet(kind, "cannon");
                int ax = st.Anchor.X, ay = st.Anchor.Y;
                foreach (var kv in st.Facings)
                {
                    bool covered = kv.Value.Still[ay][ax] != '.' || (ay > 0 && kv.Value.Still[ay - 1][ax] != '.');
                    Assert.IsTrue(covered, $"{kind}/{kv.Key} still must cover anchor ({ax},{ay})");
                }
                for (int wi = 0; wi < st.Wreck.Count; wi++)
                {
                    bool covered = st.Wreck[wi][ay][ax] != '.' || (ay > 0 && st.Wreck[wi][ay - 1][ax] != '.');
                    Assert.IsTrue(covered, $"{kind}/wreck[{wi}] must cover anchor ({ax},{ay})");
                }
            }

            // B-148: wreck playback picks by cardinal facing (0=front, 1=rear, 2=right, 3=left), never by step
            var multiWreck = TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon");
            multiWreck.Wreck.Clear();
            multiWreck.Wreck.Add(new System.Collections.Generic.List<string>(new string[14]));
            multiWreck.Wreck.Add(new System.Collections.Generic.List<string>(new string[14]));
            multiWreck.Wreck.Add(new System.Collections.Generic.List<string>(new string[14]));
            multiWreck.Wreck.Add(new System.Collections.Generic.List<string>(new string[14]));
            for (int r = 0; r < 14; r++)
            {
                multiWreck.Wreck[0][r] = new string('k', 16);
                multiWreck.Wreck[1][r] = new string('t', 16);
                multiWreck.Wreck[2][r] = new string('s', 16);
                multiWreck.Wreck[3][r] = new string('g', 16);
            }
            Assert.AreEqual('k', TacSimSpriteSheetModel.ResolvePlaybackFrame(multiWreck, "front", "wreck", 7).Rows[0][0]);
            Assert.AreEqual('t', TacSimSpriteSheetModel.ResolvePlaybackFrame(multiWreck, "rear", "wreck", 0).Rows[0][0]);
            Assert.AreEqual('s', TacSimSpriteSheetModel.ResolvePlaybackFrame(multiWreck, "front_right", "wreck", 9).Rows[0][0]);
            Assert.AreEqual('g', TacSimSpriteSheetModel.ResolvePlaybackFrame(multiWreck, "left", "wreck", 0).Rows[0][0]);

            // Ghost swatch parity (must differ from default cobalt)
            Color cobalt = TacSimSpriteSheetModel.ResolveMaterialColor("team", "cobalt");
            Color ghost = TacSimSpriteSheetModel.ResolveMaterialColor("team", "ghost");
            Assert.AreNotEqual(cobalt, ghost);

            // RemoveMuzzle parity
            Assert.IsTrue(TacSimSpriteSheetModel.RemoveMuzzle(drone, "front", "pulse"));
            Assert.IsFalse(drone.Facings["front"].Muzzles.ContainsKey("pulse"));

            // Flood fill + mirrorX + shift + flip + copy still
            var tank = TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon");
            TacSimSpriteSheetModel.FloodFill(tank, "front", "still", 0, 0, 0, 'g', true);
            Assert.AreEqual('g', tank.Facings["front"].Still[0][0]);
            Assert.AreEqual('g', tank.Facings["front"].Still[0][15]);

            TacSimSpriteSheetModel.ShiftFrame(tank, "front", "still", 0, 1, 0);
            Assert.AreEqual('.', tank.Facings["front"].Still[0][0]);
            Assert.AreEqual('g', tank.Facings["front"].Still[0][1]);

            var asym = TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon");
            TacSimSpriteSheetModel.PaintPixel(asym, "front", "still", 0, 1, 0, 'g', false);
            TacSimSpriteSheetModel.FlipFrameHorizontal(asym, "front", "still", 0);
            Assert.AreEqual('g', asym.Facings["front"].Still[0][14]);
            Assert.IsTrue(TacSimSpriteSheetModel.CopyStillToMovingFrame(asym, "front", 0));
            Assert.AreEqual(asym.Facings["front"].Still[0], asym.Facings["front"].Moving[0][0]);

            // Auto-repair malformed sheet (duplicate palette, bad anchor, partial diagonal, ragged row, 1 moving frame, no wreck)
            var broken = TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon");
            broken.Anchor = new StudioPixelCoord(99, 99);
            broken.Palette.Add(new StudioSpritePaletteEntry { Glyph = 't', Material = "team" });
            broken.Facings["front_right"] = broken.Facings["right"];
            broken.Facings["front"].Still[0] = "Z..";
            broken.Facings["front"].Moving.RemoveAt(1);
            broken.Wreck.Clear();
            var preIssues = TacSimSpriteSheetModel.Validate(broken);
            Assert.IsTrue(preIssues.Exists(i => i.Message.Contains("Duplicate palette key")));
            Assert.GreaterOrEqual(preIssues.Count, 5);

            int repairFixes = TacSimSpriteSheetModel.RepairSheet(broken);
            Assert.GreaterOrEqual(repairFixes, 5);
            Assert.AreEqual(0, TacSimSpriteSheetModel.Validate(broken).Count);
            Assert.AreEqual(8, broken.Facings.Count);

            // Unit weapon muzzle audit & 1-click sync in LookStudioView
            var catalog = new ContentStudioCatalog();
            var unitEntry = new StudioUnitCatalogEntry
            {
                PackId = "tacsim.unit.line_tank",
                UnitId = "tacsim.unit.line_tank",
                Label = "Line Tank",
            };
            unitEntry.WeaponSlots.Add("cannon_105");
            unitEntry.WeaponSlots.Add("coax_mg");
            catalog.Units.Add(unitEntry);

            var host = new GameObject("HostMuzzleSync");
            try
            {
                var view = new TacSimLookStudioView(host.transform, null, null);
                var lookDoc = TacSimSpriteSheetModel.ApplyToDoc(
                    JsonNode.Parse("{\"units\":[\"tacsim.unit.line_tank\"],\"label\":\"Line Tank\",\"short\":\"TNK\",\"size_cm\":[620,260]}"),
                    broken);
                view.Refresh(lookDoc, catalog);
                Assert.IsNotNull(view.LastSpriteMuzzleAudit);
                Assert.Less(view.LastSpriteMuzzleAudit.Score, 100);

                int muzzleFixes = view.TriggerSyncSpriteMuzzles();
                Assert.GreaterOrEqual(muzzleFixes, 3);
                Assert.AreEqual(100, view.LastSpriteMuzzleAudit.Score);
                Assert.IsTrue(view.CurrentSheet.Facings["front"].Muzzles.ContainsKey("cannon_105"));
                Assert.IsTrue(view.CurrentSheet.Facings["front"].Muzzles.ContainsKey("coax_mg"));
            }
            finally
            {
                Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void SpriteSheet_AnimatesRightFacingHandlesNegativeStepsReportsAllBadGlyphsAndStripsBlankMuzzles()
        {
            // Distinct sideMove animation on vehicle and walker
            var veh = TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon");
            Assert.AreNotEqual(veh.Facings["right"].Moving[0][9], veh.Facings["right"].Moving[1][9]);
            var walker = TacSimSpriteSheetModel.BuildStarterSheet("walker", "cannon");
            Assert.AreNotEqual(walker.Facings["right"].Moving[0][13], walker.Facings["right"].Moving[1][13]);

            // Negative playback steps wrap cleanly
            var neg = TacSimSpriteSheetModel.ResolvePlaybackFrame(veh, "front", "moving", -1);
            Assert.IsNotNull(neg);
            Assert.AreEqual(14, neg.Rows.Count);

            // Parse without anchor computes default inside size
            var parsedNoAnchor = TacSimSpriteSheetModel.Parse(JsonNode.Parse(@"{""sprites"":{""size"":[6,6],""palette"":{},""facings"":{}}}"));
            Assert.AreEqual(new StudioPixelCoord(3, 5), parsedNoAnchor.Anchor);

            // CheckFrame reports ALL unknown glyphs and row width errors without stopping on row 0
            veh.Facings["front"].Still[0] = "Z" + veh.Facings["front"].Still[0].Substring(1);
            veh.Facings["front"].Still[1] = "Q..";
            var issues = TacSimSpriteSheetModel.Validate(veh);
            Assert.IsTrue(issues.Exists(i => i.Message.Contains("row 1 is 3 wide")));
            Assert.IsTrue(issues.Exists(i => i.Message.Contains("Q, Z")));

            // PaintPixel pads short row, RepairSheet trims/strips blank muzzles
            TacSimSpriteSheetModel.PaintPixel(veh, "front", "still", 0, 14, 1, 'g', false);
            Assert.AreEqual(16, veh.Facings["front"].Still[1].Length);
            Assert.AreEqual('g', veh.Facings["front"].Still[1][14]);

            veh.Facings["front"].Muzzles["  "] = new StudioPixelCoord(2, 2);
            veh.Facings["front"].Muzzles[" coax "] = new StudioPixelCoord(99, 99);
            int fixes = TacSimSpriteSheetModel.RepairSheet(veh);
            Assert.GreaterOrEqual(fixes, 2);
            Assert.IsFalse(veh.Facings["front"].Muzzles.ContainsKey("  "));
            Assert.AreEqual(new StudioPixelCoord(15, 13), veh.Facings["front"].Muzzles["coax"]);
            Assert.AreEqual(0, TacSimSpriteSheetModel.Validate(veh).Count);

            // ApplyToDoc omits empty muzzles object when only whitespace keys exist, and PaintPixel pads missing rows
            var cleanSheet = TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon");
            cleanSheet.Facings["front"].Muzzles.Clear();
            cleanSheet.Facings["front"].Muzzles["   "] = new StudioPixelCoord(1, 1);
            var saved = TacSimSpriteSheetModel.ApplyToDoc(null, cleanSheet);
            Assert.IsFalse(saved["sprites"]["facings"]["front"].ContainsKey("muzzles"));

            cleanSheet.Facings["front"].Still.Clear();
            cleanSheet.Facings["front"].Still.Add("kk");
            TacSimSpriteSheetModel.PaintPixel(cleanSheet, "front", "still", 0, 5, 10, 'g', false);
            Assert.AreEqual(14, cleanSheet.Facings["front"].Still.Count);
            Assert.AreEqual('g', cleanSheet.Facings["front"].Still[10][5]);
        }

        [Test]
        public void B408_ARepairKeepsThePixelsAndTheEntryOfAGlyphWhoseMaterialItDoesNotKnow()
        {
            var doc = TacSimSpriteSheetModel.ApplyToDoc(null, TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon"));
            doc["sprites"]["palette"]["t"] = JsonNode.FromString("chrome");
            var sheet = TacSimSpriteSheetModel.Parse(doc);
            var issues = TacSimSpriteSheetModel.Validate(sheet);
            Assert.AreEqual(1, issues.Count);
            StringAssert.Contains("\"t\" has the unknown material \"chrome\"", issues[0].Message);

            sheet.Anchor = new StudioPixelCoord(99, 99);
            Assert.AreEqual(1, TacSimSpriteSheetModel.RepairSheet(sheet));
            doc["sprites"]["anchor"] = JsonNode.Parse("[15, 13]");
            Assert.AreEqual(doc.ToPrettyJson(), TacSimSpriteSheetModel.ApplyToDoc(null, sheet).ToPrettyJson());
        }

        [Test]
        public void B408_ALiveryChangesNothingOnASecondPressAndLeavesAnAuthorsOwnMaterialsToStandardHull()
        {
            StudioSpriteSheetModel Stock() => TacSimSpriteSheetModel.BuildStarterSheet("vehicle", "cannon");
            string Palette(StudioSpriteSheetModel s) => TacSimSpriteSheetModel.ApplyToDoc(null, s)["sprites"]["palette"].ToPrettyJson();
            var own = Stock();
            own.Palette.Find(e => e.Glyph == 't').Material = "team-dark";
            own.Palette.Find(e => e.Glyph == 'm').Material = "steel-dark";
            own.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'x', Material = "steel-dark" });
            own.Palette.Add(new StudioSpritePaletteEntry { Glyph = 'z', Material = "team" });
            var ownDoc = TacSimSpriteSheetModel.ApplyToDoc(null, own);
            foreach (string id in new[] { "standard_hull", "faction_parade", "gunmetal_stealth", "high_vis_industrial" })
            {
                foreach (var sheet in new[] { Stock(), TacSimSpriteSheetModel.Parse(ownDoc) })
                {
                    TacSimSpriteSheetModel.ApplyMaterialLivery(sheet, id);
                    Assert.AreEqual(0, TacSimSpriteSheetModel.ApplyMaterialLivery(sheet, id), id);
                }
            }
            // Back to the stock materials from any livery, and from one livery to another as from the stock.
            var worn = Stock();
            TacSimSpriteSheetModel.ApplyMaterialLivery(worn, "high_vis_industrial");
            TacSimSpriteSheetModel.ApplyMaterialLivery(worn, "faction_parade");
            var parade = Stock();
            TacSimSpriteSheetModel.ApplyMaterialLivery(parade, "faction_parade");
            Assert.AreEqual(Palette(parade), Palette(worn));
            TacSimSpriteSheetModel.ApplyMaterialLivery(worn, "standard_hull");
            Assert.AreEqual(Palette(Stock()), Palette(worn));

            var tracks = Stock();
            tracks.Palette.Find(e => e.Glyph == 't').Material = "rubber";
            Assert.AreEqual(0, TacSimSpriteSheetModel.ApplyMaterialLivery(tracks, "standard_hull"));
        }
    }
}
