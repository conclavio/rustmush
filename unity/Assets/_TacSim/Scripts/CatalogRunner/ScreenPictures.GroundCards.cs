#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of the card of a rig and of its plan. Boxes stand in for the parts of the screen that are not there yet.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] GroundCardPictures() => new[]
        {
            Card("rig-rest", "rest", "At M165, fair metals", change: rig => rig["hopper_kg"] = JsonNode.FromLong(5_000)),
            Card("rig-run", "run", "The run drills metal ore. The step needs carbon ore.", 8_200),
            Card("rig-plan", "plan", "Plan 1: step 3 of 6, mine M165", 8_200, rig => OnAPlan(rig, "live", "Plan 1: step 3 of 6, mine M165", "mine")),
            Card("rig-plan-home", "plan", "coming home to park", 8_200, rig => OnAPlan(rig, "parking", "Plan 1: step 6 of 6, coming home to park", "recover")),
            Card("rig-plan-ended", "rest", "Plan 1 ended: hold full", picked: 2, change: rig => Over(rig, "hold full")),
            // The ended plan stays under the rig also after the next launch, and hides neither the ores nor the hour.
            Card("rig-plan-old", "rest", "Plan 1 ended: hold full", change: rig =>
            {
                rig["ores"] = JsonNode.Parse(@"[""metals"",""carbon""]");
                rig["hopper_kg"] = JsonNode.FromLong(5_000);
                Over(rig, "hold full");
            }),
            Card("rig-unread", "rest", "No reading here. A core tells what the pocket has.", change: rig =>
            {
                rig["cell"] = JsonNode.Parse("[22, 26]");
                rig["ores"] = JsonNode.Null;
            }),
            new ScreenPicture { Id = "rig-cold", Room = "underWay", At = "PlanetarySurface", Words = "is still being mapped", Before = stage =>
            {
                CardPad(stage);
                stage.OnSite(Cold(), Cold());
            }, Go = Ways(CardAlone, stage =>
            {
                stage.Push("tv.status", JsonNode.Parse(@"{""rig"":{""slot"":1,""state"":""out"",""site"":""ahuna_port"",""doing"":null,""run"":null,""plan"":null}}"));
                stage.Server.Client.PumpMainThread();
                stage.Game.ExecutePlayerCommand("ui:show_rig");
                stage.Push("site.map", Cold());
                CardFrame(stage);
            }) },
            Card("rig-bay", "rest", "Ready to launch", picked: 2),
            Card("rig-full", "rest", "The hopper is full", change: rig => rig["hopper_kg"] = JsonNode.FromLong(12_000)),
            Card("rig-home", "rest", "Unloads its hopper into the hold next.", 8_200, rig =>
            {
                rig["doing"] = JsonNode.Parse(@"{""kind"":""recover"",""started_ic"":7978,""due_ic"":8416}");
                rig["queued"] = JsonNode.FromString("Unloads its hopper into the hold next.");
                rig["home_ic"] = JsonNode.Null;
                rig["hopper_kg"] = JsonNode.FromLong(8_000);
            }),
            Card("rig-dump", "rest", "Press again to send: 5 t, about 236 cr. It cannot be taken back.", change: rig =>
            {
                rig["hopper_kg"] = JsonNode.FromLong(5_000);
                rig["hopper_worth_cr"] = JsonNode.FromLong(236);
            }, then: stage => stage.Hud.Ground.Acts.Press(stage.Hud.Ground.Dump)),
            Card("rig-plan-form", "rest", "3 of 16 ticked", site: ManyReadings, then: stage => Ticks(stage, "K67", "J45", "C")),
            // The readings as they were recorded: two pockets, and five fields that cannot be ticked.
            Card("rig-plan-fields", "rest", "Sound it first, or take its block.", then: stage => Ticks(stage, "N", "M167")),
            Card("rig-plan-ore", "rest", "the quest needs it", site: ManyReadings, then: stage =>
            {
                Ticks(stage, "K67");
                stage.PressNamed(TacSimRigPlanForm.OreName);
            }),
            Card("rig-plan-sixteen", "rest", TacSimRigPlan.AtMost, site: ManyReadings, then: stage => Ticks(stage, "M165", "K67", "J45", "J52", "K34", "K50", "J61", "K12", "A", "B", "C", "D", "E", "F", "G", "H")),
            Card("rig-plan-refused", "rest", "J45: That block is under claim.", site: ManyReadings, then: stage =>
            {
                Ticks(stage, "J45", "K67");
                stage.Hud.Ground.Acts.Press(((TacSimRigPlanForm)stage.Hud.Ground.PartOf(TacSimGroundPlace.Plan)).File);
                stage.Tell("sys", JsonNode.Parse(@"[{ ""text"": ""J45: That block is under claim."", ""tag"": ""error"" }]"));
            }),
            Card("rig-field", "rest", "At M165, fair metals", change: rig => rig["hopper_kg"] = JsonNode.FromLong(5_000), then: stage =>
                stage.Hud.Trade.Rigs.ReadField(JsonNode.Parse(@"{""rows"":[{""port_name"":""Ahuna Flank"",""ordinal"":1}]}"), JsonNode.Parse(@"{""aboard_docked_port_name"":""Ahuna Flank""}"))),
            Card("rig-more", "rest", "takes the nearest", site: ThingsInReach, then: OpensMore),
            Card("rig-scrap", "rest", "Press again to send: breaks up the remains 10 m N where they lie. It cannot be taken back.", site: ThingsInReach, then: stage =>
            {
                OpensMore(stage);
                stage.PressNamed($"{TacSimRigStateCard.MenuName}_rig:scrap:7");
            }),
        };

        /// <summary>The ship stands on the pad at Ahuna Flank with two rigs, and the player is in its bay. The step of the quest is to mine carbon.</summary>
        private static void CardPad(ScreenStage stage)
        {
            var ship = stage.Parts["rooms"]["underWay"]["ambient"]["tacsim"];
            (ship["room"], ship["port"]) = (JsonNode.FromString("bay"), JsonNode.FromString("ahuna_port"));
            ship["docked"] = ship["settled_pad"] = JsonNode.FromBool(true);
            ship["rigs"] = JsonNode.Parse(@"[{ ""slot"": 1, ""state"": ""out"" }, { ""slot"": 2, ""state"": ""bay"" }]");
            stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, 2) }, null, QuestFrames.TourUpTo(4));
        }

        private static JsonNode Cold() => JsonNode.Parse(@"{""schema"":{""id"":""site.map"",""shape"":""grid"",""version"":1},""title"":""Ahuna Flank's ground is still being mapped; try again in a moment."",""width"":0,""height"":0,""rows"":[],""legend"":[],""units"":[],""window"":0,""you"":null}");

        /// <summary>The parts of the other lanes are boxes with their names. The join takes this out.</summary>
        private static void CardAlone(ScreenStage stage) => GroundStandIn.Fill(stage.Hud);

        /// <summary>What the engine does in each frame.</summary>
        private static void CardFrame(ScreenStage stage)
        {
            stage.Server.Client.PumpMainThread();
            ScreenStage.AMoment();
            stage.Game.SyncMmorpgHudFramesForTests();
            stage.Hud.LayOutChat();
            stage.Hud.FollowGround();
        }

        private static ScreenPicture Card(string id, string frame, string words, long nowIc = 7_970, Action<JsonNode> change = null, int picked = 1, Action<JsonNode> site = null, Action<ScreenStage> then = null) => new ScreenPicture
        {
            Id = id, Room = "underWay", At = "PlanetarySurface", Words = words, Before = CardPad, Go = Ways(CardAlone, stage =>
            {
                var map = ScreenStage.Fixture("site/ground_site.json")[frame];
                map["site"]["clock"] = JsonNode.Parse($@"{{ ""now_ic"": {nowIc}, ""rate"": 24 }}");
                site?.Invoke(map["site"]);
                change?.Invoke(map["site"]["rigs"].AsArray().Single(rig => rig.Int("slot") == picked));
                if (picked != 1)
                {
                    map["site"]["addressed"] = JsonNode.FromLong(picked);
                    map["you"] = JsonNode.Null;
                }
                // The same again when the client asks anew.
                stage.OnSite(map, ScreenStage.Fixture("site/ground_site.json")["whole"]);
                if (picked != 1) stage.Hud.SurfaceStage.SelectRigSlot(picked);
                stage.Push("site.map", map);
                CardFrame(stage);
                if (then == null) return;
                then(stage);
                CardFrame(stage);
            }),
        };

        private static void OnAPlan(JsonNode rig, string state, string text, string kind)
        {
            rig["plan"]["state"] = JsonNode.FromString(state);
            rig["plan"]["text"] = JsonNode.FromString(text);
            rig["plan"]["next"] = JsonNode.Parse(@"[""mine M165"",""mine M167""]");
            rig["doing"] = JsonNode.Parse($@"{{""kind"":""{kind}"",""started_ic"":7978,""due_ic"":9778{(kind == "mine" ? @",""k"":2,""cycles"":4,""ore"":""metal ore""" : string.Empty)}}}");
            if (kind == "mine") rig["run"] = JsonNode.Parse(@"{""addr"":""M165"",""blind"":false,""k"":2,""cycles"":4,""ore"":""metal ore"",""stop"":false}");
        }

        private static void Over(JsonNode rig, string why) => rig["plan"] = JsonNode.Parse($@"{{""no"":1,""state"":""ended"",""step"":4,""steps"":4,""text"":""Plan 1 ended: {why}"",""next"":[],""deadline_ic"":1051984,""end"":""hold_full""}}");

        /// <summary>Twelve readings, as many as the server sends of an ore, and the blocks that it takes in a plan.</summary>
        internal static void ManyReadings(JsonNode site)
        {
            JsonNode Row(string target, int x, int y, int m, string dir, string grade, string low, string count) => JsonNode.Parse(
                $@"{{""target"":""{target}"",""cell"":[{x},{y}],""m"":{m},""dir"":""{dir}"",""family"":""metals"",""grade"":""{grade}"",""grade_low"":""{low}"",""text"":""{target} {(low == grade ? grade : $"{low}–{grade}")} metals{count}"",""line"":""""}}");
            site["readings"] = JsonNode.Parse("[]");
            foreach (var row in new[]
            {
                Row("M165", 18, 22, 0, "", "fair", "fair", ""), Row("K34", 18, 17, 50, "S", "rich", "rich", ""), Row("K50", 18, 13, 90, "S", "fair", "fair", ""), Row("K-NW", 27, 14, 120, "SE", "rich", "rich", " (9–16 pockets)"),
                Row("J45", 29, 33, 140, "NE", "fair", "fair", ""), Row("K67", 8, 34, 160, "NW", "fair", "fair", ""), Row("J52", 31, 35, 190, "NE", "lean", "lean", ""), Row("K-SW", 2, 8, 230, "SW", "fair", "lean", " (1–8 pockets)"),
                Row("J61", 36, 2, 260, "SE", "lean", "lean", ""), Row("K12", 6, 1, 280, "S", "fair", "fair", ""), Row("K-W", 0, 20, 300, "W", "lean", "barren", " (0–4 pockets)"), Row("J70", 48, 32, 310, "E", "lean", "lean", ""),
            }) site["readings"].AsArray().Add(row);
            site["readings"][11]["worked_out"] = JsonNode.FromBool(true);
            site["read_blocks"] = JsonNode.Parse(@"[""A"",""B"",""C"",""D"",""E"",""F"",""G"",""H"",""J"",""K"",""M""]");
        }

        /// <summary>A crate under the rig, two remains and a wreck beside it, and remains that it only remembers.</summary>
        internal static void ThingsInReach(JsonNode site)
        {
            site["ground"] = JsonNode.Parse(@"[{""what"":""cargo"",""m"":0,""dir"":"""",""number"":3},{""what"":""wreck"",""m"":10,""dir"":""E"",""number"":null},{""what"":""remains"",""m"":10,""dir"":""N"",""number"":7},
                {""what"":""remains"",""m"":10,""dir"":""NE"",""number"":9},{""what"":""remains"",""m"":10,""dir"":""S"",""number"":11,""remembered"":true},{""what"":""cargo"",""m"":40,""dir"":""W"",""number"":12}]");
            site["rigs"][0]["hopper_kg"] = JsonNode.FromLong(5_000);
        }

        private static void Ticks(ScreenStage stage, params string[] targets)
        {
            stage.Hud.Ground.Acts.Press(stage.Hud.Ground.PlanForm);
            CardFrame(stage);
            var form = (TacSimRigPlanForm)stage.Hud.Ground.PartOf(TacSimGroundPlace.Plan);
            foreach (string target in targets)
            {
                (form.BlockOf(target) ?? form.Table.OpenOf(target)).onClick.Invoke();
                CardFrame(stage);
            }
        }

        private static void OpensMore(ScreenStage stage)
        {
            stage.PressNamed(TacSimRigStateCard.ActName + TacSimGroundState.MoreAct);
            CardFrame(stage);
        }
    }
}
#endif
