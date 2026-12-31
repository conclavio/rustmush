#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System.Linq;
using TacSim.Core;

namespace TacSim.Tests
{
    /// <summary>The pictures of the Journal.</summary>
    internal static partial class ScreenPictures
    {
        private const string JournalTour = "tacsim.quests.guided_onboarding/quest.";

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] JournalPictures() => new[]
        {
            new ScreenPicture
            {
                Id = "quests-log-plan", At = "quests", Words = "Drift Barge 31 charter", Before = PlanAndCharterOfANewCaptain, Go = Ways(Named("Nav_Journal")),
            },
            new ScreenPicture
            {
                Id = "quests-log-here", At = "quests", Words = "QUEST OFFERED · OPTIONAL",
                Go = Ways(Named("Nav_Journal"), stage => stage.Hud.QuestJournal.SelectQuestSubTab("available")),
            },
            new ScreenPicture
            {
                Id = "quests-log-completed", At = "quests", Words = "Corridor Captain", Before = TheTourIsDone,
                Go = Ways(Named("Nav_Journal"), stage => stage.Hud.QuestJournal.SelectQuestSubTab("completed")),
            },
        };

        internal const long FirstDepartureBy = 6 * 86_400 + 14 * 3_600 + 1_800;

        /// <summary>A quest of the tour of which one step is met, a quest that waits elsewhere, a plan that is held, and a charter before the first departure.</summary>
        internal static void PlanAndCharterOfANewCaptain(ScreenStage stage)
        {
            stage.Server.Frames["tacsim.quests"] = JsonNode.Parse($@"{{""schema"":1,""room_id"":""#110"",""room_name"":""Exchange Hall"",""available"":[],""completed"":[],""active"":[
                {{""key"":""{JournalTour}guide_08_preflight"",""title"":""Fit Out for the Surface"",""category"":""guided"",""giver_name"":""Rosalind Qureshi-Mbeki"",""turn_in_name"":""Rosalind Qureshi-Mbeki"",
                 ""next_step"":""Get a prospecting license"",""next_room_entry"":""room.c07_exchange"",""next_room_name"":""Exchange Hall"",""checkpoints"":[
                 {JournalStep("license", "Get a prospecting license", "prospecting_license", "room.c07_exchange", "Exchange Hall")},
                 {JournalStep("rig", "Lease a rig into your bay", "rig_aboard", "room.c07_exchange", "Exchange Hall")},
                 {JournalStep("food", "Have at least 10 provisions aboard", "market_purchase", "room.c08_chandlery", "Co-op Chandlery")},
                 {JournalStep("fuel", "Have at least 5 tonnes of propellant aboard", "market_purchase", "room.c07_exchange", "Exchange Hall", isReady: true)}]}},
                {{""key"":""tacsim.quests.first_steps/quest.ma_connections"",""title"":""Someone at the next table"",""category"":""optional"",""giver_name"":""Yusra \""Ma\"" Petrossian"",""turn_in_name"":""Nadia Santos"",
                 ""next_step"":""Meet Nadia and learn her public route"",""next_room_entry"":""room.c10_slack_line"",""next_room_name"":""The Slack Line"",""checkpoints"":[
                 {JournalStep("note", "Take the name from Ma", "speak", "room.c10_slack_line", "The Slack Line", isRecorded: true)},
                 {JournalStep("meet", "Meet Nadia and learn her public route", "speak", "room.c10_slack_line", "The Slack Line")}]}}]}}");
            // Of the samples of the feeds, for the ship of this picture.
            var fleet = stage.Server.Frames["port.fleet"];
            fleet["hulls"] = JsonNode.Parse(RecordedPortServer.Sample("port_fleet_held.json")["hulls"].ToJson().Replace("Salt Moth", "Drift Barge 31").Replace("\"#3\"", "\"#449\""));
            var finance = stage.Server.Frames["port.finance"];
            var coop = finance["coop"].Clone();
            coop["hull_name"] = JsonNode.FromString("Drift Barge 31");
            coop["mark"] = JsonNode.FromString("FPC-D-0401");
            coop["buyout_gap_minor"] = JsonNode.FromLong(6_520_000);
            // The frames of the recorded server come in the first seconds of 1970. She has to depart within 6 days and 14 hours.
            coop["leased_utc"] = JsonNode.FromLong(FirstDepartureBy - 604_800);
            finance["coop"] = coop;
        }

        private static string JournalStep(string id, string title, string kind, string entry, string room, bool isReady = false, bool isRecorded = false) =>
            $@"{{""id"":""{id}"",""title"":""{title}"",""room_entry"":""{entry}"",""room_name"":""{room}"",""checked"":{(isRecorded ? "true" : "false")},""live_ready"":{(isReady ? "true" : "false")},""also_rooms"":[],""objective"":{{""kind"":""{kind}""}}}}";

        /// <summary>All eight steps are done, with the closing words that the server sends.</summary>
        internal static void TheTourIsDone(ScreenStage stage)
        {
            var quests = RecordedPortServer.InRepository("crates/tacsim/content/quests/guided_onboarding.json")["entries"].AsObject()
                .Select(entry => (Key: $"tacsim.quests.guided_onboarding/{entry.Key}", Quest: entry.Value["def"]))
                .Where(one => TacSim.UI.TacSimQuestJournal.GuidedStepNumber(one.Key) > 0)
                .OrderByDescending(one => TacSim.UI.TacSimQuestJournal.GuidedStepNumber(one.Key));
            var completed = JsonNode.NewArray();
            foreach (var (key, quest) in quests)
                completed.Add(RecordedPortServer.Object(("key", JsonNode.FromString(key)), ("title", quest["title"]), ("category", JsonNode.FromString("guided")),
                    ("completion", quest["completion"]), ("reward_summary", quest["reward_summary"]), ("completed_at_utc", JsonNode.FromLong(1_797_900_000 + TacSim.UI.TacSimQuestJournal.GuidedStepNumber(key)))));
            var frame = JsonNode.Parse(@"{""schema"":1,""room_id"":""#110"",""room_name"":""Exchange Hall"",""available"":[],""active"":[]}");
            frame["completed"] = completed;
            stage.Server.Frames["tacsim.quests"] = frame;
        }
    }
}
#endif
