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

            Object.DestroyImmediate(host);
        }

        [Test]
        public void SpriteSheet_DroneGhostFloodFillTransformAutoRepairAndMuzzleSyncWork()
        {
            var drone = TacSimSpriteSheetModel.BuildStarterSheet("drone", "pulse");
            Assert.AreEqual(0, TacSimSpriteSheetModel.Validate(drone).Count);
            Assert.AreEqual(new StudioPixelCoord(8, 12), drone.Anchor);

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
    }
}
