#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the tracker, the pill of a scene, and the badges on the deck map.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] TrackerPictures() => new[]
        {
            new ScreenPicture
            {
                Id = "main-tracker-offer", At = "StationWalk", Words = "Maren Halvorsen offers a quest. It is optional.", Before = stage => Quests(stage),
                Go = Ways(stage => stage.StandIn("ceres_freeport", "room.c03_arrivals"), stage =>
                {
                    Quests(stage, offered: Tour(1, "First Papers at the Registry", "Maren Halvorsen", "Ilse Oduya-Brandt"));
                    stage.Push("tacsim.quests", stage.Server.Frames["tacsim.quests"]);
                }),
            },
            new ScreenPicture
            {
                Id = "main-tracker-next-port", At = "StationWalk", Words = "Sail to Stickney Yards",
                Before = stage =>
                {
                    Quests(stage, done: 7);
                    // The ship has what the flight needs, so nothing has to be bought here first.
                    var hold = stage.Server.Frames["port.trade"]["ship"]["stowage"];
                    hold["stores_days"] = JsonNode.FromLong(40);
                    hold["tank_kg"] = JsonNode.FromLong(70_000);
                },
            },
            new ScreenPicture { Id = "main-tracker-finished", At = "StationWalk", Words = "The whole corridor is yours to chart.", Before = stage => Quests(stage, done: 8) },
            // The steps go away then, and the title stays. The badge of the Journal and the map still lead on.
            new ScreenPicture { Id = "main-tracker-small", At = "StationWalk", Words = "Someone at the next table", Before = stage => Quests(stage, done: 6, active: SomeoneAtTheNextTable), Go = Ways(Named(TacSimTrackerPanel.SizeButton), Named(TacSimTrackerPanel.NextButton)) },
            new ScreenPicture { Id = "main-map-steps", At = "StationWalk", Words = "Have at least 10 provisions aboard", Before = stage => Quests(stage, done: 2, active: FitOut) },
        };

        private static readonly string[] TourKeys = { "01_coop_enroll", "05_refit_prospector", "08_preflight", "06_surface_mining", "07_sell_mined_ore", "02_provisions_fuel", "03_metals_delivery", "04_return_haul" };

        private static string Tour(int step, string title, string giver, string taker, string more = "") =>
            $@"{{""key"":""tacsim.quests.guided_onboarding/quest.guide_{TourKeys[step - 1]}"",""title"":""{title}"",""category"":""guided"",""giver_id"":""#326"",""giver_name"":""{giver}"",
                ""turn_in_id"":""#326"",""turn_in_name"":""{taker}"",""allow_restart"":true,""accept_cmd"":""+quest/accept #326=1.a""{more}}}";

        /// <summary>What Rosalind Qureshi-Mbeki asks for in step 3: of its four steps the license can be got anywhere, and the fuel is aboard.</summary>
        private static string FitOut
        {
            get
            {
                string Step(string id, string title, string room, string name, string objective, bool ready = false) =>
                    $@"{{""id"":""{id}"",""title"":""{title}"",""room_entry"":""{room}"",""room_name"":""{name}"",""checked"":false,""live_ready"":{(ready ? "true" : "false")},""also_rooms"":[],""objective"":{objective}}}";
                string Buys(string good, int much) => $@"{{""kind"":""market_purchase"",""market"":""ceres"",""commodity"":""{good}"",""quantity"":{much}}}";
                return Tour(3, "Fit Out for the Surface", "Rosalind Qureshi-Mbeki", "Rosalind Qureshi-Mbeki",
                    @",""next_step"":""Get a prospecting license"",""next_room_entry"":""room.c07_exchange"",""next_room_name"":""Exchange Hall"",""checkpoints"":[" + string.Join(",",
                        Step("get_license", "Get a prospecting license", "room.c07_exchange", "Exchange Hall", @"{""kind"":""prospecting_license""}"),
                        Step("lease_rig", "Lease a rig into your bay", "room.c07_exchange", "Exchange Hall", @"{""kind"":""rig_aboard""}"),
                        Step("buy_provisions", "Have at least 10 provisions aboard", "room.c08_chandlery", "Co-op Chandlery", Buys("provisions", 10)),
                        Step("buy_propellant", "Have at least 5 tonnes of propellant aboard", "room.c07_exchange", "Exchange Hall", Buys("propellant", 5), ready: true)) + "]");
            }
        }

        /// <summary>An optional quest beside the tour, whose next step waits in another room.</summary>
        private const string SomeoneAtTheNextTable = @"{""key"":""tacsim.quests.first_steps/quest.ma_connections"",""title"":""Someone at the next table"",""category"":""optional"",
            ""giver_name"":""Yusra \""Ma\"" Petrossian"",""turn_in_name"":""Yusra \""Ma\"" Petrossian"",""next_step"":""Meet Nadia and learn her public route"",
            ""next_room_entry"":""room.c10_slack_line"",""next_room_name"":""The Slack Line"",""checkpoints"":[
            {""id"":""meet_nadia"",""title"":""Meet Nadia and learn her public route"",""room_entry"":""room.c10_slack_line"",""room_name"":""The Slack Line"",""checked"":false,""live_ready"":false,""also_rooms"":[],""objective"":{""kind"":""contact""}}]}";

        /// <summary>The quests of a player who has done so many steps of the tour.</summary>
        private static void Quests(ScreenStage stage, int done = 0, string active = "", string offered = "")
        {
            string completed = string.Join(",", TourKeys.Take(done).Select((key, at) =>
                $@"{{""key"":""tacsim.quests.guided_onboarding/quest.guide_{key}"",""title"":""{TacSimQuestJournal.TourTitleOf(at + 1)}"",""category"":""guided""}}"));
            stage.Server.Frames["tacsim.quests"] = JsonNode.Parse($@"{{""schema"":1,""active"":[{active}],""available"":[{offered}],""completed"":[{completed}]}}");
        }
    }
}
#endif
