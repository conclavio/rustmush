#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the sky in the solar chart.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] ChartSkyPictures() => new[]
        {
            new ScreenPicture { Id = "chart-shared", At = "chart", Words = "3 BODIES SHARE THIS DOT", Before = EmptyHold, Go = Ways(Named("Nav_Map"), OnSky("ceres")) },
            new ScreenPicture { Id = "chart-tilted", At = "chart", Words = "Rings: as far as a signal gets in 8, 15, 30 and 60 s", Before = EmptyHold, Go = Ways(Named("Nav_Map"), Named("ChartSky_tilt"), Named("ChartSky_rings")) },
            new ScreenPicture
            {
                // Kirkwood has a name of its own then. Before that it stands in the line about the shared dot alone.
                Id = "chart-zoomed", At = "chart", Words = "\nKirkwood\n", Before = EmptyHold,
                Go = Ways(Named("Nav_Map"), stage =>
                {
                    for (int i = 0; i < 8; i++) stage.PressNamed("ChartSky_in");
                }),
            },
            // The sky of the board, in which more names meet.
            new ScreenPicture
            {
                Id = "chart-quest", At = "chart", Words = "Stickney Yards · 2 more", Before = stage =>
                {
                    stage.Server.Frames["sky.chart"] = LiveSky();
                    OwnChart(stage);
                    Tank(stage, 5, 60);
                    Passage(stage, "stickney", 5, 60, burn: 48, days: 5, needsFuel: 50, needsDays: 5, secs: 356_451, blocked: Ashore);
                    stage.Server.Frames["tacsim.quests"] = JsonNode.Parse(ToStickney);
                },
                Go = Ways(Named("Nav_Map"), OnSky("mars"), Named("ChartSkyList_stickney")),
            },
        };

        /// <summary>A press on the name of a body in the sky.</summary>
        private static Action<ScreenStage> OnSky(string body) => stage =>
        {
            var sky = (TacSimChartSky)stage.Hud.SolarMap.SkyView;
            foreach (var name in sky.Names)
                if (name.Mark.Key == body)
                {
                    sky.PressAt(name.Box.center);
                    return;
                }
            throw new InvalidOperationException($"the sky has no name for {body}");
        };

        private const string ToStickney = @"{""schema"":1,""available"":[],""completed"":[],""active"":[
            {""key"":""tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery"",""title"":""Deliver Metals to Stickney"",""category"":""guided"",""turn_in_name"":""Jonas Achterberg-Nkemelu"",
             ""next_step"":""Sail to Stickney Yards"",""next_room_entry"":""room.p07_receiving"",""next_room_name"":""Receiving"",""checkpoints"":[
             {""id"":""sail"",""title"":""Deliver 5 t of metal ore to Stickney Yards"",""instructions"":""Sail to Stickney Yards."",""room_entry"":""room.p07_receiving"",""checked"":false,""live_ready"":false,""also_rooms"":[]}]}]}";

        /// <summary>
        /// The recorded chart with the sky of the live game on 2356-02-16, of which the boards are drawn (`unity-hud-brief/02-trade-and-sailing.md`).
        /// Its routes, figures and latitudes are the recorded ones.
        /// </summary>
        internal static JsonNode LiveSky()
        {
            var sky = ScreenStage.Fixture("chart/sky_chart.json");
            sky["chart"]["date"] = JsonNode.FromString("2356-02-16");
            // The server draws as far as a little beyond the last body.
            sky["chart"]["scale"]["au_max"] = JsonNode.FromDouble(9.21);
            foreach (var body in sky["chart"]["bodies"].AsArray())
            {
                var (au, degrees) = body.Str("id") switch
                {
                    "mercury" => (0.33, 130), "venus" => (0.72, 135), "earth" => (0.99, 142), "luna" => (0.99, 142), "mars" => (1.64, 124), "phobos" => (1.64, 124), "deimos" => (1.64, 124),
                    "vesta" => (2.16, 282), "pallas" => (2.59, 203), "kirkwood" => (2.90, 292), "ceres" => (2.91, 293), "juno" => (3.03, 194), "hygiea" => (3.04, 172), "jupiter" => (4.98, 45),
                    _ => (9.03, 82),
                };
                body["r_au"] = JsonNode.FromDouble(au);
                body["lon_deg"] = JsonNode.FromLong(degrees);
            }
            return sky;
        }
    }
}
#endif
