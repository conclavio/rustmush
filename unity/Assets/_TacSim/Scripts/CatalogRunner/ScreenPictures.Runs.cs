#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the page Runs from here of the tab Sailing plan.</summary>
    internal static partial class ScreenPictures
    {
        private const string NightPill = TacSimRunsView.TimesName + "_" + nameof(TacSimRunTime.Night), HourPill = TacSimRunsView.TimesName + "_" + nameof(TacSimRunTime.AnHour);

        private static ScreenPicture[] RunsPictures() => new[]
        {
            Runs("sailing-runs", AtCeres, TacSimRunsView.Question),
            Runs("sailing-runs-open", AtCeres, "OPENED RUN", OpenRun("volatiles:ceres:luna")),
            Runs("sailing-runs-night", AtCeres, "Within 10 h, one way", Named(NightPill)),
            Runs("sailing-runs-thin", AtCeres, "No trade run fits.", Named(HourPill)),
            Runs("sailing-runs-mining", stage =>
            {
                AtCeres(stage);
                SailsA(stage, "dray_p");
                Hold(stage, 86);
                var places = stage.Server.Frames[PortFeedStore.PassageFeed]["destinations"];
                foreach (string site in TacSim.World.TacSimReference.SiteIds)
                    places.Add(JsonNode.Parse($@"{{""venue"":""{site}"",""port_name"":""{TacSim.World.TacSimReference.PortName(site)}"",""is_site"":true,""via_options"":[]}}"));
            }, "Within 1 h, one way", Named(HourPill)),
            Runs("sailing-runs-no-ship", stage =>
            {
                AtCeres(stage);
                stage.Server.Frames["port.trade"]["ship"] = JsonNode.Null;
                stage.Server.Frames[PortFeedStore.PassageFeed]["destinations"] = JsonNode.NewArray();
            }, "You hold no charter."),
            new ScreenPicture
            {
                Id = "sailing-runs-under-way", Room = "underWay", At = "trade Sailing", Words = "Runs start where the ship lies.", Before = stage => stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth."),
                Go = Ways(Press("Sailing plan"), Named($"{TacSimSailingDesk.ViewsName}_{TacSimSailingPage.Runs}")),
            },
            Runs("sailing-runs-none", stage =>
            {
                AtCeres(stage);
                // No port pays more than the board of Ceres asks.
                foreach (var good in stage.Server.Frames["port.trade"]["market_bulletins"]["by_good"].AsObject().Values)
                    foreach (var quote in good.AsArray().Where(quote => quote["best_bid_minor"].IsNumber)) quote["best_bid_minor"] = JsonNode.FromLong(100);
            }, "No good sells for more elsewhere"),
        };

        private static Action<ScreenStage> OpenRun(string key) => stage =>
        {
            ScreenStage.AMoment();
            ((TacSimRunsView)stage.Hud.Sailing.ViewOf(TacSimSailingPage.Runs)).List.Table.OpenOf(key).onClick.Invoke();
        };

        /// <summary>The tab opens on this page.</summary>
        private static ScreenPicture Runs(string id, Action<ScreenStage> before, string words, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, At = "trade Sailing", Words = words, Before = before, Go = new[] { Press(Board), Named("TradeTab_Sailing") }.Concat(then).ToArray(),
        };
    }
}
#endif
