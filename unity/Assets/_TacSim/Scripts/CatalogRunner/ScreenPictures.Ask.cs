#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>The pictures of questions of the game, and the Co-op desk.</summary>
    internal static partial class ScreenPictures
    {
        // What the scenes of the game ask (`mush-scenes/src/commands.rs`).
        private const string Sealed = "Nadia Okafor-Sato sealed the outcome of scene #12 as \"The factor signs, and the ice goes to Stickney\". Do you agree?";
        private const string YourTurn = "It has been your turn in scene #12 for 10 minutes. Pass, or hold it?";
        private const string Ended = "Nadia Okafor-Sato ended scene #14. Do you agree with ending it here?";
        private const string BargeName = "Drift Barge 31", NameTaken = "The Registry already lists a Dray by that name.";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] AskPictures() => new[]
        {
            new ScreenPicture
            {
                Id = "main-ask-waits", At = "StationWalk", Words = "A QUESTION FOR YOU · 2 MORE", Before = SevenOffers,
                Go = Ways(AtAskingTime, OfferThem, stage =>
                {
                    stage.Ask("choice", YourTurn, 2, 13.6, ("pass", "Pass"), ("hold", "Hold"));
                    stage.Ask("confirm", Sealed, 1, 8.6);
                    stage.Ask("confirm", Ended, 3, 14.6);
                }),
            },
            new ScreenPicture
            {
                Id = "main-ask-options", At = "question", Words = "Do not answer", Go = Ways(stage => stage.Ask("choice", YourTurn, 1, 12.6, ("pass", "Pass"), ("hold", "Hold")), PressAnswer),
            },
            new ScreenPicture
            {
                Id = "main-ask-helm", Room = "underWay", At = "ShipHelmSeated", Words = "A QUESTION FOR YOU · 8 MIN LEFT",
                Before = stage => { InSpace(stage); SevenOffers(stage); },
                Go = Ways(Press("Take helm"), AtAskingTime, PushOffers, stage =>
                {
                    stage.Ask("confirm", Ended, 1, 8.6);
                    stage.Ask("choice", YourTurn, 2, 13.6, ("pass", "Pass"), ("hold", "Hold"));
                }),
            },
            new ScreenPicture
            {
                Id = "main-ask-over", At = "question", Words = "The time is up. The game went on without your answer.",
                Go = Ways(stage => stage.Ask("confirm", Ended, 1, 1.6), PressAnswer, stage =>
                {
                    stage.At(stage.Server.Client.ServerNow.Value + 100.0);
                    stage.Server.Client.PumpMainThread();
                    stage.Hud.TakeOverQuestions();
                }),
            },
            new ScreenPicture { Id = "coop-sign-on", Room = "registry", At = "coop", Words = $"Sign on as {BargeName}", Before = AtTheCoop, Go = Ways(OpenCoop, NameTheShip) },
            new ScreenPicture
            {
                Id = "coop-sign-on-armed", Room = "registry", At = "coop", Words = $"Press again to send: signs on with the {BargeName}", Before = AtTheCoop,
                Go = Ways(OpenCoop, NameTheShip, SignOn),
            },
            new ScreenPicture
            {
                Id = "coop-sign-on-refused", Room = "registry", At = "coop", Words = NameTaken, Before = AtTheCoop,
                Go = Ways(OpenCoop, NameTheShip, SignOn, stage =>
                {
                    SignOn(stage);
                    stage.Tell("sys", JsonNode.Parse($@"[{{""text"":""{NameTaken}"",""tag"":""error""}}]"));
                }),
            },
            new ScreenPicture
            {
                Id = "coop-sign-on-off", Room = "registry", At = "coop", Words = $"Sign on as {BargeName}",
                Before = stage =>
                {
                    AtTheCoop(stage);
                    var offer = stage.Server.Frames["port.finance"]["coop_offer"];
                    offer["can_enroll"] = JsonNode.FromBool(false);
                    offer["enroll_blocked_text"] = JsonNode.FromString("The Co-op has no Dray free to charter. The Trust has a Dray on order at Stickney Yards, due at Ceres in 41 IC days.");
                    offer["ship_class"] = offer["cargo_limit_kg"] = JsonNode.Null;
                    offer["free_ship_count"] = JsonNode.FromLong(0);
                },
                Go = Ways(OpenCoop, NameTheShip),
            },
            new ScreenPicture { Id = "coop-signed", Room = "registry", At = "coop", Words = $"Charter active · {BargeName} · FPC-D-0401", Before = HasSigned, Go = Ways(OpenCoop) },
        };

        /// <summary>Before what has an end by the same clock, which a question would move on.</summary>
        private static void AtAskingTime(ScreenStage stage) => stage.At(ScreenStage.FirstAsk);

        private static void PressAnswer(ScreenStage stage)
        {
            ScreenStage.AMoment();
            stage.PressNamed("QuestionAnswer");
        }

        private static void OpenCoop(ScreenStage stage) => stage.Game.ExecutePlayerCommand("ui:open_coop_enrol");

        private static void NameTheShip(ScreenStage stage) => stage.Hud.CoopDesk.Field.Input.text = BargeName;

        private static void SignOn(ScreenStage stage)
        {
            ScreenStage.AMoment();
            stage.Hud.CoopPanel.Press("Sign on");
        }

        /// <summary>A player without a ship stands in the Registry before Ilse, and the first step of the tour sends them there.</summary>
        private static void AtTheCoop(ScreenStage stage)
        {
            stage.Parts["rooms"]["registry"] = JsonNode.Parse($@"{{""id"":""#115"",""name"":""Registry & Co-op Desk"",""desc"":[{{""text"":""Two counters share one room and do not share a style.""}}],
                ""contents"":[{{""id"":""#318"",""name"":""{Ilse}"",""kind"":""npc""}}],""exits"":[{{""name"":""Arrivals"",""aliases"":[""s""]}}],
                ""ambient"":{{""atlas"":{{""pack"":""neighborhood.ceres_freeport"",""entry"":""room.c05_registry""}},""occupants"":{{""players"":[],""npcs"":[""#318""],""things"":[],""dormant"":[]}},
                ""ic_time"":{{""text"":""22:59, 12 March 2350""}}}}}}");
            var frames = stage.Server.Frames;
            frames["port.trade"]["ship"] = JsonNode.Null;
            frames["port.finance"]["coop"] = JsonNode.Null;
            var offer = frames["port.finance"]["coop_offer"];
            foreach (var (key, value) in new[]
            {
                ("can_enroll", JsonNode.FromBool(true)), ("enroll_blocked_text", JsonNode.Null), ("pays_stake", JsonNode.FromBool(true)), ("free_ship_count", JsonNode.FromLong(8)),
            }) offer[key] = value;
            HasPapersToSign(stage, isSigned: false);
        }

        private static void HasPapersToSign(ScreenStage stage, bool isSigned)
        {
            const string quest = @"""tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll""", title = @"""First Papers at the Registry""";
            string yes = isSigned ? "true" : "false";
            if (isSigned)
                stage.Server.Frames["tacsim.marks"]["marks"].AsArray().Add(JsonNode.Parse(
                    $@"{{""category"":""guided"",""command"":""+quest/finish #318"",""count"":1,""marker"":""turn_in"",""npc_id"":""#318"",""npc_name"":""{Ilse}"",""quest_key"":{quest},""title"":{title}}}"));
            stage.Server.Frames["tacsim.quests"] = JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":{quest},""title"":{title},""category"":""guided"",
                ""giver_id"":""#331"",""giver_name"":""Maren Halvorsen"",""turn_in_id"":""#318"",""turn_in_name"":""{Ilse}"",""can_finish_now"":{yes},""ready_to_finish"":{yes},""finish_cmd"":""+quest/finish #318"",
                ""next_step"":""Enroll with the Co-op"",""next_room_entry"":""room.c05_registry"",""next_room_name"":""Registry & Co-op Desk"",""checkpoints"":[{{""id"":""enroll_coop"",
                ""title"":""Enroll in the Belt Co-op"",""instructions"":""Sign on at the desk with a name for your ship: +coop/enroll <ship name>."",""checked"":{yes},""live_ready"":{yes},
                ""room_entry"":""room.c05_registry"",""room_name"":""Registry & Co-op Desk"",""objective"":{{""kind"":""coop_enrolment""}}}}]}}]}}");
        }

        /// <summary>The charter is signed, the ship lies in the gallery, and Ilse takes the quest in.</summary>
        private static void HasSigned(ScreenStage stage)
        {
            AtTheCoop(stage);
            HasPapersToSign(stage, isSigned: true);
            var frames = stage.Server.Frames;
            var ship = frames["port.trade"]["ship"] = RecordedPortServer.Sample("port_trade.json")["ship"];
            var mine = frames["port.finance"]["coop"] = RecordedPortServer.Sample("port_finance.json")["coop"];
            mine["hull_id"] = ship["hull_id"];
            mine["hull_name"] = ship["hull_name"] = JsonNode.FromString(BargeName);
            mine["mark"] = JsonNode.FromString("FPC-D-0401");
            var offer = frames["port.finance"]["coop_offer"];
            offer["can_enroll"] = JsonNode.FromBool(false);
            offer["enroll_blocked_text"] = JsonNode.FromString("The Registry already has you on its books: the Co-op charters each pilot one Dray at a time.");
            offer["pays_stake"] = JsonNode.FromBool(false);
            offer["free_ship_count"] = JsonNode.FromLong(7);
        }
    }
}
#endif
