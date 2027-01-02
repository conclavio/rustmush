#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using static TacSim.Tests.PricesFrames;
using Made = TacSim.Tests.PricesFrames;

namespace TacSim.Tests
{
    /// <summary>
    /// The pictures of the tab Prices &amp; listings: prices, own listings, lots and the forms for an offer. The player stands in the Exchange Hall of Ceres Freeport, and
    /// book and board are both of that port. What is not in a recorded frame is made, and says so here.
    /// </summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] PricesPictures() => new[]
        {
            // Invented: the recorded world is a week old. Board 10b-1 has the same 24 weeks.
            OfPrices("trade-history", TacSimPricesSection.Prices, "asks 440 to 462, average 451", Alloys, PickGood(Alloy)),
            OfPrices("prices-one-week", TacSimPricesSection.Prices, "cr a tonne · asks 450 · pays 449", stage => Made.AtCeres(stage.Server), PickGood(Alloy)),
            OfPrices("prices-one-side", TacSimPricesSection.Prices, "no price kept, 1 week", stage =>
            {
                // Made: six weeks of a good that no house buys, with one week missing and its own listing, and a player who sells it beside a house.
                Made.AtCeres(stage.Server);
                var periods = JsonNode.NewArray();
                foreach (var (week, ask) in new[] { (0, 9_800L), (1, 9_800L), (2, 9_900L), (4, 9_900L), (5, 10_000L) }) periods.Add(Kept(week, ask, null));
                Put(Made.RowOf(stage.Server, "market_history", Ice), ("periods", periods), ("latest_ask_minor", Num(10_000)), ("latest_bid_minor", JsonNode.Null));
                Finance(stage.Server)["now_ic"] = Num(5L * 604_800L + 200_000L);
                SetBook(stage.Server, Book(Ice, "water ice", List(Made.Ask(10_000, 9_600)), List(Made.Lot(9_000, 12)), List(), 9_900, 0));
                Made.Trade(stage.Server)["listings"].Add(Put(Offer(91, "ask", Ice, "water ice", 12, 9_000, "person"), ("is_exact_lot", Yes(true))));
            }, PickGood(Ice)),
            // Recorded: the book of water ice of Stickney Yards, whose buyer wants more than it can pay for now.
            OfPrices("trade-depth", TacSimPricesSection.Prices, "wants 6,577 t more", stage => Made.AtCeres(stage.Server), PickGood(Ice)),
            OfPrices("prices-goods", TacSimPricesSection.Prices, "type to filter", stage => Made.AtCeres(stage.Server), PickGood(Alloy), Named(TacSimPricesView.BoxName)),
            new ScreenPicture
            {
                // A new session under way, and no quest: what the other ports ask and pay is known there too.
                Id = "prices-away", Room = "bridge", At = "trade Prices", Words = TacSimPriceWords.NoneAway, Before = stage =>
                {
                    NoMarket(stage.Server);
                    stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth.");
                    stage.Server.Frames["tacsim.quests"] = JsonNode.Parse(@"{""schema"":1,""active"":[],""available"":[],""completed"":[]}");
                },
                Go = Ways(stage => stage.Hud.OpenPrices(TacSimPricesSection.Prices)),
            },

            OfPrices("trade-listings", TacSimPricesSection.Yours, "1 of 32 places used", stage => Made.AtCeres(stage.Server)),
            OfPrices("trade-listings-confirm", TacSimPricesSection.Yours, "Press again to send: it ends the listing and forfeits its fee", stage => Made.AtCeres(stage.Server), OneAct(TacSimListingRows.WithdrawId("88"))),
            new ScreenPicture
            {
                Id = "trade-listings-refused", At = "trade Prices", Words = "Too many requests.",
                Go = Ways(stage => { stage.Server.Refusal = "Too many requests. Wait a moment."; stage.Hud.OpenPrices(TacSimPricesSection.Yours); }),
            },
            OfPrices("yours-states", TacSimPricesSection.Yours, "run out, the lot is still held", States, null),
            OfPrices("yours-ship", TacSimPricesSection.Yours, "pays 4,500 cr for a Dray-class bulk hauler. It is yours once the sale has settled", stage =>
            {
                // Made: what passes by title, one to pay and one that is paid. The server sends the code for a name.
                Made.AtCeres(stage.Server);
                JsonNode Of(int id, string code, string state) => Put(Order(stage.Server, id, 1, 450_000, state: state), ("good", Text(code)), ("good_label", Text(code)));
                Finance(stage.Server)["my_orders"] = List(Of(9, "hull.tacsim.unit.dray", "open"), Of(8, "facility.yard", "paid"));
            }, OneAct(TacSimListingRows.PayId("9"))),

            OfPrices("prices-lots", TacSimPricesSection.Lots, "Where it came from", stage => LotsOf(stage.Server), stage => stage.Hud.PricePage<TacSimLotsView>().Turn(Metals)),
            OfPrices("offer-ask", TacSimPricesSection.Offer, "Press again to send: lists 20 t structural alloy stock, grade 4, at 450 cr a tonne for 14 real days", OwnLot, Sells(MyLot, "as the ask"), OneAct(TacSimOfferForms.AskId)),
            OfPrices("offer-ask-org", TacSimPricesSection.Offer, "that Larkline pays", stage =>
            {
                // Made: a lot of Larkline in the chartered hold, of a good that a port can take a duty on. No form has longer words.
                OwnLot(stage);
                Finance(stage.Server)["lots"] = List(LotRow(MyLot, "strategic_ore", "strategic ore, run-of-mine", 120, 4, 167, "FPC-D-0401 hold", OfLarkline), Finance(stage.Server)["lots"]["rows"][0]);
            }, Sells(MyLot, "1 under the ask"), stage => OfferPage(stage).AskFields.To.Input.text = "Purser", OneAct(TacSimOfferForms.AskId)),
            OfPrices("offer-ship", TacSimPricesSection.Offer, "with the fuel and the stores in it", stage =>
            {
                OwnLot(stage);
                Finance(stage.Server)["assets"] = List(Asset("#564", "ship", "Grey Tern"), Asset("#570", "facility", "Basin yard"));
            }, stage => OfferPage(stage).Sell("#564"), stage => OfferPage(stage).AskFields.Price.Input.text = "450000", OneAct(TacSimOfferForms.AskId)),
            OfPrices("offer-bid", TacSimPricesSection.Offer, "Press again to send: holds 2,000 cr for 10 t water ice", stage =>
            {
                OwnLot(stage);
                Locker(stage.Server);
            }, Bids, OneAct(TacSimOfferForms.BidId)),
            OfPrices("offer-unread", TacSimPricesSection.Offer, TacSimOfferForms.NotAllKnown, stage =>
            {
                // Made: the lots do not read, and the list of the ships and the facilities was cut.
                OwnLot(stage);
                Finance(stage.Server)["lots"] = Put(List(), ("record_unreadable", Yes(true)));
                Finance(stage.Server)["assets"] = Put(List(), ("total", Num(3)), ("truncated", Yes(true)));
            }),
            OfPrices("offer-away", TacSimPricesSection.Offer, TacSimOfferView.Away, stage => Made.Aboard(stage.Server)),
            new ScreenPicture { Id = "kit-prices", At = "StationWalk", Words = KitPriceBoard.Title, Go = Ways(KitPriceBoard.Prices) },
        };

