#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the helm on a pad and at a berth.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] HelmBerthPictures() => new[]
        {
            OnThePadHelm("helm-pad", "hopper empty.", Mines(0), Rigs(@"{""slot"":1,""state"":""bay""}"), RigRow(1, null, 95, 0)),
            OnThePadHelm("helm-pad-works", "cycle 2 of 4", Mines(2), Rigs(@"{""slot"":1,""state"":""out""},{""slot"":2,""state"":""bay""}"), RigRow(2, null, 71, 0), stage =>
                stage.Push("tv.status", RecordedPortServer.RigProgressStatus(1, "out", @"{""kind"":""mine"",""started_ic"":291700,""due_ic"":294600,""k"":2,""cycles"":4,""ore"":""carbon ore""}", hull: 200))),
            OnThePadHelm("helm-pad-recover", "hopper 12 of 12 t.", Mines(3), Rigs(@"{""slot"":1,""state"":""out""}"), RigRow(1, "[130,126]", 71, 12_000)),
            OnThePadHelm("helm-pad-home", "needs 1 t.", Mines(3), Rigs(@"{""slot"":1,""state"":""bay""}"), RigRow(1, null, 71, 0), null, null, OneAct("helm:FlyHome")),
            OnThePadHelm("helm-pad-rig-out", "the locker holds 0.", null, Rigs(@"{""slot"":1,""state"":""out""},{""slot"":2,""state"":""bay""}"), RigRow(1, "[146,178]", null, 4_000), stage => stage.Hud.PickTripTo("ceres"),
                "Rig 1 is out on Ahuna Flank; the Salt Moth lifts only with every rig in her bay: +tv/1 recover brings it in.\nThe passage to Ceres Freeport needs 1 crew-day of stores; the locker holds 0. Nothing was burned."),
            OnThePadHelm("helm-pad-no-rig", TacSimHelmDepart.NoDestination, Mines(0), Rigs(string.Empty), null),

            AtTheBerthHelm("helm-berth", "10 h 00 min (10.0 game days)", stage =>
            {
                Voyage(stage, "+10h", 80, 120);
                WithoutAPlan(stage);
            }, Picks("stickney", "+10h")),
            AtTheBerthHelm("helm-berth-armed", "Press again to send", stage => Voyage(stage, "+10h", 80, 120), Picks("stickney", "+10h"), stage =>
            {
                Draws(stage);
                OneAct(TacSimDepartureActs.UndockId)(stage);
                Draws(stage);
            }),
            AtTheBerthHelm("helm-berth-short", "With the fuel aboard", stage =>
            {
                Voyage(stage, null, 19, 2, "The plan for Stickney Yards burns 36 t of reaction mass and keeps 1 t for maneuvers; the tank holds 19 t. Buy 18 t of reaction mass. Nothing was burned.\nThe passage to Stickney Yards needs 4 crew-days of stores; the locker holds 2. Nothing was burned.",
                    row =>
                    {
                        row["duty_estimate_text"] = JsonNode.FromString("120.00cr");
                        foreach (var arrival in row["arrivals"].AsArray()) arrival["fits"] = JsonNode.FromBool(arrival.Str("arrive") == "+6h");
                    });
                WithoutAPlan(stage);
            }, OneOffer, Picks("stickney", null)),
            AtTheBerthHelm("helm-berth-none", TacSimHelmDepart.NoDestination, stage =>
            {
                Voyage(stage, null, 80, 120);
                WithoutAPlan(stage);
            }),
            // The departure of the plan alone: its own hour of arrival, and a button that is off.
            AtTheBerthHelm("helm-berth-plan", TacSimHelmDepart.OpenPlan, stage =>
            {
                Voyage(stage, "+10h", 80, 120);
                Hulls(stage, Commanded(Plan("running", 4, 4, Filed(1, "depart for Stickney Yards now", Leaves("stickney", "now")), Filed(2, "sell metal concentrate, all", @"""kind"":""sell"",""good"":""metals"",""qty"":""all""", "stickney"))));
            }),
            AtTheBerthHelm("helm-berth-quest", "Depart for Stickney Yards", stage =>
            {
                Voyage(stage, null, 19, 0, "The plan for Stickney Yards burns 36 t of reaction mass and keeps 1 t for maneuvers; the tank holds 19 t. Buy 18 t of reaction mass. Nothing was burned.");
                MetalsOf(stage, 1);
            }, Picks("stickney", null)),
            AtTheBerthHelm("helm-berth-sail", TacSimHelmDepart.NoDestination, stage =>
            {
                Voyage(stage, null, 80, 120);
                MetalsOf(stage, 1);
            }),
            AtTheBerthHelm("helm-arrived", "76 t of ", stage =>
            {
                Voyage(stage, null, 71, 112);
                MetalsOf(stage, 1, atStickney: true);
            }, ComesIn),
        };

        // ---- The ship -----------------------------------------------------------------------------------------------

        /// <summary>What the bridge says of a ship that lies still.</summary>
        private static void QuietBridge(ScreenStage stage) => stage.Server.Frames["space.cockpit"] = JsonNode.Parse(
            @"{""mode"":""docked"",""callsign"":""Salt Moth"",""bridge"":{""assigned"":true,""seat"":""command"",""guidance"":""manual""},""hull_pct"":100,""heat_permille"":0,""emcon"":""standard"",""decoys_remaining"":4,""bubble_active"":false}");

        /// <summary>The panel takes up what has come since. In the engine each frame does it.</summary>
        private static void Draws(ScreenStage stage) => stage.Hud.FollowHelm();

        private static ScreenPicture AtTheBerthHelm(string id, string words, Action<ScreenStage> before, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, Room = "bridge", At = "ShipHelmSeated", Words = words, Go = Ways(new[] { Press("Take helm") }.Concat(then).ToArray()),
            Before = stage =>
            {
                QuietBridge(stage);
                stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame();
                before(stage);
            },
        };

        private static Action<ScreenStage> Picks(string port, string arrive) => stage =>
        {
            stage.Hud.PickTripTo(port);
            stage.Game.TradeState.Passages.Arrive = arrive;
            Draws(stage);
        };

        private static ScreenPicture OnThePadHelm(string id, string words, JsonNode quest, string rigs, string row, Action<ScreenStage> then = null, string blocked = null, params Action<ScreenStage>[] more) => new ScreenPicture
        {
            Id = id, Room = "bridge", At = "ShipHelmSeated", Words = words,
            Before = stage =>
            {
                OnThePad(stage);
                QuietBridge(stage);
                var passage = stage.Server.Frames[PortFeedStore.PassageFeed]["passage"];
                (passage["can_depart"], passage["depart_blocked_text"]) = (JsonNode.FromBool(blocked == null), blocked == null ? JsonNode.Null : JsonNode.FromString(blocked));
                WithoutAPlan(stage);
                // What stops the ship has the locker empty, so the figures have to say that too.
                if (blocked != null)
                {
                    Tank(stage, 22, 0);
                    (passage["stores_crew_days"], passage["stores_short_crew_days"]) = (JsonNode.FromLong(0), passage["stores_needed_crew_days"].Clone());
                }
                stage.Server.Frames["tacsim.quests"] = quest == null ? QuestFrames.Frame() : QuestFrames.Frame(new[] { quest }, null, QuestFrames.TourUpTo(3), "#201");
            },
            Go = Ways(stage =>
            {
                var bridge = stage.Parts["rooms"]["bridge"].Clone();
                bridge["ambient"]["tacsim"].MergeObjectDelta(JsonNode.Parse($@"{{""unit"":""tacsim.unit.dray_p"",""class"":""Dray-P"",""room"":""bridge"",""port"":""ahuna_port"",""settled_pad"":true,""rigs"":{rigs}}}"));
                stage.Tell("room", bridge);
            }, stage =>
            {
                stage.Press("Take helm");
                if (row != null) stage.Hud.QuestJournal.ObserveSiteRigs(JsonNode.Parse($@"{{""site"":{{""rigs"":[{row}]}}}}"), 0);
                then?.Invoke(stage);
                Draws(stage);
            }).Concat(more).ToArray(),
        };

        private static string Rigs(string rigs) => $"[{rigs}]";
        private static string RigRow(int slot, string cell, int? charge, int hopperKg) =>
            $@"{{""slot"":{slot},""cell"":{cell ?? "null"},""charge_pct"":{charge?.ToString() ?? "null"},""hopper_kg"":{hopperKg},""hopper_capacity_kg"":12000,""doing"":null,""run"":null,""plan"":null,""queued"":null}}";

        // ---- The quest and the arrival --------------------------------------------------------------------------------

        private static JsonNode Mines(int recorded) => QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, recorded);

        /// <summary>The first delivery of the tour, with its load aboard.</summary>
        private static void MetalsOf(ScreenStage stage, int recorded, bool atStickney = false)
        {
            Hold(stage, 100, FullHoldFeed.Held("metals", 76, 0));
            WithoutAPlan(stage);
            stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Metals, recorded) }, null, QuestFrames.TourUpTo(6), "#201");
            if (!atStickney) return;
            stage.Server.Frames["port.trade"]["aboard_docked_port"] = JsonNode.FromString("Stickney Yards");
            stage.Server.Frames["port.trade"]["ship"].MergeObjectDelta(JsonNode.Parse(@"{""port"":""stickney_port"",""port_name"":""Stickney Yards""}"));
            stage.Parts["rooms"]["bridge"]["ambient"]["tacsim"]["port"] = JsonNode.FromString("stickney_port");
        }

        /// <summary>The ship was under way until now, and the player sat at the controls.</summary>
        private static void ComesIn(ScreenStage stage)
        {
            var told = stage.Server.Frames["port.trade"].Clone();
            told["aboard_docked_port"] = JsonNode.Null;
            told["ship"].MergeObjectDelta(JsonNode.Parse(@"{""docked"":false,""berth_state"":""under_way"",""port"":null,""port_name"":null,""voyage"":{""status"":""under_way"",""destination"":""Stickney Yards"",""eta_real_seconds"":5}}"));
            var trade = stage.Game.TradeState;
            trade.ApplyPortTradeFeed(told);
            trade.StandAboard(trade.ShipHullId, docked: false, settledPad: false, port: null);
            trade.StandAboard(trade.ShipHullId, docked: true, settledPad: false, port: "stickney_port");
            trade.ApplyPortTradeFeed(stage.Server.Frames["port.trade"]);
            Draws(stage);
        }

        /// <summary>One offer stands in the log, which makes that higher.</summary>
        private static void OneOffer(ScreenStage stage)
        {
            OfferThem(stage);
            Draws(stage);
        }
    }
}
#endif
