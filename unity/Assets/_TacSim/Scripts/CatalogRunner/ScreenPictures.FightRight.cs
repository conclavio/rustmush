#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    internal static partial class ScreenPictures
    {
        // ---- A fight on the ground: the match, the target, the contacts and the own body ----

        private static ScreenPicture[] FightRightPictures() => new[]
        {
            // The cannon loads and the laser is too hot, so the row says why, and a part is destroyed and is not vital.
            RightSide("target-read", "badly damaged", () => Biped(cannonMs: 5_120)),
            RightSide("target-unread", "No reading yet. Drive closer.", () => Target(Biped(), @"{ ""condition"": null, ""health"": null, ""aspect"": ""left"", ""moving"": true, ""range_m"": 450, ""band"": ""far"" }").With(@"{ ""lock_range_m"": 450 }")),
            // Past the reach of every gun, with the longest words that the line of the facts has.
            RightSide("target-far", "beyond your gun's reach", () =>
            {
                var frame = Target(Biped(), @"{ ""aspect"": ""right"", ""moving"": false, ""range_m"": 1550, ""band"": ""beyond"", ""health"": ""crippled"", ""age_ms"": 2100 }").With(@"{ ""lock_range_m"": 1550 }");
                foreach (int at in new[] { 1, 2 }) frame["weapons"][at].With(@"{ ""range_band"": null, ""percent"": null, ""bands_cm"": [60000, 120000] }");
                return frame;
            }),
            RightSide("target-unknown", "Not told apart yet. Keep it in sight.", () => Biped().With(@"{ ""lock"": ""3333333333333333"", ""lock_range_m"": 196 }")),
            RightSide("target-friend", "RB is friendly. Nothing was fired.", () => Biped().With(@"{ ""lock"": ""2222222222222222"", ""lock_range_m"": 104 }")),
            RightSide("target-neutral", "press again to fire on them", () => Target(Biped(), @"{ ""designator"": ""N1"", ""relation"": ""neutral"", ""condition"": null, ""health"": null, ""unit_type"": ""tacsim.unit.drone_mk1"" }").With(@"{ ""lock_designator"": ""N1"" }"),
                stage => stage.Hud.Fight.Acts.Press(stage.Hud.Fight.Fire)),
            RightSide("target-wreck", "BA is a wreck. Nothing was fired.", () => Target(Biped(), @"{ ""reads_dead"": true, ""health"": ""wreck"" }")),
            RightSide("target-no-lock", "No target", () => Biped().With(@"{ ""lock"": null, ""lock_range_m"": null }")),
            RightSide("target-none", "Nothing on sensors. Sight 450 m", () => Biped().With(@"{ ""lock"": null, ""lock_range_m"": null, ""contacts"": [], ""score"": null, ""power"": ""off"" }")),
            // A rule that somebody typed fires at whatever is locked, so a friend asks first.
            RightSide("target-rule-asks", "Confirm", () => FightFrames.Tank, stage => stage.Hud.Fight.Acts.Press(stage.Hud.Fight.Lock("RB"))),
            RightSide("fight-body-tank", "armor 15 of 120", () => FightFrames.Hold.With(TankHurt)),
            RightSide("fight-body-biped", "no front armor", () => Biped().With(BipedHurt)),
            RightSide("fight-drill", "time to beat 3:00", () => Biped().With(FightFrames.Ship).With(@"{ ""t_ms"": 19000, ""time_left_ms"": 881000, ""ship_sim"": { ""hull_name"": ""Salt Moth"", ""others"": false, ""drill_title"": ""Belt Gunnery Qualification"", ""target_s"": 180, ""docked"": false, ""voyage_dest"": ""Ceres Freeport"", ""voyage_eta_s"": 29 } }")),
            RightSide("fight-short", "Hold · 6 v 6", () => FightFrames.Hold.With(@"{ ""time_left_ms"": 107000, ""score"": { ""text"": ""31/52 shots hit (59%), 2 kills"" } }"), stage => stage.Hud.Fight.HearSimulator(JsonNode.Parse(@"{ ""match_state"": ""running"", ""ai_fill"": 6, ""slots"": [] }"))),
            RightSide("fight-wreck", "A wreck has no sensors.", () => Biped().With(BipedHurt).With(@"{ ""wreck"": true, ""weapons"": [], ""notices"": [{ ""kind"": ""destroyed"", ""text"": ""Your tank is destroyed. The match runs on without you: wait it out, or EXIT."" }] }")),
            RightSide("fight-crowd", "left arm gone", () => Eleven(), hasSquad: true),
            RightSide("fight-crowd-open", "no front armor", () => Eleven(), stage => stage.Hud.Fight.BodyIsOpen = true, hasSquad: true),
            RightSide("fight-field-line", "Open field 1", () => FightFrames.Field),
        };

        private static ScreenPicture RightSide(string id, string words, Func<JsonNode> frame, Action<ScreenStage> then = null, bool hasSquad = false)
        {
            Action<ScreenStage> sit = stage =>
            {
                if (hasSquad) WithSquad(stage);
                FightFrames.Sit(stage, frame(), FightFrames.Ground);
            };
            return new ScreenPicture
            {
                Id = id, Room = "simulator", At = "SimulatorArena", Words = words,
                Before = stage => stage.Parts["rooms"]["simulator"]["ambient"]["tacsim"] = JsonNode.Parse(@"{ ""mode"": ""simulator"", ""in_pod"": true, ""match_state"": ""running"" }"),
                Go = then == null ? Ways(sit) : Ways(sit, then),
            };
        }

        /// <summary>A box as high as the card of a squad with six slots, while that card is not built: the fullest column that there is.</summary>
        private static void WithSquad(ScreenStage stage)
        {
            FightStandIn.Fill(stage.Hud);
            if (stage.Hud.Fight.PartOf(TacSimFightPlace.Squad) is FightStandIn squad) squad.HighNow = squad.LeastNow = () => 218f;
        }

        private static JsonNode Target(JsonNode frame, string change)
        {
            frame["contacts"][0].With(change);
            return frame;
        }

        /// <summary>A Mk2 with the plates of the content, whole, and a Mk1 biped as its lock.</summary>
        internal static JsonNode Biped(int cannonMs = 0)
        {
            var frame = FightFrames.Mk2(heat: 20, cannonMs: cannonMs).With(@"{ ""sight_m"": 450, ""time_left_ms"": 654000, ""lock_range_m"": 104, ""scan_tables"": [[""head"", ""left_arm"", ""left_leg"", ""right_arm"", ""right_leg"", ""torso""]], ""sections"": [
                { ""id"": ""torso"", ""condition"": ""intact"", ""internals"": 300, ""internals_max"": 300, ""facets"": [{ ""id"": ""front"", ""armor"": 520, ""armor_max"": 520 }, { ""id"": ""rear"", ""armor"": 250, ""armor_max"": 250 }] },
                { ""id"": ""head"", ""condition"": ""intact"", ""internals"": 80, ""internals_max"": 80, ""facets"": [{ ""id"": ""front"", ""armor"": 170, ""armor_max"": 170 }] },
                { ""id"": ""left_arm"", ""condition"": ""intact"", ""internals"": 130, ""internals_max"": 130, ""facets"": [{ ""id"": ""front"", ""armor"": 230, ""armor_max"": 230 }] },
                { ""id"": ""right_arm"", ""condition"": ""intact"", ""internals"": 130, ""internals_max"": 130, ""facets"": [{ ""id"": ""front"", ""armor"": 230, ""armor_max"": 230 }] },
                { ""id"": ""left_leg"", ""condition"": ""intact"", ""internals"": 160, ""internals_max"": 160, ""facets"": [{ ""id"": ""front"", ""armor"": 300, ""armor_max"": 300 }] },
                { ""id"": ""right_leg"", ""condition"": ""intact"", ""internals"": 160, ""internals_max"": 160, ""facets"": [{ ""id"": ""front"", ""armor"": 300, ""armor_max"": 300 }] }] }");
            return Target(frame, @"{ ""unit_type"": ""tacsim.unit.biped_mk1"", ""range_m"": 100, ""band"": ""close"", ""aspect"": ""front"", ""health"": ""damaged"", ""age_ms"": 300, ""fatal"": [""head"", ""torso""], ""condition"": { ""table"": 0, ""bands"": ""gdyrgg"", ""age_ms"": 15000 } }");
        }

        private const string BipedHurt = @"{ ""rules"": [], ""sections"": [
            { ""id"": ""torso"", ""condition"": ""damaged"", ""internals"": 140, ""internals_max"": 300, ""facets"": [{ ""id"": ""front"", ""armor"": 169, ""armor_max"": 520 }, { ""id"": ""rear"", ""armor"": 40, ""armor_max"": 250 }] },
            { ""id"": ""head"", ""condition"": ""intact"", ""internals"": 80, ""internals_max"": 80, ""facets"": [{ ""id"": ""front"", ""armor"": 122, ""armor_max"": 170 }] },
            { ""id"": ""left_arm"", ""condition"": ""destroyed"", ""internals"": 0, ""internals_max"": 130, ""facets"": [{ ""id"": ""front"", ""armor"": 0, ""armor_max"": 230 }] },
            { ""id"": ""right_arm"", ""condition"": ""damaged"", ""internals"": 90, ""internals_max"": 130, ""facets"": [{ ""id"": ""front"", ""armor"": 0, ""armor_max"": 230 }] },
            { ""id"": ""left_leg"", ""condition"": ""intact"", ""internals"": 160, ""internals_max"": 160, ""facets"": [{ ""id"": ""front"", ""armor"": 300, ""armor_max"": 300 }] },
            { ""id"": ""right_leg"", ""condition"": ""intact"", ""internals"": 160, ""internals_max"": 160, ""facets"": [{ ""id"": ""front"", ""armor"": 210, ""armor_max"": 300 }] }] }";

        private const string TankHurt = @"{ ""sections"": [
            { ""id"": ""engine"", ""condition"": ""damaged"", ""internals"": 38, ""internals_max"": 120, ""facets"": [] },
            { ""id"": ""hull"", ""condition"": ""damaged"", ""internals"": 150, ""internals_max"": 200, ""facets"": [{ ""id"": ""front"", ""armor"": 210, ""armor_max"": 400 }, { ""id"": ""left"", ""armor"": 0, ""armor_max"": 250 }, { ""id"": ""rear"", ""armor"": 150, ""armor_max"": 150 }] },
            { ""id"": ""left_track"", ""condition"": ""intact"", ""internals"": 62, ""internals_max"": 100, ""facets"": [{ ""id"": ""left"", ""armor"": 15, ""armor_max"": 120 }] },
            { ""id"": ""right_track"", ""condition"": ""destroyed"", ""internals"": 0, ""internals_max"": 100, ""facets"": [{ ""id"": ""right"", ""armor"": 0, ""armor_max"": 120 }] },
            { ""id"": ""turret"", ""condition"": ""intact"", ""internals"": 150, ""internals_max"": 150, ""facets"": [{ ""id"": ""front"", ""armor"": 260, ""armor_max"": 350 }, { ""id"": ""rear"", ""armor"": 62, ""armor_max"": 140 }] }] }";

        /// <summary>A lead in a hold with eleven contacts of every side around the machine.</summary>
        internal static JsonNode Eleven()
        {
            var frame = Biped().With(@"{ ""mode"": ""hold"", ""objective"": { ""cell"": [129, 97], ""hold_s"": 120, ""letter"": ""B"", ""radius_cells"": 6 }, ""score"": { ""text"": ""31/52 shots hit (59%), 2 kills"" } }").With(BipedHurt);
            var all = JsonNode.NewArray();
            all.Add(frame["contacts"][0]);
            int at = 0;
            foreach (var (name, side, unit, far) in new[]
            {
                ("RD", "own", "line_tank", 150), ("X3", "unknown", null, 200), ("BK", "hostile", "raider_heavy", 690), ("N1", "neutral", "target_mk1", 410), ("RK", "own", "scout_mk1", 900), ("BD", "hostile", "scout_mk1", 90),
                ("BC", "hostile", "line_tank_laser", 320), ("RE", "own", "heavy_mk1", 180), ("X4", "unknown", null, 760), ("BN", "hostile", "line_tank", 180),
            })
                all.Add(JsonNode.Parse($@"{{ ""id"": ""c{++at}"", ""designator"": ""{name}"", ""relation"": ""{side}"", ""unit_type"": {(unit == null ? "null" : $@"""tacsim.unit.{unit}""")}, ""cell"": [{124 + at}, {90 + 2 * at}], ""range_m"": {far}, ""bearing_deg"": {30 * at}, ""band"": ""far"", ""aspect"": ""front"",
                    ""moving"": true, ""age_ms"": {(name == "BC" ? 2400 : 100)}, ""health"": null, ""reads_dead"": {(name == "BD" ? "true" : "false")}, ""condition"": null, ""fatal"": null }}"));
            return frame.With($@"{{ ""contacts"": {all.ToJson()} }}");
        }
    }
}
#endif
