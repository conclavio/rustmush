// The Tools panel of the Content Studio window: a list of the tools of the open tab, the boxes of the picked
// one, Run, and what came of it. TacSimContentStudioModal.ToolLists.cs says which tools there are.
using System;
using System.Collections.Generic;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public sealed partial class TacSimContentStudioModal
    {
        private const int ToolBoxes = 10;
        private const int MostShown = 12000;

        private Button _toolsBtn;
        private GameObject _toolsPanel;
        private TacSimStudioScrollList _toolList;
        private Text _toolTitleText;
        private Text _toolNoteText;
        private readonly Text[] _toolLabels = new Text[ToolBoxes];
        private readonly InputField[] _toolInputs = new InputField[ToolBoxes];
        private readonly Button[] _toolNextBtns = new Button[ToolBoxes];
        private Button _toolRunBtn;
        private InputField _toolResultInput;
        private string _toolResult = string.Empty;
        private List<StudioTool> _tools = new List<StudioTool>();
        private StudioTool _tool;
        // The changes that the last press listed, with the boxes that they came from.
        private string _toolAsked;
        // While a tool is tried out: the text that it would give the open document.
        private JsonNode _toolTrial;
        private bool _toolTrying;

        /// <summary>The tools of the list, for the tests.</summary>
        internal IReadOnlyList<StudioTool> Tools => _tools;

        private bool ToolHasFocus
        {
            get
            {
                if (_toolsPanel == null || !_toolsPanel.activeSelf) return false;
                foreach (var input in _toolInputs)
                    if (input.isFocused) return true;
                return _toolList.Filter.isFocused || _toolResultInput.isFocused;
            }
        }

        private void BuildToolsPanel(Transform parent)
        {
            _toolsPanel = CreatePanel(parent, "ToolsPanel", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.05f, 0.08f, 0.13f, 1f), TacSimUiTheme.ChromeKind.Card);
            var root = _toolsPanel.transform;
            var listPane = CreatePanel(root, "ToolListPane", Vector2.zero, new Vector2(0.34f, 1f), new Vector2(8f, 8f), new Vector2(0f, -8f), Color.clear);
            _toolList = CreateScrollList(listPane.transform, "ToolList", -4f, PickTool);

            var form = CreatePanel(root, "ToolForm", new Vector2(0.35f, 0f), Vector2.one, new Vector2(0f, 8f), new Vector2(-8f, -8f), Color.clear).transform;
            _toolTitleText = CreateText(form, string.Empty, 14, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.88f, 0.94f, 1f));
            SetRect(_toolTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(0.80f, 1f), new Vector2(0f, -28f), Vector2.zero);
            var closeBtn = CreateButton(form, "Close Tools", new Color(0.20f, 0.24f, 0.34f), CloseTools);
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(0.82f, 1f), Vector2.one, new Vector2(0f, -28f), Vector2.zero);
            _toolNoteText = CreateText(form, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.78f, 0.88f, 0.96f));
            SetRect(_toolNoteText.rectTransform, new Vector2(0f, 1f), Vector2.one, new Vector2(0f, -80f), new Vector2(0f, -32f));

            for (int i = 0; i < ToolBoxes; i++)
            {
                int box = i;
                float left = i % 2 == 0 ? 0f : 0.51f;
                float top = -84f - (i / 2) * 44f;
                _toolLabels[i] = CreateText(form, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.65f, 0.78f, 0.90f));
                SetRect(_toolLabels[i].rectTransform, new Vector2(left, 1f), new Vector2(left + 0.49f, 1f), new Vector2(0f, top - 16f), new Vector2(0f, top));
                _toolInputs[i] = CreateInputField(form, "ToolInput" + (i + 1), string.Empty, false);
                SetRect(_toolInputs[i].GetComponent<RectTransform>(), new Vector2(left, 1f), new Vector2(left + 0.40f, 1f), new Vector2(0f, top - 40f), new Vector2(0f, top - 16f));
                _toolNextBtns[i] = CreateButton(form, "Next", new Color(0.18f, 0.28f, 0.42f), () => NextToolChoice(box));
                SetRect(_toolNextBtns[i].GetComponent<RectTransform>(), new Vector2(left + 0.41f, 1f), new Vector2(left + 0.49f, 1f), new Vector2(0f, top - 40f), new Vector2(0f, top - 16f));
            }

            _toolRunBtn = CreateButton(form, "Run", new Color(0.16f, 0.36f, 0.24f), RunTool);
            SetRect(_toolRunBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(0.24f, 1f), new Vector2(0f, -336f), new Vector2(0f, -308f));
            var copyBtn = CreateButton(form, "Copy Result", new Color(0.18f, 0.24f, 0.34f), CopyToolResult);
            SetRect(copyBtn.GetComponent<RectTransform>(), new Vector2(0.26f, 1f), new Vector2(0.50f, 1f), new Vector2(0f, -336f), new Vector2(0f, -308f));
            _toolResultInput = CreateInputField(form, "ToolResult", "What a tool finds is shown here.", true);
            _toolResultInput.readOnly = true;
            SetRect(_toolResultInput.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, -342f));
            _toolsPanel.SetActive(false);
        }

        private void OpenTools()
        {
            _wizardPanel.SetActive(false);
            _toolsPanel.SetActive(true);
            RefreshTools();
        }

        private void CloseTools()
        {
            _toolsPanel.SetActive(false);
        }

        // The tools follow the open tab, document and entry. The picked one stays while the list still has it.
        private void RefreshTools()
        {
            if (_toolsPanel == null || !_toolsPanel.activeSelf || _toolTrying) return;
            string picked = _tool?.Label;
            _tools = ToolsOfTab();
            _tool = _tools.Find(t => t.Label == picked);
            var rows = new List<(string id, string label)>();
            foreach (var tool in _tools) rows.Add((tool.Label, tool.Label));
            _toolList.Show(ActiveTab.ToString(), rows, picked);
            if (_tool == null) PickTool(_tools.Count > 0 ? _tools[0].Label : string.Empty);
        }

        private void PickTool(string label)
        {
            _tool = _tools.Find(t => t.Label == label);
            _toolAsked = null;
            _toolTitleText.text = _tool != null ? _tool.Label : string.Empty;
            _toolNoteText.text = _tool != null ? _tool.Note : string.Empty;
            _toolRunBtn.interactable = _tool != null;
            for (int i = 0; i < ToolBoxes; i++)
            {
                var field = _tool != null && i < _tool.Fields.Length ? _tool.Fields[i] : null;
                _toolLabels[i].gameObject.SetActive(field != null);
                _toolInputs[i].gameObject.SetActive(field != null);
                _toolNextBtns[i].gameObject.SetActive(field?.Choices != null);
                if (field == null) continue;
                _toolLabels[i].text = field.Optional ? field.Label + " (optional)" : field.Label;
                _toolInputs[i].SetTextWithoutNotify(field.Start());
            }
            ShowToolResult(string.Empty);
            var rows = new List<(string id, string label)>();
            foreach (var tool in _tools) rows.Add((tool.Label, tool.Label));
            _toolList.Show(ActiveTab.ToString(), rows, _tool?.Label);
        }

        private void NextToolChoice(int box)
        {
            var choices = _tool.Fields[box].Choices();
            if (choices.Count == 0)
            {
                ShowToolResult($"There is nothing to choose for \"{_tool.Fields[box].Label}\" here.");
                return;
            }
            int at = -1;
            for (int i = 0; i < choices.Count; i++)
                if (string.Equals(choices[i], _toolInputs[box].text, StringComparison.Ordinal)) at = i;
            _toolInputs[box].SetTextWithoutNotify(choices[(at + 1) % choices.Count]);
        }

        // One text box can draw some 16,000 characters. Copy Result has them all.
        private void ShowToolResult(string text)
        {
            _toolResult = text ?? string.Empty;
            _toolResultInput.SetTextWithoutNotify(_toolResult.Length <= MostShown
                ? _toolResult
                : $"{_toolResult.Substring(0, MostShown)}\n... {_toolResult.Length - MostShown} more characters. Copy Result has all of it.");
        }

        private void CopyToolResult()
        {
            GUIUtility.systemCopyBuffer = _toolResult;
            StatusMessage = "Copied the result of the tool.";
            RefreshBanner();
        }

        private void RunTool()
        {
            var tool = _tool;
            if (tool == null) return;
            try
            {
                var values = new string[tool.Fields.Length];
                for (int i = 0; i < values.Length; i++) values[i] = _toolInputs[i].text;
                var input = new StudioToolInput(tool.Fields, values);
                if (tool.AsksFirst && !ToolWasAsked(tool, input)) return;
                _toolAsked = null;
                ShowToolResult(RunAndTell(tool, input));
            }
            catch (StudioToolProblem problem)
            {
                _toolAsked = null;
                ShowToolResult(problem.Message);
            }
        }

        // What the tool says, or else what the status line, the refusal or the view of the tab says after it.
        private string RunAndTell(StudioTool tool, StudioToolInput input)
        {
            string statusBefore = StatusMessage;
            string saidBefore = tool.Says?.Invoke();
            StatusMessage = string.Empty;
            ErrorMessage = string.Empty;
            string text = tool.Run(input);
            if (string.IsNullOrEmpty(text))
            {
                string said = tool.Says?.Invoke();
                text = ErrorMessage.Length > 0 ? ErrorMessage
                    : StatusMessage.Length > 0 ? StatusMessage
                    : said != saidBefore ? said
                    : "This changes nothing.";
            }
            if (StatusMessage.Length == 0) StatusMessage = statusBefore;
            RefreshBanner();
            return text;
        }

        /// <summary>
        /// Whether this press confirms the changes that the last one listed. Otherwise it lists them now.
        /// </summary>
        private bool ToolWasAsked(StudioTool tool, StudioToolInput input)
        {
            string said = "This changes nothing.";
            string changes = tool.Changes != null ? tool.Changes(input) : ChangesOfTrial(tool, input, ref said);
            if (changes.Length == 0)
            {
                _toolAsked = null;
                ShowToolResult(said);
                return false;
            }
            string ask = $"{SelectedDocumentId}|{SelectedEntryId}|{input.Key}|{changes}";
            if (string.Equals(_toolAsked, ask, StringComparison.Ordinal)) return true;
            _toolAsked = ask;
            ShowToolResult($"This would change:\n{changes.Replace("; ", "\n")}\n\nPress Run again to apply it.");
            return false;
        }

        // Try the tool out on the open document and put everything back.
        private string ChangesOfTrial(StudioTool tool, StudioToolInput input, ref string said)
        {
            string status = StatusMessage;
            string error = ErrorMessage;
            _toolTrying = true;
            _toolTrial = null;
            try
            {
                string saidBefore = tool.Says?.Invoke();
                string text = tool.Run(input);
                string saidAfter = tool.Says?.Invoke();
                if (!string.IsNullOrEmpty(text)) said = text;
                else if (saidAfter != saidBefore) said = saidAfter;
                return _toolTrial != null ? TacSimSemanticDiffModel.ListChanges(ActiveDocument, _toolTrial) : string.Empty;
            }
            finally
            {
                _toolTrying = false;
                _toolTrial = null;
                StatusMessage = status;
                ErrorMessage = error;
                RefreshAllViews(keepTypedText: true);
            }
        }

        // An edit that a view of the window or a tool makes to the open document.
        private void CommitFromView(JsonNode updated, string message)
        {
            if (_toolTrying)
            {
                _toolTrial = updated;
                return;
            }
            ApplyDocumentEdit(updated);
            StatusMessage = message;
            RefreshBanner();
        }
    }
}
