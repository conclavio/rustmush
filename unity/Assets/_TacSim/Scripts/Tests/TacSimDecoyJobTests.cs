using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>
    /// The decoy canister at the bay (doc 53 units CL.13b and CL.35b). A job for the decoy rack is one more row of the quote, so the
    /// planner of the munitions shows it by what the server sent. The twin is `decoyJob.test.ts`.
    /// </summary>
    [TestFixture]
    public sealed class TacSimDecoyJobTests
    {
        [Test]
        public void TheMunitionsPlanner_ShowsTheCanistersOfADecoyJob()
        {
            var row = RecordedPortServer.Sample("../bay_desk_words.json")["cases"].AsArray()
                .Find(of => of.Str("name").StartsWith("a ship short of decoy canisters"))["row"];
            var job = row["quote"]["jobs"][0]["job"];
            var plan = TacSimEconomyParsers.BuildMunitionsRestockPlan(new TacSimTradeAndShipState(), TacSimBayDesk.FactsOf(row));
            var canisters = plan.Rows.Find(of => of.GoodId == job.Str("good"));
            Assert.AreEqual((job.Int("rounds"), job.Int("units")), (canisters.MissingRoundsInBay, canisters.UnitsNeededForBay));
        }

        [Test]
        public void ACanister_HasTheIconOfTheMunitions() =>
            Assert.AreEqual("munitions", TacSimUiTheme.NormalizeCommodityIconFamily("decoy_canister", out _));
    }

    public sealed partial class TacSimPortFeedTests
    {
        [Test]
        public void TheWorksCatalog_CountsItsRecipes()
        {
            OpenTrade(TradeTerminalTab.Industry);
            int count = TacSimEconomyParsers.GetIndustryCatalogEntries(TacSimEconomyParsers.IndustryCatalogCategory.Munitions).Count;
            Press($"Munitions ({count})");
            Assert.AreEqual(count, Desk.VisibleIndustryCatalogCountSnapshot);
        }
    }
}
