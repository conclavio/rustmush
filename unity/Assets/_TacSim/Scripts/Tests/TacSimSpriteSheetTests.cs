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
    }
}
