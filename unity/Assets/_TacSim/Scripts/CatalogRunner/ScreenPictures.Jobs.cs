#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The pictures of the tab Jobs &amp; crew: the board and the jobs in hand.</summary>
    internal static partial class ScreenPictures
    {
        private const string JobsFeed = "port.jobs";

        private static ScreenPicture Jobs(string id, string words, Action<ScreenStage> before = null) => Trade(id, "Jobs", words, words, before, "TradeTab_Jobs");

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] JobsPictures() => new[]
        {
            OfJobs("trade-jobs", TacSimJobsSection.Board, "Press again to send: takes the haul of 3 t", InOrder, OneAct("job:haul:19:take")),
            OfJobs("jobs-escort", TacSimJobsSection.Board, "Press again to send: takes the escort of Poster Moth", stage =>
            {
                InOrder(stage);
                // Made: the recorded ones pay too little for a bond.
                WithFields(JobOf(stage, "board", "17"), @"{""pay_minor"":1200000,""pay_text"":""12000.00cr"",""bond_minor"":240000,""bond_text"":""2400.00cr""}");
            }, Named("JobsKind_escort"), Settles, stage => stage.Hud.JobsBoard.PickGuard("escort:17", "#468"), OneAct("job:escort:17:take")),
            OfJobs("jobs-long", TacSimJobsSection.Board, "32 of 35 shown", FullBoard, Named("JobsKind_haul")),
            OfJobs("jobs-mine", TacSimJobsSection.Board, "5 of 9 shown", InOrder, stage => stage.Hud.PickTripTo("stickney"), Named(TacSimJobsBoardView.OnlyMineName)),
            OfJobs("jobs-away", TacSimJobsSection.Board, "you are at no market", stage =>
            {
                FullHoldFeed.StepAboard(stage.Server.Frames["port.trade"]);
                var frame = stage.Server.Frames[JobsFeed];
                foreach (string key in new[] { "port", "port_name", "venue" }) frame[key] = JsonNode.Null;
                frame["board"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false,""record_unreadable"":false,""more_posted"":false,""port"":null,""port_name"":null,""venue"":null}");
            }, Named(TacSimJobsBoardView.BoxName)),
            OfJobs("jobs-other-port", TacSimJobsSection.Board, "Leila Mensah", stage =>
            {
                InOrder(stage);
                // Made: a second job beside the recorded passage, which counts down.
                var board = RecordedPortServer.Sample("port_jobs_passage.json")["board"];
                var survey = JobOf(stage, "board", "kerwan-f").Clone();
                WithFields(survey, @"{""can_take"":true,""take_blocked_text"":null,""term"":{""kind"":""by"",""deadline_ic"":187800},""for_operation"":3}");
                var rows = JsonNode.NewArray();
                foreach (var row in new[] { survey }.Concat(board["rows"].AsArray())) rows.Add(row);
                (board["rows"], board["total"]) = (rows, JsonNode.FromLong(2));
                OfVenue(stage, "stickney", board);
            }, Named(TacSimJobsBoardView.BoxName), Named($"{TacSimJobsBoardView.MenuName}_stickney")),
            OfJobs("jobs-quest", TacSimJobsSection.Board, TacSimJobsCallWords, stage =>
            {
                InOrder(stage);
                // Made: the player has no survey in hand, so each of them can be taken.
                foreach (var row in Rows(stage, "board").Where(row => row.Str("kind") == "survey")) WithFields(row, @"{""can_take"":true,""take_blocked_text"":null}");
                InOrder(stage);
                stage.Server.Frames[JobsFeed]["work"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false,""record_unreadable"":false}");
                stage.Server.Frames["tacsim.quests"] = JsonNode.Parse(SurveyQuest);
            }),
            OfJobs("trade-jobs-work", TacSimJobsSection.InHand, "0 of 256 pockets", MoreWork),
            OfJobs("jobs-withdraw", TacSimJobsSection.InHand, "Press again to send: withdraws the haul of 10 t of water ice", stage =>
            {
                MoreWork(stage);
                WithoutAQuest(stage);
            }, OneAct("job:haul:31:withdraw")),
            Jobs("trade-jobs-crew", "Rook Adeyemi", Take("port.jobs", "port_jobs_crew.json", "crew_for_hire", "crew")),
            Jobs("trade-jobs-passengers", "Leila Mensah"),
            Jobs("trade-jobs-salvage", "[SALVAGE CLAIMS", stage =>
            {
                stage.Take("port.operations", "port_operations_salvage.json", "salvage");
                stage.Take("port.operations", "port_operations_used_hulls.json", "used_hulls");
            }),
        };

        private const string TacSimJobsCallWords = "Show the surveys";
        private const string SurveyQuest = @"{""schema"":1,""available"":[],""completed"":[],""active"":[{""key"":""tacsim.quests.survey_work/quest.qureshi_signed_work"",""title"":""Work worth signing"",
            ""category"":""side"",""giver_name"":""Qureshi"",""turn_in_name"":""Qureshi"",""next_room_entry"":""room.c07_exchange"",""next_room_name"":""Exchange Hall"",""checkpoints"":[
            {""id"":""paid_commission"",""title"":""Complete a survey commission and receive its payment"",""instructions"":"""",""room_entry"":""room.c07_exchange"",""room_name"":""Exchange Hall"",
             ""checked"":false,""live_ready"":false,""objective"":{""kind"":""survey_commission""}}]}]}";

        private static ScreenPicture OfJobs(string id, TacSimJobsSection section, string words, Action<ScreenStage> before, params Action<ScreenStage>[] then) => new ScreenPicture
        {
            Id = id, At = "trade Jobs", Words = words, Before = before, Go = new Action<ScreenStage>[]
            {
                stage =>
                {
                    JobsStandIn.Fill(stage.Hud.Jobs);
                    stage.Hud.OpenJobs(section);
                },
            }.Concat(then).ToArray(),
        };

        private static List<JsonNode> Rows(ScreenStage stage, string list) => stage.Server.Frames[JobsFeed][list]["rows"].AsArray();
        private static JsonNode JobOf(ScreenStage stage, string list, string job) => Rows(stage, list).First(row => row.Str("job") == job);

        /// <summary>The sample was recorded when the server still sorted by pay. Its rows stand here as it sends them now: what can be taken, the time, the kind, the name.</summary>
        private static void InOrder(ScreenStage stage)
        {
            string NameOf(JsonNode row) => row.Str("kind") == "haul" ? row["haul"].Str("good_label") : row.Str("kind") == "escort" ? row["escort"].Str("hull_name", string.Empty) : row.Str("kind") == "retrieval" ? row["retrieval"].Str("hull_name")
                : row.Str("kind") == "survey" ? row["survey"].Str("port_name") : row["poster"].Str("name");
            long TimeOf(JsonNode row) => row["term"]["term_ic_secs"].IsNumber ? row["term"].Long("term_ic_secs") : long.MaxValue;
            var board = stage.Server.Frames[JobsFeed]["board"];
            var rows = JsonNode.NewArray();
            foreach (var row in board["rows"].AsArray().OrderBy(row => row["can_take"].Kind == JsonKind.Bool && !row.Bool("can_take")).ThenBy(TimeOf).ThenBy(row => row.Str("kind"), StringComparer.Ordinal)
                .ThenBy(row => NameOf(row).ToLowerInvariant(), StringComparer.Ordinal)) rows.Add(row);
            board["rows"] = rows;
            // The recorded plan is that of another captain, and the board would say which jobs end at its port.
            foreach (var hull in stage.Server.Frames["port.fleet"]["hulls"]["rows"].AsArray()) hull["orders_plan"] = JsonNode.Null;
        }

        /// <summary>The board of one port, and for every other question what was there before.</summary>
        private static void OfVenue(ScreenStage stage, string venue, JsonNode board) => stage.Server.FramesBy[JobsFeed] = query => query.Str("venue") == venue ? WithBoard(stage, board) : null;

        private static JsonNode WithBoard(ScreenStage stage, JsonNode board)
        {
            var frame = stage.Server.Frames[JobsFeed].Clone();
            frame["board"] = board;
            return frame;
        }

        /// <summary>Made: 41 jobs, of which 35 are hauls. The server sends 32 of each answer.</summary>
        private static void FullBoard(ScreenStage stage)
        {
            InOrder(stage);
            var first = JobOf(stage, "board", "19");
            var hauls = Enumerable.Range(0, 35).Select(i =>
            {
                var row = first.Clone();
                row["job"] = JsonNode.FromString((i + 40).ToString());
                int tonnes = 3 + i % 20;
                WithFields(row["haul"], $@"{{""qty"":{tonnes},""mass_kg"":{tonnes * 1000},""volume_l"":{tonnes * 400}}}");
                row["pay_minor"] = JsonNode.FromLong(tonnes * 6_666L);
                return row;
            }).ToList();
            JsonNode Cut(IEnumerable<JsonNode> all)
            {
                var board = stage.Server.Frames[JobsFeed]["board"].Clone();
                var rows = JsonNode.NewArray();
                foreach (var row in all.Take(32)) rows.Add(row);
                WithFields(board, $@"{{""total"":{all.Count()},""more_posted"":true,""truncated"":true}}");
                board["rows"] = rows;
                return board;
            }
            var ofHauls = Cut(hauls);
            stage.Server.Frames[JobsFeed]["board"] = Cut(hauls.Concat(Rows(stage, "board").Where(row => row.Str("kind") != "haul").Take(6)).ToList());
            stage.Server.FramesBy[JobsFeed] = query => query.Str("kind") == "haul" ? WithBoard(stage, ofHauls) : null;
        }

        /// <summary>Made beside the recorded jobs: a haul that can be handed over, an escort whose time is over, and a haul that the player posted.</summary>
        private static void MoreWork(ScreenStage stage)
        {
            var work = stage.Server.Frames[JobsFeed]["work"];
            long now = stage.Server.Frames[JobsFeed].Long("now_ic");
            var haul = JobOf(stage, "work", "18");
            JsonNode Like(JsonNode row, string fields)
            {
                var made = row.Clone();
                WithFields(made, fields);
                return made;
            }
            var ready = Like(haul, $@"{{""job"":""27"",""can_deliver"":true,""deliver_blocked_text"":null,""deadline_ic"":{now + 187_800},""pay_minor"":15000,""bond_minor"":78000}}");
            WithFields(ready["haul"], @"{""qty"":6,""good"":""industrial_parts"",""good_label"":""yard fittings, crated"",""to"":{""port"":""ceres_port"",""port_name"":""Ceres Freeport"",""venue"":""ceres""}}");
            var posted = Like(haul, $@"{{""job"":""31"",""roles"":[""poster""],""poster"":{{""id"":""#7"",""kind"":""object"",""name"":""Ann""}},""taker"":null,""stage"":""posted"",""stage_text"":""posted, waiting for a hauler"",
                ""deadline_ic"":{now + 1_908_000},""pay_minor"":25000,""bond_minor"":null,""can_deliver"":false,""deliver_blocked_text"":""You carry no haul #31."",""can_withdraw"":true,""withdraw_blocked_text"":null}}");
            WithFields(posted["haul"], @"{""qty"":10,""good"":""volatiles"",""good_label"":""water ice"",""mass_kg"":10000,""volume_l"":11000,""to"":{""port"":""aitken_port"",""port_name"":""Aitken Highport"",""venue"":""luna""}}");
            WithFields(JobOf(stage, "work", "2"), $@"{{""deadline_ic"":{now - 600}}}");
            work["rows"].Add(ready);
            work["rows"].Add(posted);
            work["total"] = JsonNode.FromLong(6);
        }

        /// <summary>Until the other four sections have their pages the tab does not stand, so the pictures of these two fill them. Goes with the last page.</summary>
        private sealed class JobsStandIn : ITacSimDeskPage
        {
            internal static void Fill(TacSimDeskTab tab)
            {
                foreach (string section in Enum.GetNames(typeof(TacSimJobsSection)))
                    if (tab.Host.PageOf(section) == null) tab.Put(section, new JobsStandIn());
            }

            public string Title => string.Empty;
            public string Line => null;
            public string Words => string.Empty;
            public void Draw(Vector2 size) { }
            public void SetShown(bool on) { }
            public void Follow() { }
            public bool Leaves() => false;
            public void Ask() { }
            public void Reset() { }
        }
    }
}
#endif
