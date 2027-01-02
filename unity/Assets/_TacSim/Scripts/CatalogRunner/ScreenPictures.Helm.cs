#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of the frame around the helm.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] HelmPictures() => new[]
        {
            new ScreenPicture { Id = "space-bridge", Room = "underWay", Before = InSpace, At = "ShipHelmSeated", Words = "TAC STATUS", Go = Ways(Press("Take helm")) },
            new ScreenPicture { Id = "space-waiting", Room = "underWay", Before = WaitsInSpace, At = "ShipHelmSeated", Words = "GO ON", Go = Ways(Press("Take helm")) },
            new ScreenPicture
            {
                Id = "space-docking", Room = "underWay", Before = InSpace, At = "docking", Words = "6-DOF BOW COLLAR ALIGNMENT",
                Go = Ways(Press("Take helm"), stage => stage.Push("space.docking", ScreenStage.Fixture("space/space_docking.json"))),
            },
            AtTheHelm("helm-ops", "Around the ship", stage => UnderWayAtTheHelm(stage), OpensOps),
            AtTheHelm("helm-ops-berth", "Reset the view", AtABerth, OpensOps),
            AtTheHelm("helm-ops-decouple", "Press again to send: takes her off her passage", stage => UnderWayAtTheHelm(stage), stage => stage.Hud.Ops.PressDecouple()),
            AtTheHelm("helm-ops-drift", "She would drift.", stage => UnderWayAtTheHelm(stage), stage => stage.Hud.Ops.PressDecouple(), stage => stage.Hud.Ops.PressDecouple(), OffersToDrift),
            At("question", AtTheHelm("helm-beside-panel", "Without an answer the game decides.", stage => UnderWayAtTheHelm(stage), AtAskingTime, stage => stage.Ask("confirm", Ended, 1, 8.6), PressAnswer)),
            AtTheHelm("helm-log-open", "You take the command couch.", stage => UnderWayAtTheHelm(stage), ALongLog),
            AtTheHelm("helm-no-station", "No station", stage => UnderWayAtTheHelm(stage, Cockpit("passage", seat: null, orders: new[] { ("+helm/station", "Only the ship's captain or command station may assign bridge stations.") }))),
            AtTheHelm("helm-damaged", "Damaged: radiator, drive", stage => UnderWayAtTheHelm(stage, Cockpit("passage", hull: 62, more: @",""damaged_subsystems"":[""radiator"",""drive""]"))),
        };

        private static void InSpace(ScreenStage stage)
        {
            foreach (string name in new[] { "cockpit", "holotank" }) stage.Server.Frames[$"space.{name}"] = ScreenStage.Fixture($"space/space_{name}.json");
        }

        /// <summary>The voyage waits beside a ship that is out of the fight.</summary>
        private static void WaitsInSpace(ScreenStage stage)
        {
            var holotank = ScreenStage.Fixture("space/space_holotank.json");
            holotank["torpedoes"] = JsonNode.NewArray();
            foreach (var contact in holotank["contacts"].AsArray().Where(contact => !contact.Bool("you", false)))
            {
                contact["id"] = JsonNode.FromString("raider.14.1");
                contact["kind"] = JsonNode.FromString("derelict");
                contact["label"] = JsonNode.FromString("Belt Raider");
                contact["locked"] = JsonNode.FromBool(false);
            }
            stage.Server.Frames["space.holotank"] = holotank;
            stage.Server.Frames["space.cockpit"] = ScreenStage.Fixture("space/space_cockpit_waiting.json");
        }

        // ---- The quiet helm ------------------------------------------------------------------------------------------

        /// <summary>The player takes the seat of a ship that nobody hunts.</summary>
        private static ScreenPicture AtTheHelm(string id, string words, Action<ScreenStage> before, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, Room = "underWay", At = "ShipHelmSeated", Words = words, Before = before, Go = Ways(Press("Take helm")).Concat(then).ToArray(),
        };

        private static ScreenPicture At(string place, ScreenPicture picture)
        {
            picture.At = place;
            return picture;
        }

        private static void OpensOps(ScreenStage stage) => stage.Press(TacSimHelmBar.LastWord);

        private static readonly (string Order, string Why)[] OnAPassage = { ("+helm/station", null), ("+helm/emcon", null), ("+helm/decouple", null), ("+helm/dock", null) };
        private static readonly (string Order, string Why)[] InABerth = { ("+helm/station", null), ("+helm/emcon", null) };

        /// <summary>A frame of `space.cockpit` outside an encounter, for somebody at the helm.</summary>
        /// <param name="seat">Null for somebody without a station.</param>
        /// <param name="orders">With the reason of the server for each that is off. Null for all that somebody in command has.</param>
        private static JsonNode Cockpit(string mode, string seat = "command", int hull = 91, (string Order, string Why)[] orders = null, string more = "")
        {
            orders ??= mode == "passage" ? OnAPassage : InABerth;
            var whys = orders.Select(one => one.Why).Where(why => why != null).Distinct().ToList();
            string rows = string.Join(",", orders.Select(one => one.Why == null ? $@"{{""order"":""{one.Order}"",""can_give"":true}}" : $@"{{""order"":""{one.Order}"",""can_give"":false,""refusal"":{whys.IndexOf(one.Why)}}}"));
            return JsonNode.Parse($@"{{""mode"":""{mode}"",""bridge"":{(seat == null ? "null" : $@"{{""seat"":""{seat}"",""assigned"":true}}")},""hull_pct"":{hull},""heat_permille"":0,""emcon"":""standard"",""decoys_remaining"":4,
                ""speed_mps"":{(mode == "passage" ? 131500 : 0)},""contacts"":[],""bodies"":[],""orders"":[{rows}],""order_refusals"":[{string.Join(",", whys.Select(why => $"\"{why}\""))}]{more}}}");
        }

        /// <summary>A passage of two legs on its first one, which ends in four hours.</summary>
        private static void UnderWayAtTheHelm(ScreenStage stage, JsonNode cockpit = null)
        {
            OnTheFirstLeg(stage);
            Stows(stage);
            var voyage = stage.Server.Frames["port.trade"]["ship"]["voyage"];
            voyage["eta_real_seconds"] = JsonNode.FromLong(4 * 3600 + 20);
            stage.Server.Frames["space.cockpit"] = cockpit ?? Cockpit("passage");
        }

        private static void AtABerth(ScreenStage stage)
        {
            var ship = ScreenStage.Fixture("voyage_strip.json")["cases"].AsArray().Find(one => one.Str("name") == "at the berth")["ship"].Clone();
            ship["hull_id"] = JsonNode.FromString("#200");
            stage.Server.Frames["port.trade"]["ship"].MergeObjectDelta(ship);
            Stows(stage);
            WithoutAPlan(stage);
            stage.Server.Frames["space.cockpit"] = Cockpit("docked");
        }

        /// <summary>The recorded ships of the strip have no hold, and the line at the upper right has its figures from there.</summary>
        private static void Stows(ScreenStage stage) => stage.Server.Frames["port.trade"]["ship"]["stowage"] =
            JsonNode.Parse(@"{""cargo_kg"":76000,""cargo_limit_kg"":100000,""stores_days"":119,""stores_limit_days"":120,""tank_kg"":74000,""tank_limit_kg"":80000}");

        /// <summary>What the server answers to `+helm/decouple` from a ship without the fuel to stop anywhere (`helm_decouple`).</summary>
        private static void OffersToDrift(ScreenStage stage) => stage.Tell("sys", JsonNode.Parse(
            @"[{""text"":""She cannot stop at any port from here: she needs 41 t of fuel and has 12 t. She would drift. To decouple all the same, type: ""},{""text"":""+helm/decouple go"",""tag"":""offer""}]"));

        private static void ALongLog(ScreenStage stage)
        {
            for (int i = 1; i <= 14; i++) stage.Tell("sys", JsonNode.Parse($@"[{{""text"":""Watch {i}: the drive is off, and nothing is on the plot."",""tag"":""tacsim.space""}}]"));
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""You take the command couch."",""tag"":""tacsim.space""}]"));
            stage.PressNamed("LogSize");
        }
    }
}
#endif
