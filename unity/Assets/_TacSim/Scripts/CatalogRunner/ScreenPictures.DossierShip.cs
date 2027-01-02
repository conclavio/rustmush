#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The dossier: the pages `Ship`, with the charter, the posture and the people held aboard, and `Space fit`.</summary>
    internal static partial class ScreenPictures
    {
        private const string OwnHull = "#200", CoopDesk = "room.c05_registry";
        // Sentences of the server for frames that are made: of `posture/order.rs`, and `RELEASE_WHERE`, `BUYOUT_WHERE` and `BUYOUT_FUNDS` in `port/recall.rs` and `port/buyout.rs`.
        private const string ReleaseWhere = "A charter is handed back at the Registry & Co-op Desk in Ceres Freeport.", BuyoutWhere = "The buyout is signed at the Registry & Co-op Desk in Ceres Freeport.", BuyoutFunds = "The buyout is 90000.00cr; you have 23493.00cr available.";
        // `CHARTER_NOT_IN_FORCE` of `port/coop.rs`.
        private const string CharterNotInForce = "Your charter of the Salt Moth (FPC-D-0403) is not in force.";
        private const string FromAboard = "A posture is an order to a ship in the world. Set the Salt Moth's from aboard her.";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] DossierShipPictures() => new[]
        {
            OnPage("coop-charter", TacSimDossierPage.Ship, "Press again to send: releases Ash to the arrivals of Ceres Freeport.", TwoHeld, room: "bridge", then: OneAct("release:#892")),
            OnPage("charter-desk", TacSimDossierPage.Ship, "Everybody aboard is put ashore", AtTheDesk, then: OneAct(TacSimShipRows.ReleaseId), at: CoopDesk),
            OnPage("charter-enough", TacSimDossierPage.Ship, "Press again to send: pays 90,000 cr", stage =>
            {
                AtTheDesk(stage);
                stage.Server.Frames["port.trade"]["balance_minor"] = JsonNode.FromLong(9_640_000);
                Puts(stage.Server.Frames["port.finance"]["coop"], @"{""can_buy_out"":true,""buy_out_blocked_text"":null,""buyout_gap_minor"":0,""buyout_gap_text"":""0.00cr"",""sales"":14,""margin_minor"":9640000,""shares_minor"":2410000}");
            }, then: OneAct(TacSimShipRows.BuyId), at: CoopDesk),
            // Ashore at the port, where the walk to the desk helps.
            OnPage("charter-walk", TacSimDossierPage.Ship, "Walk to the Registry & Co-op Desk", LeftTheShip),
            OnPage("charter-ended", TacSimDossierPage.Ship, "ENDED", stage =>
            {
                LeftTheShip(stage);
                Ship(stage, "Long Haul", "#500", "FPC-D-0777");
                Puts(stage.Server.Frames["port.finance"]["coop"], @"{""status"":""revoked"",""in_force"":false,""release_forfeits"":null,""can_buy_out"":false,""can_release"":false}");
            }),
            // A buyout that was paid back, while the charter is made anew: no list has the ship then.
            OnPage("charter-not-in-force", TacSimDossierPage.Ship, "NOT IN FORCE", stage =>
            {
                LeftTheShip(stage);
                Ship(stage, "Long Haul", "#500", "FPC-D-0777");
                string why = JsonNode.FromString(CharterNotInForce).ToJson();
                Puts(stage.Server.Frames["port.finance"]["coop"], $@"{{""in_force"":false,""buyout_gap_minor"":null,""release_forfeits"":null,""can_buy_out"":false,""buy_out_blocked_text"":{why},""can_release"":false,""release_blocked_text"":{why}}}");
            }),
            OnPage("sheet-ship", TacSimDossierPage.Ship, "YOUR SHIPS, BY NAME", SeveralShips, then: Named(TacSimShipPage.ChooserName)),
            OnPage("trade-posture", TacSimDossierPage.Ship, "a mind flies the ship on Guard.", stage =>
            {
                OneShip(stage);
                HullsOf(stage)["posture"] = JsonNode.FromString("guard");
            }, room: "bridge"),
            OnPage("trade-captives", TacSimDossierPage.Ship, "Press again to send: releases Birch, who stays aboard", stage =>
            {
                LeftTheShip(stage);
                Holds(stage);
            }, then: OneAct("release:#893")),
            OnPage("ship-none", TacSimDossierPage.Ship, TacSimShipRows.NoShip, HasNoShip),
            OnPage("ship-stopped", TacSimDossierPage.Ship, "stopped, at no port and on no passage", stage =>
            {
                stage.AtSea("port_fleet_stopped.json", "The Salt Moth is not at a berth.");
                OneShip(stage);
                stage.Server.Frames["port.trade"]["ship"]["hull_id"] = HullsOf(stage)["hull_id"];
                HullsOf(stage)["voyage"]["stopped_text"] = JsonNode.FromString("carrier hull disabled into an open-epoch derelict");
            }),
            OnPage("ship-berth-owed", TacSimDossierPage.Ship, "owed 15 cr", stage =>
            {
                LeftTheShip(stage);
                HullsOf(stage)["berth_arrears"] = JsonNode.Parse(@"{""debts"":[],""total_minor"":1500,""total_text"":""15.00cr""}");
                Puts(HullsOf(stage)["orders_plan"], @"{""state"":""held"",""hold"":{""step_id"":4,""reason"":""There is no 78 t of reaction mass for sale at Ceres Freeport."",""retry"":false},""unfinished_step_count"":3,""total_step_count"":3}");
            }),
            OnPage("sheet-space-fit", TacSimDossierPage.SpaceFit, TacSimSpaceFitRows.FromHelm, InAnEncounter, room: "underWay"),
            OnPage("space-fit-port", TacSimDossierPage.SpaceFit, TacSimSpaceFitRows.FromBay, stage =>
            {
                LeftTheShip(stage);
                SetBay(stage, WholeShipElsewhere());
            }),
            OnPage("space-fit-work", TacSimDossierPage.SpaceFit, "The ship bay works on the Salt Moth.", stage =>
            {
                LeftTheShip(stage);
                SetBay(stage, ShipUnderWork());
                var ship = stage.Server.Frames["port.industry"]["bay"]["rows"][0];
                // As `damage_line` of the server writes it.
                ship["structure_damage"] = JsonNode.FromString("Damage: hull 480/600.");
            }),
            OnPage("space-fit-untold", TacSimDossierPage.SpaceFit, TacSimSpaceFitRows.NotTold, stage =>
            {
                LeftTheShip(stage);
                // The first row of the bay is a rig, and not the ship that was asked for.
                SetBay(stage, RigOfTheWorkshop());
            }),
        };

        /// <summary>Puts each of these fields into an object, and a null as a null: a delta of the protocol would take the field away.</summary>
        internal static void Puts(JsonNode into, string fields)
        {
            foreach (var field in JsonNode.Parse(fields).AsObject()) into[field.Key] = field.Value;
        }

        /// <param name="room">A room of the parts, or null for the Exchange Hall.</param>
        /// <param name="at">A room of Ceres Freeport that the player walks into, or null.</param>
        private static ScreenPicture OnPage(string id, TacSimDossierPage page, string words, Action<ScreenStage> before, string room = null, Action<ScreenStage> then = null, string at = null)
        {
            var picture = new ScreenPicture
            {
                Id = id, At = $"sheet {page}", Words = words,
                Before = before,
                Go = new[] { at == null ? null : stage => stage.StandIn("neighborhood.ceres_freeport", at), Named("Nav_Sheet"), Named(TacSimWindowFrame.TabName + page), then }.Where(go => go != null).ToArray(),
            };
            if (room != null) picture.Room = room;
            return picture;
        }

        /// <summary>
        /// The recorded worlds of the fleet, of the money and of the trade have a ship of their own each, at two ports. Here all of them have one: the Salt
        /// Moth, at Ceres Freeport, with nothing filed for its departure. Its plan stays as it was recorded.
        /// </summary>
        private static void OneShip(ScreenStage stage)
        {
            foreach (string feed in new[] { "port.fleet", "port.finance" })
                stage.Server.Frames[feed] = JsonNode.Parse(stage.Server.Frames[feed].ToJson().Replace("Passenger Moth", "Salt Moth").Replace("\"#449\"", $"\"{OwnHull}\"").Replace("\"#411\"", $"\"{OwnHull}\"")
                    .Replace("\"#412\"", $"\"{OwnHull}\"").Replace("Stickney Yards", "Ceres Freeport").Replace("stickney_port", "ceres_port").Replace("\"stickney\"", "\"ceres\""));
            var row = HullsOf(stage);
            (row["voyage"]["passage"], row["voyage"]["pending"]) = (JsonNode.Null, JsonNode.Null);
            stage.Server.Frames["port.fleet"]["commanded_hull_id"] = row["hull_id"];
            stage.Server.Frames["port.trade"]["ship"]["hull_id"] = row["hull_id"];
            stage.Server.Frames["port.trade"]["balance_minor"] = JsonNode.FromLong(2_349_300);
            var coop = stage.Server.Frames["port.finance"]["coop"];
            (coop["release_blocked_text"], coop["buy_out_blocked_text"]) = (JsonNode.FromString(ReleaseWhere), JsonNode.FromString(BuyoutWhere));
            // The berth is rented from the Registry there (`berth_billed`).
            stage.Server.Frames["port.finance"]["obligations"]["rows"][0]["counterparty"]["name"] = JsonNode.FromString("Freeport Registry");
        }

        /// <summary>The player has left the ship and stands in its port, where the ship takes no order on its posture.</summary>
        private static void LeftTheShip(ScreenStage stage)
        {
            OneShip(stage);
            Puts(HullsOf(stage), $@"{{""aboard"":false,""may_set_posture"":false,""set_posture_blocked_text"":{JsonNode.FromString(FromAboard).ToJson()}}}");
        }

        /// <summary>Two of the recorded captives on the ship that the player stands in. One of them is made an injured one.</summary>
        private static void TwoHeld(ScreenStage stage)
        {
            Holds(stage);
            OneShip(stage);
            var held = stage.Server.Frames["port.fleet"]["captives"];
            var rows = JsonNode.NewArray();
            foreach (var row in held["rows"].AsArray().Where(row => row.Str("carrier_id") == OwnHull)) rows.Add(row);
            (held["rows"], held["total"]) = (rows, JsonNode.FromLong(2));
            Puts(rows[1], $@"{{""condition"":""injured"",""since_ic"":{stage.Server.Frames["port.fleet"].Long("now_ic") - 3L * 86_400L}}}");
        }

        private static void Holds(ScreenStage stage)
        {
            stage.Take("port.fleet", "port_fleet_captives.json", "captives");
            stage.Server.Frames["port.fleet"] = JsonNode.Parse(stage.Server.Frames["port.fleet"].ToJson().Replace("Passenger Moth", "Salt Moth").Replace("\"#411\"", $"\"{OwnHull}\""));
        }

        /// <summary>At the desk of the Co-op, where a charter is handed back.</summary>
        private static void AtTheDesk(ScreenStage stage)
        {
            LeftTheShip(stage);
            var coop = stage.Server.Frames["port.finance"]["coop"];
            Puts(coop, @"{""can_release"":true,""release_blocked_text"":null,""sales"":4,""margin_minor"":800000,""shares_minor"":200000}");
            coop["buy_out_blocked_text"] = JsonNode.FromString(BuyoutFunds);
        }

        /// <summary>A ship of the player in place of the recorded one, which is their own and no charter.</summary>
        private static void Ship(ScreenStage stage, string name, string id, string mark)
        {
            Puts(HullsOf(stage), $@"{{""hull_id"":""{id}"",""hull_name"":""{name}"",""mark"":""{mark}"",""standing"":""title""}}");
            if (HullsOf(stage)["set_posture_blocked_text"].AsString() is { } why) HullsOf(stage)["set_posture_blocked_text"] = JsonNode.FromString(why.Replace("Salt Moth", name));
            stage.Server.Frames["port.fleet"]["commanded_hull_id"] = JsonNode.FromString(id);
            Puts(stage.Server.Frames["port.trade"]["ship"], $@"{{""hull_id"":""{id}"",""hull_name"":""{name}""}}");
        }

        /// <summary>Made: three ships of their own. The player commands the second by name, and the third is under way.</summary>
        private static void SeveralShips(ScreenStage stage)
        {
            LeftTheShip(stage);
            stage.Server.Frames["port.finance"]["coop"] = JsonNode.Null;
            var list = stage.Server.Frames["port.fleet"]["hulls"];
            JsonNode Another(string name, string id, string mark, string more)
            {
                var row = list["rows"][0].Clone();
                Puts(row, $@"{{""hull_id"":""{id}"",""hull_name"":""{name}"",""mark"":""{mark}"",""is_commanded"":false,""is_active"":false,""posture"":null,""may_set_posture"":false,""orders_plan"":null}}");
                Puts(row, more);
                return row;
            }
            list["rows"].Add(Another("Red Moth", "#897", "FPC-D-0511", "{}"));
            list["rows"].Add(Another("Long Haul", "#500", "FPC-D-0777", @"{""berth_state"":""under_way"",""port"":null,""port_name"":null}"));
            list["rows"][2]["voyage"]["passage"] = JsonNode.Parse($@"{{""status"":""under_way"",""to_port_name"":""Stickney Yards"",""arrival_ic"":{stage.Server.Frames["port.fleet"].Long("now_ic") + 518_400}}}");
            Ship(stage, "Quiet Margin", OwnHull, "FPC-D-0403");
            list["total"] = JsonNode.FromLong(3);
        }

        private static void HasNoShip(ScreenStage stage)
        {
            var fleet = stage.Server.Frames["port.fleet"];
            fleet["hulls"] = JsonNode.Parse(@"{""record_unreadable"":false,""rows"":[],""total"":0,""truncated"":false}");
            (fleet["commanded_hull_id"], fleet["active_hull_id"], fleet["no_ship_text"]) = (JsonNode.Null, JsonNode.Null, JsonNode.FromString(TacSimShipRows.NoShip));
            stage.Server.Frames["port.finance"]["coop"] = JsonNode.Null;
            stage.Server.Frames["port.trade"]["ship"] = JsonNode.Null;
        }

        /// <summary>The recorded encounter with a customs picket, which is locked. Damage control works on one of the two faults, and the other one waits for its turn.</summary>
        private static void InAnEncounter(ScreenStage stage)
        {
            Coasting(stage);
            OneShip(stage);
            HullsOf(stage)["berth_state"] = JsonNode.FromString("under_way");
            var cockpit = ScreenStage.Fixture("space/space_cockpit.json");
            cockpit["patches"] = JsonNode.Parse(@"[{""subsystem"":""drive"",""remaining_ms"":18000},{""subsystem"":""radiator"",""remaining_ms"":30000}]");
            stage.Server.Frames["space.cockpit"] = cockpit;
        }
    }
}
#endif
