using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The proving bench (`mind.bulk`) with the library of the doctrines: what a mind of the player does against another one over many matches, the runs
    /// with their reports, and the text of a doctrine. Nothing tells when a run is over, so there is a button to ask.
    /// </summary>
    public sealed partial class TacSimMindTerminal
    {
        private const string BenchFeed = "mind.bulk";
        private const float BenchRowHeight = 38f, ReportLine = 16f;
        private const int LettersOnALine = 100;
        private const int FewestGames = 10, MostGames = 100, MostPerSide = 6;

        private readonly PortFeedPane _provingFeed = new PortFeedPane(BenchFeed, PortFeedStore.WholeFrame), _reportFeed = new PortFeedPane(BenchFeed, PortFeedStore.WholeFrame);
        private readonly List<PooledActionRow> _benchRows = new List<PooledActionRow>();
        private readonly List<string> _doctrineLines = new List<string>();
        private GameObject _benchPane;
        private Transform _benchRowsContainer;
        private Text _benchSummaryText, _scenarioLabel, _doctrineLabel;
        private InputField _benchMindInput, _benchOpponentInput;
        private Button _proveBtn;
        /// <summary>The run and the page of the report that is open, or null.</summary>
        private JsonNode _reportOf;
        private int _scenario = 1, _benchGames = 30, _perSide = 1, _doctrine;
        private string _doctrineAsked, _benchDrawnFrom;
        private float _doctrineUntil = -1f;

        private static string Scenario(int at) => TacSimEconomyParsers.MindProvingScenarios[at];
        private static string Doctrine(int at) => TacSimEconomyParsers.MindDoctrinePresets[at];
        private PortSectionView ProvingView => _provingFeed.View(PortFeedStore.WholeFrame);
        private List<JsonNode> ProvingRuns => ProvingView.Data?["runs"].AsArray() ?? new List<JsonNode>();
        private string ProveCommand => TacSimEconomyParsers.FormatMindProveCommand(_benchMindInput.text, _benchOpponentInput.text, _benchGames, Scenario(_scenario), _perSide);

        /// <summary>Each row of the bench as it reads, with its buttons.</summary>
        internal IReadOnlyList<string> BenchRowsForTests => _benchRows.Where(row => row.Root.activeSelf)
            .Select(row => string.Join(" | ", new[] { row.Label }.Concat(new[] { (row.BtnA, row.BtnALabel), (row.BtnB, row.BtnBLabel), (row.BtnC, row.BtnCLabel) }.Where(one => one.Item1.gameObject.activeSelf).Select(one => one.Item2)).Select(text => text.text))).ToList();
        internal string BenchSummaryForTests => _benchSummaryText.text;
        internal void PressBenchForTests(int row, string label) => _benchRows[row].Root.GetComponentsInChildren<Button>().Single(button => button.GetComponentInChildren<Text>().text == label).onClick.Invoke();

        /// <summary>How many matches, and how many on each side. The window has no boxes for these two, and a test can ask for others.</summary>
        internal void SetBenchForTests(int scenario, int games, int perSide, int doctrine)
        {
            (_scenario, _benchGames, _perSide, _doctrine) = (scenario, Mathf.Clamp(games, FewestGames, MostGames), Mathf.Clamp(perSide, 1, MostPerSide), doctrine);
            LabelBench();
        }

        private void BuildBenchPane(Transform parent)
        {
            _benchRows.Clear();
            _benchDrawnFrom = null;
            _benchPane = CreatePanel(parent, "ProvingBenchPane", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 40f), new Vector2(-16f, -92f), Color.clear);
            var bar = CreateRow(_benchPane.transform, "MindProveRow", -36f, 0f);
            _benchMindInput = CreateMiniInput(bar, "Your mind", string.Empty);
            _benchOpponentInput = CreateMiniInput(bar, "Opponent", "Standard/Line");
            _scenarioLabel = CreateBtn(bar, "Scenario", new Color(0.22f, 0.34f, 0.48f), () =>
            {
                _scenario = (_scenario + 1) % TacSimEconomyParsers.MindProvingScenarios.Length;
                LabelBench();
            }).GetComponentInChildren<Text>();
            _proveBtn = CreateBtn(bar, "Prove", new Color(0.16f, 0.46f, 0.40f), PressProve);
            _doctrineLabel = CreateBtn(bar, "Doctrine", new Color(0.24f, 0.30f, 0.46f), () =>
            {
                _doctrine = (_doctrine + 1) % TacSimEconomyParsers.MindDoctrinePresets.Length;
                LabelBench();
            }).GetComponentInChildren<Text>();
            CreateBtn(bar, "Read Doctrine", new Color(0.20f, 0.36f, 0.50f), ReadDoctrine);
            CreateBtn(bar, "Refresh Runs", new Color(0.16f, 0.36f, 0.48f), _provingFeed.Refresh);
            _benchSummaryText = CreateTxt(_benchPane.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.82f, 0.92f, 1f));
            SetRect(_benchSummaryText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -62f), new Vector2(-4f, -40f));
            _benchRowsContainer = CreateScrollListArea(_benchPane.transform, "BenchRowsViewport", -66f);
            LabelBench();
        }

        private void LabelBench()
        {
            _scenarioLabel.text = $"{Scenario(_scenario)} {_perSide}v{_perSide}";
            _doctrineLabel.text = $"Doctrine: {Doctrine(_doctrine)}";
        }

        // ---- What it asks for -------------------------------------------------------------------------------------------

        private void FollowBench()
        {
            bool on = IsTerminalOpen && ActiveTab == MindTerminalTab.Bench;
            _provingFeed.Follow(on, _ws?.PortFeeds);
            _reportFeed.Follow(on && _reportOf != null, _ws?.PortFeeds, _reportOf);
        }

        private void CloseBench()
        {
            _provingFeed.Close();
            _reportFeed.Close();
        }

        /// <summary>Opens a page of the report on this run.</summary>
        private void ShowReport(long run, long page)
        {
            _reportOf = JsonNode.NewObject();
            _reportOf["run"] = JsonNode.FromLong(run);
            _reportOf["page"] = JsonNode.FromLong(page);
            FollowBench();
            ShowBench();
        }

        private void ForgetBench()
        {
            (_reportOf, _doctrineAsked, _doctrineUntil) = (null, null, -1f);
            _doctrineLines.Clear();
            FollowBench();
            if (_benchMindInput == null) return;
            _benchMindInput.text = string.Empty;
            _benchOpponentInput.text = "Standard/Line";
            ShowBench();
        }

        // ---- What it sends ----------------------------------------------------------------------------------------------

        private void SendBench(string command)
        {
            if (_ws == null) return;
            _ws.SendLine(command);
            SetStatus($"> {command}");
            // The refusal of a run is a line of the game alone.
            _berthAnswerUntil = Time.realtimeSinceStartup + BerthAnswerSeconds;
            _provingFeed.Refresh();
        }

        private void PressProve()
        {
            string command = ProveCommand;
            if (command.Length == 0)
            {
                SetStatus("Name your mind and the one that it is to meet.");
                return;
            }
            InvokeWithTwoClickConfirm(command, _proveBtn.GetComponentInChildren<Text>(), "Prove", "CONFIRM RUN", $"{command}: click CONFIRM RUN.", () => SendBench(command));
        }

        private void ReadDoctrine()
        {
            if (_ws == null) return;
            _doctrineLines.Clear();
            _doctrineAsked = Doctrine(_doctrine);
            _doctrineUntil = Time.realtimeSinceStartup + BerthAnswerSeconds;
            string command = TacSimEconomyParsers.FormatMindDoctrineCommand(_doctrineAsked);
            _ws.SendLine(command);
            SetStatus($"> {command}");
            ShowBench();
        }

        /// <summary>The text of a doctrine comes in lines of the game, and only right after it was asked for.</summary>
        private void HearBench(string line)
        {
            if (_doctrineAsked == null || !IsTerminalOpen || ActiveTab != MindTerminalTab.Bench || Time.realtimeSinceStartup > _doctrineUntil || string.IsNullOrWhiteSpace(line) || line.IndexOf(" says, \"", StringComparison.Ordinal) >= 0) return;
            _doctrineLines.Add(line.TrimEnd());
            ShowBench();
        }

        // ---- What it shows ----------------------------------------------------------------------------------------------

        private void ShowBench()
        {
            if (_benchRowsContainer == null || !IsTerminalOpen || ActiveTab != MindTerminalTab.Bench) return;
            var view = ProvingView;
            string page = _reportOf == null ? null : $"{_reportFeed.View(PortFeedStore.WholeFrame).Notice}\n{_reportFeed.View(PortFeedStore.WholeFrame).Data?["report"].ToJson()}\n{_reportOf.ToJson()}";
            string from = $"{view.Notice}\n{view.Data?["runs"].ToJson()}\n{page}\n{string.Join("\n", _doctrineLines)}";
            // An answer that changes nothing leaves a button that waits for its second press alone.
            if (from == _benchDrawnFrom) return;
            _benchDrawnFrom = from;
            _twice.Disarm();
            _benchSummaryText.text = view.Notice ?? (!view.Data["runs"].IsArray ? TacSimFeedWords.UnknownList : ProvingRuns.Count == 0 ? "No retained proving runs." : "Proving runs");
            int used = 0;
            foreach (var run in ProvingRuns) DrawRun(RowOfBench(used++), run);
            if (_reportOf != null) DrawReport(RowOfBench(used++));
            if (_doctrineLines.Count > 0) DrawText(RowOfBench(used++), $"[DOCTRINE {_doctrineAsked}]\n{string.Join("\n", _doctrineLines)}");
            for (int i = used; i < _benchRows.Count; i++) _benchRows[i].Root.SetActive(false);
        }

        private PooledActionRow RowOfBench(int at)
        {
            if (at == _benchRows.Count) _benchRows.Add(CreatePooledActionRow(_benchRowsContainer, $"BenchRow_{at}", BenchRowHeight));
            var row = _benchRows[at];
            row.Root.SetActive(true);
            // What a mind or a doctrine is called is the word of a player.
            row.Label.supportRichText = false;
            return row;
        }

        private static void SizeRow(PooledActionRow row, float height) => row.Root.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, height);

        private void DrawRun(PooledActionRow row, JsonNode run)
        {
            SizeRow(row, BenchRowHeight);
            row.Label.rectTransform.offsetMax = new Vector2(-296f, -2f);
            string id = run.Str("run"), state = run.Str("state", TacSimFeedWords.Unknown);
            string minutes = run["charged_unit_ms"].IsNumber ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}", run.Long("charged_unit_ms") / 60_000.0) : TacSimFeedWords.Unknown;
            row.Label.text = $"[PROVE #{id}] {state.Replace('_', ' ')} · {run.Str("games", TacSimFeedWords.Unknown)} games · {minutes} unit-min";
            Action Asks(Text label, string idle, string command) => () => InvokeWithTwoClickConfirm(command, label, idle, "CONFIRM", $"{command}: click CONFIRM.", () => SendBench(command));
            BindRowButton(row.BtnA, row.BtnALabel, "REPORT", state == "complete" ? () => ShowReport(run.Long("run"), 1) : (Action)null, out row.ActA);
            BindRowButton(row.BtnB, row.BtnBLabel, "CANCEL", run.Bool("can_cancel") && state != "cancel_requested" ? Asks(row.BtnBLabel, "CANCEL", TacSimEconomyParsers.FormatMindCancelCommand(id)) : null, out row.ActB);
            BindRowButton(row.BtnC, row.BtnCLabel, "FORGET", run.Bool("can_forget") ? Asks(row.BtnCLabel, "FORGET", TacSimEconomyParsers.FormatMindForgetCommand(id)) : null, out row.ActC);
        }

        private void DrawText(PooledActionRow row, string words)
        {
            // A long line wraps.
            SizeRow(row, Mathf.Max(BenchRowHeight, 12f + ReportLine * words.Split('\n').Sum(line => 1 + line.Length / LettersOnALine)));
            row.Label.rectTransform.offsetMax = new Vector2(-204f, -2f);
            row.Label.text = words;
            BindRowButton(row.BtnA, row.BtnALabel, "A", null, out row.ActA);
            BindRowButton(row.BtnB, row.BtnBLabel, "B", null, out row.ActB);
            BindRowButton(row.BtnC, row.BtnCLabel, "C", null, out row.ActC);
        }

        private void DrawReport(PooledActionRow row)
        {
            var asked = _reportFeed.View(PortFeedStore.WholeFrame);
            var report = asked.Data?["report"] ?? JsonNode.Null;
            string title = $"[REPORT #{_reportOf.Str("run")} P{_reportOf.Str("page")}";
            if (!report.IsObject)
            {
                DrawText(row, $"{title}] {asked.Notice ?? TacSimFeedWords.Unknown}");
                return;
            }
            var lines = report["lines"].AsArray() ?? new List<JsonNode>();
            long page = report.Long("page"), pages = report.Long("pages");
            DrawText(row, $"{title}/{pages}] {(lines.Count > 0 ? string.Join("\n", lines.ConvertAll(line => line.AsString(string.Empty))) : "(empty page)")}");
            if (page > 1) BindRowButton(row.BtnB, row.BtnBLabel, "PAGE BACK", () => ShowReport(report.Long("run"), page - 1), out row.ActB);
            if (page < pages) BindRowButton(row.BtnC, row.BtnCLabel, "NEXT PAGE", () => ShowReport(report.Long("run"), page + 1), out row.ActC);
        }
    }
}
