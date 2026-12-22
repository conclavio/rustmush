using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimGoodsAuditTests
    {
        [Test]
        public void GoodsAuditFlagsInvalidMeasuresAndDensityAndRepairs()
        {
            var doc = JsonNode.Parse(@"{
                ""version"": 10,
                ""measures"": [{ ""id"": ""si.mass_kg"" }, { ""id"": ""si.volume_l"" }],
                ""goods"": [
                    { ""id"": ""metals"", ""label"": ""Metals"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 200 },
                    { ""id"": ""hyperdense"", ""label"": ""Dense Brick"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 20 }, ""reference_major"": 5000 },
                    { ""id"": ""broken"", ""label"": ""Broken"", ""class"": ""trade"", ""stowage"": ""stow.ore"", ""measures"": { ""si.mass_kg"": 0, ""si.volume_l"": -5 }, ""reference_major"": 0 }
                ]
            }");

            var rep = TacSimGoodsAuditModel.Audit(doc);
            Assert.AreEqual(3, rep.TotalGoods);
            Assert.AreEqual(2, rep.StowageClassCount);
            Assert.AreEqual(2, rep.ErrorCount);
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "INVALID_PRICE"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "INVALID_MEASURES"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "EXTREME_BULK_DENSITY"));

            var fixedDoc = TacSimGoodsAuditModel.RepairInvalidMeasures(doc, out int fixedCount);
            Assert.AreEqual(3, fixedCount);
            var after = TacSimGoodsAuditModel.Audit(fixedDoc);
            Assert.AreEqual(0, after.ErrorCount);
        }

        [Test]
        public void GoodsAuditFlagsAndRepairsEmptyIdDuplicateIdAndUnknownStowage()
        {
            var broken = JsonNode.Parse(@"{
                ""version"": 10,
                ""goods"": [
                    { ""id"": """", ""label"": ""Nameless"", ""class"": ""trade"", ""stowage"": ""crate"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 1000 }, ""reference_major"": 50 },
                    { ""id"": ""metals"", ""label"": ""Metals A"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 200 },
                    { ""id"": ""metals"", ""label"": ""Metals B"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 200 }
                ]
            }");

            var rep = TacSimGoodsAuditModel.Audit(broken);
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "EMPTY_GOOD_ID"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "DUPLICATE_GOOD_ID"));
            Assert.IsTrue(rep.Findings.Exists(f => f.Code == "UNKNOWN_STOWAGE_CLASS"));

            var fixedDoc = TacSimGoodsAuditModel.RepairInvalidMeasures(broken, out int fixedCount);
            Assert.AreEqual(3, fixedCount);
            var after = TacSimGoodsAuditModel.Audit(fixedDoc);
            Assert.AreEqual(0, after.ErrorCount);
            Assert.AreEqual(0, after.WarningCount);
            Assert.AreEqual(1, after.StowageBuckets.Count);
            Assert.AreEqual("stow.bulk", after.StowageBuckets[0].Stowage);
            Assert.AreSame(fixedDoc, TacSimGoodsAuditModel.RepairInvalidMeasures(fixedDoc, out int noopFixes));
            Assert.AreEqual(0, noopFixes);
        }

        [Test]
        public void GoodsCatalogReadiness_ScoresAnEmptyCatalogThroughView()
        {
            var host = new GameObject("HostGoodsFull");
            var view = new TacSimComponentStudioView(host.transform, null, (_, __) => { });

            var emptyCatalog = JsonNode.Parse(@"{ ""version"": 10, ""measures"": [], ""goods"": [] }");
            view.Refresh(emptyCatalog, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastGoodsCatalogReadiness);
            Assert.IsTrue(view.LastGoodsCatalogReadiness.IsGoodsTable);
            Assert.AreEqual(5, view.LastGoodsCatalogReadiness.TotalErrors);
            Assert.IsFalse(view.LastGoodsCatalogReadiness.ReadyForRelease);

            var oneGood = JsonNode.Parse(@"{
                ""version"": 10, ""measures"": [""si.mass_kg"", ""si.volume_l""],
                ""goods"": [{ ""id"": ""metals"", ""label"": ""Metals"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": { ""si.mass_kg"": 1000, ""si.volume_l"": 400 }, ""reference_major"": 200 }]
            }");
            view.Refresh(oneGood, string.Empty, ContentStudioCatalog.Empty());
            Assert.IsNotNull(view.LastGoodsEconomyDensity);
            Assert.Greater(view.LastGoodsEconomyDensity.TotalBenchmarkedGoods, 0);
            Assert.Greater(view.LastGoodsEconomyDensity.DiversityScore, 0);

            Object.DestroyImmediate(host);
        }
    }
}
