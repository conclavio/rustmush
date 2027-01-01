#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of the page Tonight of the tab Sailing plan.</summary>
    internal static partial class ScreenPictures
    {
        private const string IceToStickney = "volatiles:ceres:stickney", AlloysToLuna = "structural_alloys:ceres:luna";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] NightPictures() => new[]
        {
            // From the runs, with the hour that is typed there, as a player does it.
            Night("sailing-night", AboardAtCeres, "after 8 h 00 min", stage => RunsOf(stage).BackAt(ClockIn(stage, 8 * 60 + 11)), OpenRun(IceToStickney), OneAct(TacSimRunCard.NightId), stage => stage.PressNamed("NightArrive_+8h")),
            Night("sailing-night-empty", AboardAtCeres, TacSimNightWords.PickOne, ToNight(null)),
            Night("sailing-night-list", AboardAtCeres, "buyer takes", ToNight(null), stage => stage.PressNamed(TacSimNightView.RunsName)),
            Night("sailing-night-early", AboardAtCeres, "The ship then waits", ToNight(IceToStickney, 9 * 60 + 46)),
            Night("sailing-night-late", AboardAtCeres, "before the ship docks.", ToNight(IceToStickney, 3 * 60 + 10)),
            Night("sailing-night-ashore", stage =>
            {
                AtCeres(stage);
                WithoutAPlan(stage);
            }, TacSimNightWords.Ashore, ToNight(IceToStickney, 9 * 60 + 46)),
            Night("sailing-night-short", stage =>
            {
                AboardAtCeres(stage);
                foreach (var quote in stage.Server.Frames["port.trade"]["market_bulletins"]["by_good"]["volatiles"].AsArray().Where(quote => quote.Str("port_id") == "stickney")) quote["best_bid_qty"] = JsonNode.FromLong(40);
            }, "may stay aboard.", ToNight(IceToStickney, 9 * 60 + 46), stage => stage.Hud.NightPage.LoadField.Input.text = "120", stage => stage.PressNamed("NightShort_partial")),
            // The price is over the limit that was typed, so the ship stays.
            Night("sailing-night-limit", AboardAtCeres, "over your limit.", ToNight(IceToStickney, 9 * 60 + 46), stage => stage.Hud.NightPage.BuyLimitField.Input.text = "90"),
            // Everything at once: the band of the quest, a held plan that ends elsewhere, six orders, and nobody aboard.
            Night("sailing-night-crowded", stage =>
            {
                HeldPlan(stage);
                AtCeres(stage);
                Hulls(stage, Commanded(Plan("held", 2, 4, Filed(1, "buy reaction mass, fill", @"""kind"":""buy"",""good"":""propellant"",""qty"":""fill""", state: "held"), Filed(2, "depart for Stickney Yards now", Leaves("stickney", "now")), Filed(3, "sell water ice, all", @"""kind"":""sell"",""good"":""volatiles"",""qty"":""all""", "stickney"))));
                stage.Server.Frames["port.trade"]["market_bulletins"]["by_good"]["structural_alloys"] = JsonNode.Parse(@"[{""port_id"":""ceres"",""venue"":""ceres"",""port_name"":""Ceres Freeport"",""best_ask_minor"":42000,""best_ask_qty"":900,""is_current_port"":true},
                    {""port_id"":""luna"",""venue"":""luna"",""port_name"":""Aitken Highport"",""best_bid_minor"":61000,""best_bid_qty"":20}]");
                stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, 0) });
            }, "Orders it writes", ToNight(AlloysToLuna, 9 * 60 + 46)),
            new ScreenPicture
            {
                Id = "sailing-night-under-way", Room = "underWay", At = "trade Sailing", Words = "Runs start where the ship lies.", Before = stage => stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth."),
                Go = Ways(ToNight(null)),
            },
        };

        private static TacSimRunsView RunsOf(ScreenStage stage) => (TacSimRunsView)stage.Hud.Sailing.ViewOf(TacSimSailingPage.Runs);

        /// <summary>The player stands on the bridge, the ship lies at Ceres with an empty hold, and no order is filed.</summary>
        private static void AboardAtCeres(ScreenStage stage)
        {
            Aboard(stage);
            AtCeres(stage);
            Tank(stage, 30, 60);
            WithoutAPlan(stage);
        }

        /// <summary>The hour of the player's own clock in so many minutes.</summary>
        private static string ClockIn(ScreenStage stage, int minutes) => TacSimOwnTime.Clock(TacSimOwnTime.Now + minutes * 60L).Substring(0, 5);

        /// <summary>Opens the page, with a run and with an hour in so many minutes.</summary>
        private static Action<ScreenStage> ToNight(string run, int? minutes = null) => stage =>
        {
            stage.Hud.OpenTonight(run);
            if (minutes is int ahead) stage.Hud.NightPage.HourField.Input.text = ClockIn(stage, ahead);
        };

        private static ScreenPicture Night(string id, Action<ScreenStage> before, string words, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, Room = id == "sailing-night-ashore" || id == "sailing-night-crowded" ? "exchange" : "bridge", At = "trade Sailing", Words = words, Before = before, Go = Ways(stage => stage.Hud.OpenSailing(TacSimSailingPage.Runs)).Concat(then).ToArray(),
        };
    }
}
#endif
