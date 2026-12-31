#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the hold on the Exchange, and the run that sells all of it.</summary>
    internal static partial class ScreenPictures
    {
        private const string InHoldPill = TacSimExchange.PillName + "_InHold";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] HoldPictures() => new[]
        {
            Trade("trade-hold", "Exchange", "Sell all 3 lots", null, Holds(100, FullHoldFeed.FourLots), InHoldPill),
            Trade("trade-hold-crowded", "Exchange", "for the quest: the works needs it", null, stage =>
            {
                Holds(200, FullHoldFeed.TwelveLots)(stage);
                stage.Server.Frames["tacsim.quests"] = FullHoldFeed.ThreeWants();
            }, InHoldPill),
            new ScreenPicture
            {
                Id = "trade-hold-armed", At = "trade Exchange", Words = "Confirm sell all (3)", Before = Holds(100, FullHoldFeed.FourLots),
                Go = Ways(Press(Board), Named(InHoldPill), PressSellAll),
            },
            new ScreenPicture
            {
                // The first lot has gone out, and the second is on its way.
                Id = "trade-hold-selling", At = "trade Exchange", Words = "Selling 2 of 3 lots...", Before = Holds(100, FullHoldFeed.FourLots),
                Go = Ways(Press(Board), Named(InHoldPill), PressSellAll, PressSellAll, stage => HoldIsNow(stage, FullHoldFeed.FourLots().Skip(1).ToArray())),
            },
            new ScreenPicture
            {
                Id = "trade-hold-waits", At = "trade Exchange", Words = "Waiting: too many sales are open. It goes on by itself.", Before = Holds(100, FullHoldFeed.FourLots),
                Go = Ways(Press(Board), Named(InHoldPill), PressSellAll, PressSellAll, stage => HoldIsNow(stage, FullHoldFeed.Held("volatiles", 10, 10_000, FullHoldFeed.Bid(31, 9_700, 400, FullHoldFeed.TooManySales, waits: true)),
                    FullHoldFeed.Held("carbon_ore", 18, null, FullHoldFeed.Bid(3, 5_000, 120, FullHoldFeed.TooManySales, waits: true)), FullHoldFeed.Held("metals", 3, 20_000))),
            },
            new ScreenPicture
            {
                Id = "trade-hold-aboard", Room = "bridge", At = "trade Exchange", Words = "Step ashore to trade",
                Before = stage =>
                {
                    Holds(100, FullHoldFeed.FourLots)(stage);
                    FullHoldFeed.StepAboard(stage.Server.Frames["port.trade"]);
                },
                Go = Ways(stage => stage.Hud.OpenTerminal(TradeTerminalTab.Exchange)),
            },
        };

        private static Action<ScreenStage> Holds(int limit, Func<JsonNode[]> lots) => stage =>
        {
            FullHoldFeed.Load(stage.Server.Frames["port.trade"], limit, lots());
            FullHoldFeed.ClearsFor(stage.Server, "stickney", "luna", "deimos");
        };

        private static void HoldIsNow(ScreenStage stage, params JsonNode[] lots)
        {
            FullHoldFeed.Load(stage.Server.Frames["port.trade"], 100, lots);
            stage.Server.Change("port.trade/ship");
        }

        private static void PressSellAll(ScreenStage stage)
        {
            ScreenStage.AMoment();
            stage.PressNamed(TacSimHoldView.AllName);
        }
    }
}
#endif
