using System;
using System.Collections.Generic;
using System.Globalization;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The proving bench (`mind.bulk`) with the doctrine library.</summary>
    public sealed partial class TacSimEconomyPanels
    {
        // The proving bench, with the doctrine library
        private GameObject _benchPanel;
        private InputField _mindDraftInput;
        private InputField _mindOpponentInput;
        private int _mindProveScenarioIndex = 1; // MUSTER
        private int _mindProveGames = 30;
        private int _mindProveTeamSize = 1;
        private int _mindDoctrineIndex;
        private Text _mindProveScenarioBtnLbl;
        private Text _mindDoctrineBtnLbl;
        private Button _mindProveBtn;
        private Button _mindDoctrineReadBtn;
        private Button _mindProvingReportNextBtn;
        private readonly Dictionary<string, Button> _mindProvingCancelBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _mindProvingForgetBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        public bool IsBenchOpen => _benchPanel != null && _benchPanel.activeSelf;
        public int ParsedMindProvingRunCount => ProvingRuns.Count;

        private void BuildBench()
        {
            // The proving bench, with the doctrine library
            _benchPanel = CreatePanel(IndustryTabBody.transform, "MindBenchPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -170f), new Vector2(0f, -132f), new Color(0.06f, 0.12f, 0.22f, 0.96f));
            var benchRow = CreateRow(_benchPanel.transform, "MindProveDoctrineRow", -34f, -4f);
            _mindDraftInput = CreateMiniInput(benchRow, "Your mind", string.Empty);
            _mindOpponentInput = CreateMiniInput(benchRow, "Opponent", "Standard/Line");
            var scenBtn = CreateButton(benchRow, "MUSTER 1v1", new Color(0.22f, 0.34f, 0.48f), () =>
            {
                _mindProveScenarioIndex = (_mindProveScenarioIndex + 1) % TacSimEconomyParsers.MindProvingScenarios.Length;
                if (_mindProveScenarioBtnLbl != null)
                    _mindProveScenarioBtnLbl.text = $"{TacSimEconomyParsers.MindProvingScenarios[_mindProveScenarioIndex]} {_mindProveTeamSize}v{_mindProveTeamSize}";
            });
            _mindProveScenarioBtnLbl = scenBtn.GetComponentInChildren<Text>();
            _mindProveBtn = CreateConfirmButton(
                benchRow,
                "Prove",
                "CONFIRM RUN",
                new Color(0.16f, 0.46f, 0.40f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatMindProveCommand(
                    ResolveEffectiveMindDraft(),
                    _mindOpponentInput != null ? _mindOpponentInput.text : "Standard/Line",
                    _mindProveGames,
                    TacSimEconomyParsers.MindProvingScenarios[_mindProveScenarioIndex],
                    _mindProveTeamSize)),
                sends: () => TacSimEconomyParsers.FormatMindProveCommand(
                        ResolveEffectiveMindDraft(),
                        _mindOpponentInput != null ? _mindOpponentInput.text : "Standard/Line",
                        _mindProveGames,
                        TacSimEconomyParsers.MindProvingScenarios[_mindProveScenarioIndex],
                        _mindProveTeamSize),
                onSent: () => _provingFeed.Refresh());
            var docCycBtn = CreateButton(benchRow, "Doc: Line", new Color(0.24f, 0.30f, 0.46f), () =>
            {
                _mindDoctrineIndex = (_mindDoctrineIndex + 1) % TacSimEconomyParsers.MindDoctrinePresets.Length;
                if (_mindDoctrineBtnLbl != null)
                    _mindDoctrineBtnLbl.text = $"Doc: {TacSimEconomyParsers.MindDoctrinePresets[_mindDoctrineIndex]}";
            });
            _mindDoctrineBtnLbl = docCycBtn.GetComponentInChildren<Text>();
            _mindDoctrineReadBtn = CreateButton(benchRow, "Read Doc", new Color(0.20f, 0.36f, 0.50f), () =>
            {
                _emitCommand?.Invoke(TacSimEconomyParsers.FormatMindDoctrineCommand(TacSimEconomyParsers.MindDoctrinePresets[_mindDoctrineIndex]));
            });
            _benchPanel.SetActive(false);
        }

        public void SetBenchOpen(bool open)
        {
            if (_benchPanel == null) return;
            _benchPanel.SetActive(open);
            BringUp(IndustryDesk.Bench, open);
            UpdateIndustryVerticalLayout();
        }

        public void SetBenchInputsForTests(
            string draftName = "",
            string opponent = "Standard/Line",
            int proveGames = 30,
            int proveScenarioIndex = 1,
            int proveTeamSize = 1,
            int doctrineIndex = 0)
        {
            if (_mindDraftInput != null) _mindDraftInput.text = draftName ?? string.Empty;
            if (_mindOpponentInput != null) _mindOpponentInput.text = opponent ?? string.Empty;
            _mindProveGames = Mathf.Clamp(proveGames, 10, 100);
            _mindProveScenarioIndex = Mathf.Clamp(proveScenarioIndex, 0, TacSimEconomyParsers.MindProvingScenarios.Length - 1);
            _mindProveTeamSize = Mathf.Clamp(proveTeamSize, 1, 6);
            if (_mindProveScenarioBtnLbl != null)
                _mindProveScenarioBtnLbl.text = $"{TacSimEconomyParsers.MindProvingScenarios[_mindProveScenarioIndex]} {_mindProveTeamSize}v{_mindProveTeamSize}";
            _mindDoctrineIndex = Mathf.Clamp(doctrineIndex, 0, TacSimEconomyParsers.MindDoctrinePresets.Length - 1);
            if (_mindDoctrineBtnLbl != null)
                _mindDoctrineBtnLbl.text = $"Doc: {TacSimEconomyParsers.MindDoctrinePresets[_mindDoctrineIndex]}";
        }

        public bool TriggerBenchActionForTests(string action, string runId = "")
        {
            string key = (action ?? string.Empty).Trim().ToLowerInvariant();
            Button btn = key switch
            {
                "mind_prove" => _mindProveBtn,
                "mind_doctrine" => _mindDoctrineReadBtn,
                "report_next" => _mindProvingReportNextBtn,
                "run_cancel" => _mindProvingCancelBtns.TryGetValue(runId ?? string.Empty, out var cb) ? cb : null,
                "run_forget" => _mindProvingForgetBtns.TryGetValue(runId ?? string.Empty, out var fb) ? fb : null,
                _ => null
            };
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        private string ResolveEffectiveMindDraft()
        {
            if (_mindDraftInput != null && !string.IsNullOrWhiteSpace(_mindDraftInput.text))
                return _mindDraftInput.text.Trim();
            return string.Empty;
        }

        // ---- The proving bench (`mind.bulk`). Nothing tells when a run is over, so there is a button to ask.

        private List<JsonNode> ProvingRuns => _provingFeed.View(PortFeedStore.WholeFrame).Data?["runs"].AsArray() ?? new List<JsonNode>();

        /// <summary>Opens a page of the report on this run.</summary>
        private void ShowReport(long run, long page)
        {
            _reportOf = JsonNode.NewObject();
            _reportOf["run"] = JsonNode.FromLong(run);
            _reportOf["page"] = JsonNode.FromLong(page);
            FollowFeeds(_feedsHere, TradeTerminalTab.Industry);
            RefreshIndustryCards();
        }

        private void DrawProvingBench()
        {
            Text Row(string name, string words, float right)
            {
                var card = CreateCardRow(_industryOrderCardsRoot, name, new Color(0.10f, 0.20f, 0.30f, 0.95f), 38f);
                var text = CreateText(card.transform, words, 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(right, -2f));
                return text;
            }
            void Place(Button btn, float left, float right) =>
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(left, 4f), new Vector2(right, -4f));

            var view = _provingFeed.View(PortFeedStore.WholeFrame);
            string line = view.Notice ?? (!view.Data["runs"].IsArray ? TacSimFeedWords.UnknownList : ProvingRuns.Count == 0 ? "No retained proving runs." : "Proving runs");
            var head = Row("ProvingHeadCard", line, -100f);
            Place(CreateButton(head.transform.parent, "REFRESH", new Color(0.16f, 0.36f, 0.48f), () => _provingFeed.Refresh()), -88f, -6f);
            foreach (var run in ProvingRuns)
            {
                string rid = run.Str("run");
                string minutes = run["charged_unit_ms"].IsNumber ? string.Format(CultureInfo.InvariantCulture, "{0:0.0}", run.Long("charged_unit_ms") / 60_000.0) : TacSimFeedWords.Unknown;
                var card = Row($"ProvingRunCard_{rid}", $"[PROVE #{rid}] {run.Str("state", TacSimFeedWords.Unknown).Replace('_', ' ')} · {run.Str("games", TacSimFeedWords.Unknown)} games · {minutes} unit-min", -260f).transform.parent;
                if (run.Str("state") == "complete")
                    Place(CreateButton(card, "REPORT", new Color(0.16f, 0.44f, 0.38f), () => ShowReport(run.Long("run"), 1)), -254f, -180f);
                if (run.Bool("can_cancel") && run.Str("state") != "cancel_requested")
                {
                    string cancel = $"@mind/cancel {rid}";
                    var btn = CreateConfirmButton(card, "CANCEL", "CONFIRM", new Color(0.52f, 0.20f, 0.22f), () => NotifyIndustryConfirm(cancel), () => cancel, () => _provingFeed.Refresh());
                    Place(btn, -174f, -94f);
                    _mindProvingCancelBtns[rid] = btn;
                }
                if (run.Bool("can_forget"))
                {
                    string forget = $"@mind/forget {rid}";
                    var btn = CreateConfirmButton(card, "FORGET", "CONFIRM", new Color(0.32f, 0.24f, 0.38f), () => NotifyIndustryConfirm(forget), () => forget, () => _provingFeed.Refresh());
                    Place(btn, -88f, -6f);
                    _mindProvingForgetBtns[rid] = btn;
                }
            }

            if (_reportOf == null) return;
            var asked = _reportFeed.View(PortFeedStore.WholeFrame);
            var report = asked.Data?["report"] ?? JsonNode.Null;
            string title = $"[REPORT #{_reportOf.Str("run")} P{_reportOf.Str("page")}";
            if (!report.IsObject)
            {
                Row("ProvingReportCard", $"{title}] {asked.Notice ?? TacSimFeedWords.Unknown}", -10f);
                return;
            }
            var lines = report["lines"].AsArray() ?? new List<JsonNode>();
            long page = report.Long("page"), pages = report.Long("pages");
            var body = Row("ProvingReportCard", $"{title}/{pages}] {(lines.Count > 0 ? string.Join("\n", lines.ConvertAll(l => l.AsString(string.Empty))) : "(empty page)")}", -106f);
            body.transform.parent.GetComponent<LayoutElement>().minHeight = body.transform.parent.GetComponent<LayoutElement>().preferredHeight = Math.Max(38f, 8f + 13f * lines.Count);
            if (page >= pages) return;
            _mindProvingReportNextBtn = CreateButton(body.transform.parent, "NEXT P", new Color(0.18f, 0.38f, 0.50f), () => ShowReport(report.Long("run"), page + 1));
            Place(_mindProvingReportNextBtn, -100f, -6f);
        }
        private readonly PortFeedPane _provingFeed = new PortFeedPane("mind.bulk", PortFeedStore.WholeFrame);
        private readonly PortFeedPane _reportFeed = new PortFeedPane("mind.bulk", PortFeedStore.WholeFrame);
        private JsonNode _reportOf;

        /// <summary>What the bench shows of a feed: the line in its place, and what is in it.</summary>
        private static string DrawnFrom(PortFeedPane feed)
        {
            var view = feed.View(PortFeedStore.WholeFrame);
            return $"{view.Notice}\n{view.Data?.ToJson()}";
        }
    }
}