        // ---- The ways ---------------------------------------------------------------------------------------------------

        private static TacSimOfferView OfferPage(ScreenStage stage) => stage.Hud.PricePage<TacSimOfferView>();

        private static ScreenPicture OfPrices(string id, TacSimPricesSection section, string words, Action<ScreenStage> before, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, At = "trade Prices", Words = words, Before = before, Go = new Action<ScreenStage>[] { stage => stage.Hud.OpenPrices(section) }.Concat((then ?? new Action<ScreenStage>[0]).Where(way => way != null)).ToArray(),
        };

        private static Action<ScreenStage> PickGood(string good) => stage => stage.Hud.OpenPrices(TacSimPricesSection.Prices, good);

        private static Action<ScreenStage> Sells(string thing, string price) => stage =>
        {
            OfferPage(stage).Sell(thing);
            stage.Pass(ScreenStage.SettleMs);
            ScreenStage.AMoment();
            stage.Press(price);
        };

        private static void Bids(ScreenStage stage)
        {
            OfferPage(stage).BidFor(Ice);
            var (amount, price, _, _) = OfferPage(stage).BidFields;
            (amount.Input.text, price.Input.text) = ("10", "200");
        }

        // ---- What the server says ---------------------------------------------------------------------------------------

        private static void Alloys(ScreenStage stage) => Invent24Weeks(stage.Server);

