#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the belts in the solar chart. No recording has a flight to a belt, so its figures are set here by hand.</summary>
    internal static partial class ScreenPictures
    {
        private const string BeltsTab = TacSimChart.TabName + "_Belts";
        private const string Halo = "ceres_halo", Kirkwood = "kirkwood_gap_3_1", Pallas = "pallas_inclined_belt", SaturnRing = "saturn_b_ring_edge";

        /// <summary>The ship of the player is a prospector that lies at Ceres with an empty hold, and this flight is asked of the server.</summary>
        /// <param name="changes">Over a flight of a minute that the ship can make.</param>
        private static Action<ScreenStage> Prospects(string changes = "{}", string unit = "dray_p", string license = null, bool hasPrices = true) => stage =>
        {
            var trade = stage.Server.Frames["port.trade"];
            var ship = trade["ship"];
            ship.MergeObjectDelta(JsonNode.Parse($@"{{""hull_id"":""#200"",""unit"":""tacsim.unit.{unit}"",""class"":""{(unit == "dray_p" ? "Dray-P" : "Dray")}""}}"));
            ship["stowage"].MergeObjectDelta(JsonNode.Parse($@"{{""cargo_kg"":0,""cargo_limit_kg"":{(unit == "dray_p" ? 86_000 : 100_000)},""cargo_l"":0,""cargo_limit_l"":{(unit == "dray_p" ? 103_200 : 120_000)},""tank_kg"":60000,""stores_days"":60,""items"":[]}}"));
            if (!hasPrices) trade["market_bulletins"] = JsonNode.Null;
            if (license != null) stage.Server.Frames["port.operations"]["license"].MergeObjectDelta(JsonNode.Parse(license));

            var frame = stage.Server.Frames[PortFeedStore.PassageFeed];
            frame["from"] = JsonNode.Parse(@"{""port"":""ceres_port"",""port_name"":""Ceres Freeport"",""venue"":""ceres""}");
            frame["passage"].MergeObjectDelta(JsonNode.Parse(@"{""burn_t"":1,""crew_days"":1,""total_ic_secs"":60,""tank_t"":60,""tank_needed_t"":1,""tank_short_t"":0,""stores_crew_days"":60,""stores_needed_crew_days"":1,
                ""stores_short_crew_days"":0,""home_leg"":null,""throttle_permille"":1000,""throttle_that_fits"":null,""arrivals"":[],""can_depart"":true,""depart_blocked_text"":null,""plan_blocked_text"":null}"));
            frame["passage"].MergeObjectDelta(JsonNode.Parse(changes));
        };

        private static Action<ScreenStage> PickBelt(string id) => stage => stage.Hud.SolarMap.Belts.List.Table.OpenOf(id).onClick.Invoke();
        private static Action<ScreenStage> PressOnChart(string id) => stage =>
        {
            ScreenStage.AMoment();
            stage.PressNamed(id);
        };

        private static ScreenPicture Belts(string id, string words, Action<ScreenStage> before, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, Room = "bridge", At = "chart", Words = words, Before = before, Go = new[] { Named("Nav_Map"), Named(BeltsTab) }.Concat(then).ToArray(),
        };

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] ChartBeltsPictures() => new[]
        {
            Belts("chart-belts", "Undock for Ceres Halo", Prospects(), PickBelt(Halo)),
            Belts("chart-belts-armed", "Press again to send: undocks for Ceres Halo", Prospects(), PickBelt(Halo), PressOnChart(TacSimChartBelts.UndockId)),
            // Long enough for a low throttle, which the server then chooses by itself.
            Belts("chart-belts-held", "The Syndicate holds rocks A and B of this belt.",
                Prospects(@"{""burn_t"":24,""crew_days"":10,""total_ic_secs"":800000,""tank_needed_t"":24,""stores_needed_crew_days"":10,""throttle_permille"":250}"), PickBelt(Pallas)),
            Belts("chart-belts-short", "28 t short", Prospects(@"{""burn_t"":88,""crew_days"":66,""total_ic_secs"":2280000,""tank_needed_t"":88,""tank_short_t"":28,""stores_needed_crew_days"":66,""stores_short_crew_days"":6,""can_depart"":false,
                ""depart_blocked_text"":""A sample of the first reason of the server, which is long enough to go on a second line of the card. Nothing was burned.\nA sample of its second line.""}"), PickBelt(SaturnRing)),
            Belts("chart-belts-no-license", TacSimChartBelts.NoLicense, Prospects(license: @"{""status"":""unlicensed"",""authorized"":false,""remaining_ic_secs"":null,""expires_ic"":null,""lapses_ic"":null}"), PickBelt(Kirkwood)),
            new ScreenPicture
            {
                Id = "chart-belts-flight", Room = "underWay", At = "chart", Words = "Autopilot to Ceres Halo", Go = Ways(Named("Nav_Map"), Named(BeltsTab), PickBelt(Halo)),
                Before = stage =>
                {
                    Prospects()(stage);
                    stage.Server.Frames["port.trade"]["ship"].MergeObjectDelta(JsonNode.Parse(@"{""berth_state"":""free_flight"",""docked"":false,""port"":null,""port_name"":null}"));
                    stage.Server.Frames["port.trade"]["venue"] = JsonNode.Null;
                    // It drifts at the belt of Pallas.
                    stage.Server.Frames["space.cockpit"] = ScreenStage.Fixture("space/space_cluster_cockpit.json");
                    stage.Server.Frames["space.holotank"] = ScreenStage.Fixture("space/space_cluster_holotank.json");
                },
            },
            Belts("chart-belts-no-prices", "Metal ore: no prices yet.", Prospects(hasPrices: false), PickBelt(Halo)),
            Belts("chart-belts-no-ore", "This hull takes no ore.", Prospects(unit: "dray"), PickBelt(Halo)),
        };
    }
}
#endif
