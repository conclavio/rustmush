#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the right column of the ground: quest, chips, readings and hopper.</summary>
    internal static partial class ScreenPictures
    {
        private const string RightTwo = @"[{ ""slot"": 1, ""state"": ""out"" }, { ""slot"": 2, ""state"": ""out"" }]";

        private static ScreenPicture[] GroundRightPictures() => new[]
        {
            // The drill of the first rig asks, and the second one drives.
            Right("trial-two-rigs", "asks: hole N241", 2, RightTwo, TrialWithTwo, 9_984),
            Right("rig-four", "full, waits", 2, @"[{ ""slot"": 1, ""state"": ""out"" }, { ""slot"": 2, ""state"": ""out"" }, { ""slot"": 3, ""state"": ""bay"" }, { ""slot"": 4, ""state"": ""parked"" }]", FourRigs, 7_978),
            // All that the column can have at once: the step as a button, four rigs, two ores, an ended plan and more than five goods.
            Right("rig-column", "Plan 1 ended: hold full", 2, @"[{ ""slot"": 1, ""state"": ""out"" }, { ""slot"": 2, ""state"": ""out"" }, { ""slot"": 3, ""state"": ""bay"" }, { ""slot"": 4, ""state"": ""parked"" }]", FourRigsAtRest, 7_978),
            Right("rig-none-read", "You have no readings of metals in view.", 1, null, NothingRead, 7_978),
            // The step is about carbon, and the tab shows metals.
            Right("rig-step-row", "Drive to M169", 2, null, () => ScreenStage.Fixture("site/ground_site.json")["rest"], 7_978, then: stage =>
            {
                // The client asks for the ore of the quest too, beside that of the open tab.
                var whole = ScreenStage.Fixture("site/ground_site.json")["whole"];
                stage.Server.FramesBy["site.map"] = query => query.Str("view") == "site" ? whole : query.Str("family") == "carbon" ? CarbonRead() : null;
                stage.Push("site.map", CarbonRead());
                Follow(stage);
                stage.Push("site.map", ScreenStage.Fixture("site/ground_site.json")["rest"]);
            }),
            Right("rig-step-slot", "READINGS, NEAREST FIRST · 2", 2, null, CarbonRead, 7_978),
            Right("trial-hole-left", "Show the question", 2, null, () => ScreenStage.Fixture("site/ground_trial.json")["ask"], 9_984, then: stage => stage.Hud.Ground.Leave()),
        };

        private static ScreenPicture Right(string id, string words, int recorded, string rigs, Func<JsonNode> map, long nowIc, Action<ScreenStage> then = null) => new ScreenPicture
        {
            Id = id, Room = "underWay", At = "PlanetarySurface", Words = words,
            Before = stage =>
            {
                var ship = stage.Parts["rooms"]["underWay"]["ambient"]["tacsim"];
                (ship["room"], ship["port"]) = (JsonNode.FromString("bay"), JsonNode.FromString("ahuna_port"));
                ship["docked"] = ship["settled_pad"] = JsonNode.FromBool(true);
                ship["rigs"] = JsonNode.Parse(rigs ?? @"[{ ""slot"": 1, ""state"": ""out"" }, { ""slot"": 2, ""state"": ""bay"" }]");
                var quest = QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, recorded);
                quest["checkpoints"].AsArray()[2]["progress"] = JsonNode.Parse(@"{ ""have"": 0, ""need"": 1, ""pending"": 0, ""left"": 1 }");
                // The same ground before it, with nothing read there yet: the step of the quest goes by the readings.
                var before = map();
                before["site"]["readings"] = JsonNode.NewArray();
                before["site"]["no_readings"] = JsonNode.Null;
                foreach (var rig in before["site"]["rigs"].AsArray()) rig["plan"] = JsonNode.Null;
                stage.OnSite(before, ScreenStage.Fixture("site/ground_site.json")["whole"]);
                stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { quest }, null, QuestFrames.TourUpTo(4));
            },
            Go = Ways(stage =>
            {
                var frame = map();
                frame["site"]["clock"] = JsonNode.Parse($@"{{ ""now_ic"": {nowIc}, ""rate"": 24 }}");
                // The same again when the client asks anew.
                stage.OnSite(frame, ScreenStage.Fixture("site/ground_site.json")["whole"]);
                Follow(stage);
                int slot = frame["site"].Int("addressed");
                if (slot != stage.Hud.Ground.Slot) stage.Hud.Ground.Acts.Press(stage.Hud.Ground.Pick(slot));
                stage.Hud.SurfaceStage.SetOreFamilyFilter(frame["site"].Str("family_word"));
                stage.Push("site.map", frame);
                Follow(stage);
                if (then == null) return;
                then(stage);
                Follow(stage);
            }),
        };

        private static JsonNode RigAt(JsonNode like, int slot, string cell, string doing = "null")
        {
            var rig = like.Clone();
            (rig["slot"], rig["mark"], rig["cell"], rig["doing"]) = (JsonNode.FromLong(slot), JsonNode.FromString($"OWP-TV-0{slot}"), JsonNode.Parse(cell), JsonNode.Parse(doing));
            foreach (string key in new[] { "ask", "find", "core", "run", "contents", "hopper_worth_cr", "home_ic" }) rig[key] = JsonNode.Null;
            return rig;
        }

        private static JsonNode TrialWithTwo()
        {
            var frame = ScreenStage.Fixture("site/ground_trial.json")["ask"];
            var rigs = frame["site"]["rigs"].AsArray();
            var second = RigAt(rigs[0], 2, "[70, 6]", @"{ ""kind"": ""drive"", ""started_ic"": 9800, ""due_ic"": 10600 }");
            (second["hopper_kg"], second["charge_pct"]) = (JsonNode.FromLong(400), JsonNode.FromLong(64));
            rigs.Add(second);
            return frame;
        }

        /// <summary>One that mines, one with a full hopper, one in the bay and one that is parked with little charge, and twelve readings with two more that are worked out.</summary>
        private static JsonNode FourRigs()
        {
            var frame = ScreenStage.Fixture("site/ground_site.json")["run"];
            var site = frame["site"];
            var rigs = site["rigs"].AsArray();
            var first = rigs[0];
            first["hopper_kg"] = JsonNode.FromLong(8_000);
            first["contents"] = JsonNode.Parse(@"[{ ""good"": ""sealed_crate"", ""label"": ""sealed crate"", ""unit"": ""each"", ""qty"": 1, ""worth_cr"": 500, ""prize"": false, ""is_find"": true },
                { ""good"": ""cobalt_bloom_ore"", ""label"": ""cobalt bloom"", ""unit"": ""case"", ""qty"": 2, ""worth_cr"": 260, ""prize"": true, ""is_find"": false }, { ""good"": ""metal_ore"", ""label"": ""metal ore"", ""unit"": ""t"", ""qty"": 3, ""worth_cr"": 210, ""prize"": false, ""is_find"": false },
                { ""good"": ""penny_copper_ore"", ""label"": ""penny copper"", ""unit"": ""case"", ""qty"": 6, ""worth_cr"": 102, ""prize"": false, ""is_find"": false }, { ""good"": ""star_iron_ore"", ""label"": ""star iron"", ""unit"": ""case"", ""qty"": 10, ""worth_cr"": 40, ""prize"": false, ""is_find"": false },
                { ""good"": ""rust_cake_ore"", ""label"": ""rust cake"", ""unit"": ""case"", ""qty"": 3, ""worth_cr"": 3, ""prize"": false, ""is_find"": false }]");
            first["hopper_worth_cr"] = JsonNode.FromLong(1_115);
            var full = RigAt(first, 2, "[30, 30]");
            (full["hopper_kg"], full["charge_pct"]) = (JsonNode.FromLong(12_000), JsonNode.FromLong(22));
            var bay = rigs[1];
            bay["slot"] = JsonNode.FromLong(3);
            var parked = RigAt(first, 4, "[26, 22]");
            parked["charge_pct"] = JsonNode.Null;
            rigs.RemoveAt(1);
            foreach (var rig in new[] { full, bay, parked }) rigs.Add(rig);
            var rows = site["readings"].AsArray();
            for (int i = 0; i < 7; i++)
                rows.Add(JsonNode.Parse($@"{{ ""target"": ""M{180 + i}"", ""cell"": [{34 + 4 * i}, 22], ""m"": {160 + 40 * i}, ""dir"": ""E"", ""family"": ""metals"", ""grade"": ""{(i % 2 == 0 ? "lean" : "fair")}"", ""grade_low"": ""lean"", ""text"": ""M{180 + i} {(i % 2 == 0 ? "lean" : "fair")} metals""{(i < 2 ? @", ""worked_out"": true" : string.Empty)} }}"));
            (site["presence_line"], site["other_rigs"]) = (JsonNode.FromString("Presence: N 200-500 m."), JsonNode.FromString("1 other rig in sight."));
            return frame;
        }

        private static JsonNode FourRigsAtRest()
        {
            var frame = FourRigs();
            var first = frame["site"]["rigs"][0];
            (first["doing"], first["run"], first["ores"]) = (JsonNode.Null, JsonNode.Null, JsonNode.Parse(@"[""metals"",""carbon""]"));
            first["home_ic"] = JsonNode.FromLong(7_978 + 86_400);
            Over(first, "hold full");
            return frame;
        }

        private static JsonNode NothingRead()
        {
            var frame = ScreenStage.Fixture("site/ground_site.json")["rest"];
            (frame["site"]["readings"], frame["site"]["no_readings"]) = (JsonNode.NewArray(), JsonNode.FromString("You have no readings of metals in view."));
            return frame;
        }

        private static JsonNode CarbonRead()
        {
            var frame = ScreenStage.Fixture("site/ground_site.json")["rest"];
            (frame["site"]["family"], frame["site"]["family_word"]) = (JsonNode.FromString("carbon feedstock"), JsonNode.FromString("carbon"));
            frame["site"]["readings"] = JsonNode.Parse(@"[{ ""target"": ""M-SE"", ""cell"": [48, 16], ""m"": 300, ""dir"": ""E"", ""family"": ""carbon"", ""grade"": ""fair"", ""grade_low"": ""lean"", ""text"": ""M-SE lean–fair carbon feedstock (1–8 pockets)"" },
                { ""target"": ""M169"", ""cell"": [26, 26], ""m"": 90, ""dir"": ""NE"", ""family"": ""carbon"", ""grade"": ""fair"", ""grade_low"": ""fair"", ""text"": ""M169 fair carbon feedstock"" }]");
            return frame;
        }
    }
}
#endif
