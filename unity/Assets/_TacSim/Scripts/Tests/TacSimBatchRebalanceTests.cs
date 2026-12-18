using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimBatchRebalanceTests
    {
        [Test]
        public void BatchRebalanceModel_PreviewsAndAppliesAllFiveMacrosToWorkspace()
        {
            var ws = new ContentWorkspaceChangeSet();
            var goodsDoc = JsonNode.Parse(@"{""goods"":[{""id"":""iron_ore"",""label"":""Iron Ore"",""class"":""raw"",""reference_major"":100},{""id"":""optics"",""label"":""Optics"",""class"":""manufactured"",""reference_major"":500}]}");
            var unitDoc = JsonNode.Parse(@"{""entries"":{""tacsim.unit.line_tank"":{""kind"":""unit"",""def"":{""label"":""Line Tank"",""class"":""tank"",""sections"":[{""id"":""hull"",""facets"":[{""id"":""front"",""armor"":200,""armor_max"":200}]}]}}}}");
            var weaponDoc = JsonNode.Parse(@"{""entries"":{""tacsim.weapon.cannon"":{""kind"":""weapon"",""def"":{""label"":""Cannon"",""cycle_ms"":4000,""heat_per_shot"":20}}}}");
            var portDoc = JsonNode.Parse(@"{""entries"":{""ceres_port"":{""kind"":""port"",""def"":{""vendors"":[{""asks"":[{""good"":""water"",""price_major"":50}],""bids"":[{""good"":""water"",""price_major"":40}]}]}}}}");
            var recipeDoc = JsonNode.Parse(@"{""entries"":{""refine_alloys"":{""kind"":""recipe"",""def"":{""label"":""Refine Alloys"",""work_units"":20}}}}");

            ws.StageEdit("market.goods", "market/goods.json", goodsDoc, goodsDoc);
            ws.StageEdit("units.tank", "units/tank.json", unitDoc, unitDoc);
            ws.StageEdit("weapons.cannon", "weapons/cannon.json", weaponDoc, weaponDoc);
            ws.StageEdit("lane.corridor", "lane/ceres_phobos.json", portDoc, portDoc);
            ws.StageEdit("industry.recipes", "industry/recipes-v2.json", recipeDoc, recipeDoc);

            int appliedGoods = TacSimBatchRebalanceModel.ApplyBatchToWorkspace(
                ws,
                new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleGoodsPrices, DeltaPct = 20, FilterText = "raw" },
                out var goodsPrev);
            Assert.AreEqual(1, appliedGoods);
            Assert.AreEqual(1, goodsPrev.TotalFieldsChanged);

            var armorPrev = TacSimBatchRebalanceModel.PreviewBatchMacro(
                ws.GetAllFiles(),
                new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleUnitArmor, DeltaPct = -10, FilterText = "tank" });
            Assert.AreEqual(1, armorPrev.TotalFieldsChanged);

            var weaponPrev = TacSimBatchRebalanceModel.PreviewBatchMacro(
                ws.GetAllFiles(),
                new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleWeaponCycleHeat, DeltaPct = 25 });
            Assert.AreEqual(2, weaponPrev.TotalFieldsChanged);

            var vendorPrev = TacSimBatchRebalanceModel.PreviewBatchMacro(
                ws.GetAllFiles(),
                new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleVendorSpreads, DeltaPct = 10, FilterText = "water" });
            Assert.AreEqual(2, vendorPrev.TotalFieldsChanged);

            var recipePrev = TacSimBatchRebalanceModel.PreviewBatchMacro(
                ws.GetAllFiles(),
                new StudioBatchMacroSpec { Kind = StudioBatchMacroKind.ScaleRecipeWorkUnits, DeltaPct = 50 });
            Assert.AreEqual(1, recipePrev.TotalFieldsChanged);
        }
    }
}
