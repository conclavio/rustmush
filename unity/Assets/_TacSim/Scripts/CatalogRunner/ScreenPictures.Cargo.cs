#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the cargo window, and that of the sale out of the locker on the Exchange.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] CargoPictures() => new[]
        {
            new ScreenPicture { Id = "cargo-hold", At = "hold", Words = "CARGO HOLD & INVENTORY MANIFEST", Go = Ways(Named("Nav_Cargo")) },
            new ScreenPicture { Id = "cargo-locker", At = "hold", Words = "PORT LOCKER NOT OPEN", Go = Ways(Named("Nav_Cargo"), Press("PORT LOCKER")) },
            new ScreenPicture { Id = "cargo-hold-full", At = "hold", Words = "Sells here: 70.00cr/t", Before = FullHold, Go = Ways(Named("Nav_Cargo")) },
            new ScreenPicture { Id = "cargo-charter", At = "hold", Words = FullHoldFeed.StaysAboard, Before = FullHold, Go = Ways(Named("Nav_Cargo"), Press("PORT LOCKER")) },
            Sale("trade-wanted-locker", "Sell 6 from the locker", PersonsBuy, WholePort, Lot(25), stage => stage.Hud.Exchange.Pick(TacSimTradeView.Wanted)),
        };

        /// <summary>The ship is the player's own, so that goods can go both ways.</summary>
        private static void IsOwn(ScreenStage stage)
        {
            var ship = stage.Server.Frames["port.trade"]["ship"];
            ship["standing"] = JsonNode.FromString("title");
            ship["stowage"]["charter_locked"] = JsonNode.FromBool(false);
            ship["stowage"]["stays_aboard"] = JsonNode.Null;
        }

        /// <summary>An open locker with these goods. No locker with goods in it was ever recorded, so all of it is made.</summary>
        private static void LockerHas(ScreenStage stage, params JsonNode[] lots)
        {
            var locker = stage.Server.Frames["port.trade"]["locker"];
            long mass = lots.Sum(lot => lot.Long("total_mass_kg")), rent = (mass + 999L) / 1000L * 100L;
            locker.MergeObjectDelta(JsonNode.Parse($@"{{""open"":true,""venue"":""ceres"",""vault_id"":77,""mass_kg"":{mass},""volume_l"":{lots.Sum(lot => lot.Long("total_volume_l"))},""rate_minor"":{rent},""rate_text"":""{rent / 100}.00cr""}}"));
            locker["items"] = JsonNode.NewArray();
            foreach (var lot in lots) locker["items"].Add(lot);
        }

        /// <summary>Two players and an organization buy beside the houses, and one of the bids is the player's own.</summary>
        private static void PersonsBuy(ScreenStage stage)
        {
            IsOwn(stage);
            var trade = stage.Server.Frames["port.trade"];
            FullHoldFeed.Load(trade, 100, FullHoldFeed.Held("industrial_parts", 20, 52_000), FullHoldFeed.Held("metals", 3, 20_000));
            LockerHas(stage, FullHoldFeed.Held("industrial_parts", 6, 52_000), FullHoldFeed.Held("structural_alloys", 9, 45_000, goingOut: 4));
            void Bids(long id, string good, string label, string who, string party, int takes, long price)
            {
                var row = RowOf(stage, 18).Clone();
                row["id"] = JsonNode.FromLong(id);
                row["good"] = JsonNode.FromString(good);
                row["good_label"] = JsonNode.FromString(label);
                row["vendor_name"] = JsonNode.FromString(who);
                row["party"] = JsonNode.FromString(party);
                row["is_personal"] = JsonNode.FromBool(true);
                row["available_qty"] = row["wanted_qty"] = JsonNode.FromLong(takes);
                row["unit_price_minor"] = JsonNode.FromLong(price);
                // The port takes two parts in a hundred of a sale to a person.
                row["net_unit_minor"] = JsonNode.FromLong(price * 98 / 100);
                row["price_text"] = JsonNode.FromString($"{price / 100}.00cr");
                trade["listings"].Add(row);
            }
            Bids(74, "industrial_parts", "yard fittings, crated", "Bob", "person", 40, 61_000);
            Bids(75, "structural_alloys", "structural alloy stock", "Larkline", "organization", 12, 50_000);
            Bids(76, "metals", "metal concentrate", "Ann", "person", 30, 21_000);
            stage.Server.Frames["port.finance"]["my_listings"]["rows"].Add(JsonNode.Parse(@"{""id"":76,""side"":""bid"",""good"":""metals"",""good_label"":""metal concentrate"",""is_open"":true,""is_personal"":true,""venue"":""ceres"",""port"":""ceres_port"",
                ""port_name"":""Ceres Freeport"",""quantity"":30,""unit_price_minor"":21000,""price_text"":""210.00cr"",""can_withdraw"":true}"));
        }
    }
}
#endif
