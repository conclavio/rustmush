#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the cargo window, and that of the sale out of the locker on the Exchange.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] CargoPictures() => new[]
        {
            CargoWindow("cargo-hold", "1 GOOD", stage => FullHoldFeed.Load(stage.Server.Frames["port.trade"], 100, FullHoldFeed.Held("metals", 3, 20_000))),
            CargoWindow("cargo-hold-full", "1 t takes 0.4 m³.", stage =>
            {
                FullHold(stage);
                stage.Server.Frames["port.trade"]["ship"]["stowage"]["items"][0]["note"] = JsonNode.FromString("Ore as it comes out of the ground. A works makes concentrate of it.");
            }, stage => stage.Hud.Cargo.Bar.PressOf("CargoHold_metal_ore").onClick.Invoke()),
            CargoWindow("cargo-charter", FullHoldFeed.StaysAboard, stage =>
            {
                FullHold(stage);
                var ship = stage.Server.Frames["port.trade"]["ship"];
                ship["class"] = JsonNode.FromString("Dray-P");
                ship["stowage"]["cargo_limit_l"] = JsonNode.FromLong(103_200);
                FullHoldFeed.Load(stage.Server.Frames["port.trade"], 86, FullHoldFeed.Held("metals", 35, 20_000), FullHoldFeed.Held("metal_ore", 51, 0, source: "mined"));
                Supplies(stage, 78, 117);
            }),
            CargoWindow("cargo-locker", "No locker open here", stage =>
            {
                IsOwn(stage);
                FullHoldFeed.Load(stage.Server.Frames["port.trade"], 100, FullHoldFeed.Held("metals", 3, 20_000));
                Supplies(stage, 20, 40);
            }),
            CargoWindow("cargo-own", "Room for 3 t", OwnShip, stage => stage.Hud.Cargo.SetAmount("cargo:in:volatiles", 10)),
            CargoWindow("cargo-many", "12 GOODS", stage =>
            {
                IsOwn(stage);
                FullHoldFeed.Load(stage.Server.Frames["port.trade"], 220, FullHoldFeed.TwelveLots().Append(FullHoldFeed.Held("ammo_he_105", 4, 15_000)).Where(lot => lot.Str("good") != "star_iron_ore").ToArray());
                stage.Server.Frames["port.trade"]["ship"]["stowage"]["cargo_limit_l"] = JsonNode.FromLong(200_000);
                Supplies(stage, 62, 80);
                LockerHas(stage);
            }),
            CargoWindow("cargo-charter-locker", "On a charter they stay there until they are sold", CharterBesideLocker, PressesCargo("cargo:out:metals")),
            CargoWindow("cargo-charter-all", "of reaction mass and 10 crew-days of voyage provisions go into the Salt Moth.", stage =>
            {
                CharterBesideLocker(stage);
                LockerHas(stage, FullHoldFeed.Held("metals", 5, 20_000), FullHoldFeed.Held("propellant", 8, 4_000), FullHoldFeed.Held("provisions", 10, 1_000));
            }, PressesCargo(TacSimCargoRows.AllOut)),
            CargoWindow("cargo-no-place", "This ship has no place for it", stage =>
            {
                IsOwn(stage);
                FullHoldFeed.Load(stage.Server.Frames["port.trade"], 100, FullHoldFeed.Held("metals", 3, 20_000));
                Supplies(stage, 20, 40);
                LockerHas(stage, FullHoldFeed.Held("carbon_ore", 10, null, source: "mined"), FullHoldFeed.Held("metals", 5, 20_000));
            }),
            CargoWindow("cargo-stopped", "The ship is at no port", stage =>
            {
                AtSeaWithCargo(stage);
                var ship = stage.Server.Frames["port.trade"]["ship"];
                (ship["berth_state"], ship["voyage"]) = (JsonNode.FromString("elsewhere"), JsonNode.Null);
            }, room: "underWay"),
            CargoWindow("cargo-lost-connection", "Nothing can be sent now.", NoShipButALocker, stage =>
            {
                stage.SetConnection(MushWsConnectionState.Reconnecting, 7.0);
                stage.Hud.Cargo.Desk.Tick();
            }),
            CargoWindow("cargo-aboard", "You are aboard: goods are moved and sold from the port.", stage =>
            {
                OwnShip(stage);
                FullHoldFeed.StepAboard(stage.Server.Frames["port.trade"]);
            }, room: "bridge"),
            CargoWindow("cargo-under-way", "Under way: the hold can be read", AtSeaWithCargo, room: "underWay"),
            CargoWindow("cargo-cleared", "is cleared to sail, so its hold is closed.", stage =>
            {
                OwnShip(stage);
                stage.Server.Frames["port.trade"]["ship"]["voyage"] = JsonNode.Parse(@"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}");
            }),
            CargoWindow("cargo-no-ship", "You have no ship here.", NoShipButALocker),
            CargoWindow("cargo-rent", "You owe 32 cr of rent for this locker.", stage =>
            {
                OwnShip(stage);
                stage.Server.Frames["port.trade"]["locker"]["arrears_minor"] = JsonNode.FromLong(3_200);
            }),
            CargoWindow("cargo-empty", "The hold is empty.", stage =>
            {
                IsOwn(stage);
                FullHoldFeed.Load(stage.Server.Frames["port.trade"], 100);
                Supplies(stage, 80, 120);
                LockerHas(stage);
            }),
            CargoWindow("cargo-pilot", "You may fly the Salt Moth, but not trade from its hold.", stage =>
            {
                OwnShip(stage);
                var hull = stage.Server.Frames["port.fleet"]["hulls"]["rows"][0];
                hull["hull_id"] = stage.Server.Frames["port.trade"]["ship"]["hull_id"].Clone();
                hull["may_trade_hold"] = JsonNode.FromBool(false);
            }),
            Sale("trade-wanted-locker", "Sell 6 from the locker", PersonsBuy, WholePort, Lot(25), stage => stage.Hud.Exchange.Pick(TacSimTradeView.Wanted)),
        };

        private static ScreenPicture CargoWindow(string id, string words, Action<ScreenStage> before, Action<ScreenStage> then = null, string room = "exchange") => new ScreenPicture
        {
            Id = id, At = "hold", Words = words, Room = room, Before = before, Go = then == null ? Ways(Named("Nav_Cargo")) : Ways(Named("Nav_Cargo"), then),
        };

        private static Action<ScreenStage> PressesCargo(string act) => stage =>
        {
            ScreenStage.AMoment();
            stage.Hud.Cargo.ButtonOf(act).Button.onClick.Invoke();
        };

        private static void Supplies(ScreenStage stage, int tonnes, int crewDays)
        {
            var stowage = stage.Server.Frames["port.trade"]["ship"]["stowage"];
            stowage["tank_kg"] = JsonNode.FromLong(tonnes * 1000L);
            stowage["stores_days"] = JsonNode.FromLong(crewDays);
            stowage["supplies"] = JsonNode.NewArray();
            stowage["supplies"].Add(FullHoldFeed.Held("propellant", tonnes, 4_000));
            stowage["supplies"].Add(FullHoldFeed.Held("provisions", crewDays, 1_000));
        }

        /// <summary>
        /// Board 13-2: the player's own ship and a locker that is nearly full. 5 t of the fittings are sold, a haul holds 3 t of the concentrate, and a
        /// listing holds the alloy in the locker.
        /// </summary>
        private static void OwnShip(ScreenStage stage)
        {
            IsOwn(stage);
            FullHoldFeed.Load(stage.Server.Frames["port.trade"], 100, FullHoldFeed.Held("metal_ore", 18, 0, source: "mined"), FullHoldFeed.Held("volatiles", 30, 9_800), FullHoldFeed.Held("industrial_parts", 14, 51_000, goingOut: 5),
                FullHoldFeed.Held("metals", 7, 20_000, loose: 4));
            Supplies(stage, 62, 90);
            LockerHas(stage, FullHoldFeed.Held("carbon_ore", 10, null, source: "mined"), FullHoldFeed.Held("structural_alloys", 6, 45_000, loose: 0), FullHoldFeed.Held("provisions", 120, 1_000));
            stage.Server.Frames["port.finance"]["my_listings"]["rows"].Add(JsonNode.Parse(@"{""id"":90,""side"":""ask"",""good"":""structural_alloys"",""good_label"":""structural alloy stock"",""is_open"":true,""is_personal"":true,""venue"":""ceres"",""port"":""ceres_port"",
                ""port_name"":""Ceres Freeport"",""quantity"":6,""unit_price_minor"":50000,""price_text"":""500.00cr"",""can_withdraw"":true}"));
        }

        private static void CharterBesideLocker(ScreenStage stage)
        {
            FullHoldFeed.Load(stage.Server.Frames["port.trade"], 86, FullHoldFeed.Held("metal_ore", 51, 0, source: "mined"));
            Supplies(stage, 60, 90);
            LockerHas(stage, FullHoldFeed.Held("metals", 5, 20_000), FullHoldFeed.Held("propellant", 8, 4_000));
        }

        private static void NoShipButALocker(ScreenStage stage)
        {
            stage.Server.Frames["port.trade"]["ship"] = JsonNode.Null;
            LockerHas(stage, FullHoldFeed.Held("metals", 10, 20_000), FullHoldFeed.Held("provisions", 120, 1_000));
        }

        private static void AtSeaWithCargo(ScreenStage stage)
        {
            stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth.");
            var trade = stage.Server.Frames["port.trade"];
            FullHoldFeed.Load(trade, 86, FullHoldFeed.Held("metals", 35, 20_000), FullHoldFeed.Held("metal_ore", 28, 700, source: "mixed"));
            Supplies(stage, 3, 7);
            foreach (string key in new[] { "venue", "port_name", "locker", "aboard_docked_port" }) trade[key] = JsonNode.Null;
        }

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
