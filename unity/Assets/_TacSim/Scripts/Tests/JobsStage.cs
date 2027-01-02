using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The tab Jobs &amp; crew in a whole client beside the recorded server, and its rows by themselves for made answers.</summary>
    internal static class JobsStage
    {
        internal const string Feed = "port.jobs";

        /// <summary>Opens a section of the tab, and forgets what went out until then. Sections without a page have a stand-in.</summary>
        internal static void With(TacSimJobsSection section, Action<ScreenStage> check, Action<ScreenStage> before = null)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "jobs", Before = before });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            Fill(stage);
            stage.Hud.OpenJobs(section);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Commands.Clear();
            stage.Server.Asked.Clear();
            ScreenStage.AMoment();
            check(stage);
        }

        internal static void Fill(ScreenStage stage) => DeskStandIn.Fill(stage.Hud.Jobs, Enum.GetNames(typeof(TacSimJobsSection)).Where(one => stage.Hud.Jobs.Host.PageOf(one) == null).ToList());

        internal static JsonNode Frame(ScreenStage stage) => stage.Server.Frames[Feed];
        internal static void Rows(ScreenStage stage, string section, params JsonNode[] rows)
        {
            var list = Frame(stage)[section];
            list["rows"] = ListOf(rows);
            list["total"] = JsonNode.FromLong(rows.Length);
        }

        internal static JsonNode ListOf(IEnumerable<JsonNode> rows)
        {
            var list = JsonNode.NewArray();
            foreach (var row in rows) list.Add(row);
            return list;
        }

        internal static void Changed(ScreenStage stage, string section)
        {
            if (section == "board") stage.Hud.JobsState.AskAgain(TacSimJobsSection.Board);
            else stage.Server.Change($"{Feed}/{section}");
            stage.Pass(ScreenStage.SettleMs);
        }

        /// <summary>All that the open page says. Words that wrap stand on one line here.</summary>
        internal static string Page(ScreenStage stage) => stage.Hud.Jobs.Host.Words.Replace('\u00a0', ' ');
        internal static IReadOnlyList<string> Board(ScreenStage stage) => stage.Hud.JobsBoard.List.Table.Shown;
        internal static IReadOnlyList<string> InHand(ScreenStage stage) => stage.Hud.JobsInHand.List.Table.Shown;
        /// <summary>What was asked of the jobs since the last time.</summary>
        internal static string[] Asked(ScreenStage stage)
        {
            stage.Pass(ScreenStage.SettleMs);
            var asked = stage.Server.Asked.Where(ask => ask.StartsWith(Feed)).ToArray();
            stage.Server.Asked.Clear();
            return asked;
        }

        internal static TacSimKitButton ActButton(ScreenStage stage, string id) => stage.Hud.Jobs.Body.GetComponentsInChildren<TacSimKitTouch>().Select(one => one.On).FirstOrDefault(one => one?.Id == id && one.Root.gameObject.activeInHierarchy);

        /// <summary>Two presses. The first one sends nothing, and says what the second one does.</summary>
        internal static void PressTwice(ScreenStage stage, string id, string names, string command)
        {
            stage.Server.Commands.Clear();
            MoneyStage.Press(stage, id);
            CollectionAssert.IsEmpty(MoneyStage.Sent(stage), id);
            StringAssert.Contains($"Press again to send: {names}", Page(stage), id);
            MoneyStage.Press(stage, id);
            CollectionAssert.AreEqual(new[] { command }, MoneyStage.Sent(stage), id);
        }

        // ---- Rows by themselves -----------------------------------------------------------------------------------------

        /// <summary>A row of the sample of the server, by its job, with other fields.</summary>
        internal static JsonNode Job(string section, string job, string fields = "{}")
        {
            var row = RecordedPortServer.Sample("port_jobs.json")[section]["rows"].AsArray().Single(one => one.Str("job") == job);
            MoneyStage.Set(row, fields);
            return row;
        }

        internal static JsonNode With(JsonNode row, string part, string fields)
        {
            MoneyStage.Set(row[part], fields);
            return row;
        }

        /// <summary>The game is at second 434, as in the sample.</summary>
        internal static TacSimJobsLook Look(double passed = 0d) => new TacSimJobsLook { Frame = JsonNode.Parse(@"{""now_ic"":434,""now_utc"":1609801200}"), Passed = passed };

        internal static string Says(TacSimKitTableRow row)
        {
            string leads = string.Join(" ", new[] { row.Cells?[0]?.Lead, row.Cells?[0]?.Words }.Where(words => words != null));
            var said = row.Cells == null ? row : row.Copy();
            if (said.Cells != null && said.Cells[0] != null) (said.Cells[0].Words, said.Cells[0].Lead) = (leads, null);
            string part = row.Part is TacSimJobStateOf state ? $"[{state.Says}] " : string.Empty, unit = string.Concat((row.Cells ?? new TacSimKitCell[0]).Select(cell => cell?.Unit).Where(words => words != null).Select(words => $" | {words}"));
            return part + MoneyStage.Says(said) + unit;
        }
    }
}
