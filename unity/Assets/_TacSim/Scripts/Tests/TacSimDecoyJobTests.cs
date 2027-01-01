using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The decoy canister (doc 53 units CL.13b and CL.35b). A job for the decoy rack is one more row of the bay's quote, and the words
    /// of that row are held by <see cref="TacSimBayDeskTests"/>.
    /// </summary>
    [TestFixture]
    public sealed class TacSimDecoyJobTests
    {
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
