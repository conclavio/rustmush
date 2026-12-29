using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    public sealed class TacSimGoodsAuditTests
    {
        [Test]
        public void GoodsAuditFlagsInvalidMeasuresAndDensity()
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
        }

        [Test]
        public void GoodsAuditFlagsEmptyIdDuplicateIdAndUnknownStowage()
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
        }

        [Test]
        public void GoodsAuditJudgesNeitherAMineralInCasesNorAFindAsOreThatSomebodyMills()
        {
            JsonNode Table(string stowage, string more) => JsonNode.Parse($@"{{ ""version"": 12, ""goods"": [
                {{ ""id"": ""x_ore"", ""label"": ""X"", ""family"": ""metals"", ""class"": ""trade"", ""stowage"": ""{stowage}"", ""measures"": {{ ""si.mass_kg"": 1000, ""si.volume_l"": 500 }}, ""reference_major"": 9000, {more} }},
                {{ ""id"": ""metals"", ""label"": ""Metals"", ""family"": ""metals"", ""class"": ""trade"", ""stowage"": ""stow.bulk"", ""measures"": {{ ""si.mass_kg"": 1000, ""si.volume_l"": 500 }}, ""reference_major"": 200 }}
            ] }}");
            (int, int, int) Judged(string more)
            {
                var chain = TacSimGoodsAuditModel.AnalyzeValueChain(Table("stow.ore", more));
                // What a whole hold of them is worth.
                var dear = Table("stow.bulk", more);
                Assert.AreEqual(TacSimGoodsAuditModel.AnalyzeValueChain(dear).HoldOutlierCount, TacSimGoodsAuditModel.Audit(dear).Findings.FindAll(f => f.Code == "HIGH_HOLD_VALUE_OUTLIER").Count);
                return (chain.Links.Count, chain.InvertedLinkCount, TacSimGoodsAuditModel.AnalyzeValueChain(dear).HoldOutlierCount);
            }
            Assert.AreEqual((1, 1, 1), Judged(@"""ledger_unit"": ""t"""));
            Assert.AreEqual((0, 0, 0), Judged(@"""ledger_unit"": ""case"""));
            Assert.AreEqual((0, 0, 0), Judged(@"""ledger_unit"": ""t"", ""is_find"": true"));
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