        internal static void SetBook(RecordedPortServer server, JsonNode book)
        {
            var rows = Finance(server)["order_depth"]["rows"].AsArray();
            rows[rows.FindIndex(row => row.Str("good") == book.Str("good"))] = book;
        }

        /// <summary>Made of the recorded rows: one for each state that a listing, a bid, an order and a sale can have.</summary>
        internal static void States(ScreenStage stage)
        {
            var server = stage.Server;
            Made.AtCeres(server);
            var finance = Finance(server);
            var purser = JsonNode.Parse(@"{""id"":""#894"",""kind"":""object"",""name"":""Purser""}");
            finance["my_listings"] = Put(List(
                Mine(server, 88, "ask", Alloy, AlloyLabel, 20, 30_000, ("grade", Num(4))),
                Mine(server, 92, "bid", Ice, "water ice", 10, 20_000),
                Mine(server, 93, "ask", "metals", "metal concentrate", 4, 28_000, ("grade", Num(4)), ("private_to", purser)),
                Mine(server, 94, "ask", "facility.yard", "yard", 1, 45_000_000, ("object_id", Text("#570")), ("object_name", Text("Basin yard"))),
                Mine(server, 95, "ask", "carbon_ore", "carbon ore, run-of-mine", 120, 5_500, OfLarkline),
                Mine(server, 85, "ask", "metals", "metal concentrate", 4, 28_000, NotOpen(true).Append(("grade", Num(4))).ToArray()),
                Mine(server, 84, "ask", Alloy, AlloyLabel, 5, 44_000, NotOpen(false))), ("open_listing_count", Num(4)), ("max_listings", Num(32)));
            finance["my_orders"] = List(Order(server, 9, 1, 45_000), Order(server, 8, 2, 45_000), Order(server, 6, 1, 45_000, isCeres: false), Order(server, 5, 1, 45_000, state: "paid"), Order(server, 4, 1, 45_000, state: "settled"));
        }

        /// <summary>Made: the two lots of metal concentrate and the listed one of the sample, one in the locker, one of Larkline, and loose goods in the hold.</summary>
        internal static void LotsOf(RecordedPortServer server)
        {
            Made.AtCeres(server);
            var finance = Finance(server);
            var lots = finance["lots"]["rows"].AsArray();
            finance["lots"] = List(lots[0], lots[1], lots[2], LotRow("lot#00000000000000a1", "wire_gold_ore", "wire gold", 1, 7, 161, "locker at ceres", ("can_merge", JsonNode.Null), ("can_split", Yes(false)), ("split_blocked_text", Text("that lot holds 1; a split of 1 leaves nothing behind"))),
                LotRow("lot#00000000000000a2", "carbon_ore", "carbon ore, run-of-mine", 120, 0, 190, "Larkline stores", OfLarkline.Append(("can_merge", JsonNode.Null)).ToArray()));
            finance["vaults"]["rows"].Add(JsonNode.Parse(@"{""can_close"":false,""close_blocked_text"":""It is not empty."",""has_goods"":true,""hull_id"":null,""hull_name"":null,""is_personal"":true,""kind"":""locker"",""last_seen"":null,
                ""objects"":{""rows"":[],""total"":0,""truncated"":false},""organization_id"":null,""organization_name"":null,""status"":""active"",""vault_id"":161,""vault_name"":""locker at ceres""}"));
            Locker(server);
        }

        /// <summary>Made: the lot that the recorded listing sells is not listed yet.</summary>
        internal static void OwnLot(ScreenStage stage)
        {
            Made.AtCeres(stage.Server);
            var finance = Finance(stage.Server);
            var lot = finance["lots"]["rows"].AsArray()[2];
            Put(lot, ("is_listed", Yes(false)), ("can_split", Yes(true)), ("can_dissolve", Yes(true)), ("can_merge", JsonNode.Null), ("split_blocked_text", JsonNode.Null), ("dissolve_blocked_text", JsonNode.Null), ("merge_blocked_text", JsonNode.Null));
            finance["my_listings"] = Put(List(), ("open_listing_count", Num(0)), ("max_listings", Num(32)));
            Made.Trade(stage.Server)["listings"].AsArray().RemoveAll(row => row.Long("id") == 88);
            SetBook(stage.Server, Book(Alloy, AlloyLabel, List(Made.Ask(45_000, 6_989)), List(), List(Bid(44_900, 10, 44_900)), 45_000, 450_000));
        }
    }
}
#endif
