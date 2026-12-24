using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>
    /// No planner asks for a part of a lot that the server sells only whole, however cheap it is (53a B-473). The twin of
    /// `soldWhole.test.ts`.
    /// </summary>
    public sealed class TacSimSoldWholeTests
    {
        [SetUp]
        public void TurnTradeLoopsOn() => TacSimFeatureSwitches.SetTradeLoopsForTests(true);

        [TearDown]
        public void TurnTradeLoopsOff() => TacSimFeatureSwitches.SetTradeLoopsForTests(false);

        private const string Sight = "tacsim.part.sensor.thermal_mk1";
        private static readonly (string Good, int Price, int Qty)[] InParts =
        {
            ("metals", 15000, 80), ("structural_alloys", 38000, 60), ("industrial_parts", 45000, 60), ("instrument_boards", 90000, 60),
            ("provisions", 1000, 100), (Sight, 1800000, 4), ("ammo_he_105", 15000, 40),
        };

        private static string Lot(int id, string good, int price, int qty, bool whole = false) =>
            $@"{{""id"":{id},""side"":""ask"",""good"":""{good}"",""good_label"":""{good}"",""available_qty"":{qty},""unit_price_minor"":{price},""price_text"":""x"",""funded"":true,""is_exact_lot"":{(whole ? "true" : "false")}}}";

        private static string Quote(string port, string side, int price) =>
            $@"{{""venue"":""{port}"",""port_id"":""{port}"",""port_name"":""{port}"",""best_{side}_minor"":{price},""best_{side}_qty"":80,""is_current_port"":false}}";

        private static TacSimTradeAndShipState Trade(IEnumerable<string> lots)
        {
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":""ceres"",""credits_minor"":90000000,""balance_text"":""x"",
                ""listings"":[{string.Join(",", lots)},{{""id"":50,""side"":""bid"",""good"":""instrument_boards"",""good_label"":""b"",""available_qty"":40,""unit_price_minor"":120000,""price_text"":""x"",""funded"":true}}],
                ""ship"":{{""hull_id"":""#77"",""hull_name"":""Phoenix"",""docked"":true,""port"":""ceres"",""stowage"":{{""cargo_kg"":0,""cargo_limit_kg"":100000,""cargo_l"":0,""cargo_limit_l"":120000,""stores_days"":4,""stores_limit_days"":120,""items"":[]}}}},
                ""market_bulletins"":{{""published_ic_day"":45,""by_good"":{{
                    ""metals"":[{Quote("stickney", "bid", 26000)}],
                    ""structural_alloys"":[{Quote("stickney", "ask", 35000)},{Quote("luna", "bid", 50000)}],
                    ""instrument_boards"":[{Quote("luna", "ask", 80000)}]}}}}}}"));
            return trade.Charted();
        }

        private static IEnumerable<string> Sold => InParts.Select((lot, i) => Lot(i + 1, lot.Good, lot.Price, lot.Qty));
        private static IEnumerable<string> Whole => InParts.Select((lot, i) => Lot(i + 101, lot.Good, 1, 500, whole: true));

        private static TacSimBayFacts Bay => TacSimBayRows.Of($@"""components"":[{{""component"":""thermal_sensor"",""part"":{{""good"":""{Sight}""}}}}]",
            TacSimBayRows.Job("replace:thermal_sensor", 400),
            TacSimBayRows.Job("rearm:cannon_105", 6, @"""job"":{""kind"":""rearm"",""good"":""ammo_he_105"",""rounds"":25,""units"":25}"));

        /// <summary>Every quote of the exchange that a plan has in it.</summary>
        private static IEnumerable<string> Quotes(object of, int depth = 0)
        {
            if (of == null || depth > 5) yield break;
            if (of is string text)
            {
                if (text.StartsWith("+market/quote", StringComparison.Ordinal)) yield return text;
                yield break;
            }
            if (of is IEnumerable list)
            {
                foreach (var item in list)
                    foreach (string quote in Quotes(item, depth + 1)) yield return quote;
                yield break;
            }
            if (of.GetType().Assembly != typeof(TacSimEconomyParsers).Assembly) yield break;
            foreach (var field in of.GetType().GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance))
                foreach (string quote in Quotes(field.GetValue(of), depth + 1)) yield return quote;
        }

        private static readonly Dictionary<string, Func<TacSimTradeAndShipState, object>> Plans = new Dictionary<string, Func<TacSimTradeAndShipState, object>>
        {
            ["a recipe"] = trade => TacSimEconomyParsers.BuildRecipeProcurementPlan(trade, "tv_prospector"),
            ["parts for the bay"] = trade => TacSimEconomyParsers.BuildBayRefitPartsPlan(trade, Bay, 16),
            ["rounds"] = trade => TacSimEconomyParsers.BuildMunitionsRestockPlan(trade, Bay),
            ["a mix of cargo"] = trade => TacSimEconomyParsers.BuildOptimalCargoMixPlan(trade, "stickney"),
            ["a round trip"] = trade => TacSimEconomyParsers.BuildRoundTripCircuitPlan(trade),
            ["a triangle"] = trade => TacSimEconomyParsers.BuildTriangleTradeLoopPlan(trade, null, 4),
            ["stores for the crew"] = trade => TacSimEconomyParsers.BuildCrewPayrollBurnAdvisor(new TacSimRosterFacts { CrewCount = 1, DailyWageMinor = 20000 }, trade),
            ["spares"] = trade => TacSimEconomyParsers.BuildFieldRepairBalePlanner(Bay, trade),
        };

        private static IEnumerable<string> PlanNames => Plans.Keys;

        [TestCaseSource(nameof(PlanNames))]
        public void ALotSoldWhole_IsNoPartOfThePlan(string name)
        {
            var without = Plans[name](Trade(Sold));
            CollectionAssert.IsNotEmpty(Quotes(without));
            var with = Plans[name](Trade(Whole.Concat(Sold)));
            CollectionAssert.AreEqual(Quotes(without), Quotes(with));
            Assert.AreEqual(TacSimDrawnData.Digest(without), TacSimDrawnData.Digest(with));
        }

        [Test]
        public void ItIsNoPriceThatLooksLow_ButOneUnitCanBeQuoted()
        {
            var history = TacSimMarketBooks.HistoryOf(BookFeed.List(BookFeed.Weeks("metals", "metals", 15000, 17000, (19000, 17000), (20000, 18000), (21000, 19000))),
                JsonNode.Parse(@"{""now_ic"":14515200,""history_period_ic_secs"":604800}"), "metals");
            StringAssert.StartsWith("+market/quote 1=", TacSimEconomyParsers.BuildHistoryPriceSignalAdvisor(history, Trade(Whole.Concat(Sold))).BuyDipQuoteCommand);
            var one = TacSimEconomyParsers.BuildBayRefitPartsPlan(Trade(new[] { Lot(9, Sight, 5000, 1, whole: true) }), Bay, 16);
            CollectionAssert.Contains(Quotes(one), "+market/quote 9=1");
        }
    }
}
