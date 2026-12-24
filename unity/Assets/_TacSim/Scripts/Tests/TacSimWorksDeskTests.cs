using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The words of the works, the yard, the fitting shop and the register (doc 53 unit CL.36). `works_desk_words.json` is read
    /// by the tests of all three clients: the same answer makes the same lines, the same acts and the same reasons in each. The
    /// twin of `worksDesk.test.ts`.
    /// </summary>
    [TestFixture]
    public sealed class TacSimWorksDeskTests
    {
        private static List<TacSimBayGroup> GroupsOf(JsonNode of)
        {
            var frame = of["sample"].IsNull ? of["frame"] : RecordedPortServer.Sample(of.Str("sample"));
            switch (of.Str("desk"))
            {
                case "fronts": return new List<TacSimBayGroup> { TacSimWorksDesk.FrontsOf(frame["facilities"], frame) };
                case "orders": return TacSimWorksDesk.OrdersOf(frame["orders"]);
                case "cores": return TacSimCoreDesk.Of(frame["core_shop"], frame["now_ic"].IsNumber ? frame.Long("now_ic") : (long?)null);
                case "register": return new List<TacSimBayGroup> { TacSimCoreDesk.RegisterOf(frame["end_user"]) };
                default:
                    var (row, front) = TacSimWorksDesk.QuotedRow(frame["recipes"]);
                    return new List<TacSimBayGroup> { TacSimWorksDesk.QuoteOf(row, front, frame["facilities"][front], of.Str("organization", string.Empty)) };
            }
        }

        [Test]
        public void TheDesks_SayTheSameAsTheOtherClients()
        {
            var cases = RecordedPortServer.Sample("../works_desk_words.json")["cases"].AsArray();
            Assert.AreEqual(5, cases.Select(of => of.Str("desk")).Distinct().Count());
            foreach (var of in cases)
            {
                var words = new List<string>();
                foreach (var group in GroupsOf(of))
                {
                    words.Add($"== {group.Title}");
                    words.AddRange(group.Lines.SelectMany(line => TacSimBayDeskTests.WordsOf(line.Text, line.Act)));
                }
                CollectionAssert.AreEqual(of["words"].AsArray().ConvertAll(text => text.AsString()), words, of.Str("name"));
            }
        }

        [Test]
        public void TheSupplyCard_IsToldWhatTheOpenOrdersHereLack_AndNothingWhileTheyWereNotRead()
        {
            Assert.IsNull(TacSimWorksDesk.FactsOfOrders(null));
            var facts = TacSimWorksDesk.FactsOfOrders(RecordedPortServer.Sample("port_industry.json")["orders"]);
            Assert.AreEqual(("169", "fittings", ("carbon_ore", 1)), (facts.Single().OrderId, facts.Single().Recipe, facts.Single().Shortfalls.Single()));
            var quote = TacSimWorksDesk.QuoteFacts(RecordedPortServer.Sample("port_industry_recipe.json")["recipes"]);
            Assert.AreEqual(("dray", ("structural_alloys", 163)), (quote.Recipe, quote.Shortfalls[0]));
        }

        [Test]
        public void AnOfferOfACore_NeedsThePrice_AndFollowsTheGateOfTheCore()
        {
            var shop = RecordedPortServer.Sample("port_industry_core_shop.json")["core_shop"];
            var offer = TacSimCoreDesk.OfferOf(shop, "902", " Vex ", "1200.50").Act;
            Assert.AreEqual(("+core/offer #902=Vex price=120050", "Offer #902 to Vex for 1200.50cr", true), (offer.Command, offer.Names, offer.Gate.Interactable));
            StringAssert.Contains("a price in credits", TacSimCoreDesk.OfferOf(shop, "902", "Vex", string.Empty).Act.Gate.Reason);
            shop["cores"][0]["can_offer"] = JsonNode.FromBool(false);
            shop["cores"][0]["offer_blocked_text"] = JsonNode.FromString("It is offered already.");
            Assert.AreEqual("It is offered already.", TacSimCoreDesk.OfferOf(shop, "#902", "Vex", "5").Act.Gate.Reason);
        }
    }
}
