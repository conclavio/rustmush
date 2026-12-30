using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The log at the lower left: its tabs, its lines, its search and the line that the player types.</summary>
    public sealed partial class TacSimHudController
    {
        private const string PrefShowCommsTimestamps = "TacSim.ShowCommsTimestamps";

        public bool ShowCommsTimestamps { get; private set; }
        public bool IsCommsSearchOpen => _commsSearchRow != null && _commsSearchRow.activeSelf;
        public string CommsSearchQuery => _commsSearchQuery ?? string.Empty;
        public int VisibleFilteredLineCount => CommsLog?.Matches ?? 0;
        public int NarrativeBacklogLoadedCount => _seenBacklogSeqs.Count;
        public ulong? OldestNarrativeBacklogSeq => _oldestNarrativeBacklogSeq;
        public bool HasMoreNarrativeBacklog => _hasMoreNarrativeBacklog;

        // Composing typing indicator debounce
        private bool _composingActive;
        private float _composingIdleAt;

        // Tabbed Comms / Combat Log, Search Filter, Timestamps, Narrative Scrollback & Command History
        private RectTransform _commsPanelRect;
        private RectTransform _commsViewportRect;
        private bool _commsExpanded;
        private Text _commsExpandLabel;
        private Image _commsTimeBtnImg;
        private Image _commsFindBtnImg;
        private Button _commsHistoryBtn;
        private GameObject _commsSearchRow;
        private InputField _commsSearchInput;
        private Text _commsSearchCountText;
        private string _commsSearchQuery = string.Empty;
        private readonly HashSet<ulong> _seenBacklogSeqs = new HashSet<ulong>();
        private ulong? _oldestNarrativeBacklogSeq;
        private bool _hasMoreNarrativeBacklog = true;
        private readonly List<Image> _chatTabImages = new List<Image>();
        /// <summary>The dot on a tab with something unread. The open tab is cyan as a whole, so this may not be.</summary>
        private readonly List<Image> _chatTabDots = new List<Image>();
        private readonly bool[] _chatTabUnread = new bool[5];
        private readonly List<string> _commandHistory = new List<string>();
        private int _commandHistoryCursor = -1;
        private int _pendingChatCaretToEndFrames;
        private const int MaxCommandHistory = 40;
        private int _chatFocusArmedFrame = -10;
        private string _chatFocusArmedPrefix;

        /// <summary>What is offered to the player stands here, between the lines and the input.</summary>
        private RectTransform _offerSlot;
        private const float OfferFoot = 62f;
        /// <summary>The foot of the lines while nothing is offered, and the least that stays of them.</summary>
        private const float LinesFoot = 64f, FewestLines = 84f;

        /// <summary>Whether the player has made the log high.</summary>
        internal bool IsLogOpen => _commsExpanded;

        /// <summary>Makes the log high, for what has no room in the low one.</summary>
        internal void ShowLog()
        {
            if (!IsLogOpen) ToggleCommsExpanded();
        }

        /// <summary>How high the offers can be, so that some lines of the log stay over them.</summary>
        internal float OfferRoom => _commsPanelRect == null ? 0f
            : Mathf.Max(0f, _commsPanelRect.offsetMax.y - _commsPanelRect.offsetMin.y + _commsViewportRect.offsetMax.y - LinesFoot - FewestLines);

        /// <summary>Gives the offers this height, and the lines the rest. The offers call it, also with 0.</summary>
        internal void SetOfferHeight(float h)
        {
            if (_offerSlot != null) _offerSlot.offsetMax = new Vector2(_offerSlot.offsetMax.x, OfferFoot + h);
            if (_commsViewportRect == null) return;
            Vector2 offMin = _commsViewportRect.offsetMin;
            float rose = LinesFoot + h - offMin.y;
            offMin.y = LinesFoot + h;
            _commsViewportRect.offsetMin = offMin;
            CommsLog?.BottomRose(rose);
        }

        private void BuildLog()
        {
            _chatTabImages.Clear();
            _chatTabDots.Clear();

            // 4. Bottom-Left Tabbed Comms & Combat Log Drawer (WoW/EQ tabs + history recall + search filter + timestamps + quick-prefix pills + expand toggle + Up/Down history)
            if (Application.isPlaying)
                ShowCommsTimestamps = PlayerPrefs.GetInt(PrefShowCommsTimestamps, 0) != 0;

            var commsPanel = CreatePanel(_hudRoot.transform, "CommsDrawer", new Vector2(0f, 0f), new Vector2(0f, 0f), new Vector2(14f, 16f), new Vector2(436f, 282f), new Color(0.03f, 0.05f, 0.08f, 0.96f));
            _commsPanelRect = commsPanel.GetComponent<RectTransform>();
            _commsExpanded = false;

            var chatTabStrip = CreatePanel(commsPanel.transform, "CommsTabStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -26f), new Vector2(-118f, -4f), Color.clear);
            var ctHlg = chatTabStrip.AddComponent<HorizontalLayoutGroup>();
            ctHlg.spacing = 3f;
            ctHlg.childControlWidth = true;
            ctHlg.childControlHeight = true;
            ctHlg.childForceExpandWidth = true;
            string[] chatTabLabels = { "ALL", "LOCAL", "COMMS", "COMBAT", "SYS" };
            for (int i = 0; i < chatTabLabels.Length; i++)
            {
                var capturedTab = (ChatLogTab)i;
                var tb = CreateButton(chatTabStrip.transform, chatTabLabels[i], new Color(0.10f, 0.18f, 0.26f), () => SelectChatLogTab(capturedTab));
                var tTxt = tb.GetComponentInChildren<Text>();
                if (tTxt != null) tTxt.fontSize = 9;
                _chatTabImages.Add(tb.GetComponent<Image>());
                var dot = TacSimBarParts.Box(tb.transform, "UnreadDot").gameObject.AddComponent<Image>();
                dot.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Dot);
                dot.color = TacSimPalette.Cyan;
                dot.raycastTarget = false;
                SetRect(dot.rectTransform, Vector2.one, Vector2.one, new Vector2(-9f, -9f), new Vector2(-3f, -3f));
                _chatTabDots.Add(dot);
            }

            _commsHistoryBtn = CreateButton(commsPanel.transform, "<<", new Color(0.12f, 0.24f, 0.34f), RequestEarlierNarrativeBacklog);
            SetRect(_commsHistoryBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-114f, -26f), new Vector2(-88f, -4f));
            var histLbl = _commsHistoryBtn.GetComponentInChildren<Text>();
            if (histLbl != null) histLbl.fontSize = 10;

            var findBtn = CreateButton(commsPanel.transform, "?", new Color(0.12f, 0.24f, 0.34f), ToggleCommsSearch);
            SetRect(findBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-86f, -26f), new Vector2(-62f, -4f));
            _commsFindBtnImg = findBtn.GetComponent<Image>();
            var findLbl = findBtn.GetComponentInChildren<Text>();
            if (findLbl != null) findLbl.fontSize = 10;

            var timeBtn = CreateButton(commsPanel.transform, "T", new Color(0.12f, 0.24f, 0.34f), () => SetShowCommsTimestamps(!ShowCommsTimestamps));
            SetRect(timeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-60f, -26f), new Vector2(-36f, -4f));
            _commsTimeBtnImg = timeBtn.GetComponent<Image>();
            var timeLbl = timeBtn.GetComponentInChildren<Text>();
            if (timeLbl != null) timeLbl.fontSize = 10;

            var expBtn = CreateButton(commsPanel.transform, "^", new Color(0.14f, 0.24f, 0.34f), ToggleCommsExpanded);
            SetRect(expBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-34f, -26f), new Vector2(-8f, -4f));
            _commsExpandLabel = expBtn.GetComponentInChildren<Text>();
            if (_commsExpandLabel != null) _commsExpandLabel.fontSize = 11;

            _commsSearchRow = CreatePanel(commsPanel.transform, "CommsSearchRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -52f), new Vector2(-8f, -28f), new Color(0.05f, 0.10f, 0.16f, 0.96f));
            _commsSearchInput = CreateInputField(_commsSearchRow.transform, "Filter log (plain text)...", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(2f, 1f), new Vector2(-78f, -1f));
            _commsSearchInput.onValueChanged.AddListener(SetCommsSearchQuery);
            _commsSearchCountText = CreateText(_commsSearchRow.transform, "", 10, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.62f, 0.86f, 0.98f));
            SetRect(_commsSearchCountText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-76f, 0f), new Vector2(-24f, 0f));
            var clearSearchBtn = CreateButton(_commsSearchRow.transform, "X", new Color(0.32f, 0.14f, 0.16f), () => { SetCommsSearchQuery(string.Empty); ToggleCommsSearch(); });
            SetRect(clearSearchBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-22f, 1f), new Vector2(-2f, -1f));
            _commsSearchRow.SetActive(false);

            RefreshChatTabHighlights();
            RefreshCommsToolbarVisuals();

            var commsViewport = CreatePanel(commsPanel.transform, "CommsViewport", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(12f, 64f), new Vector2(-12f, -32f), Color.clear);
            _commsViewportRect = commsViewport.GetComponent<RectTransform>();
            var commsColumn = TacSimReadingPane.AddColumn(commsViewport, 0f, rowsHaveOwnHeight: false);
            commsColumn.offsetMin = Vector2.zero;
            commsColumn.offsetMax = new Vector2(-10f, 0f);
            var commsScroll = commsViewport.GetComponent<ScrollRect>();
            var commsTrack = CreatePanel(commsViewport.transform, "CommsScrollbar", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-7f, 0f), Vector2.zero, new Color(0.08f, 0.14f, 0.20f, 0.92f));
            TacSimScroll.AddBar(commsScroll, commsTrack, CreatePanel(commsTrack.transform, "Handle", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.28f, 0.72f, 0.92f, 0.95f)));
            commsScroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            var newBelowBtn = CreateButton(commsViewport.transform, "new lines below", new Color(0.14f, 0.38f, 0.48f), null);
            SetRect(newBelowBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-124f, 0f), new Vector2(-10f, 18f));
            newBelowBtn.GetComponentInChildren<Text>().fontSize = 10;
            CommsLog = new TacSimCommsLog(commsScroll, commsColumn, _uiFont, newBelowBtn);

            _offerSlot = TacSimBarParts.Box(commsPanel.transform, "OfferSlot");
            SetRect(_offerSlot, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, OfferFoot), new Vector2(-10f, OfferFoot));
            BuildOffers(_offerSlot);

            // Quick-Comms Prefix Bar (`SAY` | `POSE` | `PAGE` | `CTRL+K`)
            var prefixBar = CreatePanel(commsPanel.transform, "QuickCommsPrefixBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 41f), new Vector2(-10f, 60f), Color.clear);
            var pfHlg = prefixBar.AddComponent<HorizontalLayoutGroup>();
            pfHlg.spacing = 4f;
            pfHlg.childControlWidth = true;
            pfHlg.childControlHeight = true;
            pfHlg.childForceExpandWidth = true;
            AddCommsPrefixChip(prefixBar.transform, "SAY", () => PrefillChatInput("say "));
            AddCommsPrefixChip(prefixBar.transform, "POSE", () => PrefillChatInput(":"));
            AddCommsPrefixChip(prefixBar.transform, "PAGE", () => PrefillChatInput("page "));
            AddCommsPrefixChip(prefixBar.transform, "CTRL+K", () => CommandPalette?.SetOpen(true));

            _chatInput = CreateInputField(commsPanel.transform, "Enter command (+coop, look, say hi)...", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 8f), new Vector2(-78f, 38f));
            TacSimFonts.WearCode(_chatInput);
            _chatInput.onSubmit.AddListener(_ => SubmitChatInput());
            _chatInput.onValueChanged.AddListener(HandleChatInputValueChanged);

            var sendBtn = CreateButton(commsPanel.transform, "SEND", new Color(0.14f, 0.44f, 0.52f), SubmitChatInput);
            SetRect(sendBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-72f, 8f), new Vector2(-10f, 38f));
        }

        partial void ResetLog()
        {
            _seenBacklogSeqs.Clear();
            _oldestNarrativeBacklogSeq = null;
            _hasMoreNarrativeBacklog = true;
            _commsSearchQuery = string.Empty;
            if (_commsSearchInput != null) _commsSearchInput.SetTextWithoutNotify(string.Empty);
            if (_commsSearchRow != null) _commsSearchRow.SetActive(false);
            UpdateCommsViewportInsets();
            _commandHistoryCursor = _commandHistory.Count;
            for (int i = 0; i < _chatTabUnread.Length; i++) _chatTabUnread[i] = false;
            ActiveChatTab = ChatLogTab.All;
            RefreshChatTabHighlights();
            CommsLog?.Clear();
            if (_chatInput != null) _chatInput.text = string.Empty;
        }

        public void PrefillChatInput(string prefixText)
        {
            if (_chatInput == null) return;
            string value = prefixText ?? string.Empty;
            if (value.Length == 1 && (value[0] == '+' || value[0] == '/' || value[0] == '@'))
            {
                _chatFocusArmedFrame = Time.frameCount;
                _chatFocusArmedPrefix = value;
            }
            else
            {
                _chatFocusArmedPrefix = null;
            }
            _chatInput.SetTextWithoutNotify(value);
            _chatInput.Select();
            _chatInput.ActivateInputField();
            MoveChatCaretToEnd();
            // Unity's InputField defers ActivateInputFieldInternal() -> SelectAll() to LateUpdate on the next frame;
            // re-apply MoveChatCaretToEnd() in LateUpdate for 2 frames so typing appends instead of overwriting "say ".
            _pendingChatCaretToEndFrames = 2;
            HandleInputComposingEdited(value, isNpcSayBox: false);
        }

        private static string PrimaryObjectName(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            int semi = raw.IndexOf(';');
            return (semi >= 0 ? raw.Substring(0, semi) : raw).Trim();
        }

        /// <summary>
        /// Wave 213: Builds or cleanly swaps a `say &lt;Npc&gt;, ...` chat line without losing already-typed speech.
        /// It has the full name: only by that does the server tell that the person left while the player typed.
        /// </summary>
        public static string ApplyNpcAddressPrefill(string currentInput, string targetName)
        {
            string addr = PrimaryObjectName(targetName);
            if (string.IsNullOrEmpty(addr)) return "say ";
            string prefix = $"say {addr}, ";
            string raw = currentInput ?? string.Empty;
            string trimmed = raw.TrimStart();
            if (string.IsNullOrWhiteSpace(trimmed))
                return prefix;

            if (trimmed.StartsWith("say ", StringComparison.OrdinalIgnoreCase))
            {
                string afterSay = trimmed.Substring(4).TrimStart();
                if (string.IsNullOrEmpty(afterSay))
                    return prefix;
                int sep = afterSay.IndexOfAny(new[] { ',', ':' });
                // A name can have a nickname in quotes; a separator inside quoted speech ends no name.
                if (sep > 0 && sep <= 64 && afterSay[0] != '"' && afterSay.Substring(0, sep).Split('"').Length % 2 == 1)
                {
                    string remainder = afterSay.Substring(sep + 1).TrimStart();
                    return string.IsNullOrEmpty(remainder) ? prefix : $"{prefix}{remainder}";
                }
                return $"{prefix}{afterSay}";
            }

            if (trimmed.StartsWith("+", StringComparison.Ordinal) ||
                trimmed.StartsWith("@", StringComparison.Ordinal) ||
                trimmed.StartsWith("/", StringComparison.Ordinal) ||
                trimmed.StartsWith(":", StringComparison.Ordinal) ||
                trimmed.StartsWith("page ", StringComparison.OrdinalIgnoreCase))
                return prefix;

            return $"{prefix}{trimmed}";
        }

        public void PrefillAddressToNpc(string npcName)
        {
            string current = _chatInput != null ? _chatInput.text : string.Empty;
            string next = ApplyNpcAddressPrefill(current, npcName);
            PrefillChatInput(next);
        }

        /// <summary>Puts a command in the input line and sends nothing (Q-53-6). What was typed there goes to the history.</summary>
        private void FillChatInput(string command)
        {
            if (_chatInput == null) return;
            string typed = _chatInput.text.Trim();
            if (!string.Equals(typed, command, StringComparison.Ordinal))
                RecordCommandHistory(typed);
            // The cinematic view hides the input line, but not the offers in an open talk window.
            if (_isCinematicHudActive) DisplayOptions?.ToggleCinematicHudMode();
            PrefillChatInput(command);
        }

        /// <summary>The chat is on the screen, and no field but its own has the keys.</summary>
        internal bool CommsTakesPageKeys
        {
            get
            {
                // In the editor a component that is not there is an object which only == knows as null.
                var group = _commsPanelRect.GetComponent<CanvasGroup>();
                return _commsPanelRect.gameObject.activeInHierarchy && (group == null || group.alpha > 0f) &&
                    (_chatInput.isFocused || !IsTextInputFocused);
            }
        }

        private void MoveChatCaretToEnd()
        {
            if (_chatInput == null) return;
            int len = _chatInput.text != null ? _chatInput.text.Length : 0;
            _chatInput.caretPosition = len;
            _chatInput.selectionAnchorPosition = len;
            _chatInput.selectionFocusPosition = len;
        }

        private void HandleChatInputValueChanged(string val)
        {
            if (!string.IsNullOrEmpty(_chatFocusArmedPrefix) && _chatFocusArmedPrefix.Length == 1)
            {
                if (Time.frameCount <= _chatFocusArmedFrame + 1 &&
                    string.Equals(val, _chatFocusArmedPrefix + _chatFocusArmedPrefix, StringComparison.Ordinal))
                {
                    string single = _chatFocusArmedPrefix;
                    _chatFocusArmedPrefix = null;
                    _chatInput.SetTextWithoutNotify(single);
                    MoveChatCaretToEnd();
                    HandleInputComposingEdited(single, isNpcSayBox: false);
                    return;
                }
                if (Time.frameCount > _chatFocusArmedFrame + 1 || !string.Equals(val, _chatFocusArmedPrefix, StringComparison.Ordinal))
                    _chatFocusArmedPrefix = null;
            }
            HandleInputComposingEdited(val, isNpcSayBox: false);
        }

        /// <summary>
        /// Activates the command/chat input box when the player presses `+`, `/`, `@`, or `Enter`
        /// outside of an already-focused text box. Works while a window is open too, since the log stands beside it, but not under
        /// one that covers the log.
        /// </summary>
        public bool TryHandleChatActivationInput(string typedInput, bool plusKeyDown, bool slashKeyDown, bool atKeyDown, bool enterKeyDown)
        {
            if (_chatInput == null || IsTextInputFocused)
                return false;
            if (_loginPanel != null && _loginPanel.activeSelf)
                return false;
            if (_hudRoot != null && !_hudRoot.activeSelf)
                return false;
            if (CommandPalette != null && CommandPalette.IsOpen)
                return false;
            // Nobody sees there what they type, and Enter would send it.
            if (IsLogCovered)
                return false;

            bool hasPlus = plusKeyDown || (!string.IsNullOrEmpty(typedInput) && typedInput.IndexOf('+') >= 0);
            if (hasPlus)
            {
                PrefillChatInput("+");
                return true;
            }

            bool hasSlash = slashKeyDown || (!string.IsNullOrEmpty(typedInput) && typedInput.IndexOf('/') >= 0);
            if (hasSlash)
            {
                PrefillChatInput("/");
                return true;
            }

            bool hasAt = atKeyDown || (!string.IsNullOrEmpty(typedInput) && typedInput.IndexOf('@') >= 0);
            if (hasAt)
            {
                PrefillChatInput("@");
                return true;
            }

            if (enterKeyDown && !_windowFieldHadKeys)
            {
                PrefillChatInput(_chatInput.text);
                return true;
            }

            return false;
        }

        private void HandleInputComposingEdited(string rawValue, bool isNpcSayBox)
        {
            if (isNpcSayBox && (!string.IsNullOrEmpty(_modalCommandPrefix) || _activeServerRequest != null))
                return;

            string trimmed = rawValue != null ? rawValue.TrimStart() : string.Empty;
            bool shouldCompose = !string.IsNullOrEmpty(trimmed) &&
                (isNpcSayBox || (trimmed[0] != '+' && trimmed[0] != '@' && trimmed[0] != '/'));

            if (shouldCompose)
            {
                _composingIdleAt = Time.unscaledTime + 4.0f;
                SetComposingState(true);
            }
            else if (_composingActive)
            {
                SetComposingState(false);
            }
        }

        private void SetComposingState(bool active)
        {
            if (_composingActive == active) return;
            _composingActive = active;
            OnComposingChanged?.Invoke(active);
        }

        private void SubmitChatInput()
        {
            if (_chatInput == null || string.IsNullOrWhiteSpace(_chatInput.text)) return;
            string line = _chatInput.text.Trim();
            RecordCommandHistory(line);
            _chatInput.text = string.Empty;
            SetComposingState(false);
            // A command and its answer stand in the tab System, and elsewhere the player would see neither.
            if (ActiveChatTab != ChatLogTab.All && ActiveChatTab != ChatLogTab.System && !TacSimTypedLine.IsSpeech(line, SocialModal?.ChannelWords))
                ShowWholeLog();
            // What the player typed is no press of a button.
            TacSimSecondPress.LetGo(line);
            SendsTypedLine = true;
            try { OnCommandSubmitted?.Invoke(line); }
            finally { SendsTypedLine = false; }
        }

        /// <summary>The command that goes out now is one that the player typed. The server answers it, also when it refuses it.</summary>
        internal bool SendsTypedLine { get; private set; }

        public List<string> GetRecentCommsLogLines(int maxCount = 25)
        {
            var result = new List<string>();
            if (maxCount <= 0) return result;
            foreach (var (_, line) in CommsLog.Lines.Skip(Math.Max(0, CommsLog.Lines.Count - maxCount)))
            {
                string raw = line ?? string.Empty;
                // Strip Unity rich-text tags so server-queued log excerpts stay clean plain text
                string plain = System.Text.RegularExpressions.Regex.Replace(raw, "<[^>]+>", string.Empty).Trim();
                if (!string.IsNullOrEmpty(plain))
                    result.Add(plain);
            }
            return result;
        }

        public void RecordCommandHistory(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            if (_commandHistory.Count == 0 || !string.Equals(_commandHistory[_commandHistory.Count - 1], line, StringComparison.Ordinal))
                _commandHistory.Add(line);
            while (_commandHistory.Count > MaxCommandHistory)
                _commandHistory.RemoveAt(0);
            _commandHistoryCursor = _commandHistory.Count;
        }

        public string RecallCommandHistory(int delta)
        {
            if (_commandHistory.Count == 0) return string.Empty;
            _commandHistoryCursor = Mathf.Clamp(_commandHistoryCursor + delta, 0, _commandHistory.Count);
            string recalled = _commandHistoryCursor < _commandHistory.Count ? _commandHistory[_commandHistoryCursor] : string.Empty;
            if (_chatInput != null)
                _chatInput.text = recalled;
            return recalled;
        }

        public void SelectChatLogTab(ChatLogTab tab)
        {
            ActiveChatTab = tab;
            // All shows what waits in the others too.
            for (int i = 0; i < _chatTabUnread.Length; i++)
                if (tab == ChatLogTab.All || i == (int)tab) _chatTabUnread[i] = false;
            RefreshChatTabHighlights();
            RebuildVisibleCommsLog();
        }

        /// <summary>The tab with all lines, and no search that hides one of them.</summary>
        private void ShowWholeLog()
        {
            if (IsCommsSearchOpen) ToggleCommsSearch();
            else if (CommsSearchQuery.Length > 0) SetCommsSearchQuery(string.Empty);
            if (ActiveChatTab != ChatLogTab.All) SelectChatLogTab(ChatLogTab.All);
        }

        /// <summary>Whether something came into the tab since the player saw it last.</summary>
        internal bool HasUnread(ChatLogTab tab) => _chatTabUnread[(int)tab];

        public void ToggleCommsExpanded()
        {
            _commsExpanded = !_commsExpanded;
            LayOutChat();
            if (_commsExpandLabel != null)
                _commsExpandLabel.text = _commsExpanded ? "v" : "^";
        }

        private void LayOutChat()
        {
            if (_commsPanelRect != null)
                _commsPanelRect.offsetMax = new Vector2(436f, _commsExpanded ? 430f : Room.ChatTop(_hudRoot.GetComponent<RectTransform>().rect.height));
        }

        private void AddCommsPrefixChip(Transform parent, string label, Action onClick)
        {
            var btn = CreateButton(parent, label, new Color(0.09f, 0.17f, 0.25f, 0.94f), onClick);
            var txt = btn.GetComponentInChildren<Text>();
            if (txt != null) txt.fontSize = 10;
        }

        private void RefreshChatTabHighlights()
        {
            for (int i = 0; i < _chatTabImages.Count; i++)
            {
                if (_chatTabImages[i] == null) continue;
                bool active = i == (int)ActiveChatTab;
                _chatTabImages[i].color = active ? new Color(0.20f, 0.56f, 0.74f, 1f) : new Color(0.09f, 0.16f, 0.24f, 0.92f);
                _chatTabDots[i].enabled = !active && i < _chatTabUnread.Length && _chatTabUnread[i];
            }
        }

        public static string StripUnityRichTextTags(string richLine)
        {
            if (string.IsNullOrEmpty(richLine)) return string.Empty;
            var sb = new StringBuilder(richLine.Length);
            bool inTag = false;
            for (int i = 0; i < richLine.Length; i++)
            {
                char c = richLine[i];
                if (c == '<')
                {
                    inTag = true;
                    continue;
                }
                if (inTag)
                {
                    if (c == '>') inTag = false;
                    continue;
                }
                sb.Append(c);
            }
            return sb.ToString();
        }

        public void ToggleCommsSearch()
        {
            if (_commsSearchRow == null) return;
            bool next = !_commsSearchRow.activeSelf;
            _commsSearchRow.SetActive(next);
            UpdateCommsViewportInsets();
            RefreshCommsToolbarVisuals();
            if (next && _commsSearchInput != null)
            {
                _commsSearchInput.Select();
                _commsSearchInput.ActivateInputField();
            }
            else if (!next)
            {
                if (_commsSearchInput != null)
                {
                    _commsSearchInput.SetTextWithoutNotify(string.Empty);
                    _commsSearchInput.DeactivateInputField();
                }
                if (!string.IsNullOrEmpty(_commsSearchQuery))
                {
                    _commsSearchQuery = string.Empty;
                    RebuildVisibleCommsLog();
                }
            }
        }

        public void SetCommsSearchQuery(string query)
        {
            _commsSearchQuery = query != null ? query.Trim() : string.Empty;
            RebuildVisibleCommsLog();
        }

        public void SetShowCommsTimestamps(bool show, bool persist = true)
        {
            ShowCommsTimestamps = show;
            if (persist && Application.isPlaying)
            {
                PlayerPrefs.SetInt(PrefShowCommsTimestamps, show ? 1 : 0);
                PlayerPrefs.Save();
            }
            RefreshCommsToolbarVisuals();
        }

        public void RequestEarlierNarrativeBacklog()
        {
            if (!_hasMoreNarrativeBacklog && _oldestNarrativeBacklogSeq.HasValue)
                return;
            OnNarrativeBacklogRequested?.Invoke(_oldestNarrativeBacklogSeq);
        }

        public void ApplyNarrativeBacklog(JsonNode data)
        {
            if (data == null || !data.IsObject) return;
            var backlog = data["backlog"];
            if (backlog == null || !backlog.IsObject) return;

            _hasMoreNarrativeBacklog = backlog.Bool("more", false);
            var linesArr = backlog["lines"].AsArray();
            var prepended = new List<TacSimLogLine>();

            if (linesArr != null)
            {
                // `narrative_backlog_reply` returns lines newest-first; iterate backwards for chronological order.
                for (int i = linesArr.Count - 1; i >= 0; i--)
                {
                    var item = linesArr[i];
                    if (!item.IsObject) continue;
                    ulong seq = item.ULong("seq", 0);
                    if (seq > 0)
                    {
                        if (!_oldestNarrativeBacklogSeq.HasValue || seq < _oldestNarrativeBacklogSeq.Value)
                            _oldestNarrativeBacklogSeq = seq;
                        if (!_seenBacklogSeqs.Add(seq))
                            continue;
                    }

                    string kind = item.Str("kind", "emit");
                    var actorNode = item["actor"];
                    string speaker = actorNode != null && actorNode.IsObject ? actorNode.Str("name", string.Empty) : string.Empty;
                    string rich = MushProtocol.RenderRichTextToUnityMarkup(item["text"]);
                    if (string.IsNullOrEmpty(rich))
                        rich = MushProtocol.EscapeUnityRichText(MushProtocol.FlattenRichText(item["text"]));
                    if (string.IsNullOrEmpty(rich)) continue;

                    prepended.Add(TacSimLogLine.Narrative(kind, speaker, MushProtocol.FlattenRichText(item["text"]), rich, item.Long("ts", -1)).Older());
                }
            }

            if (prepended.Count > 0) CommsLog.Prepend(prepended, ShowCommsTimestamps);
            RefreshCommsToolbarVisuals();
            RefreshCommsSearchCount();
        }

        private void UpdateCommsViewportInsets()
        {
            if (_commsViewportRect == null) return;
            float topInset = IsCommsSearchOpen ? -56f : -32f;
            _commsViewportRect.offsetMax = new Vector2(-12f, topInset);
        }

        private void RefreshCommsToolbarVisuals()
        {
            if (_commsFindBtnImg != null)
                _commsFindBtnImg.color = IsCommsSearchOpen ? new Color(0.20f, 0.56f, 0.74f, 1f) : new Color(0.12f, 0.24f, 0.34f, 0.94f);
            if (_commsTimeBtnImg != null)
                _commsTimeBtnImg.color = ShowCommsTimestamps ? new Color(0.20f, 0.56f, 0.74f, 1f) : new Color(0.12f, 0.24f, 0.34f, 0.94f);
            if (_commsHistoryBtn != null)
                _commsHistoryBtn.interactable = _hasMoreNarrativeBacklog || !_oldestNarrativeBacklogSeq.HasValue;
        }

        private void RebuildVisibleCommsLog()
        {
            CommsLog.Show(ActiveChatTab, CommsSearchQuery);
            RefreshCommsSearchCount();
        }

        private void RefreshCommsSearchCount() =>
            _commsSearchCountText.text = CommsSearchQuery.Length > 0 ? $"{CommsLog.Matches}/{CommsLog.LinesInTab}" : string.Empty;

        public string ChatLogSnapshot => string.Join("\n", CommsLog.Lines.Select(one => one.shown));

        /// <summary>A word of the client on itself. What the server sends and what happens in a fight has a type of its own.</summary>
        public void AppendLogLine(string richLine) => AppendLogLine(TacSimLogLine.Note(null, richLine));

        public void AppendLogLine(in TacSimLogLine line)
        {
            if (string.IsNullOrWhiteSpace(line.Markup)) return;
            CommsLog.Append(line, ShowCommsTimestamps);

            // What the player sent is no news to them.
            if (ActiveChatTab != ChatLogTab.All && ActiveChatTab != line.Tab && line.Source != LogSource.Command)
            {
                _chatTabUnread[(int)line.Tab] = true;
                RefreshChatTabHighlights();
            }

            RefreshCommsSearchCount();
        }
    }
}
