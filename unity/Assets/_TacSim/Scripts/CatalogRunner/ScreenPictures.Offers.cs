#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.Tests
{
    /// <summary>The pictures of what is offered.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] OfferPictures() => new[]
        {
            new ScreenPicture
            {
                Id = "main-offers", At = "StationWalk", Words = "Press again to send: Buy 1 structural alloy stock at Stickney Yards for 450.00cr", Before = SevenOffers,
                Go = Ways(OfferThem, stage =>
                {
                    ScreenStage.AMoment();
                    stage.Hud.ClickChatOfferForTests(1);
                }),
            },
            new ScreenPicture { Id = "main-offers-list", At = "StationWalk", Words = "Show fewer", Before = SevenOffers, Go = Ways(OfferThem, Named("OffersMore")) },
            new ScreenPicture
            {
                Id = "main-offers-line", At = "StationWalk", Words = "Passage, Quote and 5 more", Before = SevenOffers,
                Go = Ways(stage =>
                {
                    if (stage.Hud.IsLogOpen) stage.Hud.ToggleCommsExpanded();
                    PushOffers(stage);
                }),
            },
            new ScreenPicture
            {
                Id = "main-offers-talk", At = "detail", Words = "Stickney, if anybody has a berth.", Before = SevenOffers,
                Go = Ways(OfferThem, stage => stage.Hud.ShowDetailModal("NADIA OKAFOR-SATO", "Stickney, if anybody has a berth. I can pay my way.", npcName: "Nadia Okafor-Sato")),
            },
            new ScreenPicture { Id = "kit-lists", At = "StationWalk", Words = KitListBoard.Title, Go = Ways(KitListBoard.Lists) },
        };

        private static JsonNode OfferCase(string verb) => RecordedPortServer.InRepository("web/src/lib/fixtures/offer_buttons.json")["cases"].AsArray()
            .Find(one => one["offer"].Str("verb") == verb && !one["button"].IsNull);

        /// <summary>The recorded server has the row of each of them.</summary>
        private static void SevenOffers(ScreenStage stage)
        {
            var frames = stage.Server.Frames;
            frames["port.jobs"] = RecordedPortServer.Sample("port_jobs_crew.json");
            frames["port.finance"]["my_orders"] = OfferCase("accept_quote")["answer"]["my_orders"];
            frames["party"]["invitations"] = OfferCase("join_party")["answer"]["invitations"];
            frames["port.industry"]["core_shop"] = OfferCase("buy_core")["answer"]["core_shop"];
        }

        private static void OfferThem(ScreenStage stage)
        {
            stage.Hud.ShowLog();
            PushOffers(stage);
        }

        /// <summary>A passage and a quote come first, as on the board. Their ends are counted from the clock of the picture.</summary>
        private static void PushOffers(ScreenStage stage)
        {
            // The client finds its server by itself, but not without an engine.
            stage.Hud.BindWsClient(stage.Server.Client);
            var frame = RecordedPortServer.Sample("panel_offers.json");
            var known = frame["offers"]["rows"].AsArray();
            JsonNode Of(string id) => known.Find(row => row.Str("id").StartsWith(id, StringComparison.Ordinal)).Clone();
            double utc = stage.Server.Client.ServerNow ?? 0, ic = stage.Game.TradeState.Rigs.Clock.Now ?? 0;
            JsonNode Ends(JsonNode offer, string clock, double at)
            {
                offer["ends"] = RecordedPortServer.Object(("clock", JsonNode.FromString(clock)), ("at", JsonNode.FromLong((long)at)));
                return offer;
            }
            var rows = JsonNode.NewArray();
            foreach (var row in new[]
            {
                Ends(Of("accept_fare"), "utc", utc + 8.6 * 60), Ends(OfferCase("accept_quote")["offer"].Clone(), "utc", utc + 65.6 * 60),
                Of("hire_crew:#803"), Of("hire_crew:#804"), Ends(Of("accept_survey"), "utc", utc + 9.6 * 60),
                Ends(OfferCase("join_party")["offer"].Clone(), "utc", utc + 27.6 * 3600), Ends(OfferCase("buy_core")["offer"].Clone(), "ic", ic + 6.6 * 24 * 86_400),
            }) rows.Add(row);
            frame["offers"]["rows"] = rows;
            stage.Push(PanelOffers.Feed, frame);
        }
    }
}
#endif
