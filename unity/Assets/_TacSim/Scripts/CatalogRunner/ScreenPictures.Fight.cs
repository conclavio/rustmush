#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    internal static partial class ScreenPictures
    {
        // ---- A fight on the ground: header, machine, map and view -------------------------------------------

        private static ScreenPicture[] FightPictures() => new[]
        {
            Sits("cockpit-seat", "Line tank · red team", () => FightFrames.Tank),
            Sits("fight-cold", "Mk2 biped · red team", () => ColdOnTheGround(), Ground, size: 1),
            Sits("fight-hurt", "jammer on", () => Hurt(), Ground, size: 1),
            Sits("fight-map-near", "100 m", () => Crowd(), Ground, size: 6, then: stage => stage.PressNamed($"{TacSimFightMapCard.SizesName}_{TacSimFightMapCard.Near}")),
            Sits("fight-map-whole", "BK · Mk1 heavy tank · hostile · 689 m", () => Crowd(), Ground, size: 6, then: stage =>
            {
                stage.PressNamed($"{TacSimFightMapCard.SizesName}_{TacSimFightMapCard.All}");
                stage.Hud.Fight.Point("BK");
            }),
            Sits("fight-hold", "32 of 54 kph", () => Crowd(), Ground, size: 6),
            // The pointer is on a contact, so the foot has its words.
            Sits("fight-log-open", "RC · line tank · hostile · 318 m", () => Crowd(), Ground, size: 6, then: stage =>
            {
                stage.Hud.ToggleCommsExpanded();
                stage.Hud.Fight.Point("RC");
            }),
            // The cross of the optics, an own plate hit at the front, and the word at the target. A hit is there for a moment, so the picture comes soon after it.
            Sits("fight-optics", "31 of 54 kph", () => Crowd(), Ground, size: 6, settle: 6, then: stage =>
            {
                stage.Game.CycleArenaOpticsZoom();
                var frame = Crowd().With(@"{ ""speed_kph"": 31, ""t_ms"": 3500, ""notices"": [{ ""kind"": ""hit"", ""designator"": ""BA"", ""section"": ""turret"", ""weapon"": ""cannon"", ""text"": ""Your cannon hits BA's turret."" }] }");
                var plate = frame["sections"].AsArray().First(part => part.Str("id") == "hull")["facets"][0];
                plate["armor"] = JsonNode.FromLong(plate.Int("armor") - 20);
                stage.Push("arena.cockpit", frame);
            }),
            new ScreenPicture { Id = "fight-no-map", Room = "simulator", At = "SimulatorArena", Words = TacSimFightWords.AskingForMap, Before = InThePod, Go = Ways(stage =>
            {
                FightStandIn.Fill(stage.Hud);
                stage.Push("arena.cockpit", FightFrames.Hold);
            }) },
            Sits("fight-field", "Line tank · party R", () => FightFrames.Field),
            Sits("fight-map-window", "all loaded", () => AtTheEdge(), Window, size: 6),
        };

        /// <summary>The player sits in a tank of the simulator.</summary>
        private static void Seat(ScreenStage stage) => FightFrames.Sit(stage, FightFrames.Tank);

        /// <summary>
        /// The same with the older screen, which stands while a place of the new one has no part. For the tests of what makes room around it. It is no picture, and goes
        /// with that screen.
        /// </summary>
        internal const string OldSeat = "old-seat";
        internal static ScreenPicture Of(string id) => id != OldSeat ? All.First(one => one.Id == id) : new ScreenPicture
        {
            Id = OldSeat, Room = "simulator", At = "SimulatorArena", Words = "LIVE MATCH", Go = Ways(stage =>
            {
                stage.Push("arena.map", FightFrames.Yard);
                stage.Push("arena.cockpit", FightFrames.Tank);
            }),
        };

        private static JsonNode Ground() => FightFrames.Ground;

        private static ScreenPicture Sits(string id, string words, Func<JsonNode> frame, Func<JsonNode> ground = null, int size = 0, int settle = 60, Action<ScreenStage> then = null) => new ScreenPicture
        {
            Settle = settle, Id = id, Room = "simulator", At = "SimulatorArena", Words = words,
            Before = InThePod,
            Go = Ways(stage =>
            {
                FightFrames.Sit(stage, frame(), ground?.Invoke());
                if (size > 0) stage.Hud.Fight.HearSimulator(RunningMatch(size));
                stage.Hud.Fight.Touch();
            }).Concat(then == null ? Array.Empty<Action<ScreenStage>>() : Ways(then)).ToArray(),
        };

        /// <summary>The room of the simulator as the server tells it to who sits in a pod there. The recorded lobby has nobody in one.</summary>
        private static void InThePod(ScreenStage stage) => stage.Parts["rooms"]["simulator"]["ambient"]["tacsim"] = JsonNode.Parse(@"{ ""mode"": ""simulator"", ""in_pod"": true, ""match_state"": ""running"" }");

        /// <summary>A running match of so many on each side.</summary>
        internal static JsonNode RunningMatch(int size) => JsonNode.Parse($@"{{ ""match_state"": ""running"", ""ai_fill"": {size}, ""slots"": [] }}");

        /// <summary>A contact by hand, so many cells east and north of the machine at (124, 97).</summary>
        private static JsonNode Contact(string name, string relation, int east, int north, string unit = "line_tank", bool isWreck = false)
        {
            int meters = (int)Math.Round(10.0 * Math.Sqrt(east * east + north * north)), bearing = ((int)Math.Round(Math.Atan2(east, north) * 180.0 / Math.PI) + 360) % 360;
            string type = relation == "unknown" ? "null" : $@"""tacsim.unit.{unit}""";
            return JsonNode.Parse($@"{{ ""id"": ""{name}"", ""designator"": ""{name}"", ""relation"": ""{relation}"", ""party"": {(relation == "unknown" ? "null" : relation == "own" ? @"""R""" : @"""B""")}, ""friendly"": {(relation == "own" ? "true" : "false")}, ""class"": ""{relation}"",
                ""unit_type"": {type}, ""cell"": [{124 + east}, {97 + north}], ""range_m"": {meters}, ""bearing_deg"": {bearing}, ""band"": ""effective"", ""aspect"": ""front"", ""facing"": ""front"", ""moving"": false, ""age_ms"": 200,
                ""health"": {(isWreck ? @"""wreck""" : "null")}, ""reads_dead"": {(isWreck ? "true" : "false")}, ""condition"": null, ""fatal"": null, ""odds"": [] }}");
        }

        /// <summary>The recorded hold with eleven contacts of every kind around it, while the machine drives to the North Barn.</summary>
        internal static JsonNode Crowd()
        {
            var frame = FightFrames.Hold;
            var all = JsonNode.NewArray();
            foreach (var one in new[]
            {
                Contact("BA", "hostile", -5, 15, "biped_mk2"), Contact("RC", "hostile", -28, -15), Contact("BK", "hostile", 30, 62, "heavy_mk1"), Contact("X3", "unknown", -14, 22), Contact("X4", "unknown", 70, 30),
                Contact("RB", "own", 6, -5), Contact("RD", "own", 15, 2), Contact("RE", "own", 9, -16), Contact("N1", "neutral", -33, 8), Contact("RK", "own", 90, 0), Contact("W2", "hostile", -6, 34, isWreck: true),
            }) all.Add(one);
            frame["contacts"] = all;
            return frame.With(@"{ ""lock"": ""BA"", ""lock_designator"": ""BA"", ""lock_range_m"": 158, ""speed_kph"": 32, ""heading_mdeg"": 335000, ""heading_deg"": 335, ""motor"": { ""goal"": [106, 194], ""outcome"": null } }");
        }

        /// <summary>A Mk2 that has just come into the pod, with nobody in sight.</summary>
        internal static JsonNode ColdOnTheGround() => FightFrames.Mk2(heat: 0).With(@"{ ""power"": ""off"", ""speed_kph"": 0, ""max_speed_kph"": 36, ""reverse_kph"": 14, ""x_cm"": 70500, ""y_cm"": 99500, ""cell"": [70, 99], ""heading_mdeg"": 90000, ""heading_deg"": 90, ""sight_m"": 450, ""contacts"": [], ""lock"": null, ""lock_designator"": null, ""lock_range_m"": null, ""notices"": [], ""sections"": [] }").With(FightFrames.Ship);

        /// <summary>The same one later: hot, an arm gone, the other without its front plate, jammed, and its own jammer on.</summary>
        internal static JsonNode Hurt() => ColdOnTheGround().With(@"{ ""power"": ""online"", ""speed_kph"": -5, ""heading_mdeg"": 258000, ""heading_deg"": 258, ""heat"": { ""heat"": 52, ""max"": 60, ""overheated"": false }, ""ecm"": ""on"", ""receiver"": { ""reach_percent"": 40 },
            ""sections"": [{ ""id"": ""torso"", ""condition"": ""damaged"", ""internals"": 300, ""internals_max"": 300, ""facets"": [{ ""id"": ""front"", ""armor"": 169, ""armor_max"": 520 }] },
                { ""id"": ""left_arm"", ""condition"": ""destroyed"", ""internals"": 0, ""internals_max"": 130, ""facets"": [{ ""id"": ""front"", ""armor"": 0, ""armor_max"": 230 }] },
                { ""id"": ""right_arm"", ""condition"": ""damaged"", ""internals"": 90, ""internals_max"": 130, ""facets"": [{ ""id"": ""front"", ""armor"": 5, ""armor_max"": 230 }] }] }");

        /// <summary>The machine stands near the eastern end of a window of a large ground.</summary>
        internal static JsonNode AtTheEdge() => Crowd().With(@"{ ""x_cm"": 124500, ""motor"": null }");

        /// <summary>The Proving Ground as if the server had sent only 96 by 96 cells of it, from (60, 48).</summary>
        internal static JsonNode Window()
        {
            const int side = 96, west = 60, south = 48;
            var frame = FightFrames.Ground;
            var rows = JsonNode.NewArray();
            foreach (var row in frame["rows"].AsArray().Skip(south).Take(side))
            {
                var line = row.AsArray().SelectMany(run => Enumerable.Repeat(run[0].AsString(), run[1].AsInt())).Skip(west).Take(side);
                var runs = JsonNode.NewArray();
                foreach (string cell in line) runs.Add(JsonNode.Parse($@"[{JsonNode.FromString(cell).ToJson()}, 1]"));
                rows.Add(runs);
            }
            frame["rows"] = rows;
            return frame.With($@"{{ ""elev"": null, ""width"": {side}, ""height"": {side}, ""origin_cell"": [{west}, {south}], ""extent"": [256, 256] }}");
        }
    }
}
#endif
