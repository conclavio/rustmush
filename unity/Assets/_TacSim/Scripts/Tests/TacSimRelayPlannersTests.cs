using System;
using System.IO;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The relay cards of the advisor: who may order a pair, and where the foundry's commands are (53c, CL.59).</summary>
    public sealed class TacSimRelayPlannersTests
    {
        private const string Officials = "Only officials of the lunar foundry can order blanks and pairs there.";

        private static TacSimTradeAndShipState Trade(long blankBidMinor, int held)
        {
            string cargo = string.Join(",", Array.ConvertAll(new[] { "structural_alloys", "instrument_boards", "relay_blank" },
                good => $@"{{ ""good"": ""{good}"", ""label"": ""{good}"", ""qty"": {held}, ""unit"": ""t"", ""unit_mass_kg"": 1, ""unit_volume_l"": 1 }}"));
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{
                ""enabled"": true, ""venue"": ""luna"",
                ""listings"": [{{ ""id"": 1, ""side"": ""bid"", ""good"": ""relay_blank"", ""available_qty"": 4, ""unit_price_minor"": {blankBidMinor}, ""price_text"": ""x"", ""funded"": true }}],
                ""ship"": {{ ""hull_id"": ""#77"", ""hull_name"": ""Phoenix"", ""hull_class"": ""dray"", ""docked"": true, ""port"": ""luna"",
                    ""stowage"": {{ ""cargo_kg"": 0, ""cargo_limit_kg"": 60000, ""cargo_l"": 0, ""cargo_limit_l"": 80000, ""items"": [{(held > 0 ? cargo : string.Empty)}] }} }}
            }}"));
            return trade;
        }

        [TestCase(90000000L, 400, "ready_to_craft")]
        [TestCase(1L, 0, "negative_spread")]
        [TestCase(90000000L, 0, "buy_inputs")]
        public void EachCardSaysThatAPlayerCannotOrderAPair(long bid, int held, string status)
        {
            var trade = Trade(bid, held);
            var made = TacSimEconomyParsers.BuildRelayManufacturingAdvisor(trade);
            var tariff = TacSimEconomyParsers.BuildRelayServiceTariffAdvisor(trade);
            var chain = TacSimEconomyParsers.BuildTwoStageRelayChainPlanner(trade);
            var trunks = TacSimEconomyParsers.BuildRelayTrunkCoverageAtlas(trade);
            Assert.AreEqual(status, made.Status);
            foreach (var (label, note) in new[]
            {
                (made.StatusLabel, made.AdvisoryNote), (tariff.StatusLabel, tariff.AdvisoryNote),
                (chain.StatusLabel, chain.AdvisoryNote), (trunks.StatusLabel, trunks.AdvisoryNote),
            })
            {
                StringAssert.Contains(Officials, note);
                StringAssert.DoesNotMatch(@"(?i)manufacture|fabricate|@wo|@facility|\bready\b", $"{label} {note}");
            }
        }

        [Test]
        public void TheTradeWindowSendsNoCommandOfTheFoundryOrTheCruiser()
        {
            foreach (string file in new[] { "TacSimEconomyParsers.cs", "TacSimEconomyPanels.cs" })
                StringAssert.DoesNotMatch(@"\+relay(pair|fleet)|RelayPairCommand|RelayFleetCommand", File.ReadAllText(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/UI/" + file)), file);
        }
    }
}
