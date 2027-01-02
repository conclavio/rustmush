#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of For sale and Wanted, on the Exchange.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] SalePictures() => new[]
        {
            Sale("trade-sale-armed", "Then 700 cr stay; fuel and stores for Stickney Yards cost 2,180 cr", stage => HasMoney(stage, 5_700), WholePort, Lot(25), PicksStickney, PressesRow(63)),
            Sale("trade-sale-reasons", "Listing #68 is no longer available to buy right now.", ManyReasons, WholePort, Lot(25), Types(65, 12), IsRefused(68, "Listing #68 is no longer available to buy right now.")),
            Sale("trade-wanted", "21 more bids at the Registry & Co-op Desk", HasCargoToSell, WholePort, Lot(25), stage => stage.Hud.Exchange.Pick(TacSimTradeView.Wanted)),
            Sale("trade-shop", "Matthias Kalu · Registry & Co-op Desk", HasCargoToSell, stage => stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, "assay")),
            Sale("trade-sale-none", "1 bid matches under Wanted.", null, WholePort, stage => stage.Hud.Exchange.Find("hauler power")),
            Sale("trade-sale-locker", "No ship of yours is here. Buys need a locker.", stage =>
            {
                var ship = stage.Server.Frames["port.trade"]["ship"];
                ship["port"] = JsonNode.FromString("stickney_port");
                ship["port_name"] = JsonNode.FromString("Stickney Yards");
            }, WholePort),
            Sale("trade-sale-aboard", "You are aboard.", stage =>
            {
                var trade = stage.Server.Frames["port.trade"];
                foreach (string key in new[] { "venue", "port_name", "locker", "berth", "next_after" }) trade[key] = JsonNode.Null;
                trade["listings"] = JsonNode.NewArray();
                trade["shops"] = JsonNode.NewArray();
                trade["aboard_docked_port"] = JsonNode.FromString("Ceres Freeport");
            }, stage => stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.ForSale)),
        };

        private static ScreenPicture Sale(string id, string words, Action<ScreenStage> before, params Action<ScreenStage>[] ways) =>
            new ScreenPicture { Id = id, At = "trade Exchange", Words = words, Before = before, Go = ways };

        private static void WholePort(ScreenStage stage) => stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.ForSale);
        private static Action<ScreenStage> Lot(int lot) => stage => stage.PressNamed($"{TacSimExchange.LotName}_{lot}");
        private static void PicksStickney(ScreenStage stage)
        {
            stage.Hud.Trade.PickTrip("stickney");
            stage.Hud.DrawTerminal();
        }

        private static Action<ScreenStage> PressesRow(int listing) => stage =>
        {
            ScreenStage.AMoment();
            stage.Hud.Sale.List.Table.ButtonOf(TacSimSaleBoard.RowName + listing).Button.onClick.Invoke();
        };

        /// <summary>The player types an amount, and is still in the field.</summary>
        private static Action<ScreenStage> Types(ulong listing, int amount) => stage =>
        {
            stage.Hud.Sale.Type(TacSimSaleBoard.KeyOf(listing));
            stage.Hud.Sale.Field.Input.text = amount.ToString();
        };

        /// <summary>The player buys, and the server says no before the board was read again.</summary>
        private static Action<ScreenStage> IsRefused(int listing, string words) => stage =>
        {
            PressesRow(listing)(stage);
            PressesRow(listing)(stage);
            stage.Tell("sys", JsonNode.Parse($@"[{{""text"":{JsonNode.FromString(words).ToJson()},""tag"":""error""}}]"));
        };

        private static void HasMoney(ScreenStage stage, long credits)
        {
            var trade = stage.Server.Frames["port.trade"];
            trade["balance_minor"] = JsonNode.FromLong(credits * 100);
            trade["balance_text"] = JsonNode.FromString($"{credits}.00cr");
        }

        private static JsonNode RowOf(ScreenStage stage, long id) => stage.Server.Frames["port.trade"]["listings"].AsArray().First(row => row.Long("id") == id);

        /// <summary>Little money, room for 12 t, a price that nobody said, and a lot that is sold whole.</summary>
        private static void ManyReasons(ScreenStage stage)
        {
            HasMoney(stage, 1_100);
            var stowage = stage.Server.Frames["port.trade"]["ship"]["stowage"];
            stowage["cargo_kg"] = JsonNode.FromLong(88_000);
            foreach (string key in new[] { "unit_price_minor", "price_text" }) RowOf(stage, 71).RemoveKey(key);
            RowOf(stage, 68)["is_exact_lot"] = JsonNode.FromBool(true);
            RowOf(stage, 68)["is_private"] = JsonNode.FromBool(true);
            RowOf(stage, 68)["available_qty"] = JsonNode.FromLong(4);
        }

        /// <summary>
        /// 20 t of fittings in the hold, of which 5 t are sold already, and a find. The rest of the board is what the houses of Ceres post for
        /// minerals. One buyer has no money.
        /// </summary>
        private static void HasCargoToSell(ScreenStage stage)
        {
            var trade = stage.Server.Frames["port.trade"];
            var fittings = FullHoldFeed.Lot("industrial_parts", "yard fittings, crated", 20, "purchased", null);
            fittings["handing_over_qty"] = JsonNode.FromLong(5);
            FullHoldFeed.Load(trade, 100, fittings, FullHoldFeed.Lot("star_iron_ore", "star iron", 3, "mined", null));
            RowOf(stage, 12)["funded"] = JsonNode.FromBool(false);
            var more = trade.Clone();
            more["listings"] = JsonNode.NewArray();
            more["next_after"] = JsonNode.Null;
            long id = 1_000;
            foreach (var posted in TacSimShops.PostedRows("ceres").Where(row => row.Shop == "assay"))
            {
                var row = RowOf(stage, 18).Clone();
                long price = TacSimReference.PostedBid("ceres", posted.GoodCode).PriceMinor;
                row["id"] = JsonNode.FromLong(id++);
                row["good"] = JsonNode.FromString(posted.GoodCode);
                row["good_label"] = JsonNode.FromString(posted.ItemName);
                row["shop"] = JsonNode.FromString("assay");
                row["available_qty"] = row["wanted_qty"] = JsonNode.FromLong(40);
                row["unit_price_minor"] = row["net_unit_minor"] = JsonNode.FromLong(price);
                row["price_text"] = JsonNode.FromString($"{price / 100}.00cr");
                more["listings"].Add(row);
            }
            stage.Server.Frames["port.trade after"] = more;
        }
    }
}
#endif
