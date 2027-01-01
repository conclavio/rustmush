#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of the ports and sites of the solar chart, and of the ground charts that open from it.</summary>
    internal static partial class ScreenPictures
    {
        /// <summary>
        /// Lines of the server for a landing site that is too far, as it wrote them for a Dray-P with 80 t in its tank. No sample of `port.passage`
        /// has this flight.
        /// </summary>
        private const string TooFar = "The passage to Rheasilvia Commons and the leg home burn 108 t of reaction mass, and 1 t is kept for maneuvers; the tank holds 80 t. She is 29 t of reaction mass short. Her tank takes 80 t at most.\n" +
            "Throttle: no throttle from 457 permille fits the passage and the leg home today with the tank and locker full; throttle=457 does on 0000-06-06 (in 156 IC days).";
        private const string Ashore = "You undock from aboard the Salt Moth.";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] ChartPlacesPictures() => new[]
        {
            new ScreenPicture { Id = "chart-sky", At = "chart", Words = "From Ceres Freeport", Before = EmptyHold, Go = Ways(Named("Nav_Map")) },
            Chart("chart-port", "stickney", stage =>
            {
                Aboard(stage);
                Passage(stage, "stickney", 80, 60, burn: 50, days: 5, needsFuel: 51, needsDays: 5, secs: 356_451, blocked: null);
            }, room: "bridge", words: "Open the departure"),
            // The recorded answer is for an arrival that the player picked on the sailing desk.
            new ScreenPicture { Id = "chart-port-short", Room = "bridge", At = "chart", Words = "Buy 5 t of reaction mass. Nothing was burned.", Before = ShortForTheArrival, Go = Ways(Named("Nav_Map"), PickAnArrival) },
            new ScreenPicture
            {
                Id = "chart-port-armed", At = "chart", Words = "Press again to send: buys 45 t of reaction mass", Before = ShortAshore,
                // The button comes with the answer for the passage, and a card whose foot has just moved takes no press for half a second.
                Go = Ways(Named("Nav_Map"), Pick("stickney"), _ => { }, _ => { }, OnePress(TacSimChartActs.SuppliesId)),
            },
            Chart("chart-top-up", "stickney", ShortAshore, words: "5 of 50 t · 45 t short"),
            Chart("chart-site", "ahuna", stage =>
            {
                OwnChart(stage);
                SailsA(stage, "dray_p");
                Tank(stage, 5, 60);
                Hold(stage, 86);
                Passage(stage, "ahuna", 5, 60, burn: 1, days: 1, needsFuel: 3, needsDays: 2, secs: 3_641, blocked: Ashore, homeBurn: 1, homeDays: 1);
                stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, 0) });
            }, words: "Prep: +license"),
            Chart("chart-site-far", "rheasilvia", stage =>
            {
                Aboard(stage);
                SailsA(stage, "dray_p");
                Tank(stage, 80, 120);
                Hold(stage, 86);
                // The row has the way out of the card.
                RouteTo(stage.Server.Frames["sky.chart"]["chart"], "rheasilvia")["loaded"] = JsonNode.Parse(@"{""total_s"":480000,""burn_t"":68,""crew_days"":5}");
                Passage(stage, "rheasilvia", 80, 120, burn: 68, days: 5, needsFuel: 109, needsDays: 14, secs: 480_000, blocked: TooFar, homeBurn: 40, homeDays: 9);
                stage.Server.Frames["body.ground body"] = GroundOfVesta();
            }, room: "bridge", words: "80 of 109 t · 29 t short"),
            new ScreenPicture { Id = "chart-body", At = "chart", Words = "A BODY WITH NO PORT", Before = EmptyHold, Go = Ways(Named("Nav_Map"), stage => stage.Hud.SolarMap.SelectBody("juno")) },
            Chart("chart-crowded", "stickney", stage =>
            {
                MorePorts(OwnChart(stage));
                Tank(stage, 5, 60);
                Passage(stage, "stickney", 5, 60, burn: 48, days: 5, needsFuel: 50, needsDays: 5, secs: 356_451, blocked: Ashore);
            }, words: "5 of 50 t · 45 t short"),
            new ScreenPicture { Id = "chart-pad", Room = "bridge", At = "chart", Words = "A pad has no market.", Before = OnThePad, Go = Ways(StandOnThePad, Named("Nav_Map")) },
            Chart("chart-no-ship", "stickney", stage =>
            {
                stage.Server.Frames["port.trade"]["ship"] = JsonNode.Null;
                stage.Server.Frames[PortFeedStore.PassageFeed]["destinations"] = JsonNode.NewArray();
            }, words: "The Republic of Mars builds its ships here"),
            Chart("chart-voyage", "luna", stage =>
            {
                OnTheFirstLeg(stage);
                // Aboard a ship under way the player stands in no port.
                foreach (string key in new[] { "venue", "port_name", "locker", "berth" }) stage.Server.Frames["port.trade"][key] = JsonNode.Null;
            }, room: "underWay", words: "Fuel for this trip is already spent."),
            new ScreenPicture
            {
                Id = "chart-none", At = "chart", Words = "+chart reads the sky from a port",
                Before = stage => stage.Server.Frames["sky.chart"] = JsonNode.Parse(@"{""schema"":{""id"":""sky.chart"",""version"":1},""title"":""+chart reads the sky from a port: stand in one, or aboard a hull docked at one.""}"),
                Go = Ways(Named("Nav_Map")),
            },
            Chart("chart-cargo", "stickney", stage =>
            {
                // 62 t of metals that cost more than the Moon pays, and a port that buys none.
                var chart = OwnChart(stage);
                AtLoad(chart, 62);
                Fly(chart, "Ligeia Terminal", "titan", "titan", 662_400, 80, 871_200, 80);
                Tank(stage, 60, 60);
                Hold(stage, 100, FullHoldFeed.Held("metals", 62, 27_500));
                NoCharter(stage);
                Passage(stage, "stickney", 60, 60, burn: 55, days: 6, needsFuel: 56, needsDays: 6, secs: 422_107, blocked: Ashore);
            }, words: "over cost, before fuel"),
            new ScreenPicture { Id = "quarry-ground", At = "ground", Words = "PROSPECTING SITES", Go = Ways(Named("Nav_Map"), Pick("ahuna"), OnePress(TacSimChartActs.GroundId)) },
            new ScreenPicture
            {
                Id = "quarry-claims", At = "ground", Words = "The Registry at Ahuna Flank",
                Before = stage =>
                {
                    // The Registry of one site has that site alone.
                    var one = RecordedPortServer.Sample("port_operations.json");
                    foreach (string list in new[] { "rows", "sites" })
                    {
                        var ofSite = JsonNode.NewArray();
                        foreach (var row in one["claims"][list].AsArray().Where(row => row.Str("venue") == "ahuna")) ofSite.Add(row);
                        one["claims"][list] = ofSite;
                    }
                    stage.Server.Frames["port.operations site"] = one;
                },
                Go = Ways(Named("Nav_Map"), Pick("ahuna"), OnePress(TacSimChartActs.GroundId), Press("CLAIMS")),
            },
        };

        private static void ShortAshore(ScreenStage stage)
        {
            OwnChart(stage);
            Tank(stage, 5, 60);
            Passage(stage, "stickney", 5, 60, burn: 48, days: 5, needsFuel: 50, needsDays: 5, secs: 356_451, blocked: Ashore);
        }

        /// <summary>The chart with this place picked in the picture.</summary>
        private static ScreenPicture Chart(string id, string venue, Action<ScreenStage> before, string words, string room = "exchange") =>
            new ScreenPicture { Id = id, Room = room, At = "chart", Words = words, Before = before, Go = Ways(Named("Nav_Map"), Pick(venue)) };

        private static Action<ScreenStage> Pick(string venue) => stage => stage.Hud.SolarMap.Pick(pick => pick.PickPort(venue));

        private static Action<ScreenStage> OnePress(string act) => stage =>
        {
            ScreenStage.AMoment();
            stage.PressNamed(act);
        };

        // ---- What the server says ---------------------------------------------------------------------------

        private static JsonNode RouteTo(JsonNode chart, string venue) => chart["routes"].AsArray().First(route => route.Str("venue") == venue);

        private static void EmptyHold(ScreenStage stage) => OwnChart(stage);

        /// <summary>The kind of the ship, in the feed and in its rooms: the header, the deck plan, the row and the card go by it.</summary>
        private static void SailsA(ScreenStage stage, string unit)
        {
            string kind = $@"{{""unit"":""tacsim.unit.{unit}"",""class"":""{(unit == "dray_p" ? "Dray-P" : "Dray")}""}}";
            stage.Server.Frames["port.trade"]["ship"].MergeObjectDelta(JsonNode.Parse(kind));
            foreach (string room in new[] { "bridge", "underWay" }) stage.Parts["rooms"][room]["ambient"]["tacsim"].MergeObjectDelta(JsonNode.Parse(kind));
        }

        /// <summary>The flights with so much in a hold of 100 t, between those of an empty and a full one. The server reckons them, and this is only near it.</summary>
        private static void AtLoad(JsonNode chart, int tonnes)
        {
            chart["vantage"]["payload_kg"] = JsonNode.FromLong(tonnes * 1000L + 100L);
            foreach (var route in chart["routes"].AsArray())
                foreach (string figure in new[] { "total_s", "burn_t", "crew_days" })
                {
                    long empty = route["empty"].Long(figure), more = (route["full"].Long(figure) - empty) * tonnes;
                    route["loaded"][figure] = JsonNode.FromLong(empty + (figure == "total_s" ? more / 100L : (more + 99L) / 100L));
                }
        }

        private static void ShortForTheArrival(ScreenStage stage)
        {
            Aboard(stage);
            Tank(stage, 5, 60);
            stage.Server.Frames[PortFeedStore.PassageFeed] = RecordedPortServer.Sample("port_passage_coast.json");
        }

        private static void PickAnArrival(ScreenStage stage)
        {
            stage.Game.TradeState.PickTrip("stickney");
            stage.Game.TradeState.SelectedDestinationPort = "stickney";
            stage.Game.TradeState.Passages.Arrive = "+8h";
            Pick("stickney")(stage);
        }

        /// <summary>The chart of the ship of the player, whose hold is empty: `loaded` is for that then.</summary>
        private static JsonNode OwnChart(ScreenStage stage)
        {
            var chart = stage.Server.Frames["sky.chart"]["chart"];
            chart["vantage"].MergeObjectDelta(JsonNode.Parse(@"{""load"":""aboard"",""hull"":""Salt Moth"",""payload_kg"":100}"));
            foreach (var route in chart["routes"].AsArray()) route["loaded"] = route["empty"].Clone();
            Hold(stage, 100);
            return chart;
        }

        private static void Aboard(ScreenStage stage)
        {
            OwnChart(stage);
            Tank(stage, 80, 60);
            FullHoldFeed.StepAboard(stage.Server.Frames["port.trade"]);
        }

        private static void Tank(ScreenStage stage, int tonnes, int crewDays) =>
            stage.Server.Frames["port.trade"]["ship"]["stowage"].MergeObjectDelta(JsonNode.Parse($@"{{""tank_kg"":{tonnes * 1000},""stores_days"":{crewDays}}}"));

        private static void Hold(ScreenStage stage, int limit, params JsonNode[] lots) => FullHoldFeed.Load(stage.Server.Frames["port.trade"], limit, lots);

        /// <summary>The ship is the player's own, so the Co-op takes no share.</summary>
        private static void NoCharter(ScreenStage stage) => stage.Server.Frames["port.trade"]["ship"]["stowage"]["charter_locked"] = JsonNode.FromBool(false);

        /// <summary>The flight to this place, and all places of the recorded sample of Ceres to choose from.</summary>
        private static void Passage(ScreenStage stage, string to, int tank, int stores, int burn, int days, int needsFuel, int needsDays, long secs, string blocked, int? homeBurn = null, int homeDays = 0)
        {
            var frame = RecordedPortServer.Sample("port_passage_coast.json");
            var row = frame["passage"];
            row.MergeObjectDelta(JsonNode.Parse($@"{{""to"":{{""venue"":""{to}"",""port"":""{to}_port"",""port_name"":""{TacSimReference.PortName(to)}""}},""tank_t"":{tank},""tank_needed_t"":{needsFuel},""tank_short_t"":{Math.Max(0, needsFuel - tank)},
                ""stores_crew_days"":{stores},""stores_needed_crew_days"":{needsDays},""stores_short_crew_days"":{Math.Max(0, needsDays - stores)},""burn_t"":{burn},""crew_days"":{days},""total_ic_secs"":{secs},""can_depart"":{(blocked == null ? "true" : "false")}}}"));
            row["depart_blocked_text"] = blocked == null ? JsonNode.Null : JsonNode.FromString(blocked);
            row["home_leg"] = homeBurn == null ? JsonNode.Null : JsonNode.Parse($@"{{""burn_t"":{homeBurn},""crew_days"":{homeDays},""throttle_permille"":1000,""laden"":null}}");
            row["asked"] = JsonNode.Null;
            row["arrivals"] = JsonNode.NewArray();
            stage.Server.Frames[PortFeedStore.PassageFeed] = frame;
        }

        /// <summary>The Registry of Vesta has one site, and the recorded answer is of Ceres.</summary>
        private static JsonNode GroundOfVesta()
        {
            var frame = ScreenStage.Fixture("site/body_ground.json");
            var site = frame["ground"]["sites"].AsArray().First(one => one.Str("venue") == "commons").Clone();
            site.MergeObjectDelta(JsonNode.Parse(@"{""venue"":""rheasilvia"",""site"":""Rheasilvia Commons"",""entry"":""rheasilvia_port"",""survey"":""metals fair, volatiles lean, carbon feedstock barren, strategic elements lean""}"));
            frame["ground"]["body"] = JsonNode.FromString("vesta");
            frame["ground"]["name"] = JsonNode.FromString("Vesta");
            frame["ground"]["sites"] = JsonNode.NewArray();
            frame["ground"]["sites"].Add(site);
            return frame;
        }

        /// <summary>One more flight, in seconds of the game and tonnes: at the load aboard, and with a full hold or none.</summary>
        private static void Fly(JsonNode chart, string name, string venue, string body, long secs, int burn, long? fullSecs, int fullBurn, string kind = null)
        {
            string Load(long total, int tonnes) => $@"{{""total_s"":{total},""burn_t"":{tonnes},""crew_days"":{total / 90_000 + 1}}}";
            chart["routes"].Add(JsonNode.Parse($@"{{""to"":""{name}"",""venue"":""{venue}"",""body"":""{body}"",""direct"":null,""legs"":[{{""from"":""ceres"",""to"":""{body}""}}],
                ""about"":{(kind == null ? "null" : $@"{{""kind"":""{kind}"",""about"":""A port of this picture alone."",""why"":""It fills the table.""}}")},""loaded"":{Load(secs, burn)},""full"":{(fullSecs == null ? "null" : Load(fullSecs.Value, fullBurn))}}}"));
        }

        /// <summary>A sky with 15 ports. The names are of this picture alone.</summary>
        private static void MorePorts(JsonNode chart)
        {
            Fly(chart, "Ligeia Terminal", "titan", "titan", 662_400, 80, 871_200, 80, "Company port over Titan, Saturn");
            Fly(chart, "First Sample Port", "sample_1", "vesta", 184_320, 26, 237_600, 29, "Sample port, Vesta");
            Fly(chart, "Second Sample Port", "sample_2", "venus", 351_360, 49, 455_040, 55, "Sample port, Venus");
            Fly(chart, "Third Sample Port", "sample_3", "pallas", 370_080, 52, 480_960, 58, "Sample port, Pallas");
            Fly(chart, "Fourth Sample Port", "sample_4", "pallas", 371_520, 52, 482_400, 59, "Sample port in orbit around Pallas");
            Fly(chart, "Fifth Sample Port", "sample_5", "juno", 396_000, 56, 512_640, 62, "Sample port, Juno");
            Fly(chart, "Sixth Sample Port", "sample_6", "hygiea", 421_920, 59, null, 0, "Sample port, Hygiea");
            Fly(chart, "Seventh Sample Port", "sample_7", "kirkwood", 21_600, 3, 28_800, 4, "Sample port, Kirkwood");
            Fly(chart, "Eighth Sample Port", "sample_8", "jupiter", 604_800, 71, 777_600, 78, "Sample port, Jupiter");
        }

        /// <summary>The chart of the pad at Ahuna Flank, from which one flight goes, and a hold with ore that was mined there.</summary>
        private static void OnThePad(ScreenStage stage)
        {
            var chart = stage.Server.Frames["sky.chart"]["chart"];
            var site = chart["routes"].AsArray().First(route => route.Str("venue") == "ahuna");
            var home = site.Clone();
            (home["to"], home["venue"], home["about"]) = (JsonNode.FromString("Ceres Freeport"), JsonNode.FromString("ceres"), chart["vantage"]["about"].Clone());
            chart["vantage"].MergeObjectDelta(JsonNode.Parse(@"{""port"":""Ahuna Flank"",""load"":""aboard"",""hull"":""Salt Moth"",""payload_kg"":62100}"));
            chart["vantage"]["about"] = site["about"].Clone();
            chart["routes"] = JsonNode.NewArray();
            chart["routes"].Add(home);
            var window = chart["window"].AsArray().First(one => one.Str("to") == "Ahuna Flank").Clone();
            window["to"] = JsonNode.FromString("Ceres Freeport");
            chart["window"] = JsonNode.NewArray();
            chart["window"].Add(window);

            stage.Server.Frames.Remove("site.map");
            var trade = stage.Server.Frames["port.trade"];
            FullHoldFeed.StepAboard(trade);
            trade["aboard_docked_port"] = JsonNode.Null;
            SailsA(stage, "dray_p");
            trade["ship"].MergeObjectDelta(JsonNode.Parse(@"{""hull_id"":""#200"",""berth_state"":""settled"",""port"":""ahuna_port"",""port_name"":""Ahuna Flank""}"));
            Hold(stage, 86, FullHoldFeed.Held("metal_ore", 62, 0, source: "mined"));
            NoCharter(stage);
            Tank(stage, 22, 96);
            Passage(stage, "ceres", 22, 96, burn: 1, days: 1, needsFuel: 1, needsDays: 1, secs: 5_610, blocked: "Rig 1 is out on Ahuna Flank; the Salt Moth lifts only with every rig in her bay: +tv/1 recover brings it in.");
            var frame = stage.Server.Frames[PortFeedStore.PassageFeed];
            // No fuel is sold on a pad, so none is kept for maneuvers.
            frame["passage"]["maneuver_t"] = JsonNode.FromLong(0);
            frame["from"] = JsonNode.Parse(@"{""port"":""ahuna_port"",""port_name"":""Ahuna Flank"",""venue"":""ahuna""}");
            frame["destinations"] = JsonNode.Parse(@"[{""venue"":""ceres"",""port"":""ceres_port"",""port_name"":""Ceres Freeport"",""is_site"":false,""about"":null,""via_options"":[]}]");
        }

        private static void StandOnThePad(ScreenStage stage)
        {
            var bay = stage.Parts["rooms"]["bridge"].Clone();
            bay["ambient"]["tacsim"].MergeObjectDelta(JsonNode.Parse(
                @"{""room"":""bay"",""port"":""ahuna_port"",""settled_pad"":true,""rigs"":[{""slot"":1,""state"":""out""},{""slot"":2,""state"":""bay""}]}"));
            stage.Tell("room", bay);
        }
    }
}
#endif
