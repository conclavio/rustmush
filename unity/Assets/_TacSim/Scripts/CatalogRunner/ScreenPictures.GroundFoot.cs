#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.Tests
{
    /// <summary>The pictures of the foot of the ground: slots, line and the card of the drill. Boxes stand in for the parts of the screen that are not there yet.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] GroundFootPictures() => new[]
        {
            // The sample of the server as it is: a find, five goods, and metal ore while the quest needs carbon.
            Foot("trial-ask", _ => { }, "About the same below"),
            Foot("trial-coring", rig => Works(rig, "mine", 9_804, 10_524, "N195"), "Coring N195"),
            Foot("trial-first", rig =>
            {
                Ask(rig, "none", 53, 2, "warm", "No clear sign from below. 53 in 100 full cores come up crushed here. Whatever made that echo is still below you.");
                rig["ask"]["advice"] = JsonNode.FromString("You may also leave: the ore counts for your job. At Ceres, Matthias Kalu at the Registry & Co-op Desk buys the cases.");
                Cored(rig, "Rig 1 cored N241: 3 cases penny copper, 5 star iron, 2 rust cake, 2 t metal ore, about 213 cr.");
            }, "No clear sign from below."),
            Foot("trial-crushed", rig =>
            {
                Ask(rig, "leaner", 92, 8, "very hot", "Leaner below, and 92 in 100 come up crushed.");
                Cored(rig, "Rig 1 cored N241: crushed. It was good ground: cobalt bloom, penny copper and star iron, ground to rust cake. 10 cases rust cake, 1 t metal ore, about 80 cr.");
            }, "Leaner below, and 92 in 100 come up crushed."),
            // The longest words of a find, and the longest sign: the card is as high as it gets.
            Foot("trial-ring", rig =>
            {
                Ask(rig, "ring", 82, 5, "hot", "Something hard rings on the bit. 82 in 100 cores come up crushed here, but a find never is.");
                Cored(rig, "Rig 1 cored N241: FLIGHT RECORDER, 3 cases penny copper, 5 star iron, 1 rust cake, 1 t metal ore, about 2142 cr.");
                rig["find"] = JsonNode.Parse(@"{""id"":""565-7"",""good"":""flight_recorder"",""title"":""FLIGHT RECORDER"",""lines"":[""Tender Long Tuesday, 2171. The last entry:"",
                    ""\""Day 61. Two of us, and air for one and a half. We flipped a coin. It landed on its edge in the dust,"",""and we laughed until the alarm stopped. We are both walking to the beacon.\""""]}");
            }, "Something hard rings on the bit."),
            Foot("trial-full", rig =>
            {
                Cored(rig, "Rig 1 cored N241: 9 cases rust cake, 2 t metal ore, about 149 cr.", "A slab of black rock. That was your echo.");
                rig["ask"]["yes"] = JsonNode.Null;
                rig["ask"]["full"] = JsonNode.FromString("The hopper has less than 3 t of room: bring the rig in first (+tv/1 recover go).");
                rig["hopper_kg"] = JsonNode.FromLong(10_000);
            }, "The hopper has less than 3 t of room"),
            Foot("trial-since", rig =>
            {
                Cored(rig, "Rig 1 cored N241: 3 cases penny copper, 5 star iron, 1 rust cake, 1 t metal ore, about 142 cr.");
                rig["ask"]["yes"] = JsonNode.Null;
                rig["ask"]["question"] = rig["ask"]["text"] = JsonNode.FromString("Someone else has drilled here since.");
            }, "Someone else has drilled here since."),
            Foot("trial-left", _ => { }, "82%", then: stage => stage.Hud.Ground.Leave()),
            // After a press that came too late.
            Foot("trial-late", rig => Cored(rig, "Rig 1 cored N241: 3 cases penny copper, 5 star iron, 1 rust cake, 1 t metal ore, about 142 cr."), "That hole has changed; look again.", then: stage =>
            {
                stage.Hud.Ground.Acts.Press(stage.Hud.Ground.Deeper);
                stage.Tell("sys", JsonNode.Parse(@"[{ ""text"": ""That hole has changed; look again."", ""tag"": ""error"" }]"));
            }),
            new ScreenPicture { Id = "rig-line", Room = "underWay", At = "PlanetarySurface", Words = "Rig 2: Unloading into the hold", Before = OnThePad(), Go = Ways(FootAlone, stage =>
            {
                var map = ScreenStage.Fixture("site/ground_site.json")["run"];
                Works(map["site"]["rigs"][1], "unload", 7_878, 8_478);
                Look(stage, map, 8_200);
            }) },
            new ScreenPicture { Id = "rig-line-lost", Room = "underWay", At = "PlanetarySurface", Words = "No connection", Before = OnThePad(), Go = Ways(FootAlone, stage =>
            {
                Look(stage, ScreenStage.Fixture("site/ground_site.json")["run"], 8_200);
                stage.Hud.BindWsClient(stage.Server.Client);
                stage.SetConnection(MushWsConnectionState.Reconnecting, 7.0);
                Follow(stage);
            }) },
        };

        /// <summary>The ship stands on the pad at Ahuna Flank with two rigs, and the player is in its bay. The step of the quest is to mine carbon.</summary>
        private static Action<ScreenStage> OnThePad() => stage =>
        {
            var ship = stage.Parts["rooms"]["underWay"]["ambient"]["tacsim"];
            ship["room"] = JsonNode.FromString("bay");
            ship["port"] = JsonNode.FromString("ahuna_port");
            ship["docked"] = ship["settled_pad"] = JsonNode.FromBool(true);
            ship["rigs"] = JsonNode.Parse(@"[{ ""slot"": 1, ""state"": ""out"" }, { ""slot"": 2, ""state"": ""bay"" }]");
            stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Mining, 2) }, null, QuestFrames.TourUpTo(4));
        };

        /// <summary>The parts of the other lanes are boxes with their names. The join takes this out.</summary>
        private static void FootAlone(ScreenStage stage) => GroundStandIn.Fill(stage.Hud);

        private static void Look(ScreenStage stage, JsonNode map, long nowIc)
        {
            map["site"]["clock"] = JsonNode.Parse($@"{{ ""now_ic"": {nowIc}, ""rate"": 24 }}");
            // The same again when the client asks anew.
            stage.OnSite(map, ScreenStage.Fixture("site/ground_site.json")["whole"]);
            stage.Push("site.map", map);
            stage.Server.Client.PumpMainThread();
            Follow(stage);
        }

        /// <summary>What the engine does in each frame.</summary>
        private static void Follow(ScreenStage stage)
        {
            ScreenStage.AMoment();
            stage.Game.SyncMmorpgHudFramesForTests();
            stage.Hud.LayOutChat();
            stage.Hud.FollowGround();
        }

        private static ScreenPicture Foot(string id, Action<JsonNode> change, string words, Action<ScreenStage> then = null) => new ScreenPicture
        {
            Id = id, Room = "underWay", At = "PlanetarySurface", Words = words, Before = OnThePad(), Go = Ways(FootAlone, stage =>
            {
                var map = ScreenStage.Fixture("site/ground_trial.json")["ask"];
                change(map["site"]["rigs"][0]);
                Look(stage, map, 9_984);
                if (then == null) return;
                then(stage);
                stage.Server.Client.PumpMainThread();
                Follow(stage);
            }),
        };

        private static void Ask(JsonNode rig, string sign, int crushPct, int depthT, string heat, string question)
        {
            var ask = rig["ask"];
            (ask["sign"], ask["crush_pct"], ask["depth_t"], ask["heat"]) = (JsonNode.FromString(sign), JsonNode.FromLong(crushPct), JsonNode.FromLong(depthT), JsonNode.FromString(heat));
            ask["question"] = ask["text"] = JsonNode.FromString(question);
        }

        /// <summary>The last core told this, and no find. Without a line it told nothing.</summary>
        private static void Cored(JsonNode rig, string line, string echo = null)
        {
            rig["find"] = JsonNode.Null;
            rig["core"] = line == null ? JsonNode.Null : RecordedPortServer.Object(("addr", JsonNode.FromString("N241")), ("line", JsonNode.FromString(line)), ("echo", echo == null ? JsonNode.Null : JsonNode.FromString(echo)));
        }

        private static void Works(JsonNode rig, string kind, long from, long due, string at = null)
        {
            rig["doing"] = JsonNode.Parse($@"{{ ""kind"": ""{kind}"", ""started_ic"": {from}, ""due_ic"": {due}{(kind == "mine" ? @", ""k"": 1, ""cycles"": 1, ""ore"": ""metal ore""" : string.Empty)} }}");
            rig["ask"] = rig["find"] = rig["core"] = rig["home_ic"] = JsonNode.Null;
            if (at != null) rig["run"] = JsonNode.Parse($@"{{ ""addr"": ""{at}"", ""blind"": false, ""cycles"": 1, ""k"": 1, ""ore"": ""metal ore"", ""stop"": false }}");
        }
    }
}
#endif
