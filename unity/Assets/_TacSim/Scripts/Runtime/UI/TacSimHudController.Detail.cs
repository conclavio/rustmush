using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The window of a talk, of a thing and of a small desk.</summary>
    public sealed partial class TacSimHudController
    {
        // Modal dialog
        private GameObject _modalPanel;
        private Text _modalHeaderText;
        private Text _modalBodyText;
        private ScrollRect _modalScrollRect;
        private Transform _modalButtonsRoot;
        private InputField _npcSayInput;
        private Text _npcSayPlaceholderText;
        private string _activeNpcTargetName;
        private bool _modalNpcThinking;
        private string _modalCommandPrefix;
        private string _modalBaseIntro = string.Empty;
        private readonly List<string> _modalResponseLines = new List<string>();
        public bool IsNpcModalThinking => _modalNpcThinking;
        private void BuildModalInspector(Transform parent)
        {
            _modalPanel = CreatePanel(parent, "ModalInspector", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-390f, -255f), new Vector2(390f, 265f), new Color(0.04f, 0.08f, 0.13f, 0.99f));
            _modalHeaderText = CreateText(_modalPanel.transform, "TERMINAL", 20, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.90f, 1.0f));
            SetRect(_modalHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -46f), new Vector2(-120f, -10f));

            var closeBtn = CreateButton(_modalPanel.transform, "CLOSE [ESC]", new Color(0.45f, 0.16f, 0.18f), () => CloseDetailModal(cancelServerRequest: true));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-115f, -44f), new Vector2(-14f, -10f));

            var modalViewport = CreatePanel(_modalPanel.transform, "ModalViewport", new Vector2(0f, 0.28f), new Vector2(1f, 1f), new Vector2(20f, 8f), new Vector2(-20f, -54f), new Color(0f, 0f, 0f, 0.02f));
            _modalViewportRect = modalViewport.GetComponent<RectTransform>();
            modalViewport.AddComponent<RectMask2D>();
            _modalScrollRect = TacSimScroll.AddTo(modalViewport);

            _modalBodyText = CreateText(modalViewport.transform, "", 14, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.88f, 0.93f, 0.97f));
            _modalBodyText.supportRichText = true;
            _modalBodyText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _modalBodyText.verticalOverflow = VerticalWrapMode.Overflow;
            var modalFitter = _modalBodyText.gameObject.AddComponent<ContentSizeFitter>();
            modalFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            modalFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _modalBodyText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _modalBodyText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _modalBodyText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _modalBodyText.rectTransform.offsetMin = Vector2.zero;
            _modalBodyText.rectTransform.offsetMax = Vector2.zero;

            _modalScrollRect.viewport = _modalViewportRect;
            _modalScrollRect.content = _modalBodyText.rectTransform;
            _modalScrollRect.horizontal = false;
            _modalScrollRect.vertical = true;
            _modalScrollRect.movementType = ScrollRect.MovementType.Clamped;
            _modalScrollRect.scrollSensitivity = 28f;

            BuildModalOffers();

            _npcSayInput = CreateInputField(_modalPanel.transform, "Speak directly to NPC (Enter)...", new Vector2(0f, 0.18f), new Vector2(1f, 0.27f), new Vector2(20f, 0f), new Vector2(-20f, 0f));
            _npcSayPlaceholderText = _npcSayInput.placeholder as Text;
            _npcSayInput.onSubmit.AddListener(_ => SubmitNpcInput());
            _npcSayInput.onValueChanged.AddListener(val => HandleInputComposingEdited(val, isNpcSayBox: true));

            var btnBar = CreatePanel(_modalPanel.transform, "ModalActionButtons", new Vector2(0f, 0f), new Vector2(1f, 0.16f), new Vector2(16f, 12f), new Vector2(-16f, -2f), Color.clear);
            var hlg = btnBar.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 10f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            _modalButtonsRoot = btnBar.transform;

            _modalPanel.SetActive(false);
        }

        public string GetModalInputValue() => _npcSayInput != null ? _npcSayInput.text.Trim() : string.Empty;

        public void SetModalInputValue(string value)
        {
            if (_npcSayInput != null)
                _npcSayInput.text = value ?? string.Empty;
        }

        public void SubmitNpcInput()
        {
            if (_npcSayInput == null || string.IsNullOrWhiteSpace(_npcSayInput.text)) return;
            string spoken = _npcSayInput.text.Trim();
            // Always clear input BEFORE dispatch so single Enter can never double-submit (`U-H30`).
            _npcSayInput.text = string.Empty;
            SetComposingState(false);

            if (_activeServerRequest != null)
            {
                var req = _activeServerRequest;
                _activeServerRequest = null;
                if (_modalPanel != null) _modalPanel.SetActive(false);
                OnRequestChoiceSubmitted?.Invoke(req, spoken);
                return;
            }

            string cleanSpoken = MushProtocol.StripControlChars(spoken).Trim();
            if (string.IsNullOrEmpty(cleanSpoken)) return;

            if (!string.IsNullOrEmpty(_modalCommandPrefix))
                OnCommandSubmitted?.Invoke($"{_modalCommandPrefix} {cleanSpoken}");
            else if (MushProtocol.TryValidateSafeKeywordOrName(_activeNpcTargetName, out string safeNpcTarget))
                OnCommandSubmitted?.Invoke($"say {safeNpcTarget}, {cleanSpoken}");
            else
                OnCommandSubmitted?.Invoke($"say {cleanSpoken}");
            _npcSayInput.ActivateInputField();
        }

        /// <summary>The second press of an entry in the detail window. Closing the window drops it.</summary>
        private TacSimSecondPress _detailTwice;

        /// <summary>The first press asks the server for its price. The second one takes the offer.</summary>
        public void QuoteThenGo(string quote)
        {
            _detailTwice ??= new TacSimSecondPress(() => _modalPanel != null && _modalPanel.activeSelf);
            string go = quote + " go";
            bool second = _detailTwice.Press(go);
            OnCommandSubmitted?.Invoke(second ? go : quote);
            if (!second) ShowTradeNote($"Press again to send: {go}", asks: true);
        }

        /// <summary>
        /// A purchase or a sale at the price that its button names. The first press says so again, and the second one trades
        /// (Q-53-7).
        /// </summary>
        public void TradeOnSecondPress(string sends, string says, Action trade)
        {
            _detailTwice ??= new TacSimSecondPress(() => _modalPanel != null && _modalPanel.activeSelf);
            if (IsTradeOut(sends)) ShowTradeNote("A trade is on its way already. Try again in a moment.");
            else if (!_detailTwice.Press(sends, says)) ShowTradeNote(says, asks: true);
            else
            {
                trade();
                NoteTradeSent(sends);
            }
        }

        /// <summary>Closes it. A question that stood in it is forgotten, and nobody answers it.</summary>
        public void CloseDetailModal() => CloseDetailModal(cancelServerRequest: false);

        public void CloseDetailModal(bool cancelServerRequest)
        {
            if (_modalPanel != null)
                _modalPanel.SetActive(false);
            _activeNpcTargetName = null;
            _modalNpcThinking = false;
            _modalCommandPrefix = null;
            RefreshModalOfferRow();
            if (cancelServerRequest) CancelPendingServerRequest();
            else _activeServerRequest = null;
        }

        /// <param name="questAction">The label of the action that does the step of the quest, when the label itself has no quest mark.</param>
        public void ShowDetailModal(
            string header,
            string body,
            List<(string label, Action action)> actions = null,
            string npcName = null,
            string commandPrefix = null,
            string defaultInputValue = null,
            string questAction = null)
        {
            if (_modalPanel == null) return;
            if (_tradePanel != null) _tradePanel.SetActive(false);
            CancelPendingServerRequest();
            _modalPanel.SetActive(true);
            _modalPanel.transform.SetAsLastSibling();
            _modalHeaderText.text = header;
            _modalBody = _modalBaseIntro = body ?? string.Empty;
            _modalResponseLines.Clear();
            _modalNpcThinking = false;
            _modalBodyText.text = _modalBaseIntro;
            LayoutRebuilder.ForceRebuildLayoutImmediate(_modalBodyText.rectTransform);
            if (_modalScrollRect != null)
                _modalScrollRect.verticalNormalizedPosition = 1f;
            _activeNpcTargetName = npcName;
            _modalCommandPrefix = commandPrefix;
            bool showInput = !string.IsNullOrEmpty(npcName) || !string.IsNullOrEmpty(commandPrefix);
            _npcSayInput.gameObject.SetActive(showInput);
            if (showInput)
            {
                if (_npcSayPlaceholderText != null)
                    _npcSayPlaceholderText.text = !string.IsNullOrEmpty(commandPrefix) ? "Enter value (Enter to submit)..." : "Speak directly to NPC (Enter)...";
                _npcSayInput.text = defaultInputValue ?? string.Empty;
            }

            for (int i = _modalButtonsRoot.childCount - 1; i >= 0; i--)
            {
                // The game destroys at the end of the frame. Nobody may find the old button before that.
                var old = _modalButtonsRoot.GetChild(i);
                old.SetParent(null, false);
                DestroysModalButton(old.gameObject);
            }

            _personButtons.Clear();
            _personDrawn = null;
            // The license of the window before this one is still held here.
            DrawPerson(SetDetailModalWords);

            if (actions != null)
            {
                foreach (var item in actions)
                {
                    var act = item.action;
                    string label = item.label ?? string.Empty;
                    bool quest = label.StartsWith("[Q]", StringComparison.Ordinal) || label.StartsWith("[QUEST", StringComparison.Ordinal);
                    bool questTrade = quest && !label.StartsWith("[Q]", StringComparison.Ordinal);
                    Button btn = null;
                    btn = CreateButton(_modalButtonsRoot, label, quest || label == questAction ? QuestActionColor : new Color(0.14f, 0.38f, 0.48f), () =>
                    {
                        act?.Invoke();
                        // What the quest asked for is bought or sold once. The window opens again with what is left.
                        if (questTrade && !(_detailTwice != null && _detailTwice.Waits)) btn.gameObject.SetActive(false);
                    });
                }
            }
            RefreshModalOfferRow();
            DetailLicense.Open();
        }

        internal static bool NpcNamesMatch(string candidate, string target)
        {
            if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(target)) return false;
            string a = candidate.Trim();
            string b = target.Trim();
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ||
                   a.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   b.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static int NpcQuestMarkerPriority(MushNpcQuestMarker m)
        {
            if (m == null) return 3;
            if (string.Equals(m.Marker, "turn_in", StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(m.Marker, "available", StringComparison.OrdinalIgnoreCase)) return 1;
            return 2;
        }

        /// <summary>Sends what the mark over a passenger or a person for hire leads to.</summary>
        public void SendServiceMark(MushNpcQuestMarker mark) => OnCommandSubmitted?.Invoke(mark.Command);

        /// <summary>One button of the talk window that comes from what the server says of the person.</summary>
        private readonly struct PersonButton
        {
            public readonly string Label;
            public readonly Color Color;
            /// <summary>What it sends or opens.</summary>
            public readonly string Does;
            public readonly bool IsOn;
            public readonly Action Act;

            public PersonButton(string label, Color color, string does, Action act, bool isOn = true)
            {
                Label = label;
                Color = color;
                Does = does;
                Act = act;
                IsOn = isOn;
            }
        }

        /// <summary>The words that the detail window was opened with.</summary>
        private string _modalBody = string.Empty;
        private readonly List<Button> _personButtons = new List<Button>();
        /// <summary>What the buttons of the person were drawn from.</summary>
        private string _personDrawn;

        /// <summary>The person that the open talk window is with, or null.</summary>
        internal string TalksTo => IsDetailModalOpen && !string.IsNullOrWhiteSpace(_activeNpcTargetName) ? _activeNpcTargetName.Trim() : null;

        /// <summary>Draws the buttons of the person in the talk window again, when what the server says of them has changed.</summary>
        internal void DrawPerson() => DrawPerson(words =>
        {
            if (DetailLicense.IsOpen) DetailLicense.Under(words);
            else SetDetailModalWords(words);
        });

        private void DrawPerson(Action<string> showWords)
        {
            string name = TalksTo;
            if (name == null) return;
            var buttons = new List<PersonButton>();
            var brief = new StringBuilder(160);
            BookedPassenger.AddInvite(name, (act, isOn) => buttons.Add(new PersonButton(act.Names, QuestActionColor, act.Command, () => BookedPassenger.Invite(act), isOn)), brief);
            if (QuestJournal != null && QuestJournal.LatestPanel != null) AddNpcQuestButtons(name, buttons, brief);
            string drawn = $"{brief}|{string.Join("|", buttons.Select(b => $"{b.Label}|{b.Does}|{b.IsOn}"))}";
            if (drawn == _personDrawn) return;
            _personDrawn = drawn;
            foreach (var old in _personButtons)
            {
                old.transform.SetParent(null, false);
                DestroysModalButton(old.gameObject);
            }
            _personButtons.Clear();
            foreach (var button in buttons)
            {
                var act = button.Act;
                var made = CreateButton(_modalButtonsRoot, button.Label, button.Color, () => act());
                made.interactable = button.IsOn;
                made.transform.SetSiblingIndex(_personButtons.Count);
                _personButtons.Add(made);
            }
            showWords(brief.Length == 0 ? _modalBody : string.IsNullOrEmpty(_modalBody) ? brief.ToString().TrimStart('\n') : $"{_modalBody}\n{brief}");
        }

        private void AddNpcQuestButtons(string npcName, List<PersonButton> buttons, StringBuilder briefSb)
        {
            var qp = QuestJournal.LatestPanel;
            var distinctKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            MushNpcQuestMarker marker = null;
            MushNpcQuestMarker serviceMarker = null;
            for (int i = 0; i < QuestJournal.RoomMarkers.Count; i++)
            {
                var cand = QuestJournal.RoomMarkers[i];
                if (cand == null || !NpcNamesMatch(cand.NpcName, npcName)) continue;
                if (!cand.IsQuestMarker)
                {
                    if (serviceMarker == null) serviceMarker = cand;
                    continue;
                }
                distinctKeys.Add(!string.IsNullOrEmpty(cand.QuestKey) ? cand.QuestKey : $"{cand.Marker}:{cand.QuestTitle}");
                if (marker == null || NpcQuestMarkerPriority(cand) < NpcQuestMarkerPriority(marker))
                    marker = cand;
            }

            if (serviceMarker != null && !string.IsNullOrEmpty(serviceMarker.Command))
            {
                buttons.Add(new PersonButton(serviceMarker.IsPassenger ? "[$] Ask for a fare" : "[#] Crew terms",
                    serviceMarker.IsPassenger ? new Color(0.16f, 0.56f, 0.34f) : new Color(0.12f, 0.36f, 0.48f),
                    serviceMarker.Command, () => SendServiceMark(serviceMarker)));
            }

            MushAvailableQuest offer = null;
            for (int i = 0; i < qp.Available.Count; i++)
            {
                var av = qp.Available[i];
                if ((marker != null && !string.IsNullOrEmpty(marker.NpcId) && av.GiverId == marker.NpcId) ||
                    NpcNamesMatch(av.GiverName, npcName))
                {
                    if (!string.IsNullOrEmpty(av.Key)) distinctKeys.Add(av.Key);
                    if (offer == null) offer = av;
                }
            }

            MushActiveQuest active = null;
            for (int i = 0; i < qp.Active.Count; i++)
            {
                var q = qp.Active[i];
                if ((marker != null && !string.IsNullOrEmpty(marker.NpcId) && (q.TurnInId == marker.NpcId || q.GiverId == marker.NpcId)) ||
                    NpcNamesMatch(q.TurnInName, npcName) ||
                    NpcNamesMatch(q.GiverName, npcName))
                {
                    if (!string.IsNullOrEmpty(q.Key)) distinctKeys.Add(q.Key);
                    bool qReady = q.CanFinishNow || q.ReadyToFinish;
                    bool curReady = active != null && (active.CanFinishNow || active.ReadyToFinish);
                    if (active == null || (qReady && !curReady))
                        active = q;
                }
            }

            if (marker == null && offer == null && active == null)
                return;

            bool recoverRigFirst = active != null &&
                QuestJournal.TryGetQuestHoldReadinessSummary(active, out string preHoldSummary, out _) &&
                preHoldSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
            bool turnInUrgent = !recoverRigFirst &&
                ((marker != null && string.Equals(marker.Marker, "turn_in", StringComparison.OrdinalIgnoreCase)) ||
                (active != null && (active.CanFinishNow || active.ReadyToFinish)));

            string title;
            if (turnInUrgent)
            {
                title = (marker != null && string.Equals(marker.Marker, "turn_in", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(marker.QuestTitle))
                    ? marker.QuestTitle
                    : (active != null && !string.IsNullOrEmpty(active.Title) ? active.Title : (marker?.QuestTitle ?? string.Empty));
            }
            else
            {
                title = marker != null && !string.IsNullOrEmpty(marker.QuestTitle)
                    ? marker.QuestTitle
                    : (offer != null ? offer.Title : (active != null ? active.Title : string.Empty));
            }

            string targetNpcId = marker != null && !string.IsNullOrEmpty(marker.NpcId)
                ? marker.NpcId
                : (turnInUrgent && active != null && !string.IsNullOrEmpty(active.TurnInId)
                    ? active.TurnInId
                    : (offer != null && !string.IsNullOrEmpty(offer.GiverId)
                        ? offer.GiverId
                        : (active != null && !string.IsNullOrEmpty(active.TurnInId) ? active.TurnInId : active?.GiverId)));
            string targetKey = turnInUrgent
                ? (active != null ? active.Key : marker?.QuestKey)
                : (offer != null ? offer.Key : (active != null ? active.Key : marker?.QuestKey));

            int extraQuests = Math.Max(0, distinctKeys.Count - 1);
            string moreSuffix = extraQuests > 0 ? $" (+{extraQuests} more)" : string.Empty;
            int targetStep = TacSimQuestJournal.GuidedStepNumber(targetKey);
            string stepSuffix = TacSimQuestJournal.StepSuffix(targetStep);
            string titleSuffix = !string.IsNullOrEmpty(title) ? $": {title}" : string.Empty;
            string dlgLabel;
            if (turnInUrgent)
                dlgLabel = $"[?] TURN IN QUEST{titleSuffix}{moreSuffix}{stepSuffix}";
            else if ((marker != null && string.Equals(marker.Marker, "available", StringComparison.OrdinalIgnoreCase)) || offer != null)
                dlgLabel = $"[!] QUEST DIALOG{titleSuffix}{moreSuffix}{stepSuffix}";
            else
                dlgLabel = $"[?] QUEST DIALOG{titleSuffix}{moreSuffix}{stepSuffix}";

            buttons.Add(new PersonButton(dlgLabel, new Color(0.68f, 0.48f, 0.12f), $"{targetNpcId}={targetKey}", () =>
            {
                if (_modalPanel != null) _modalPanel.SetActive(false);
                if (!string.IsNullOrEmpty(targetNpcId) && QuestJournal.OpenNpcQuestDialog(targetNpcId))
                    return;
                if (!string.IsNullOrEmpty(targetKey))
                    QuestJournal.OpenQuestDialogByKey(targetKey);
            }));

            if (recoverRigFirst)
            {
                buttons.Add(new PersonButton($"RECOVER RIG ({TacSimRecoverRig.Command})", new Color(0.68f, 0.22f, 0.20f), TacSimRecoverRig.Command, () =>
                {
                    OnCommandSubmitted?.Invoke(TacSimRecoverRig.Command);
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                }));
            }
            else if (active != null && active.CanFinishNow && !string.IsNullOrEmpty(active.FinishCmd))
            {
                string cmd = active.FinishCmd;
                buttons.Add(new PersonButton("[?] COMPLETE NOW", new Color(0.16f, 0.56f, 0.34f), cmd, () =>
                {
                    OnCommandSubmitted?.Invoke(cmd);
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                }));
            }
            else if (active != null && active.CanCheckNow && !string.IsNullOrEmpty(active.CheckCmd))
            {
                string cmd = active.CheckCmd;
                buttons.Add(new PersonButton("[◆] VERIFY STEP", new Color(0.16f, 0.52f, 0.40f), cmd, () =>
                {
                    OnCommandSubmitted?.Invoke(cmd);
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                }));
            }
            else if (offer != null && !string.IsNullOrEmpty(offer.AcceptCmd))
            {
                string cmd = offer.AcceptCmd;
                buttons.Add(new PersonButton("[!] ACCEPT NOW", new Color(0.16f, 0.56f, 0.34f), cmd, () =>
                {
                    OnCommandSubmitted?.Invoke(cmd);
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                }));
            }

            if (active != null && (turnInUrgent || recoverRigFirst || offer == null))
            {
                if (!string.IsNullOrWhiteSpace(active.NextStep))
                    briefSb.Append($"\n<color=#77DDFF><b>NEXT:</b></color> {MushProtocol.EscapeUnityRichText(active.NextStep)}");
                if (QuestJournal.TryGetQuestHoldReadinessSummary(active, out string holdSummary, out bool holdReady))
                {
                    string holdHex = holdReady ? "#55EE99" : (recoverRigFirst ? "#FF7766" : "#FFDD44");
                    briefSb.Append($"\n<color={holdHex}><b>{MushProtocol.EscapeUnityRichText(holdSummary)}</b></color>");
                }
            }
            else if (offer != null)
            {
                if (offer.Checkpoints != null && offer.Checkpoints.Count > 0 && !string.IsNullOrWhiteSpace(offer.Checkpoints[0].Title))
                    briefSb.Append($"\n<color=#77DDFF><b>OBJECTIVE:</b></color> {MushProtocol.EscapeUnityRichText(offer.Checkpoints[0].Title)}");
                if (!string.IsNullOrWhiteSpace(offer.RewardSummary))
                    briefSb.Append($"\n<color=#FFDF77><b>REWARD:</b></color> {MushProtocol.EscapeUnityRichText(offer.RewardSummary)}");
            }
        }

        /// <summary>The words above the buttons of the detail window, for a window that a feed fills.</summary>
        internal void SetDetailModalWords(string words)
        {
            if (_modalBaseIntro == words) return;
            _modalBaseIntro = words;
            float scrolled = _modalScrollRect != null ? _modalScrollRect.verticalNormalizedPosition : 0f;
            RenderModalBodyText();
            if (_modalScrollRect != null) _modalScrollRect.verticalNormalizedPosition = scrolled;
        }

        internal string DetailModalWords => _modalBaseIntro;

        internal void SendCommand(string command) => OnCommandSubmitted?.Invoke(command);

        /// <summary>The person of the open talk window, or null.</summary>
        internal string OpenTalkName => IsDetailModalOpen ? _activeNpcTargetName : null;

        internal bool IsDetailModalOpen => _modalPanel != null && _modalPanel.activeSelf;

        internal bool IsDetailModalOpenFor(string commandPrefix) => IsDetailModalOpen && _modalCommandPrefix == commandPrefix;

        /// <summary>A test replaces it, to keep the old buttons until later as the running game does.</summary>
        internal Action<UnityEngine.Object> DestroysModalButton = DestroySafe;

        internal Button DetailModalButton(string label)
        {
            for (int i = 0; i < _modalButtonsRoot.childCount; i++)
            {
                var button = _modalButtonsRoot.GetChild(i).GetComponent<Button>();
                if (button != null && button.GetComponentInChildren<Text>(true).text == label) return button;
            }
            return null;
        }

        internal void OnDetailModalInput(Action changed) => _npcSayInput.onValueChanged.AddListener(_ => changed());

        public string DetailModalBodySnapshot => _modalBodyText != null ? _modalBodyText.text : string.Empty;

        public bool TriggerDetailModalButtonContaining(string labelFragment)
        {
            if (_modalButtonsRoot == null || string.IsNullOrEmpty(labelFragment)) return false;
            for (int i = 0; i < _modalButtonsRoot.childCount; i++)
            {
                var ch = _modalButtonsRoot.GetChild(i);
                if (!ch.gameObject.activeSelf) continue;
                var lbl = ch.GetComponentInChildren<Text>();
                var btn = ch.GetComponent<Button>();
                if (lbl != null && btn != null &&
                    lbl.text.IndexOf(labelFragment, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    btn.onClick.Invoke();
                    return true;
                }
            }
            return false;
        }

        public void SetNpcModalThinking(string npcName, bool thinking)
        {
            if (_modalPanel == null || !_modalPanel.activeSelf || string.IsNullOrWhiteSpace(_activeNpcTargetName))
                return;
            if (!string.IsNullOrWhiteSpace(npcName) &&
                !string.Equals(npcName.Trim(), _activeNpcTargetName.Trim(), StringComparison.OrdinalIgnoreCase))
                return;
            if (_modalNpcThinking == thinking) return;
            _modalNpcThinking = thinking;
            RenderModalBodyText();
        }

        private void RenderModalBodyText()
        {
            if (_modalBodyText == null) return;
            string body = _modalResponseLines.Count == 0
                ? _modalBaseIntro
                : $"{_modalBaseIntro}\n\n{string.Join("\n", _modalResponseLines)}";
            if (_modalNpcThinking && !string.IsNullOrWhiteSpace(_activeNpcTargetName))
            {
                string safeNpc = MushProtocol.EscapeUnityRichText(_activeNpcTargetName);
                body = $"{body}\n\n<color=#FFCC66><i>{safeNpc} is thinking...</i></color>";
            }
            _modalBodyText.text = body;
            LayoutRebuilder.ForceRebuildLayoutImmediate(_modalBodyText.rectTransform);
            if (_modalScrollRect != null)
                _modalScrollRect.verticalNormalizedPosition = 0f;
        }

        /// <summary>
        /// Adds a line to the open modal's reply log. `playerText` marks words another player may have written
        /// (speech, a mail, a recap, a note): they are shown, but not in the short logs of the trade terminal's tabs.
        /// `unasked` marks speech and notices, which are no answer to the player's last command: the panes that show what a player
        /// asked to read leave it out.
        /// </summary>
        public void AppendModalResponseLine(
            string richLine,
            bool resetPreviousResponses = false,
            bool playerText = false,
            bool unasked = false)
        {
            if (!unasked)
            {
                SceneIntelModal?.ShowInReadingPanes(richLine, resetPreviousResponses);
                SocialModal?.ShowInReadingPanes(richLine, resetPreviousResponses);
                ShowInAnswerStrip(richLine, resetPreviousResponses);
            }
            // The echo of the help button clears nothing: the tab's cards are drawn from its lines.
            bool helpEcho = resetPreviousResponses && _askingForTradeHelp;
            if (_tradePanel != null && _tradePanel.activeSelf && !helpEcho)
            {
                if (!playerText)
                {
                    var tabLines = _tabEchoLines[ActiveTradeTab];
                    if (resetPreviousResponses && !(EconomyPanels != null && EconomyPanels.IsAskingForPreview))
                        tabLines.Clear();
                    if (!string.IsNullOrWhiteSpace(richLine))
                    {
                        foreach (string sub in richLine.Split('\n'))
                        {
                            if (string.IsNullOrWhiteSpace(sub)) continue;
                            string clean = sub.TrimEnd('\r');
                            tabLines.Add(clean);
                        }
                        // The card of a first press stays: its line is not dropped while the press waits.
                        while (tabLines.Count > MaxTabEchoLines && !(EconomyPanels != null && EconomyPanels.WaitsForSecondPress))
                            tabLines.RemoveAt(0);
                    }
                    ShowTabLines(tabLines);
                }
            }

            if (_modalPanel == null || !_modalPanel.activeSelf || _modalBodyText == null)
                return;
            if (resetPreviousResponses)
                _modalResponseLines.Clear();

            // The answer to a look at a thing is often the text that the window opened with.
            if (!string.IsNullOrWhiteSpace(richLine) &&
                !string.Equals(StripUnityRichTextTags(richLine).Trim(), StripUnityRichTextTags(_modalBaseIntro).Trim(), StringComparison.Ordinal))
            {
                if (_modalNpcThinking && !string.IsNullOrWhiteSpace(_activeNpcTargetName) &&
                    richLine.IndexOf(_activeNpcTargetName, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    _modalNpcThinking = false;
                }
                foreach (string sub in richLine.Split('\n'))
                {
                    if (string.IsNullOrWhiteSpace(sub)) continue;
                    _modalResponseLines.Add(sub.TrimEnd('\r'));
                }
                while (_modalResponseLines.Count > 30)
                    _modalResponseLines.RemoveAt(0);
            }

            RenderModalBodyText();
        }

        private void ShowTabLines(List<string> tabLines)
        {
            if (ActiveTradeTab == TradeTerminalTab.Sailing)
                RefreshSailingOutputBox();
            else if (ActiveTradeTab == TradeTerminalTab.History ||
                     ActiveTradeTab == TradeTerminalTab.Jobs ||
                     ActiveTradeTab == TradeTerminalTab.Industry)
                EconomyPanels?.ShowTabLog(ActiveTradeTab, tabLines);
        }
    }
}
