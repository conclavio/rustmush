using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// Gives the History tab and the advisor what `port.finance` would send, for tests of a window without a server. The shapes
    /// are those of `web/src/lib/fixtures/port/port_finance.json`, which <see cref="TacSimPortFeedTests"/> holds the reader to.
    /// </summary>
    internal static class BookFeed
    {
        public static void Give(TacSimEconomyPanels panels, TradeTerminalTab tab, params (string section, JsonNode data)[] sections) =>
            Give(store => panels.FollowFeeds(store, tab), () => panels.ReadFeeds(), sections);

        /// <summary>The same for any window, by what it asks with and what it reads with.</summary>
        public static void Give(Action<PortFeedStore> follow, Action read, params (string section, JsonNode data)[] sections)
        {
            double now = 0;
            var asked = new List<(int id, string feed, JsonNode queryParams)>();
            var store = new PortFeedStore((id, feed, queryParams) => asked.Add((id, feed, queryParams)), () => now);
            follow(store);
            now += PortFeedStore.GatherMs;
            store.Tick();
            foreach (var (id, feed, queryParams) in asked)
            {
                var frame = RecordedPortServer.Object(
                    ("schema", JsonNode.Parse($@"{{""id"":""{feed}"",""version"":1}}")), ("params", queryParams.Clone()),
                    ("venue", JsonNode.FromString("ceres")), ("port", JsonNode.FromString("ceres_port")), ("port_name", JsonNode.FromString("Ceres Freeport")),
                    ("now_ic", JsonNode.FromLong(24 * Week)), ("now_utc", JsonNode.FromLong(1000)), ("history_period_ic_secs", JsonNode.FromLong(Week)));
                foreach (var name in queryParams["sections"].AsArray() ?? new List<JsonNode>())
                    frame[name.AsString()] = sections.FirstOrDefault(given => given.section == name.AsString()).data ?? JsonNode.Null;
                foreach (var given in sections.Where(given => feed == "mind.bulk")) frame[given.section] = given.data;
                store.Answer(id, "panel", RecordedPortServer.Object(("feed", JsonNode.FromString(feed)), ("data", frame)));
            }
            read();
        }

        private const long Week = 7 * 86_400;

        public static JsonNode List(params JsonNode[] rows)
        {
            var list = JsonNode.NewArray();
            foreach (var row in rows) list.Add(row);
            return RecordedPortServer.Object(("rows", list), ("total", JsonNode.FromLong(rows.Length)), ("truncated", JsonNode.FromBool(false)));
        }

        private static string Money(long minor) => TacSimMarketBooks.Money(minor);
        private static string Text(string words) => words == null ? "null" : JsonNode.FromString(words).ToJson();

        public static JsonNode Debt(long id, long minor, string creditor, string status = "active", bool canPay = true) => JsonNode.Parse(
            $@"{{""id"":{id},""role"":""debtor"",""is_personal"":true,""amount_minor"":{minor},""amount_text"":""{Money(minor)}"",""cause"":""release_fee"",
                ""counterparty"":{{""kind"":""organization"",""id"":3,""name"":{Text(creditor)}}},""status"":""{status}"",""repeats"":false,""in_debts"":{(canPay ? "true" : "false")},
                ""can_pay"":{(canPay ? "true" : "false")},""pay_blocked_text"":{(canPay ? "null" : $@"""#{id} is taken from your account when it falls due.""")}}}");

        public static JsonNode Listing(long id, string side, string good, string label, long quantity, long minor, string venue = "ceres", string port = "Ceres Freeport") => JsonNode.Parse(
            $@"{{""id"":{id},""side"":""{side}"",""good"":{Text(good)},""good_label"":{Text(good == null ? null : label)},""object_name"":{Text(good == null ? label : null)},""quantity"":{quantity},
                ""unit_price_minor"":{minor},""price_text"":""{Money(minor)}"",""venue"":""{venue}"",""port_name"":""{port}"",""private_to"":null,""is_open"":true,""is_personal"":true,
                ""organization_name"":null,""can_withdraw"":true,""withdraw_blocked_text"":null}}");

        public static JsonNode Order(long id, string state, long quantity, string label, long total) => JsonNode.Parse(
            $@"{{""id"":{id},""state"":""{state}"",""good"":""metals"",""good_label"":""{label}"",""quantity"":{quantity},""total_minor"":{total},""total_text"":""{Money(total)}"",
                ""port_name"":""Ceres Freeport"",""expires_utc"":{(state == "open" ? "1300" : "null")},""settled_utc"":null}}");

        /// <summary>The weeks of a good, the newest first, and the prices on the board now.</summary>
        public static JsonNode Weeks(string good, string label, long? askNow, long? bidNow, params (long? ask, long? bid)[] newestFirst)
        {
            string Or(long? minor) => minor?.ToString() ?? "null";
            string periods = string.Join(",", newestFirst.Select((week, ago) => $@"{{""start_ic"":{(24 - ago) * Week},""ask_minor"":{Or(week.ask)},""bid_minor"":{Or(week.bid)}}}").Reverse());
            return JsonNode.Parse($@"{{""good"":""{good}"",""good_label"":""{label}"",""venue"":""ceres"",""latest_ask_minor"":{Or(askNow)},""latest_bid_minor"":{Or(bidNow)},""periods"":[{periods}]}}");
        }

        /// <summary>The order book of a good, with these offers and bids: a price and a number of units.</summary>
        public static JsonNode Depth(string good, (long minor, int qty)[] asks, (long minor, int qty)[] bids = null, long? last = null, int wholeLots = 0)
        {
            string Side((long minor, int qty)[] levels, string quantity)
            {
                int sum = 0;
                return string.Join(",", (levels ?? new (long, int)[0]).Select(level =>
                    $@"{{""unit_price_minor"":{level.minor},""price_text"":""{Money(level.minor)}"",""{quantity}"":{level.qty},""cumulative_qty"":{sum += level.qty}}}"));
            }
            var row = JsonNode.Parse($@"{{""good"":""{good}"",""last_trade_minor"":{last?.ToString() ?? "null"},""traded_minor"":1840000,
                ""band_low_minor"":{(asks.Length > 0 ? asks.Min(a => a.minor).ToString() : "null")},""band_high_minor"":{(asks.Length > 0 ? asks.Max(a => a.minor).ToString() : "null")},
                ""asks"":{{""rows"":[{Side(asks, "qty")}]}},""bids"":{{""rows"":[{Side(bids, "funded_qty")}]}},""whole_lots"":{{""rows"":[],""total"":{wholeLots}}}}}");
            var list = List(row);
            list["window_utc_secs"] = JsonNode.FromLong(Week);
            return list;
        }

        /// <summary>A button of the advisor has opened the History tab, turned to this good, and sent nothing. Then back.</summary>
        public static void AssertShows(TacSimHudController hud, List<string> emitted, string good = null)
        {
            Assert.AreEqual(TradeTerminalTab.History, hud.ActiveTradeTab);
            if (good != null) Assert.AreEqual(good, hud.EconomyPanels.SelectedHistoryGood);
            CollectionAssert.IsEmpty(emitted.FindAll(cmd => cmd == "+debts" || cmd.StartsWith("+market/depth") || cmd.StartsWith("+market/history") || cmd == "+market/mine" || cmd == "+market/orders"));
            hud.SwitchTradeTerminalTab(TradeTerminalTab.Exchange, autoQuery: false);
        }
    }
}
