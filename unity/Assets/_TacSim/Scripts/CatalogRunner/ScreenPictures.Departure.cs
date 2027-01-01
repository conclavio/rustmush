#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Part = TacSim.World.TacSimFlight.Part;

namespace TacSim.Tests
{
    /// <summary>The pictures of the page Departure of the tab Sailing plan: a departure in all its states, the flight, and the bar of a flight.</summary>
    internal static partial class ScreenPictures
    {
        private const string ByKirkwood = "kirkwood_depot";
        /// <summary>So many seconds of the game are one real second.</summary>
        private const long GameRate = 24L;

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] DeparturePictures() => new[]
        {
            // A passage that the ship can leave on, by the way of Kirkwood, with a duty.
            Departure("sailing-route", "stickney", stage => Voyage(stage, "+8h", 30, 60, more: row => row["duty_estimate_text"] = JsonNode.FromString("120.00cr")), "Ready to leave", stage =>
            {
                stage.Game.TradeState.PreferredVia = ByKirkwood;
                stage.Game.TradeState.Passages.Arrive = "+8h";
            }),
            new ScreenPicture
            {
                Id = "sailing-under-way", Room = "underWay", At = "trade Sailing", Words = "This trip takes 41 t of fuel and 8 crew-days of provisions.", Go = Ways(Press("Sailing plan")),
                Before = stage =>
                {
                    stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth.");
                    stage.Server.Frames["port.trade"]["ship"]["voyage"]["phases"] = stage.Server.Frames["port.fleet"]["hulls"]["rows"][0]["voyage"]["passage"]["phases"].Clone();
                    // The sample was taken at the pace of the game, which live is 24 times that of the clock.
                    stage.Server.Frames["port.trade"]["ship"]["voyage"]["eta_real_seconds"] = JsonNode.FromLong(280_690L / GameRate);
                    Orders(stage, HullsOf(stage));
                },
            },
            Sailing("sailing-stopped", TacSimSailingPage.Departure, stage => stage.AtSea("port_fleet_stopped.json", "The Salt Moth is not at a berth."), "The passage stopped: carrier hull disabled into an open-epoch derelict", null),
            Departure("sailing-no-pick", null, stage => Voyage(stage, null, 30, 60), TacSimDepartureView.PickOneToSee),
            Departure("sailing-to-list", "stickney", stage =>
            {
                Voyage(stage, null, 80, 60);
                OneMoreKind(stage);
            }, "LANDING SITES ON CERES", stage => stage.Hud.Departure.OpenPlaces()),
            // Both lines of the server, and provisions that lack too.
            Departure("sailing-arrivals-short", "stickney", stage => Voyage(stage, "+8h", 5, 4,
                $"To be at Stickney Yards by {HourAt(stage, 691_200)} takes 9 t and 1 t kept for maneuvers; the tank holds 5 t. Buy 5 t of reaction mass. Nothing was burned.\nThe passage to Stickney Yards needs 8 crew-days of stores; the locker holds 4. Nothing was burned."),
                "4 of 8 crew-days · 4 short", Arrives("+8h")),
            Departure("sailing-hour", "stickney", stage =>
            {
                Voyage(stage, null, 80, 60);
                WithoutAPlan(stage);
            }, TacSimArrivalsTable.TypeIt, AnHour(null)),
            // The hour is typed when the arrivals are there, in a step of its own.
            new ScreenPicture
            {
                Id = "sailing-hour-too-soon", Room = "bridge", At = "trade Sailing", Words = TacSimDepartureActs.TypeAnother,
                Before = stage =>
                {
                    Voyage(stage, null, 30, 60);
                    WithoutAPlan(stage);
                },
                Go = Ways(Open("stickney"), stage =>
                {
                    TooSoon(stage);
                    AnHour(_ => TacSimOwnTime.Now + 7_200L)(stage);
                }),
            },
            new ScreenPicture
            {
                Id = "sailing-hour-armed", Room = "bridge", At = "trade Sailing", Words = "from now.",
                Before = stage =>
                {
                    Voyage(stage, "+10h", 30, 60, more: row =>
                    {
                        row["total_ic_secs"] = JsonNode.FromLong(GameRate * (14L * 3_600L + 31L * 60L));
                        row["duty_estimate_text"] = JsonNode.FromString("120.00cr");
                        row["asked"] = JsonNode.Parse(@"{""arrive_ic"":1,""fuel_t"":null,""is_met"":true}");
                    });
                    WithoutAPlan(stage);
                },
                Go = Ways(Open("stickney"), AnHour(_ => TacSimOwnTime.Now + 14L * 3_600L + 31L * 60L), OneAct(TacSimDepartureActs.UndockId)),
            },
            Departure("sailing-site", "ahuna", stage =>
            {
                SailsA(stage, "dray_p");
                Hold(stage, 86);
                Site(stage, "ahuna", 5, 60, burn: 1, days: 1, needsFuel: 3, needsDays: 2, secs: 3_641, homeBurn: 1, homeDays: 1, laden: @"{""burn_t"":1,""cargo_t"":86,""crew_days"":1,""throttle_permille"":521}");
                stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, 0) });
            }, "One flight time: 3 min."),
            Departure("sailing-site-far", "rheasilvia", stage =>
            {
                Aboard(stage);
                SailsA(stage, "dray_p");
                Hold(stage, 86);
                Site(stage, "rheasilvia", 80, 120, burn: 68, days: 5, needsFuel: 109, needsDays: 14, secs: 480_000, homeBurn: 40, homeDays: 9, laden: @"{""burn_t"":46,""cargo_t"":86,""crew_days"":9,""throttle_permille"":521}", blocked: TooFar);
                var row = stage.Server.Frames[PortFeedStore.PassageFeed]["passage"];
                row["arrivals"] = JsonNode.Parse(@"[{""arrive"":null,""burn_t"":68,""coast_ic_secs"":9600,""crew_days"":5,""fits"":false,""stores_short_crew_days"":0,""tank_short_t"":29,""total_ic_secs"":480000},
                    {""arrive"":""+8h"",""burn_t"":52,""coast_ic_secs"":302000,""crew_days"":8,""fits"":false,""stores_short_crew_days"":0,""tank_short_t"":13,""total_ic_secs"":691200}]");
                row["throttle_that_fits"] = JsonNode.Parse(@"{""throttle_permille"":520,""burn_t"":38,""crew_days"":9,""total_ic_secs"":900000}");
                stage.Server.Frames["body.ground body"] = GroundOfVesta();
            }, "80 of 109 t · 29 t short"),
            new ScreenPicture { Id = "sailing-pad", Room = "bridge", At = "trade Sailing", Words = TacSimChartActs.NoMarket, Before = OnThePad, Go = Ways(StandOnThePad, Open(null)) },
            new ScreenPicture
            {
                Id = "sailing-ashore-armed", At = "trade Sailing", Words = "Press again to send: buys 5 t of reaction mass for 200 cr",
                Before = stage =>
                {
                    OwnChart(stage);
                    Voyage(stage, "+8h", 5, 60, Ashore, isAboard: false);
                },
                Go = Ways(Open("stickney"), Arrives("+8h"), OneAct(TacSimDepartureActs.SuppliesId)),
            },
            Departure("sailing-heavy", "stickney", stage => Voyage(stage, null, 80, 60, "The Salt Moth carries 190 t against a rated 181 t; lighten the hold before you undock. Nothing was burned.", row => row["payload_kg"] = JsonNode.FromLong(190_000)), "Open the hold"),
            new ScreenPicture
            {
                Id = "sailing-cleared", Room = "bridge", At = "trade Sailing", Words = "the passage cannot begin yet. Staff have been told.",
                Before = stage =>
                {
                    Aboard(stage);
                    stage.Server.Frames["port.trade"]["ship"]["voyage"] = JsonNode.Parse(@"{""status"":""departing"",""is_held"":true,""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""leg"":1,""legs"":1}");
                    var row = HullsOf(stage);
                    row["hull_id"] = stage.Server.Frames["port.trade"]["ship"]["hull_id"] = JsonNode.FromString("#200");
                    row["hull_name"] = JsonNode.FromString("Salt Moth");
                    row["voyage"] = JsonNode.Parse(@"{""departed"":null,""legs"":[],""stopped_text"":null,""passage"":{""status"":""departing"",""is_held"":true,""phases"":null,""summary"":""Cleared for Stickney Yards, held"",""to_port_name"":""Stickney Yards""},
                        ""pending"":{""held_text"":""The Salt Moth's clearance for Stickney Yards is held: the passage cannot begin yet. Staff have been told.""}}");
                },
                Go = Ways(Open(null)),
            },
            new ScreenPicture
            {
                Id = "sailing-legs", Room = "underWay", At = "trade Sailing", Words = "arrives in 4 h 00 min", Go = Ways(Press("Sailing plan")),
                Before = stage =>
                {
                    stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth.");
                    TwoLegs(stage);
                },
            },
            new ScreenPicture
            {
                Id = "sailing-free-flight", Room = "underWay", At = "trade Sailing", Words = TacSimDepartureView.NoDeparture, Go = Ways(Open(null)),
                Before = stage =>
                {
                    stage.AtSea("port_fleet_under_way.json", "The Salt Moth is under way; a passage is planned at a berth.");
                    stage.Server.Frames["port.trade"]["ship"]["berth_state"] = JsonNode.FromString("free_flight");
                },
            },
            new ScreenPicture
            {
                Id = "sailing-no-ship", At = "trade Sailing", Words = TacSimDepartureView.OpenDesk, Go = Ways(Open(null)),
                Before = stage =>
                {
                    stage.Server.Frames["port.trade"]["ship"] = JsonNode.Null;
                    stage.Server.Frames[PortFeedStore.PassageFeed]["destinations"] = JsonNode.NewArray();
                    stage.Server.Frames["port.fleet"]["hulls"]["rows"] = JsonNode.NewArray();
                },
            },
            new ScreenPicture { Id = "kit-flight", At = "StationWalk", Words = FlightTitle, Go = Ways(FlightBars) },
        };

        /// <summary>A page of the tab Sailing plan, which opens on the runs from here.</summary>
        private static ScreenPicture Sailing(string id, TacSimSailingPage page, Action<ScreenStage> before, string words, string top) => Trade(id, "Sailing", words, top, before, "TradeTab_Sailing", $"{TacSimSailingDesk.ViewsName}_{page}");

        /// <summary>The player stands on the bridge at Ceres, and opens the page with this place picked, or with none.</summary>
        private static ScreenPicture Departure(string id, string venue, Action<ScreenStage> before, string words, Action<ScreenStage> then = null) => new ScreenPicture
        {
            Id = id, Room = "bridge", At = "trade Sailing", Words = words, Before = before, Go = Ways(stage =>
            {
                Open(venue)(stage);
                then?.Invoke(stage);
            }),
        };

        private static Action<ScreenStage> Open(string venue) => stage => stage.Hud.OpenSailing(TacSimSailingPage.Departure, venue);
        private static Action<ScreenStage> Arrives(string arrive) => stage => stage.Hud.Departure.Arrivals.Pick(arrive);

        private static Action<ScreenStage> OneAct(string id) => stage =>
        {
            ScreenStage.AMoment();
            stage.PressAct(id);
        };

        /// <summary>Picks an hour of the own clock and types it: the one at this second, or nothing.</summary>
        private static Action<ScreenStage> AnHour(Func<ScreenStage, long> at) => stage =>
        {
            var arrivals = stage.Hud.Departure.Arrivals;
            arrivals.Pick(string.Empty);
            if (at != null) arrivals.Type(TacSimOwnTime.Clock(at(stage)).Substring(0, 5));
        };

        // ---- What the server says ---------------------------------------------------------------------------

        private static JsonNode HullsOf(ScreenStage stage) => stage.Server.Frames["port.fleet"]["hulls"]["rows"].AsArray().First(row => row.Bool("is_commanded"));

        /// <summary>The hour of the server so many seconds of the game from now, as its lines have it.</summary>
        private static string HourAt(ScreenStage stage, long icSecs) => $"{DateTimeOffset.FromUnixTimeSeconds(stage.Server.StartedUtc + icSecs / GameRate).UtcDateTime:HH:mm} UTC {((stage.Server.StartedUtc + icSecs / GameRate) / 86_400L > stage.Server.StartedUtc / 86_400L ? "tomorrow" : "today")}";

        /// <summary>The recorded arrivals at Stickney, for a tank and a locker with so much in them, and the passage of one of them.</summary>
        private static void Voyage(ScreenStage stage, string arrive, int tank, int stores, string blocked = null, Action<JsonNode> more = null, bool isAboard = true)
        {
            if (isAboard) Aboard(stage);
            Tank(stage, tank, stores);
            var frame = RecordedPortServer.Sample("port_passage_coast.json");
            frame["now_utc"] = JsonNode.FromLong(stage.Server.StartedUtc);
            var row = frame["passage"];
            long kept = row.Long("maneuver_t");
            foreach (var arrival in row["arrivals"].AsArray())
            {
                arrival["tank_short_t"] = JsonNode.FromLong(Math.Max(0, arrival.Long("burn_t") + kept - tank));
                arrival["stores_short_crew_days"] = JsonNode.FromLong(Math.Max(0, arrival.Int("crew_days") - stores));
            }
            var picked = row["arrivals"].AsArray().First(arrival => arrive == null ? arrival["arrive"].IsNull : arrival.Str("arrive") == arrive);
            foreach (string figure in new[] { "burn_t", "crew_days", "total_ic_secs", "coast_ic_secs", "tank_short_t", "stores_short_crew_days" }) row[figure] = picked[figure].Clone();
            (row["tank_t"], row["stores_crew_days"], row["tank_needed_t"], row["stores_needed_crew_days"]) = (JsonNode.FromLong(tank), JsonNode.FromLong(stores), JsonNode.FromLong(picked.Long("burn_t") + kept), picked["crew_days"].Clone());
            row["depart_blocked_text"] = blocked == null ? JsonNode.Null : JsonNode.FromString(blocked);
            row["can_depart"] = JsonNode.FromBool(blocked == null);
            more?.Invoke(row);
            stage.Server.Frames[PortFeedStore.PassageFeed] = frame;
        }

        /// <summary>The recorded ship has a departure on its plan, and behind one no hour of arrival can be added.</summary>
        private static void WithoutAPlan(ScreenStage stage) => Hulls(stage, Commanded());

        /// <summary>The server answers for an hour that the ship cannot keep: no figures, and the soonest one in words.</summary>
        private static void TooSoon(ScreenStage stage)
        {
            var row = stage.Server.Frames[PortFeedStore.PassageFeed]["passage"];
            foreach (string figure in new[] { "burn_t", "crew_days", "total_ic_secs", "coast_ic_secs", "tank_needed_t", "tank_short_t", "stores_needed_crew_days", "stores_short_crew_days", "can_depart" }) row[figure] = JsonNode.Null;
            row["plan_blocked_text"] = JsonNode.FromString($"The Salt Moth cannot be at Stickney Yards by {HourAt(stage, 86_400 * 2)}. The soonest is {HourAt(stage, 282_547)}, on 36 t.");
            row["asked"] = JsonNode.Parse(@"{""arrive_ic"":1,""fuel_t"":null,""is_met"":false}");
        }

        /// <summary>The flight to a landing site. The server says what is held back for the way home, and what that takes with a full hold.</summary>
        private static void Site(ScreenStage stage, string venue, int tank, int stores, int burn, int days, int needsFuel, int needsDays, long secs, int homeBurn, int homeDays, string laden, string blocked = null)
        {
            FullHoldFeed.StepAboard(stage.Server.Frames["port.trade"]);
            Tank(stage, tank, stores);
            Passage(stage, venue, tank, stores, burn, days, needsFuel, needsDays, secs, blocked, homeBurn, homeDays);
            var frame = stage.Server.Frames[PortFeedStore.PassageFeed];
            frame["now_utc"] = JsonNode.FromLong(stage.Server.StartedUtc);
            frame["passage"]["home_leg"]["laden"] = JsonNode.Parse(laden);
        }

        /// <summary>The longest kind of a place beside the figures of its flight, as a test port of this picture alone.</summary>
        private static void OneMoreKind(ScreenStage stage)
        {
            Fly(stage.Server.Frames["sky.chart"]["chart"], "Voltaire Anchorage", "voltaire", "phobos", 396_000, 49, 455_040, 55, "Bonded anchorage on Deimos, Mars");
            var places = stage.Server.Frames[PortFeedStore.PassageFeed]["destinations"];
            places.Add(JsonNode.Parse(@"{""venue"":""voltaire"",""port"":""voltaire_port"",""port_name"":""Voltaire Anchorage"",""is_site"":false,""via_options"":[],""about"":{""kind"":""Bonded anchorage on Deimos, Mars"",""about"":""A port of this picture alone."",""why"":""It has the longest kind.""}}"));
        }

        /// <summary>The ship has these orders for the port ahead.</summary>
        private static void Orders(ScreenStage stage, JsonNode hull)
        {
            var plan = RecordedPortServer.Sample("port_fleet_plan.json")["hulls"]["rows"].AsArray().First(row => row["orders_plan"].IsObject)["orders_plan"].Clone();
            plan["next_due"] = JsonNode.Parse(@"{""due_utc"":null,""state"":""waiting"",""step_id"":1,""text"":""order 1 on the docking."",""waits_for"":""docking""}");
            foreach (var step in plan["steps"]["rows"].AsArray()) step["forecast"] = JsonNode.Null;
            hull["orders_plan"] = plan;
        }

        /// <summary>The second of two legs, in its coast, with four hours left of eight.</summary>
        private static void TwoLegs(ScreenStage stage)
        {
            var hull = HullsOf(stage);
            long now = stage.Server.Frames["port.fleet"].Long("now_ic"), left = (4L * 3_600L + 30L) * GameRate;
            var phases = JsonNode.Parse(@"[{""kind"":""burn"",""until_ic_secs"":40000},{""kind"":""coast"",""until_ic_secs"":150000},{""kind"":""brake"",""until_ic_secs"":190000},
                {""kind"":""burn"",""until_ic_secs"":240000},{""kind"":""coast"",""until_ic_secs"":610000},{""kind"":""brake"",""until_ic_secs"":691200}]");
            var voyage = hull["voyage"];
            voyage["legs"] = JsonNode.Parse($@"[{{""due_ic"":null,""ic_secs"":190000,""is_done"":true,""to_name"":""Kirkwood""}},{{""due_ic"":{now + left},""ic_secs"":501200,""is_done"":false,""to_name"":""Stickney Yards""}}]");
            voyage["departed"].MergeObjectDelta(JsonNode.Parse(@"{""burn_t"":31,""crew_days"":8}"));
            voyage["passage"].MergeObjectDelta(JsonNode.Parse($@"{{""leg"":2,""legs"":2,""to_port_name"":""Stickney Yards"",""progress_permille"":500,""remaining_utc_secs"":{4 * 3_600 + 30}}}"));
            voyage["passage"]["phases"] = phases;
            stage.Server.Frames["port.trade"]["ship"]["voyage"].MergeObjectDelta(JsonNode.Parse($@"{{""destination"":""Stickney Yards"",""leg"":2,""legs"":2,""progress_permille"":500,""eta_real_seconds"":{4 * 3_600 + 30}}}"));
            stage.Server.Frames["port.trade"]["ship"]["voyage"]["phases"] = phases.Clone();
            Orders(stage, hull);
        }

        // ---- The bar of a flight ----------------------------------------------------------------------------

        private const string FlightTitle = "The bar of a flight";

        private static void FlightBars(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, FlightTitle);
            var font = TacSimFonts.Base;
            var two = new[] { (Part.Burn, 0f, 0.06f), (Part.Coast, 0.06f, 0.22f), (Part.Brake, 0.22f, 0.28f), (Part.Burn, 0.28f, 0.36f), (Part.Coast, 0.36f, 0.88f), (Part.Brake, 0.88f, 1f) };
            var flip = new[] { (Part.Burn, 0f, 0.5f), (Part.Brake, 0.5f, 1f) };
            var coast = new[] { (Part.Burn, 0f, 0.15f), (Part.Coast, 0.15f, 0.85f), (Part.Brake, 0.85f, 1f) };
            float y = 100f;
            void Row(string says, IReadOnlyList<(Part, float, float)> parts, IReadOnlyList<float> legs, float? progress)
            {
                var caption = TacSimBarParts.Word(board, font, says.ToUpperInvariant(), 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextOff);
                TacSimFonts.Wear(caption, TacSimFace.Label);
                TacSimKitWords.Stand(caption.rectTransform, 32f, y, 900f, 14f);
                float x = 32f;
                // As wide as on the page of the flight, and as in the tracker.
                foreach (float wide in new[] { 612f, 300f })
                {
                    var bar = new TacSimKitFlightBar(board, font);
                    bar.Show(parts, legs, progress, wide);
                    TacSimKitChoices.Place(bar.Root, x, y + 30f, wide, bar.Root.sizeDelta.y);
                    x += wide + 60f;
                }
                y += 92f;
            }
            Row("Two legs with a coast, in the second coast", two, TacSimKitFlightBar.LegsOf(two), 0.5f);
            Row("One leg, in its burn", coast, null, 0.08f);
            Row("One leg, in its brake", coast, null, 0.93f);
            Row("A short flight has no coast", flip, null, 0.2f);
            Row("At the start and at the end", flip, null, 0f);
            Row("There", flip, null, 1f);
            Row("Nobody knows what the drive does", null, null, 0.4f);
            Row("Stopped: a piece for each leg, and no mark", null, new[] { 0.2f, 1f }, null);
        }
    }
}
#endif
