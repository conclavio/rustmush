#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The pictures of talks, things and small desks.</summary>
    internal static partial class ScreenPictures
    {
        internal const string TalkMa = "Yusra \"Ma\" Petrossian", TalkKeeper = "Rosalind Qureshi-Mbeki", TalkCrew = "Sana Okonkwo";
        /// <summary>The keeper of the ice in the recorded answer of the port.</summary>
        private const string KeeperId = "#326", CrewId = "#804", FitOut = "tacsim.quests.guided_onboarding/quest.guide_08_preflight";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] TalkPictures() => new[]
        {
            new ScreenPicture { Id = "person-vendor", At = "detail", Words = "Speak directly with Nadia Okafor-Sato.", Go = Ways(stage => stage.Use(InteractableKind.NpcActor, "Okafor")) },
            new ScreenPicture { Id = "detail-note", At = "detail", Words = "A long hall under a price board", Go = Ways(stage => stage.Use(InteractableKind.RoomDetailPlaque)) },
            new ScreenPicture
            {
                Id = "person-keeper", At = "detail", Words = "Press again to send: buys 70 t reaction mass at Ice and fuel for 2,800 cr", Before = WithKeeper,
                Go = Ways(TalkTo(TalkKeeper), stage =>
                {
                    ScreenStage.AMoment();
                    stage.Hud.TriggerDetailModalButtonContaining("t reaction mass");
                }),
            },
            new ScreenPicture
            {
                Id = "person-thinking", At = "detail", Words = $"{TalkMa} is thinking...",
                Go = Ways(TalkTo(TalkMa), stage =>
                {
                    Asks(stage, "Who's in port?");
                    Says(stage, "#325", TalkMa, "Nobody in here works the docks. Everyone in here used to. Sit down.");
                    Asks(stage, "Ask about bunks & crew calls");
                    stage.Push("npc.thinking", JsonNode.Parse($@"{{""npc"":""#325"",""name"":{JsonNode.FromString(TalkMa).ToJson()},""active"":true}}"));
                }),
            },
            new ScreenPicture
            {
                Id = "person-long-talk", At = "detail", Words = "It is personal. A notebook and a small bag, my own belongings, not freight.", Before = SevenOffers,
                Go = Ways(OfferThem, stage => stage.Use(InteractableKind.NpcActor, "Okafor"), stage =>
                {
                    Asks(stage, "Ask for a fare");
                    Says(stage, "#805", "Nadia Okafor-Sato", "Let's check the actual arrangement. +passage Nadia shows the current details; meeting me doesn't commit you to a passage.");
                    Asks(stage, "Ask about Stickney & Kirkwood lane");
                    Says(stage, "#805", "Nadia Okafor-Sato", "Quiet, they say, and that is what they said the last time. I would sooner be there a day late than not at all. If you leave tonight, tell me before the bar closes, and I will be at the lock with my bag.");
                    stage.Hud.Talks.Draft = "is the notebook cargo?";
                    stage.Hud.SubmitNpcInput();
                    Says(stage, "#805", "Nadia Okafor-Sato", "It is personal. A notebook and a small bag, my own belongings, not freight.");
                }),
            },
            new ScreenPicture
            {
                Id = "person-crew", At = "detail", Words = "Crew terms", Before = stage => Joins(stage, CrewId, TalkCrew), Go = Ways(TalkTo(TalkCrew)),
            },
            new ScreenPicture
            {
                Id = "thing-acts", At = "detail", Words = "Your prospecting rig drives down the stern ramp at a landing site",
                Go = Ways(stage => UseNew(stage, InteractableKind.VehicleBayRig)),
            },
        };

        /// <summary>One more person of the port stands in the hall.</summary>
        private static void Joins(ScreenStage stage, string id, string name)
        {
            var hall = stage.Parts["rooms"]["exchange"];
            hall["contents"].Add(RecordedPortServer.Object(("id", JsonNode.FromString(id)), ("name", JsonNode.FromString(name)), ("kind", JsonNode.FromString("npc"))));
            hall["ambient"]["occupants"]["npcs"].Add(JsonNode.FromString(id));
        }

        /// <summary>
        /// The keeper of the ice takes in the quest that wants the license and the rig, and the ship has neither a bay nor fuel: all groups of a
        /// talk stand there.
        /// </summary>
        internal static void WithKeeper(ScreenStage stage)
        {
            Joins(stage, KeeperId, TalkKeeper);
            stage.Take("port.operations", "port_operations_field.json", "rigs");
            string name = JsonNode.FromString(TalkKeeper).ToJson();
            string Step(string id, string title, string kind) => $@"{{""id"":""{id}"",""title"":""{title}"",""instructions"":"""",""room_entry"":""room.c07_exchange"",""room_name"":""Exchange Hall"",
                ""checked"":false,""live_ready"":false,""detail_text"":null,""objective"":{{""kind"":""{kind}""}}}}";
            var quests = stage.Server.Frames["tacsim.quests"].Clone();
            quests["active"] = JsonNode.Parse($@"[{{""key"":""{FitOut}"",""title"":""Fit Out for the Surface"",""category"":""guided"",""giver_id"":""{KeeperId}"",""giver_name"":{name},
                ""turn_in_id"":""{KeeperId}"",""turn_in_name"":{name},""introduction"":"""",""reward_summary"":""Guided Tour Step 3/8"",""turn_in_here"":true,""ready_to_finish"":false,""can_check_now"":false,""can_finish_now"":false,
                ""next_room_entry"":""room.c07_exchange"",""next_room_name"":""Exchange Hall"",""checkpoints"":[{Step("get_license", "Get a prospecting license", "prospecting_license")},{Step("lease_rig", "Lease a rig into your bay", "rig_aboard")}]}}]");
            stage.Server.Frames["tacsim.quests"] = quests;
            var marks = stage.Server.Frames["tacsim.marks"];
            marks["marks"].Add(JsonNode.Parse($@"{{""npc_id"":""{KeeperId}"",""npc_name"":{name},""marker"":""in_progress"",""count"":1,""quest_key"":""{FitOut}"",""title"":""Fit Out for the Surface"",""command"":""+quest""}}"));
        }

        /// <summary>The key F at this person.</summary>
        private static Action<ScreenStage> TalkTo(string name) => stage =>
        {
            var who = stage.Game.StationWorld.GetActiveRoomTargetables().First(one => one.kind == InteractableKind.NpcActor && TacSimNearby.NameOf(one) == name);
            typeof(TacSimGameCoordinator).GetMethod("PressTalkTo", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(stage.Game, new object[] { who });
        };

        private static void Asks(ScreenStage stage, string label)
        {
            ScreenStage.AMoment();
            stage.Hud.TriggerDetailModalButtonContaining(label);
        }

        private static void Says(ScreenStage stage, string id, string name, string words) => stage.Tell("narrative", RecordedPortServer.Object(
            ("kind", JsonNode.FromString("say")), ("actor", RecordedPortServer.Object(("id", JsonNode.FromString(id)), ("name", JsonNode.FromString(name)))),
            ("text", JsonNode.Parse($@"[{{""text"":{JsonNode.FromString(words).ToJson()}}}]"))));

        /// <summary>Uses a thing that this room has not.</summary>
        private static void UseNew(ScreenStage stage, InteractableKind kind)
        {
            var thing = new UnityEngine.GameObject("Thing").AddComponent<WorldInteractable>();
            thing.kind = kind;
            stage.Game.TriggerWorldInteractableForTests(thing);
            UnityEngine.Object.DestroyImmediate(thing.gameObject);
        }
    }
}
#endif
