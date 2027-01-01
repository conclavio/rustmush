#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of the helm of a ship under way, of one that is cleared or held, and of one that stopped.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] HelmVoyagePictures() => new[]
        {
            Approach("space-approach-site", "Ahuna Flank"),
            Approach("space-approach-port", "Stickney Yards"),
            AtTheHelm("helm-voyage", "Coast, brakes in 7 h 21 min", stage => Coasting(stage)),
            AtTheHelm("helm-voyage-legs", "Leg 1 to Kirkwood: passed · Leg 2 to Stickney Yards: arrives in 4 h 00 min", stage =>
            {
                AwayFromCeres(stage, 559_900, 0);
                TwoLegs(stage);
            }),
            AtTheHelm("helm-voyage-last", "40.4 km/s", stage =>
            {
                Coasting(stage, permille: 980, left: 2_010, mps: 40_400, thrust: 1_000);
            }),
            AtTheHelm("helm-voyage-due", "due now", stage => Coasting(stage, permille: 1_000, left: 0, mps: 0, thrust: 1_000)),
            // The clock of the game stands, so the server has the days and no real time.
            AtTheHelm("helm-voyage-no-hour", TacSimHelmWords.UnknownHour, stage =>
            {
                Coasting(stage);
                stage.Server.Frames["port.trade"]["ship"]["voyage"].MergeObjectDelta(JsonNode.Parse(@"{""eta_real_seconds"":null,""eta_ic_days"":""7.7""}"));
            }),
            AtTheHelm("helm-voyage-untold", TacSimHelmWords.UnknownTime, stage =>
            {
                AwayFromCeres(stage, 0, 0);
                stage.Server.Frames["port.trade"]["ship"]["voyage"] = JsonNode.Parse(@"{""status"":""under_way""}");
                HullsOf(stage)["voyage"] = JsonNode.Parse(@"{""departed"":null,""legs"":[],""stopped_text"":null,""passage"":null,""pending"":null}");
            }),
            AtTheHelm("helm-voyage-tow", "On the line: Drifter", stage => Coasting(stage, more: @",""tow"":{""hull_id"":""#812"",""name"":""Drifter"",""contact_id"":null},""clamp"":{""hull_id"":""#812"",""name"":""Drifter"",""contact_id"":null}", orders: LetGo)),
            // The first frame has no wreck, so the minute of the collar is counted from the second one. Its button waits for the second press.
            AtTheHelm("helm-voyage-collar", "Press again to send: lets the tow go", stage => Coasting(stage), stage =>
            {
                stage.Push("space.cockpit", Cockpit("passage", 559_900, 0, @",""tow"":null,""clamp"":{""hull_id"":""#812"",""name"":""Drifter"",""contact_id"":null}", @",{""order"":""+helm/tow"",""can_give"":true}" + LetGo));
            }, stage =>
            {
                stage.Hud.FollowHelm();
                ScreenStage.AMoment();
                stage.PressAct(TacSimHelmTow.LetGoId);
            }),
            new ScreenPicture { Id = "helm-cleared", Room = "bridge", At = "ShipHelmSeated", Words = TacSimHelmVoyage.LetsGo, Before = stage => AwaitsDeparture(stage, isHeld: false), Go = Ways(Press("Take helm")) },
            new ScreenPicture { Id = "helm-held", Room = "bridge", At = "ShipHelmSeated", Words = TacSimHelmVoyage.Stays, Before = stage => AwaitsDeparture(stage, isHeld: true), Go = Ways(Press("Take helm")) },
            AtTheHelm("helm-wreck", "Leg 1 to Kirkwood: passed · Leg 2 to Stickney Yards: not reached", stage =>
            {
                stage.AtSea("port_fleet_stopped.json", "The Salt Moth is not at a berth.");
                // The room is in the ship of the player, and the sample is of another one.
                HullsOf(stage)["hull_id"] = stage.Server.Frames["port.trade"]["ship"]["hull_id"] = JsonNode.FromString("#200");
                stage.Server.Frames["space.cockpit"] = Cockpit("adrift", 0, 0, orders: string.Empty);
                stage.Server.Frames["space.cockpit"]["hull_pct"] = JsonNode.FromLong(0);
            }),
        };

        private const string LetGo = @",{""order"":""+helm/tow release"",""can_give"":true}";

        /// <summary>What the server tells of a ship in this mode, without an encounter.</summary>
        internal static JsonNode Cockpit(string mode, long mps, int thrust, string more = @",""tow"":null,""clamp"":null", string orders = @",{""order"":""+helm/decouple"",""can_give"":true},{""order"":""+helm/dock"",""can_give"":true}") => JsonNode.Parse($@"{{""callsign"":""Salt Moth"",""mode"":""{mode}"",
            ""bridge"":{{""seat"":""command"",""assigned"":false,""guidance"":null,""can_intercept"":false,""intercept_blocked_text"":null,""can_match"":false,""match_blocked_text"":null,""autopilot"":null}},
            ""speed_mps"":{mps},""thrust_permille"":{thrust},""hull_pct"":100,""disabled"":false,""heat_permille"":0,""emcon"":""STANDARD"",""decoys_remaining"":4,""crits"":[],""damaged_subsystems"":[],""patches"":[],""contacts"":[],""bodies"":[],
            ""bubble_active"":false,""picket"":null,""fire"":null,""order_refusals"":[],""orders"":[{{""order"":""+helm/station"",""can_give"":true}},{{""order"":""+helm/emcon"",""can_give"":true}}{orders}]{more}}}");

        /// <summary>The ship has left Ceres for Stickney, with the plan of `sailing_plan.json` in its hold.</summary>
        private static void AwayFromCeres(ScreenStage stage, long mps, int thrust, string more = @",""tow"":null,""clamp"":null", string orders = "")
        {
            stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth.");
            foreach (string end in new[] { "origin", "from_port_name" }) stage.Server.Frames["port.trade"]["ship"]["voyage"][end] = JsonNode.FromString("Ceres Freeport");
            stage.Server.Frames["port.trade"]["ship"]["voyage"]["destination"] = JsonNode.FromString("Stickney Yards");
            stage.Server.Frames["space.cockpit"] = Cockpit("passage", mps, thrust, more, @",{""order"":""+helm/decouple"",""can_give"":true},{""order"":""+helm/dock"",""can_give"":true}" + orders);
        }

        /// <summary>One leg with a long coast, as `passage.json` has it, so far in and with so many seconds left.</summary>
        internal static void Coasting(ScreenStage stage, int permille = 40, long left = 7L * 3_600L + 41L * 60L + 30L, long mps = 559_900, int thrust = 0, string more = @",""tow"":null,""clamp"":null", string orders = "")
        {
            AwayFromCeres(stage, mps, thrust, more, orders);
            stage.Server.Frames["port.trade"]["ship"]["voyage"].MergeObjectDelta(JsonNode.Parse($@"{{""leg"":1,""legs"":1,""progress_permille"":{permille},""eta_real_seconds"":{left},
                ""phases"":[{{""kind"":""burn"",""until_ic_secs"":27360}},{{""kind"":""coast"",""until_ic_secs"":663840}},{{""kind"":""brake"",""until_ic_secs"":691200}}]}}"));
        }

        /// <summary>The ship lies at Ceres and is cleared for Stickney, and the server lets it go or holds it.</summary>
        private static void AwaitsDeparture(ScreenStage stage, bool isHeld)
        {
            Aboard(stage);
            string held = isHeld ? "true" : "false";
            stage.Server.Frames["port.trade"]["ship"]["voyage"] = JsonNode.Parse($@"{{""status"":""departing"",""is_held"":{held},""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""leg"":1,""legs"":1}}");
            var row = HullsOf(stage);
            row["hull_id"] = stage.Server.Frames["port.trade"]["ship"]["hull_id"] = JsonNode.FromString("#200");
            row["hull_name"] = JsonNode.FromString("Salt Moth");
            var pending = row["voyage"]["pending"];
            pending["to"] = JsonNode.Parse(@"{""port"":""stickney_port"",""port_name"":""Stickney Yards"",""venue"":""stickney""}");
            pending["held_text"] = isHeld ? JsonNode.FromString("The Salt Moth's clearance for Stickney Yards is held: the passage cannot begin yet. Staff have been told.") : JsonNode.Null;
            pending["plan"].MergeObjectDelta(JsonNode.Parse(@"{""total_ic_secs"":691200,""coast_ic_secs"":636480}"));
            stage.Server.Frames["space.cockpit"] = Cockpit("docked", 0, 0, orders: string.Empty);
        }

        /// <summary>The view from outside the ship, at the end of its passage from Ceres.</summary>
        private static ScreenPicture Approach(string id, string port) => new ScreenPicture
        {
            Id = id, Room = "underWay", At = "ShipHelmSeated", Words = $"to {port}", Go = Ways(Press("Take helm")),
            Before = stage =>
            {
                OnTheFirstLeg(stage);
                var voyage = stage.Server.Frames["port.trade"]["ship"]["voyage"];
                voyage["destination"] = JsonNode.FromString(port);
                voyage["leg"] = voyage["legs"] = JsonNode.FromLong(1);
                voyage["progress_permille"] = JsonNode.FromLong(950);
                // So long that it comes no nearer while the picture is taken.
                voyage["eta_real_seconds"] = JsonNode.FromLong(3600);
            },
        };
    }
}
#endif
