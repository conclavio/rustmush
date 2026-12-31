#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the runs between the ports.</summary>
    internal static partial class ScreenPictures
    {
        private const string SpreadsPill = TacSimExchange.PillName + "_Spreads";

        /// <summary>
        /// 15,800 cr, which buy less metal than the hold takes, and a bid at the Moon that does not pay for the flight there. The recorded passages
        /// are from Stickney, and here she lies at Ceres.
        /// </summary>
        private static void AtCeres(ScreenStage stage)
        {
            var passage = stage.Server.Frames[TacSim.Net.PortFeedStore.PassageFeed];
            passage["from"] = JsonNode.Parse(@"{""port"":""ceres_port"",""port_name"":""Ceres Freeport"",""venue"":""ceres""}");
            passage["destinations"] = JsonNode.Parse(@"[{""venue"":""stickney"",""port_name"":""Stickney Yards"",""is_site"":false,""via_options"":[]},{""venue"":""luna"",""port_name"":""Aitken Highport"",""is_site"":false,""via_options"":[]}]");

            var trade = stage.Server.Frames["port.trade"];
            trade["balance_minor"] = JsonNode.FromLong(1_580_000);
            trade["balance_text"] = JsonNode.FromString("15800.00cr");
            trade["market_bulletins"]["by_good"]["metals"].AsArray().First(quote => quote.Str("port_id") == "luna")["best_bid_minor"] = JsonNode.FromLong(21_500);
        }

        /// <summary>The board opens on the shop of the room, and one shop has no runs.</summary>
        private static ScreenPicture Spreads(string id, string words, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, At = "trade Exchange", Words = words, Before = AtCeres, Go = new[] { Press(Board), Named(TacSimExchange.ShopName), Named(TacSimExchange.ShopName + "_port"), Named(SpreadsPill) }.Concat(then).ToArray(),
        };

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] SpreadsPictures() => new[]
        {
            Spreads("trade-spreads", TacSimSpreadsView.OutAndBack),
            // The pill brings no new words, so the player looks at another view and comes back: it stays as it was.
            Spreads("trade-spreads-from-here", TacSimSpreadsView.OutAndBack, Named(TacSimSpreadsView.FromHereName + "_on"), Named(TacSimExchange.PillName + "_InHold"), Named(SpreadsPill)),
            // The head of the table says the order, and a wide window has other words for it. So this one comes back too.
            Spreads("trade-spreads-hour", TacSimSpreadsView.OutAndBack, Named(TacSimSpreadsView.OrderName + "_ByHour"), Named(TacSimExchange.PillName + "_InHold"), Named(SpreadsPill)),
            Spreads("trade-spreads-none", "No good or port matches", stage => stage.Hud.Exchange.Find("moonbeams")),
            Spreads("trade-spreads-off", "Hull wrecked", stage =>
            {
                stage.Game.SpaceStage.ApplyCockpitFeed(JsonNode.Parse(@"{""seated"":true,""hull_pct"":0}"));
                stage.Hud.DrawTerminal();
            }),
        };
    }
}
#endif
