using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>
    /// The charter and the license for tests of a window without a server: the server's own sample rows, and what a test changes
    /// in them (doc 53 unit CL.39).
    /// </summary>
    internal static class CharterFeed
    {
        private static JsonNode Row(string file, string section, string changes)
        {
            var row = RecordedPortServer.Sample(file)[section].Clone();
            foreach (var change in JsonNode.Parse(changes).AsObject()) row[change.Key] = change.Value;
            return row;
        }

        /// <summary>The charter as the planners reckon with it.</summary>
        /// <param name="cash">What the account that pays the buyout has to spend.</param>
        public static ParsedCoopStatement Statement(string changes = "{}", long cash = 0)
        {
            var trade = new TacSimTradeAndShipState();
            Give(trade, changes, cash);
            return trade.Charter.Statement;
        }

        public static void Give(TacSimTradeAndShipState trade, string charter = "{}", long cash = 0, string license = "{}")
        {
            double now = 0;
            var asked = new List<(int id, string feed, JsonNode queryParams)>();
            var store = new PortFeedStore((id, feed, queryParams) => asked.Add((id, feed, queryParams)), () => now);
            trade.Charter.Follow(store, true, true);
            now += PortFeedStore.GatherMs;
            store.Tick();
            var coop = Row("port_finance.json", "coop", charter);
            foreach (var (id, feed, queryParams) in asked)
            {
                var frame = RecordedPortServer.Object(
                    ("schema", JsonNode.Parse($@"{{""id"":""{feed}"",""version"":1}}")), ("params", queryParams.Clone()),
                    ("now_ic", JsonNode.FromLong(1000)), ("now_utc", JsonNode.FromLong(1000)), ("coop", coop),
                    ("credit", RecordedPortServer.Object(("id", coop["credit_account_id"]), ("available_minor", JsonNode.FromLong(cash)))),
                    ("license", Row("port_operations.json", "license", license)));
                store.Answer(id, "panel", RecordedPortServer.Object(("feed", JsonNode.FromString(feed)), ("data", frame)));
            }
        }
    }
}
