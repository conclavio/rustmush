using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The log at the lower left: its tabs, its lines, its search and the line that the player types.</summary>
    public sealed partial class TacSimHudController
    {
        private const string PrefShowCommsTimestamps = "TacSim.ShowCommsTimestamps";

        public bool ShowCommsTimestamps { get; private set; }
        public bool IsCommsSearchOpen => _log != null && _log.SearchRow.gameObject.activeSelf;
        public string CommsSearchQuery => _commsSearchQuery ?? string.Empty;
        public int VisibleFilteredLineCount => CommsLog?.Matches ?? 0;
        public int NarrativeBacklogLoadedCount => _seenBacklogSeqs.Count;
        /// <summary>The number of the oldest speech in the log, whether it was fetched or heard. What is older comes before it.</summary>
        public ulong? OldestNarrativeBacklogSeq => CommsLog?.OldestSeq;
        public bool HasMoreNarrativeBacklog { get; private set; } = true;

        // Composing typing indicator debounce
        private bool _composingActive;
        private float _composingIdleAt;

        private TacSimLogPanel _log;
        private RectTransform _commsPanelRect;
        private InputField _commsSearchInput;
        private string _commsSearchQuery = string.Empty;
        private readonly HashSet<ulong> _seenBacklogSeqs = new HashSet<ulong>();
        /// <summary>When the player asked for older lines, while the answer is still to come.</summary>
        private float? _askedForOlderAt;
        private const float OlderAnswerSeconds = 5f;
        private readonly bool[] _chatTabUnread = new bool[5];
        private readonly List<string> _commandHistory = new List<string>();
        private int _commandHistoryCursor = -1;
        /// <summary>What stood in the field before the player went through the history.</summary>
        private (LogInputMode mode, string to, string words) _draft;
        private const int MaxCommandHistory = 40;
        private int _chatFocusArmedFrame = -10;
        private string _chatFocusArmedPrefix;

        /// <summary>What the line is when it does not say so itself. It stays until the player or a prefill changes it.</summary>
        internal LogInputMode InputMode { get; private set; }
        /// <summary>Who gets the pages while the mode is <see cref="LogInputMode.Page"/>, or nobody yet.</summary>
        internal string PagesTo { get; private set; }
        private string _lastPaged;
        /// <summary>The person whom a press put before the words, as in `Rook Adeyemi, `. The next press puts another one in that place.</summary>
        private string _addressed;
        /// <summary>The words in the field, for when Esc puts back those from before.</summary>
        private string _chatWords = string.Empty, _searchWords = string.Empty;

        /// <summary>The way out that the player pressed under the text of the room.</summary>
        internal Action<MushExitRef> ExitPressed { get; set; }

        /// <summary>The height of what is offered.</summary>
        private float _offersHeight;
        /// <summary>The height of the question that waits over it.</summary>
        private float _questionHeight;
        /// <summary>Whether the log is the high one: on foot, and at the controls, where the cards of the ship or the unit need the room.</summary>
        private bool _openOnFoot = true, _openAtControls;
        private const float OpenAtControls = 430f;

        /// <summary>Whether the log is the high one now. The walk and the controls each have a choice of their own, for as long as the client runs.</summary>
        internal bool IsLogOpen => OnFoot ? _openOnFoot : _openAtControls;

        /// <summary>Makes the log high, for what has no room in the low one.</summary>
        internal void ShowLog()
        {
            if (!IsLogOpen) ToggleCommsExpanded();
        }

        /// <summary>How high the offers can be, so that some lines of the log stay over them.</summary>
        internal float OfferRoom => _log?.OfferRoom ?? 0f;

        /// <summary>Gives the offers this height, and the lines the rest. The offers call it, also with 0.</summary>
        internal void SetOfferHeight(float h)
        {
            // The question stands on them.
            if (_offersHeight != h) _questionCard?.Moved();
            _offersHeight = h;
            LayOutChat();
        }

        /// <summary>
        /// Gives the question over the offers this height, also 0. The offers have less room then, or more, so for a moment a press on one of
        /// them does nothing: it can be meant for what lay there before.
        /// </summary>
        private void SetQuestionHeight(float h)
        {
            if (_questionHeight == h) return;
            _questionHeight = h;
            _offerDesk?.RowsMoved();
            LayOutChat();
        }

        private void BuildLog()
        {
            ShowCommsTimestamps = !Application.isPlaying || PlayerPrefs.GetInt(PrefShowCommsTimestamps, 1) != 0;

            _log = new TacSimLogPanel(_hudRoot.transform, _uiFont);
            _commsPanelRect = _log.Root;
            _chatInput = _log.Input;
            _commsSearchInput = _log.Search;
            CommsLog = new TacSimCommsLog(_log.Scroll, _uiFont, _log.NewBelow) { WithTimes = ShowCommsTimestamps };

            _log.OnTab += SelectChatLogTab;
            _log.OnFind += ToggleCommsSearch;
            _log.OnSize += ToggleCommsExpanded;
            _log.OnTimes += () => SetShowCommsTimestamps(!ShowCommsTimestamps);
            _log.OnClear += () =>
            {
                _searchWords = string.Empty;
                // After Esc the field tells nothing of a new text until it has the keys again.
                _commsSearchInput.SetTextWithoutNotify(string.Empty);
                SetCommsSearchQuery(string.Empty);
                _commsSearchInput.ActivateInputField();
            };
            _log.OnMode += PressInputMode;
            _log.OnPalette += () => CommandPalette?.SetOpen(true);
            _log.OnEnter += SubmitChatInput;
            CommsLog.OnNewBelow += LayOutChat;
            CommsLog.Rows.OnOlderPressed += RequestEarlierNarrativeBacklog;
            CommsLog.Rows.OnExitPressed += exit => ExitPressed?.Invoke(exit);

            _commsSearchInput.onValueChanged.AddListener(typed =>
            {
                // On Esc the engine puts the old words back. Each new search goes to the newest line, and the player would lose their place.
                if (_commsSearchInput.wasCanceled && !_commsSearchInput.isFocused) return;
                _searchWords = typed;
                SetCommsSearchQuery(typed);
            });
            _commsSearchInput.onEndEdit.AddListener(_ =>
            {
                if (_commsSearchInput.wasCanceled) _commsSearchInput.SetTextWithoutNotify(_searchWords);
            });
            _chatInput.onSubmit.AddListener(_ => SubmitChatInput());
            _chatInput.onValueChanged.AddListener(HandleChatInputValueChanged);
            _chatInput.onEndEdit.AddListener(_ => LeaveChatInput());

            BuildOffers(_log.OfferSlot);
            BuildQuestions(_log.QuestionSlot);
            RefreshChatTabHighlights();
            RefreshCommsToolbarVisuals();
            ShowInputMode();
            LayOutChat();
        }

        partial void ResetLog()
        {
            _seenBacklogSeqs.Clear();
            HasMoreNarrativeBacklog = true;
            _askedForOlderAt = null;
            _commsSearchQuery = string.Empty;
            _searchWords = string.Empty;
            for (int i = 0; i < _chatTabUnread.Length; i++) _chatTabUnread[i] = false;
            ActiveChatTab = ChatLogTab.All;
            // Another character says other things to other people.
            _commandHistory.Clear();
            _commandHistoryCursor = 0;
            _draft = default;
            _lastPaged = null;
            _addressed = null;
            _chatFocusArmedPrefix = null;
            CommsLog?.Clear();
            if (_log == null) return;
            _commsSearchInput.SetTextWithoutNotify(string.Empty);
            _log.SearchRow.gameObject.SetActive(false);
            WriteInput(LogInputMode.Command, null, string.Empty);
            RefreshChatTabHighlights();
            RefreshCommsToolbarVisuals();
            LayOutChat();
        }

        // ---- The line that the player writes ------------------------------------------------------------------

        /// <summary>The line as it would go out now, with what the mode puts before the words.</summary>
        internal string LineInTheField => _chatInput == null ? string.Empty
            : TacSimInputMode.Lit(InputMode, _chatInput.text) == LogInputMode.Command ? _chatInput.text
            : TacSimInputMode.Before(InputMode, PagesTo) + _chatInput.text;

        private IEnumerable<string> ChannelWords => SocialModal?.ChannelWords;

        /// <summary>
        /// Puts a line in the field, and sends nothing. The mode goes with it: `page Bob=` is a page to Bob, and an order to a unit
        /// is a command, whatever the player said before. Words that have to go for it are in the history.
        /// </summary>
        public void PrefillChatInput(string prefixText)
        {
            if (_chatInput == null) return;
            // The clean view hides the field, but not every window that writes in it.
            if (_isCinematicHudActive) DisplayOptions?.ToggleCinematicHudMode();
            string value = prefixText ?? string.Empty;
            string typed = _chatInput.text.Trim();
            if (typed.Length > 1 && value.IndexOf(typed, StringComparison.Ordinal) < 0) RecordCommandHistory(TacSimInputMode.LineOf(InputMode, PagesTo, typed, ChannelWords));
            bool begins = value.Length == 1 && (value[0] == '+' || value[0] == '/' || value[0] == '@');
            _chatFocusArmedPrefix = begins ? value : null;
            if (begins) _chatFocusArmedFrame = Time.frameCount;
            var (mode, to, words) = TacSimInputMode.Of(value, InputMode, PagesTo, ChannelWords);
            // `say Rook Adeyemi, ` is a name, and the words after it are still to come.
            string said = words.TrimEnd();
            _addressed = mode == LogInputMode.Say && said.EndsWith(",", StringComparison.Ordinal) ? said.Substring(0, said.Length - 1) : null;
            WriteInput(mode, to, words);
            FocusChatInput();
        }

        /// <summary>Puts the cursor behind the words that stand in the field.</summary>
        private void FocusChatInput()
        {
            _chatInput.Select();
            _chatInput.ActivateInputField();
            // The field gets the keys only at the end of the frame, and keeps the cursor there then (`TacSimLineField`).
            _chatInput.MoveTextEnd(shift: false);
            HandleInputComposingEdited(_chatInput.text, isNpcSayBox: false);
        }

        private void WriteInput(LogInputMode mode, string to, string words)
        {
            InputMode = mode;
            PagesTo = to;
            _chatWords = words ?? string.Empty;
            _chatInput.SetTextWithoutNotify(_chatWords);
            ShowInputMode();
        }

        private void ShowInputMode() => _log.ShowMode(TacSimInputMode.Lit(InputMode, _chatInput.text), PagesTo);

        /// <summary>The words stay. A page goes to the last one who got one; a second press on Page asks for another name.</summary>
        private void PressInputMode(LogInputMode mode)
        {
            string to = mode != LogInputMode.Page ? PagesTo : InputMode == LogInputMode.Page && !string.IsNullOrEmpty(PagesTo) ? null : PagesTo ?? _lastPaged;
            WriteInput(mode, to, _chatInput.text);
            FocusChatInput();
        }

        /// <summary>
        /// The player leaves the field. After Esc the engine puts the words back that stood there when they came, so what they wrote
        /// since is written again.
        /// </summary>
        private void LeaveChatInput()
        {
            if (_chatInput.wasCanceled && _chatInput.text != _chatWords)
            {
                _chatInput.SetTextWithoutNotify(_chatWords);
                ShowInputMode();
            }
            SetComposingState(false);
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
        /// <param name="addressed">Who stands before the words already. A comma alone tells of no name: "Hi, can you help me".</param>
        public static string ApplyNpcAddressPrefill(string currentInput, string targetName, string addressed = null)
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
                foreach (string name in new[] { addressed, addr })
                    if (!string.IsNullOrEmpty(name) && afterSay.StartsWith($"{name},", StringComparison.Ordinal))
                        return prefix + afterSay.Substring(name.Length + 1).TrimStart();
                return prefix + afterSay;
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
            // A pose and a page are no words that one says to this person.
            bool keeps = InputMode == LogInputMode.Command || InputMode == LogInputMode.Say;
            PrefillChatInput(ApplyNpcAddressPrefill(keeps ? LineInTheField : string.Empty, npcName, _addressed));
            _addressed = PrimaryObjectName(npcName);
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

        private void HandleChatInputValueChanged(string val)
        {
            // While the engine puts the old words back, those of the player are not these.
            if (!_chatInput.wasCanceled || _chatInput.isFocused) _chatWords = val;
            if (!string.IsNullOrEmpty(_chatFocusArmedPrefix) && _chatFocusArmedPrefix.Length == 1)
            {
                if (Time.frameCount <= _chatFocusArmedFrame + 1 &&
                    string.Equals(val, _chatFocusArmedPrefix + _chatFocusArmedPrefix, StringComparison.Ordinal))
                {
                    string single = _chatFocusArmedPrefix;
                    _chatFocusArmedPrefix = null;
                    WriteInput(InputMode, PagesTo, single);
                    _chatInput.MoveTextEnd(shift: false);
                    HandleInputComposingEdited(single, isNpcSayBox: false);
                    return;
                }
                if (Time.frameCount > _chatFocusArmedFrame + 1 || !string.Equals(val, _chatFocusArmedPrefix, StringComparison.Ordinal))
                    _chatFocusArmedPrefix = null;
            }
            ShowInputMode();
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
            // Neither during the sign-in nor in the clean view.
            if (_hudRoot != null && !_hudRoot.activeSelf || !_commsPanelRect.gameObject.activeSelf)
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

            // The Enter that sent a line, or ended a search, does not open the field again: the next keys are for the walk.
            if (enterKeyDown && _logHadKeys)
            {
                // The engine keeps it as the selected one. The next Esc would only take that away, and open no menu.
                EventSystem.current?.SetSelectedGameObject(null);
                return false;
            }
            if (enterKeyDown && !_windowFieldHadKeys)
            {
                // A talk with a field takes the next line. A click, or `/`, still writes in the log.
                if (!Panels.TakesEnter()) FocusChatInput();
                return true;
            }

            return false;
        }

        private void HandleInputComposingEdited(string rawValue, bool isNpcSayBox)
        {
            if (isNpcSayBox && !string.IsNullOrEmpty(_modalCommandPrefix))
                return;

            bool shouldCompose = isNpcSayBox ? !string.IsNullOrWhiteSpace(rawValue) : TacSimInputMode.Composes(InputMode, rawValue, ChannelWords);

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
            // While nothing can be sent, the words stay, and the panel says why.
            if (_chatInput == null || string.IsNullOrWhiteSpace(_chatInput.text) || WhyNothingGoes != null) return;
            string line = TacSimInputMode.LineOf(InputMode, PagesTo, _chatInput.text, ChannelWords);
            RecordCommandHistory(line);
            _lastPaged = TacSimInputMode.PagedIn(line) ?? _lastPaged;
            // Also a page that was written as a command: Page goes on with the one who got the last one.
            WriteInput(InputMode, TacSimInputMode.PagedIn(line) ?? PagesTo, string.Empty);
            SetComposingState(false);
            // A command and its answer stand in the tab System, and elsewhere the player would see neither.
            if (ActiveChatTab != ChatLogTab.All && ActiveChatTab != ChatLogTab.System && !TacSimTypedLine.IsSpeech(line, ChannelWords))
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
            foreach (var (line, shown) in CommsLog.Lines.Skip(Math.Max(0, CommsLog.Lines.Count - maxCount)))
            {
                // Strip Unity rich-text tags so server-queued log excerpts stay clean plain text
                string plain = System.Text.RegularExpressions.Regex.Replace(shown ?? string.Empty, "<[^>]+>", string.Empty).Trim();
                if (!string.IsNullOrEmpty(plain))
                    result.Add($"{line.Clock} {plain}".Trim());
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

        /// <summary>An earlier line comes back in the mode that it belongs to. Behind the last one is what the player had begun.</summary>
        public string RecallCommandHistory(int delta)
        {
            if (_commandHistory.Count == 0) return string.Empty;
            int before = _commandHistoryCursor;
            _commandHistoryCursor = Mathf.Clamp(_commandHistoryCursor + delta, 0, _commandHistory.Count);
            bool isDraft = _commandHistoryCursor == _commandHistory.Count;
            string recalled = isDraft ? string.Empty : _commandHistory[_commandHistoryCursor];
            if (_chatInput == null || _commandHistoryCursor == before) return recalled;
            if (before == _commandHistory.Count) _draft = (InputMode, PagesTo, _chatInput.text);
            var (mode, to, words) = isDraft ? _draft : TacSimInputMode.Of(recalled, _draft.mode, _draft.to, ChannelWords);
            WriteInput(mode, to, words);
            _chatInput.MoveTextEnd(shift: false);
            HandleInputComposingEdited(words, isNpcSayBox: false);
            return isDraft ? words ?? string.Empty : recalled;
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
            if (OnFoot) _openOnFoot = !_openOnFoot;
            else _openAtControls = !_openAtControls;
            LayOutChat();
        }

        /// <summary>Puts the log in its place and follows what no event tells: where the player is, the connection, and the size of the screen.</summary>
        internal void LayOutChat()
        {
            if (_log == null) return;
            float height = _hudRoot.GetComponent<RectTransform>().rect.height;
            // Nothing has laid out the canvas yet, or there is no engine to do it.
            if (height < 1f) height = TacSimScreenFit.BoardHeight;
            const float foot = TacSimFrameLayout.BottomMargin;
            // On foot the open log begins under the map, also where there is none, so that it does not jump from room to room.
            float low = foot + TacSimFrameLayout.LogCollapsed;
            float top = OnFoot ? _openOnFoot ? Mathf.Max(low, height - TacSimFrameLayout.LogTop) : low
                : _openAtControls ? foot + OpenAtControls : Room?.ChatTop(height) ?? low;
            _log.ShowSize(IsLogOpen);
            _log.ShowTrouble(WhyTheLineStays());
            CommsLog.Rows.CanAsk = WhyNothingGoes == null;
            CommsLog.InRoom = OnFoot;
            FollowOlder();
            CommsLog.BottomRose(_log.LayOut(top, _offersHeight, _questionHeight, CommsLog.SaysNewBelow));
            CommsLog.Follow();
        }

        /// <summary>Why nothing can be sent, with what the connection does about it, or null.</summary>
        private string WhyTheLineStays()
        {
            if (WhyNothingGoes == null) return null;
            const string until = "Nothing can be sent until then.";
            double wait = _boundWs.SecondsToNextTry;
            return _boundWs.State switch
            {
                MushWsConnectionState.Reconnecting when wait > 0.0 => $"Reconnecting. Next try in {Math.Ceiling(wait):0} s. {until}",
                MushWsConnectionState.Reconnecting => $"Reconnecting. Trying now. {until}",
                MushWsConnectionState.Connecting => "Connecting. Nothing can be sent yet.",
                _ => "Not connected. Nothing can be sent.",
            };
        }

        private void RefreshChatTabHighlights() => _log?.ShowTabs(ActiveChatTab, HasUnread);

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
            if (_log == null) return;
            bool next = !IsCommsSearchOpen;
            _log.SearchRow.gameObject.SetActive(next);
            if (next)
            {
                _commsSearchInput.Select();
                _commsSearchInput.ActivateInputField();
            }
            else
            {
                _searchWords = string.Empty;
                _commsSearchInput.SetTextWithoutNotify(string.Empty);
                _commsSearchInput.DeactivateInputField();
                if (_commsSearchQuery.Length > 0)
                {
                    _commsSearchQuery = string.Empty;
                    RebuildVisibleCommsLog();
                }
            }
            RefreshCommsToolbarVisuals();
            LayOutChat();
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
            if (CommsLog == null) return;
            CommsLog.WithTimes = show;
            RefreshCommsToolbarVisuals();
        }

        public void RequestEarlierNarrativeBacklog()
        {
            if (!HasMoreNarrativeBacklog || _askedForOlderAt is float at && Time.unscaledTime - at < OlderAnswerSeconds) return;
            _askedForOlderAt = Time.unscaledTime;
            FollowOlder();
            // Without a number the server would send its newest lines, which stand in the log already.
            OnNarrativeBacklogRequested?.Invoke(OldestNarrativeBacklogSeq);
        }

        /// <summary>What the button over the lines says. Only speech can be fetched, so it stands in the tabs that have some.</summary>
        private void FollowOlder()
        {
            var state = !HasMoreNarrativeBacklog || ActiveChatTab == ChatLogTab.Combat || ActiveChatTab == ChatLogTab.System ? TacSimOlderLines.None
                : _askedForOlderAt is not float at ? TacSimOlderLines.More
                : Time.unscaledTime - at < OlderAnswerSeconds ? TacSimOlderLines.Loading : TacSimOlderLines.NoAnswer;
            if (CommsLog.Rows.Older != state) CommsLog.Rows.ShowOlder(state);
        }

        public void ApplyNarrativeBacklog(JsonNode data)
        {
            if (data == null || !data.IsObject) return;
            var backlog = data["backlog"];
            if (backlog == null || !backlog.IsObject) return;

            HasMoreNarrativeBacklog = backlog.Bool("more", false);
            _askedForOlderAt = null;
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
                        if (CommsLog.HasSeq(seq) || prepended.Exists(one => one.Seq == seq)) continue;
                        _seenBacklogSeqs.Add(seq);
                    }

                    string kind = item.Str("kind", "emit");
                    var actorNode = item["actor"];
                    string speaker = actorNode != null && actorNode.IsObject ? actorNode.Str("name", string.Empty) : string.Empty;
                    string rich = MushProtocol.RenderRichTextToUnityMarkup(item["text"]);
                    if (string.IsNullOrEmpty(rich))
                        rich = MushProtocol.EscapeUnityRichText(MushProtocol.FlattenRichText(item["text"]));
                    if (string.IsNullOrEmpty(rich)) continue;

                    prepended.Add(TacSimLogLine.Narrative(kind, speaker, MushProtocol.FlattenRichText(item["text"]), rich, item.Long("ts", -1)).Older().Numbered(seq));
                }
            }

            if (prepended.Count > 0) CommsLog.Prepend(prepended);
            FollowOlder();
            RefreshCommsSearchCount();
        }

        private void RefreshCommsToolbarVisuals()
        {
            if (_log == null) return;
            int all = CommsSearchQuery.Length > 0 ? CommsLog.LinesInTab : 0;
            _log.ShowSearch(IsCommsSearchOpen, CommsSearchQuery.Length > 0 ? $"{CommsLog.Matches} of {all} line{(all == 1 ? string.Empty : "s")}" : string.Empty, ShowCommsTimestamps);
        }

        private void RebuildVisibleCommsLog()
        {
            CommsLog.Show(ActiveChatTab, CommsSearchQuery);
            FollowOlder();
            RefreshCommsSearchCount();
        }

        private void RefreshCommsSearchCount()
        {
            if (IsCommsSearchOpen || CommsSearchQuery.Length > 0) RefreshCommsToolbarVisuals();
        }

        public string ChatLogSnapshot => string.Join("\n", CommsLog.Lines.Select(one => one.shown));

        /// <summary>A word of the client on itself. What the server sends and what happens in a fight has a type of its own.</summary>
        public void AppendLogLine(string richLine) => AppendLogLine(TacSimLogLine.Note(null, richLine));

        public void AppendLogLine(in TacSimLogLine line)
        {
            if (string.IsNullOrWhiteSpace(line.Markup)) return;
            // What the log had to drop can be fetched again.
            if (CommsLog.Append(line) && !HasMoreNarrativeBacklog) HasMoreNarrativeBacklog = true;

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
