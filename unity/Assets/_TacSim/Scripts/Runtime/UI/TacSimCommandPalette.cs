using System;
using System.Collections.Generic;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public readonly struct PaletteEntry
    {
        public readonly string Category;
        public readonly string Title;
        public readonly string Subtitle;
        public readonly string SearchBlob;
        public readonly Action Execute;

        public PaletteEntry(string category, string title, string subtitle, Action execute, string extraKeywords = null)
        {
            Category = category ?? string.Empty;
            Title = title ?? string.Empty;
            Subtitle = subtitle ?? string.Empty;
            SearchBlob = string.IsNullOrEmpty(extraKeywords)
                ? $"{Category} {Title} {Subtitle}".ToLowerInvariant()
                : $"{Category} {Title} {Subtitle} {extraKeywords}".ToLowerInvariant();
            Execute = execute;
        }
    }

    /// <summary>
    /// Spotlight / VSCode / EVE-style `Ctrl+K` Fuzzy Command &amp; Fast-Travel Palette.
    /// Searches live 3D Station rooms &amp; Ship compartments (lighting up 3D Wayfinder trails),
    /// Solar System ports, live role-authorized `commands.list` server verbs, and MMORPG UI modals with full keyboard control.
    /// </summary>
    public sealed class TacSimCommandPalette : MonoBehaviour
    {
        public event Action<string> OnCommandRequested;
        public event Action<string> OnPrefillCommandRequested;
        public event Action<string> OnPlotStationRoomRequested;
        public event Action<string> OnPlotShipCompartmentRequested;
        public event Action<string> OnInspectSolarPortRequested;
        public event Action<string> OnUiActionRequested;
        public event Action<string> OnArenaActionRequested;
        public event Action<int> OnReplayFollowUnitRequested;

        private const int MaxVisibleRows = 10;

        private readonly struct ServerCommandInfo
        {
            public readonly string Name;
            public readonly string Usage;
            public readonly string Summary;
            public readonly string Module;
            public readonly string ExtraKeywords;

            public ServerCommandInfo(string name, string usage, string summary, string module, string extraKeywords)
            {
                Name = name;
                Usage = usage;
                Summary = summary;
                Module = module;
                ExtraKeywords = extraKeywords;
            }
        }

        private sealed class PooledRow
        {
            public GameObject Root;
            public Image Background;
            public Button Button;
            public Text Label;
            public int MatchedIndex;
        }

        private Font _font;
        private GameObject _modalRoot;
        private InputField _searchInput;
        private Text _footerText;
        private readonly List<PooledRow> _rowPool = new List<PooledRow>(MaxVisibleRows);

        private readonly List<PaletteEntry> _allEntries = new List<PaletteEntry>(256);
        private readonly List<ServerCommandInfo> _serverCommands = new List<ServerCommandInfo>(160);
        private readonly List<int> _filteredIndices = new List<int>(256);
        /// <summary>The typed line itself, offered beside the matches. Its place in `_filteredIndices` is SendAsTyped.</summary>
        private PaletteEntry _typedEntry;
        private const int SendAsTyped = -1;
        private int _selectedCursor;

        private StationWorldController _station;
        private ShipInteriorController _ship;
        private OocArenaController _arena;
        private SpaceFlightController _space;
        private TacSimQuestJournal _quests;
        private TacSimTradeAndShipState _trade;
        private TacSimSolarSystemMap _solarMap;
        private TacSimActiveStage _activeStage = TacSimActiveStage.StationWalk;

        public bool IsOpen => _modalRoot != null && _modalRoot.activeSelf;
        public int FilteredMatchCount => _filteredIndices.Count - (_filteredIndices.Contains(SendAsTyped) ? 1 : 0);
        private PaletteEntry FilteredEntry(int row) =>
            _filteredIndices[row] == SendAsTyped ? _typedEntry : _allEntries[_filteredIndices[row]];
        public int ServerCommandCount => _serverCommands.Count;
        public int SelectedIndex => _selectedCursor;
        public string SelectedEntryTitle =>
            (_selectedCursor >= 0 && _selectedCursor < _filteredIndices.Count)
                ? FilteredEntry(_selectedCursor).Title
                : string.Empty;

        public List<string> GetFilteredTitlesSnapshot()
        {
            var list = new List<string>(_filteredIndices.Count);
            for (int i = 0; i < _filteredIndices.Count; i++)
                list.Add(FilteredEntry(i).Title);
            return list;
        }

        public List<string> GetFilteredSubtitlesSnapshot()
        {
            var list = new List<string>(_filteredIndices.Count);
            for (int i = 0; i < _filteredIndices.Count; i++)
                list.Add(FilteredEntry(i).Subtitle);
            return list;
        }

        public string GetRenderedRowMarkupForTests(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _rowPool.Count || !_rowPool[slotIndex].Root.activeSelf)
                return string.Empty;
            return _rowPool[slotIndex].Label != null ? (_rowPool[slotIndex].Label.text ?? string.Empty) : string.Empty;
        }

        private bool QuestNeedsRigRecovery(MushActiveQuest q)
        {
            return q != null &&
                   _quests != null &&
                   _quests.TryGetQuestHoldReadinessSummary(q, out string holdSummary, out _) &&
                   holdSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
        }

        private string FormatQuestReadinessTag(MushActiveQuest q)
        {
            if (q == null || _quests == null) return string.Empty;
            string holdSummary = string.Empty;
            bool hasHold = _quests.TryGetQuestHoldReadinessSummary(q, out holdSummary, out _);
            if (hasHold && holdSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal))
                return "[RECOVER RIG FIRST]";
            if (q.CanFinishNow) return string.Empty;
            if (hasHold && holdSummary.StartsWith("[ORE HOLD READY]", StringComparison.Ordinal))
                return "[ORE HOLD READY]";
            if (_quests.TryGetQuestPreflightReadinessSummary(q, out _, out bool pfStocked))
                return TacSimQuestJournal.PreflightTag(pfStocked);
            if (hasHold && !string.IsNullOrEmpty(holdSummary))
            {
                if (holdSummary.StartsWith("[HOLD READY]", StringComparison.Ordinal)) return "[HOLD READY]";
                if (holdSummary.StartsWith("[HOLD]", StringComparison.Ordinal)) return "[HOLD]";
                if (holdSummary.StartsWith("[READY]", StringComparison.Ordinal)) return "[READY]";
                if (holdSummary.StartsWith("[REFIT CHECK]", StringComparison.Ordinal)) return "[REFIT CHECK]";
                if (holdSummary.StartsWith("[ORE HOLD]", StringComparison.Ordinal)) return "[ORE HOLD]";
            }
            return string.Empty;
        }

        private static string FormatQuestStepSuffix(string key)
        {
            int step = TacSimQuestJournal.GuidedStepNumber(key);
            return step > 0 ? $" [Step {step}/7]" : string.Empty;
        }

        private static bool IsGuidedQuest(string key, string category)
        {
            return string.Equals(category, "guided", StringComparison.OrdinalIgnoreCase) ||
                TacSimQuestJournal.GuidedStepNumber(key) > 0;
        }

        private static string FormatQuestRouteTitle(string rCmd, string rRoom, int rHops)
        {
            if (string.Equals(rCmd, "+ship/board", StringComparison.OrdinalIgnoreCase))
                return "Board Ship";
            if (string.Equals(rCmd, "+ship/leave", StringComparison.OrdinalIgnoreCase))
                return "Cycle Ashore";
            if (string.Equals(rCmd, "+tv/bay in", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(rCmd, "+tv/bay", StringComparison.OrdinalIgnoreCase))
                return "Enter Vehicle Bay";
            return $"Walk -> {rRoom} ({rHops}h)";
        }

        /// <summary>
        /// Returns true when a server command's usage line shows required or optional arguments
        /// (e.g. `&lt;target&gt;`, `[args]`, `=`), indicating the palette should pre-fill chat input instead of firing bare.
        /// </summary>
        public static bool CommandTakesArguments(string usage, string primaryVerb)
        {
            if (string.IsNullOrWhiteSpace(usage)) return false;
            string trimmed = usage.Trim();
            if (trimmed.IndexOf('<') >= 0 || trimmed.IndexOf('[') >= 0 || trimmed.IndexOf('=') >= 0)
                return true;
            if (!string.IsNullOrWhiteSpace(primaryVerb) && trimmed.Length > primaryVerb.Trim().Length + 1)
            {
                int sp = trimmed.IndexOf(' ');
                if (sp > 0 && sp < trimmed.Length - 1)
                    return true;
            }
            return false;
        }

        private static readonly (string slug, string label)[] CorridorPorts =
        {
            ("ceres", "Ceres Freeport"),
            ("stickney", "Stickney Yards (Phobos)"),
            ("luna", "Aitken Highport (Luna)"),
            ("deimos", "Voltaire Anchorage (Deimos)"),
            ("titan", "Ligeia Terminal (Titan)"),
            ("commons", "Freeport Commons (Ceres Surface)"),
            ("rheasilvia", "Rheasilvia Deep (Vesta)"),
            ("occator", "Occator Rim (Ceres Surface)"),
            ("kerwan", "Kerwan Basin"),
            ("ahuna", "Ahuna Mons"),
            ("juling", "Juling Crater"),
            ("urvara", "Urvara Basin")
        };

        /// <summary>
        /// Case-insensitive multi-token fuzzy score: returns &gt;= 0 when every whitespace-separated query token is
        /// in the haystack, or is spelled in order by letters of the title (higher = stronger match), or -1 if
        /// unmatched. `loose` says that a token was only spelled that way.
        /// </summary>
        public static int ScoreFuzzyMatch(string haystackLower, string titleLower, string rawQuery, out bool loose)
        {
            loose = false;
            if (string.IsNullOrWhiteSpace(rawQuery)) return 100;
            if (string.IsNullOrEmpty(haystackLower)) return -1;

            string[] tokens = rawQuery.Trim().ToLowerInvariant().Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int totalScore = 0;
            for (int t = 0; t < tokens.Length; t++)
            {
                string tok = tokens[t];
                int idx = haystackLower.IndexOf(tok, StringComparison.Ordinal);
                if (idx >= 0)
                {
                    totalScore += idx == 0 ? 120 : (80 - Mathf.Min(60, idx));
                    continue;
                }

                // Ordered subsequence fallback (e.g. "shor" -> "ship orders")
                int hi = 0;
                for (int ci = 0; ci < tok.Length; ci++)
                {
                    hi = titleLower.IndexOf(tok[ci], hi) + 1;
                    if (hi == 0) return -1;
                }
                loose = true;
                totalScore += 25;
            }
            return totalScore;
        }

        public void BuildModal(Transform parent, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _rowPool.Clear();

            _modalRoot = CreatePanel(
                parent,
                "CommandPaletteModal",
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(-360f, -245f),
                new Vector2(360f, 245f),
                new Color(0.03f, 0.06f, 0.11f, 0.985f));

            CreatePanel(_modalRoot.transform, "TopAccent", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -3f), Vector2.zero, new Color(0.32f, 0.90f, 1.0f, 0.95f));

            var hdr = CreateText(_modalRoot.transform, "QUICK COMMAND & FAST-TRAVEL PALETTE [CTRL+K]", 14, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.92f, 1f));
            SetRect(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -34f), new Vector2(-106f, -6f));

            var closeBtn = CreateButton(_modalRoot.transform, "ESC", new Color(0.42f, 0.16f, 0.18f), () => SetOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-96f, -32f), new Vector2(-12f, -8f));

            _searchInput = CreateInputField(
                _modalRoot.transform,
                "Type room, port, command, or panel (e.g. exchange, stickney, +quest, options)...",
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(14f, -74f),
                new Vector2(-14f, -38f));
            _searchInput.onValueChanged.AddListener(SetQuery);
            _searchInput.onSubmit.AddListener(_ => ExecuteSelected());

            var listArea = CreatePanel(_modalRoot.transform, "PaletteRows", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(14f, 34f), new Vector2(-14f, -82f), new Color(0.02f, 0.05f, 0.09f, 0.88f));
            var vlg = listArea.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxVisibleRows; i++)
            {
                int slotIdx = i;
                var go = CreatePanel(listArea.transform, $"PaletteRow_{i}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 32f), new Color(0.08f, 0.13f, 0.20f, 0.92f));
                go.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 32f);
                var img = go.GetComponent<Image>();
                img.raycastTarget = true;
                var btn = go.AddComponent<Button>();
                btn.targetGraphic = img;

                var txt = CreateText(go.transform, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
                txt.supportRichText = true;
                SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));

                var row = new PooledRow
                {
                    Root = go,
                    Background = img,
                    Button = btn,
                    Label = txt,
                    MatchedIndex = -1
                };
                btn.onClick.AddListener(() =>
                {
                    _selectedCursor = slotIdx;
                    ExecuteSelected();
                });
                go.SetActive(false);
                _rowPool.Add(row);
            }

            _footerText = CreateText(_modalRoot.transform, "[Up/Down] Select   [Enter] Run   [Esc] Close", 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.64f, 0.78f, 0.88f));
            SetRect(_footerText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(16f, 8f), new Vector2(-16f, 28f));

            _modalRoot.SetActive(false);
        }

        public void BindWorldSources(
            StationWorldController station,
            ShipInteriorController ship,
            OocArenaController arena = null,
            SpaceFlightController space = null)
        {
            _station = station;
            _ship = ship;
            _arena = arena;
            _space = space;
        }

        public void BindQuestJournal(TacSimQuestJournal quests)
        {
            _quests = quests;
        }

        public void BindTradeState(TacSimTradeAndShipState trade)
        {
            _trade = trade;
        }

        public void BindSolarMap(TacSimSolarSystemMap solarMap)
        {
            _solarMap = solarMap;
        }

        public void SetActiveStage(TacSimActiveStage stage)
        {
            _activeStage = stage;
        }

        public bool HasEntryWithTitleForTests(string exactTitle)
        {
            if (string.IsNullOrEmpty(exactTitle)) return false;
            for (int i = 0; i < _allEntries.Count; i++)
            {
                if (string.Equals(_allEntries[i].Title, exactTitle, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        public void SetOpen(bool open)
        {
            if (_modalRoot == null) return;
            _modalRoot.SetActive(open);
            if (open)
            {
                RebuildCatalog();
                if (_searchInput != null)
                {
                    _searchInput.SetTextWithoutNotify(string.Empty);
                    _searchInput.Select();
                    _searchInput.ActivateInputField();
                }
                SetQuery(string.Empty);
            }
            else if (_searchInput != null)
            {
                _searchInput.DeactivateInputField();
            }
        }

        public void ToggleOpen() => SetOpen(!IsOpen);

        public void ResetSessionState()
        {
            _serverCommands.Clear();
            SetOpen(false);
        }

        /// <summary>
        /// Hydrates the palette with the live role-authorized command table from `mushd` (`commands.list`).
        /// </summary>
        public void ApplyServerCommandsList(JsonNode data)
        {
            if (data == null || !data.IsObject) return;
            var arr = data["commands"].AsArray();
            if (arr == null) return;

            _serverCommands.Clear();
            int cap = Mathf.Min(arr.Count, 512);
            for (int i = 0; i < cap; i++)
            {
                var c = arr[i];
                if (!c.IsObject) continue;
                string name = MushProtocol.StripControlChars(c.Str("name", string.Empty)).Trim();
                if (string.IsNullOrEmpty(name)) continue;

                string usage = MushProtocol.StripControlChars(c.Str("usage", string.Empty)).Trim();
                string summary = MushProtocol.StripControlChars(c.Str("summary", string.Empty)).Trim();
                string module = MushProtocol.StripControlChars(c.Str("module", string.Empty)).Trim();

                var kwParts = new List<string>(8);
                if (!string.IsNullOrEmpty(module)) kwParts.Add(module);
                if (!string.IsNullOrEmpty(usage)) kwParts.Add(usage);

                var aliases = c["aliases"].AsArray();
                if (aliases != null)
                {
                    for (int j = 0; j < aliases.Count && j < 8; j++)
                    {
                        string al = MushProtocol.StripControlChars(aliases[j].AsString()).Trim();
                        if (!string.IsNullOrEmpty(al)) kwParts.Add(al);
                    }
                }

                var switches = c["switches"].AsArray();
                if (switches != null)
                {
                    for (int j = 0; j < switches.Count && j < 12; j++)
                    {
                        string sw = MushProtocol.StripControlChars(switches[j].AsString()).Trim();
                        if (!string.IsNullOrEmpty(sw)) kwParts.Add($"{name}/{sw}");
                    }
                }

                _serverCommands.Add(new ServerCommandInfo(
                    name,
                    usage,
                    summary,
                    module,
                    kwParts.Count > 0 ? string.Join(" ", kwParts) : string.Empty));
            }

            if (IsOpen)
            {
                RebuildCatalog();
                SetQuery(_searchInput != null ? _searchInput.text : string.Empty);
            }
        }

        private void FireInArena(string order)
        {
            if (_arena != null && _arena.MayFireAtLock()) OnArenaActionRequested?.Invoke(order);
        }

        public void RebuildCatalog()
        {
            _allEntries.Clear();
            var curatedVerbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // 0. Context-First Live OOC Simulator Arena & 3D Replay Theater Actions
            if (_activeStage == TacSimActiveStage.SimulatorArena && _arena != null)
            {
                if (_arena.IsArenaActive && _arena.State != null)
                {
                    var st = _arena.State;
                    bool arenaWrecked = st.IsWreck;
                    bool arenaImmobile = st.Immobile;
                    bool allWeaponsDry = st.Weapons != null && st.Weapons.Count > 0;
                    if (allWeaponsDry)
                    {
                        for (int wi = 0; wi < st.Weapons.Count; wi++)
                        {
                            var wp = st.Weapons[wi];
                            if (wp != null && (wp.RoundsMax <= 0 || wp.Rounds > 0))
                            {
                                allWeaponsDry = false;
                                break;
                            }
                        }
                    }

                    if (!arenaWrecked)
                    {
                        bool powerCold = string.Equals(st.Power, "off", StringComparison.OrdinalIgnoreCase)
                            || string.Equals(st.Power, "offline", StringComparison.OrdinalIgnoreCase);
                        bool powerNotOnline = _arena.IsPowerNotOnline;
                        bool arenaUnarmed = _arena.IsUnarmedHull;
                        bool arenaWeaponsUnavailable = powerNotOnline || allWeaponsDry || arenaUnarmed;
                        bool hasLockedArenaCt = _arena.TryGetLockedContact(out var lockedArenaCt) && lockedArenaCt != null;
                        bool lockedNonFireable = !string.IsNullOrEmpty(st.LockedDesignator) &&
                            (!hasLockedArenaCt ||
                             lockedArenaCt.IsWreck ||
                             TacSimGroundCombatTactics.IsFriendlyContact(lockedArenaCt) ||
                             TacSimGroundCombatTactics.IsNeutralContact(lockedArenaCt));
                        string squadPrefix = (st.Detachment != null && !string.IsNullOrEmpty(st.Detachment.AllOrderPrefill))
                            ? st.Detachment.AllOrderPrefill
                            : "order all ";

                        if (powerCold)
                        {
                            _allEntries.Add(new PaletteEntry(
                                "ARENA POWER",
                                "Power Up Reactor [Z]",
                                "startup",
                                () => OnArenaActionRequested?.Invoke("startup"),
                                "reactor cold startup power online"));
                        }

                        for (int i = 0; i < st.Contacts.Count; i++)
                        {
                            var ct = st.Contacts[i];
                            if (ct.IsWreck || TacSimGroundCombatTactics.IsFriendlyContact(ct) || TacSimGroundCombatTactics.IsNeutralContact(ct)) continue;
                            if (!MushProtocol.TryValidateSafeCommandToken(ct.Designator, out string safeDesig)) continue;
                            string cls = string.IsNullOrEmpty(ct.ClassLabel) ? "unit" : ct.ClassLabel;
                            string lockLabel = arenaWeaponsUnavailable
                                ? $"Lock {safeDesig} [{cls} · {(int)ct.RangeM}m]"
                                : $"Lock {safeDesig} [{cls} · {(int)ct.RangeM}m · {ct.HitOddsPct}%]";
                            _allEntries.Add(new PaletteEntry(
                                "ARENA LOCK",
                                lockLabel,
                                $"lock {safeDesig}",
                                () => OnArenaActionRequested?.Invoke($"lock {safeDesig}"),
                                $"contact target enemy {safeDesig} {cls}"));
                            _allEntries.Add(new PaletteEntry(
                                "ARENA SCAN",
                                $"Scan {safeDesig} [{cls}]",
                                $"scan {safeDesig}",
                                () => OnArenaActionRequested?.Invoke($"scan {safeDesig}"),
                                $"inspect hull damage {safeDesig} {cls}"));
                        }

                        if (_arena.TerrainGrid?.KeySpots != null)
                        {
                            for (int i = 0; i < _arena.TerrainGrid.KeySpots.Count; i++)
                            {
                                var sp = _arena.TerrainGrid.KeySpots[i];
                                if (!MushProtocol.TryValidateSafeCommandToken(sp.Letter, out string safeLtr, maxLen: 16)) continue;
                                string sName = string.IsNullOrEmpty(sp.Name) ? safeLtr : sp.Name;
                                if (!arenaImmobile && !powerNotOnline)
                                {
                                    _allEntries.Add(new PaletteEntry(
                                        "ARENA DRIVE",
                                        $"Drive to [{safeLtr}] {sName}",
                                        $"drive {safeLtr}",
                                        () => OnArenaActionRequested?.Invoke($"drive {safeLtr}"),
                                        $"waypoint autopilot move spot {safeLtr} {sName}"));
                                }
                                string advCmd = $"{squadPrefix}advance {safeLtr}";
                                _allEntries.Add(new PaletteEntry(
                                    "ARENA SQUAD",
                                    $"Squad Advance to [{safeLtr}] {sName}",
                                    advCmd,
                                    () => OnArenaActionRequested?.Invoke(advCmd),
                                    $"squad order advance keyspot {safeLtr} {sName}"));
                            }
                        }

                        bool mindIsRom = st.Mind != null &&
                            (st.Mind.IsOff || string.Equals(st.Mind.ClassWord, "0", StringComparison.OrdinalIgnoreCase));
                        bool mindSwitchCooling = st.IsMindSwitchCoolingDown;
                        if (st.Mind != null && !mindIsRom && !mindSwitchCooling && st.Mind.Profiles != null)
                        {
                            for (int i = 0; i < st.Mind.Profiles.Count; i++)
                            {
                                if (i == st.Mind.ActiveIndex) continue;
                                string rawProf = st.Mind.Profiles[i];
                                if (!MushProtocol.TryValidateSafeCommandToken(rawProf, out string safeProf, maxLen: 32)) continue;
                                _allEntries.Add(new PaletteEntry(
                                    "ARENA MIND",
                                    $"Switch Mind Profile: {safeProf}",
                                    $"MIND PROFILE {safeProf}",
                                    () => OnArenaActionRequested?.Invoke($"MIND PROFILE {safeProf}"),
                                    $"mind profile preset doctrine {safeProf}"));
                            }
                        }

                        string[] postures = { "return", "guard", "hold" };
                        for (int p = 0; p < postures.Length; p++)
                        {
                            string pw = postures[p];
                            if (string.Equals(st.Posture, pw, StringComparison.OrdinalIgnoreCase)) continue;
                            string pwUp = pw.ToUpperInvariant();
                            _allEntries.Add(new PaletteEntry(
                                "ARENA POSTURE",
                                $"Set Hull Posture: {pwUp}",
                                $"MIND POSTURE {pw}",
                                () => OnArenaActionRequested?.Invoke($"MIND POSTURE {pw}"),
                                $"posture mind roe {pw}"));
                        }

                        string engCmd = $"{squadPrefix}engage";
                        string holdCmd = $"{squadPrefix}hold";
                        string withdrawCmd = $"{squadPrefix}withdraw";
                        string releaseCmd = $"{squadPrefix}release";
                        _allEntries.Add(new PaletteEntry("ARENA SQUAD", "Squad Engage All", engCmd, () => OnArenaActionRequested?.Invoke(engCmd), "squad attack engage all"));
                        _allEntries.Add(new PaletteEntry("ARENA SQUAD", "Squad Hold Position", holdCmd, () => OnArenaActionRequested?.Invoke(holdCmd), "squad defend hold position"));
                        _allEntries.Add(new PaletteEntry("ARENA SQUAD", "Squad Withdraw", withdrawCmd, () => OnArenaActionRequested?.Invoke(withdrawCmd), "squad retreat withdraw fall back"));
                        string rawSupportTarget = (hasLockedArenaCt && !lockedArenaCt.IsWreck &&
                                                   TacSimGroundCombatTactics.IsFriendlyContact(lockedArenaCt) &&
                                                   !string.IsNullOrEmpty(lockedArenaCt.Designator))
                            ? lockedArenaCt.Designator
                            : st.Callsign;
                        if (MushProtocol.TryValidateSafeCommandToken(rawSupportTarget, out string safeSupportTarget, maxLen: 16))
                        {
                            string supCmd = $"{squadPrefix}support {safeSupportTarget}";
                            _allEntries.Add(new PaletteEntry("ARENA SQUAD", $"Squad Support ({safeSupportTarget})", supCmd, () => OnArenaActionRequested?.Invoke(supCmd), $"squad escort support protect {safeSupportTarget}"));
                        }
                        _allEntries.Add(new PaletteEntry("ARENA SQUAD", "Squad Release Orders", releaseCmd, () => OnArenaActionRequested?.Invoke(releaseCmd), "squad release clear orders"));
                        if (st.Detachment?.MyOrder != null)
                        {
                            string resp = (st.Detachment.MyOrder.Response ?? string.Empty).Trim();
                            string objLbl = !string.IsNullOrEmpty(st.Detachment.MyOrder.Objective)
                                ? st.Detachment.MyOrder.Objective
                                : "Order";
                            if (!string.Equals(resp, "wilco", StringComparison.OrdinalIgnoreCase) &&
                                !string.IsNullOrEmpty(st.Detachment.WilcoCommand))
                            {
                                string wilcoCmd = st.Detachment.WilcoCommand;
                                _allEntries.Add(new PaletteEntry(
                                    "ARENA ORDER",
                                    $"Acknowledge Order (Wilco): {objLbl}",
                                    wilcoCmd,
                                    () => OnArenaActionRequested?.Invoke(wilcoCmd),
                                    $"arena detachment order wilco acknowledge confirm {objLbl}"));
                            }
                            if (!string.Equals(resp, "negative", StringComparison.OrdinalIgnoreCase) &&
                                !string.IsNullOrEmpty(st.Detachment.NegativeCommand))
                            {
                                string negCmd = st.Detachment.NegativeCommand;
                                _allEntries.Add(new PaletteEntry(
                                    "ARENA ORDER",
                                    $"Decline Order (Negative): {objLbl}",
                                    negCmd,
                                    () => OnArenaActionRequested?.Invoke(negCmd),
                                    $"arena detachment order negative decline refuse {objLbl}"));
                            }
                        }
                    }

                    _allEntries.Add(new PaletteEntry("ARENA", "Cycle Gunner Optics (1x / 2.5x / 4x) [Q]", "Zoom gunner sights", () => OnUiActionRequested?.Invoke("ui:cycle_optics"), "optics zoom sniper reticle sight"));

                    if (!arenaWrecked)
                    {
                        bool powerNotOnline = _arena.IsPowerNotOnline;
                        bool arenaUnarmed = _arena.IsUnarmedHull;
                        // Review B-45: Require at least one ready weapon with ammo, and conservatively treat
                        // a locked designator missing from the contact list as non-fireable (matching hotkeys).
                        bool hasReadyWeapon = st.Weapons.Count == 0 ||
                            st.Weapons.Exists(w => w != null && w.Ready && !(w.RoundsMax > 0 && w.Rounds <= 0));
                        bool hasLockedDesig = !string.IsNullOrEmpty(st.LockedDesignator);
                        bool lockedNonFireable = hasLockedDesig &&
                            (!_arena.TryGetLockedContact(out var lockedCmdCt) ||
                             lockedCmdCt == null ||
                             lockedCmdCt.IsWreck ||
                             TacSimGroundCombatTactics.IsFriendlyContact(lockedCmdCt));
                        _allEntries.Add(new PaletteEntry("ARENA", "Toggle Auto-Lock Nearest [L]", _arena.HasAutoLockRule ? "Disable standing auto-lock rule" : "LOCK nearest WHEN nolock", () => _arena.ToggleAutoLockRule(), "auto lock rule nearest"));
                        if (!arenaUnarmed && !allWeaponsDry && hasReadyWeapon && !lockedNonFireable && !powerNotOnline)
                        {
                            _allEntries.Add(new PaletteEntry("ARENA", "Fire Main Weapon [Space]", "fire", () => FireInArena("fire"), "shoot gun cannon"));
                            _allEntries.Add(new PaletteEntry("ARENA", "Volley All Weapons [G]", "fire all", () => FireInArena("fire all"), "salvo alpha strike volley"));
                        }
                        if (!arenaUnarmed && !allWeaponsDry && !powerNotOnline)
                        {
                            string fireGateVerb = st.WeaponsFree ? "fire hold" : "fire free";
                            _allEntries.Add(new PaletteEntry("ARENA", st.WeaponsFree ? "Set Weapons Hold [F]" : "Set Weapons Free [F]", fireGateVerb, () => OnArenaActionRequested?.Invoke(fireGateVerb), "hold free weapons gate"));
                        }
                        if (st.HasEcm)
                        {
                            string emconCmd = st.EmconSilent ? "emcon on" : "emcon off";
                            _allEntries.Add(new PaletteEntry("ARENA", "Toggle EMCON Jammer [M]", emconCmd, () => OnArenaActionRequested?.Invoke(emconCmd), "ecm radar silent jammer"));
                        }
                        _allEntries.Add(new PaletteEntry("ARENA", "Active Sensor Sweep [N]", "scan", () => OnArenaActionRequested?.Invoke("scan"), "radar ping scan"));
                        if (!arenaImmobile && !powerNotOnline)
                            _allEntries.Add(new PaletteEntry("ARENA", "All Stop [X / 0]", "speed 0", () => OnArenaActionRequested?.Invoke("speed 0"), "halt brake stop"));
                    }
                    _allEntries.Add(new PaletteEntry("ARENA", "Exit Simulator Pod", "exit", () => OnArenaActionRequested?.Invoke("exit"), "leave disembark pod"));
                }
                else if (_arena.IsSpectatorTheaterActive && _arena.ActiveReplayDoc != null)
                {
                    var doc = _arena.ActiveReplayDoc;
                    for (int i = 0; i < doc.Roster.Count; i++)
                    {
                        int capturedIdx = i;
                        var r = doc.Roster[i];
                        string teamTag = r.IsBlue ? "BLUE" : "RED";
                        _allEntries.Add(new PaletteEntry(
                            "REPLAY CAM",
                            $"Follow Unit {r.Callsign} [{teamTag}]",
                            "Bind 3D spectator camera to unit",
                            () => OnReplayFollowUnitRequested?.Invoke(capturedIdx),
                            $"camera spectate watch {r.Callsign} {teamTag}"));
                    }
                    if (_arena.IsReplayModeActive)
                    {
                        bool hasDuration = doc.EndMs > 0;
                        bool hasHighlights = (doc.Shots != null && doc.Shots.Count > 0) || (doc.Destroyed != null && doc.Destroyed.Count > 0);
                        bool hasWrecks = doc.Destroyed != null && doc.Destroyed.Count > 0;
                        if (hasDuration)
                            _allEntries.Add(new PaletteEntry("REPLAY", "Restart Replay from 0:00 [R]", "Rewind tape to start and play", () => _arena.RestartReplayFromStart(), "restart rewind beginning 0:00"));
                        if (hasDuration && hasHighlights)
                        {
                            _allEntries.Add(new PaletteEntry("REPLAY", "Jump to Next Combat Highlight []]", "Next hit or wreck timestamp", () => _arena.StepReplayToEvent(+1), "event kill shot next"));
                            _allEntries.Add(new PaletteEntry("REPLAY", "Jump to Previous Combat Highlight [[]", "Previous hit or wreck timestamp", () => _arena.StepReplayToEvent(-1), "event kill shot previous back"));
                        }
                        if (hasDuration && hasWrecks)
                        {
                            _allEntries.Add(new PaletteEntry("REPLAY", "Jump to Next Wreck [W]", "Next destroyed unit timestamp", () => _arena.StepReplayToWreck(+1), "wreck kill destroyed next"));
                            _allEntries.Add(new PaletteEntry("REPLAY", "Jump to Previous Wreck [Shift+W]", "Previous destroyed unit timestamp", () => _arena.StepReplayToWreck(-1), "wreck kill destroyed previous"));
                        }
                        if (hasDuration)
                            _allEntries.Add(new PaletteEntry("REPLAY", "Toggle Replay Play / Pause [Space]", "Pause or resume match tape", () => _arena.ToggleReplayPlaying(), "play pause"));
                    }
                    if (_arena.IsLiveObserverActive)
                    {
                        _allEntries.Add(new PaletteEntry("OBSERVER", "Stop Live Match Watch", "@arena/watch off", () => OnCommandRequested?.Invoke("@arena/watch off"), "stop leave exit watch observer"));
                    }
                    _allEntries.Add(new PaletteEntry("REPLAY", "Cycle Spectator Optics Zoom [Q]", "Zoom 1x / 2.5x / 4x camera", () => OnUiActionRequested?.Invoke("ui:cycle_optics"), "optics zoom camera"));
                }
            }
            else if (_activeStage == TacSimActiveStage.ShipHelmSeated && _space != null && _space.IsDockingActive)
            {
                var dockSession = _space.ActiveDockingSession;
                bool spaceWrecked = _space.IsHullWrecked;
                if (!spaceWrecked)
                {
                    bool overSpeed = dockSession != null && dockSession.VzMmps > DockingClientSession.GateClosureMaxMmps;
                    if (overSpeed)
                    {
                        _allEntries.Add(new PaletteEntry(
                            "DOCKING",
                            "Emergency Closure Brake [F]",
                            $"Over-speed {dockSession.VzMmps} mm/s — brake immediately",
                            () => _space.TriggerDockingBrakePulse(),
                            "dock brake emergency overspeed slow reverse closure"));
                    }
                    string dampDetail = dockSession != null
                        ? (dockSession.DampenersOn ? "Currently COUPLED — release RCS dampeners" : "Currently FREE — couple RCS dampeners")
                        : "Stabilize 6-DOF translation & rotation";
                    _allEntries.Add(new PaletteEntry("DOCKING", "Toggle Docking Dampeners [X]", dampDetail, () => _space.ProcessDockingHotkeys(keyXDown: true, keyGDown: false, keyBackspaceDown: false), "dock dampeners rcs stabilize"));
                    _allEntries.Add(new PaletteEntry("DOCKING", _space.GuidanceAssistEnabled ? "Disable Guidance Assist [G]" : "Enable Guidance Assist [G]", "Toggle 6-DOF docking guidance assist", () => _space.ProcessDockingHotkeys(keyXDown: false, keyGDown: true, keyBackspaceDown: false), "dock guidance assist auto"));
                    if (!overSpeed)
                    {
                        _allEntries.Add(new PaletteEntry("DOCKING", "Closure Brake Pulse [F]", "Reduce forward docking closure speed", () => _space.TriggerDockingBrakePulse(), "dock brake slow reverse closure"));
                    }
                }
                _allEntries.Add(new PaletteEntry("DOCKING", "Abort 6-DOF Docking [Backspace]", "+helm/dock abort", () => _space.ProcessDockingHotkeys(keyXDown: false, keyGDown: false, keyBackspaceDown: true), "dock abort cancel exit"));
            }
            else if (_activeStage == TacSimActiveStage.ShipHelmSeated && _space != null && !_space.IsDockingActive)
            {
                bool spaceWrecked = _space.IsHullWrecked;
                if (!spaceWrecked)
                {
                bool dryDv = _space.HasDeltaV && _space.DeltaVMps <= 0;
                bool beamsBlocked = TacSimSpaceCombatTactics.SummarizeBeamReadiness(_space.FireMounts).IsBlocked;
                bool torpsBlocked = TacSimSpaceCombatTactics.SummarizeTorpedoInventory(_space.FireMounts).IsBlocked;
                bool spinalBlocked = TacSimSpaceCombatTactics.SummarizeSpinalInventory(_space.FireMounts).IsBlocked;
                bool lockNonThreat = _space.IsLockedContactDerelictOrFriendly(out bool lockIsDerelict);
                bool canMove = TacSimSpaceCombatTactics.BridgeSeatHasChannel(_space.ActiveBridgeSeat, "movement");
                bool canSensors = TacSimSpaceCombatTactics.BridgeSeatHasChannel(_space.ActiveBridgeSeat, "sensors");
                bool canFire = TacSimSpaceCombatTactics.BridgeSeatHasChannel(_space.ActiveBridgeSeat, "fire");

                var blips = _space.RadarBlips;
                int addedContacts = 0;
                for (int i = 0; blips != null && i < blips.Count && addedContacts < 10; i++)
                {
                    var b = blips[i];
                    if (b.IsTorpedo || !MushProtocol.TryValidateSafeCommandToken(b.Id, out string safeId, maxLen: 48))
                        continue;
                    string lbl = string.IsNullOrEmpty(b.Label) ? safeId : b.Label;
                    if (b.IsRock)
                    {
                        if (dryDv || !canMove || _space.IsVelocityMatchedToRock(safeId)) continue;
                        string rockCmd = $"+helm/approach {safeId}";
                        _allEntries.Add(new PaletteEntry(
                            "SPACE ROCK",
                            $"Approach {lbl} [{b.RangeKm:0.0} km]",
                            rockCmd,
                            () => OnCommandRequested?.Invoke(rockCmd),
                            $"asteroid rock mining approach {safeId} {lbl}"));
                        addedContacts++;
                    }
                    else if (canSensors)
                    {
                        string tag = b.IsDerelict ? "DERELICT" : (b.IsHostile ? "HOSTILE" : (b.IsFriendly ? "ALLY" : "SHIP"));
                        string lockCmd = $"+tac/lock {safeId}";
                        _allEntries.Add(new PaletteEntry(
                            "SPACE LOCK",
                            $"Lock {lbl} [{b.RangeKm:0.0} km · {tag}]",
                            lockCmd,
                            () => OnCommandRequested?.Invoke(lockCmd),
                            $"contact target ship orbital {tag.ToLowerInvariant()} {safeId} {lbl}"));
                        addedContacts++;
                    }
                }

                string rawLockId = _space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.ShipId)
                    ? _space.ActiveLock.ShipId
                    : _space.LockedContactId;
                string safeLockId = string.Empty;
                bool hasSafeLock = !string.IsNullOrEmpty(rawLockId) &&
                                   MushProtocol.TryValidateSafeCommandToken(rawLockId, out safeLockId, maxLen: 48);
                if (hasSafeLock)
                {
                    bool hasKnownLockedBlip = false;
                    for (int bi = 0; blips != null && bi < blips.Count; bi++)
                    {
                        if (!blips[bi].IsTorpedo && string.Equals(blips[bi].Id, safeLockId, StringComparison.OrdinalIgnoreCase))
                        {
                            hasKnownLockedBlip = true;
                            break;
                        }
                    }
                    bool lockedKnownNotDerelict = hasKnownLockedBlip && !lockIsDerelict;
                    string lockLabel = _space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.Label)
                        ? _space.ActiveLock.Label
                        : safeLockId;
                    if (canSensors)
                    {
                        _allEntries.Add(new PaletteEntry(
                            "SPACE LOCK",
                            $"Clear Target Lock ({lockLabel})",
                            "+tac/lock off",
                            () => OnCommandRequested?.Invoke("+tac/lock off"),
                            $"clear unlock drop target lock off {lockLabel} {safeLockId}"));
                    }
                    if (canFire && !lockNonThreat)
                    {
                        var alpha = TacSimSpaceCombatTactics.EvaluateSpaceAlphaStrike(_space.FireMounts, safeLockId, salvoCount: 1);
                        if (alpha.Commands != null && alpha.Commands.Length >= 2)
                        {
                            string[] alphaCmds = alpha.Commands;
                            string alphaTitle = alpha.TotalDamage > 0
                                ? $"Alpha Strike {lockLabel} [{alpha.ReadyOffensiveCount} wpn · {alpha.TotalDamage} dmg]"
                                : $"Alpha Strike {lockLabel} [{alpha.ReadyOffensiveCount} wpn]";
                            _allEntries.Add(new PaletteEntry(
                                "SPACE WEAPONS",
                                alphaTitle,
                                string.Join(" + ", alphaCmds),
                                () =>
                                {
                                    for (int ai = 0; ai < alphaCmds.Length; ai++)
                                        OnCommandRequested?.Invoke(alphaCmds[ai]);
                                },
                                $"alpha strike volley salvo all weapons fire {lockLabel}"));
                        }
                    }
                    if (canFire && !lockNonThreat && !beamsBlocked)
                    {
                        string beamCmd = $"+tac/beam {safeLockId}";
                        _allEntries.Add(new PaletteEntry(
                            "SPACE WEAPONS",
                            $"Fire Lasers at {lockLabel} [Space]",
                            beamCmd,
                            () => OnCommandRequested?.Invoke(beamCmd),
                            $"beam laser fire shoot {lockLabel}"));
                    }
                    if (canFire && !lockNonThreat && !spinalBlocked)
                    {
                        string railCmd = $"+tac/railgun {safeLockId}";
                        _allEntries.Add(new PaletteEntry(
                            "SPACE WEAPONS",
                            $"Fire Spinal Railgun at {lockLabel} [F3]",
                            railCmd,
                            () => OnCommandRequested?.Invoke(railCmd),
                            $"railgun spinal slug fire {lockLabel}"));
                    }
                    if (canFire && !lockNonThreat && !torpsBlocked)
                    {
                        string torpCmd = $"+tac/torp {safeLockId}";
                        _allEntries.Add(new PaletteEntry(
                            "SPACE WEAPONS",
                            $"Launch Torpedo Salvo at {lockLabel} [F2]",
                            torpCmd,
                            () => OnCommandRequested?.Invoke(torpCmd),
                            $"torpedo missile salvo launch {lockLabel}"));
                    }
                    if (lockNonThreat && !lockIsDerelict)
                    {
                        string hailCmd = $"+tac/hail {safeLockId}";
                        _allEntries.Add(new PaletteEntry(
                            "SPACE COMMS",
                            $"Hail {lockLabel}",
                            hailCmd,
                            () => OnCommandRequested?.Invoke(hailCmd),
                            $"hail comms friendly ally radio {lockLabel}"));
                    }
                    if (canMove && !dryDv && !lockedKnownNotDerelict)
                    {
                        string appCmd = $"+helm/approach {safeLockId}";
                        string dockCmd = $"+helm/dock {safeLockId}";
                        _allEntries.Add(new PaletteEntry(
                            "SPACE HELM",
                            $"Approach Locked: {lockLabel}",
                            appCmd,
                            () => OnCommandRequested?.Invoke(appCmd),
                            $"approach close range {lockLabel}"));
                        _allEntries.Add(new PaletteEntry(
                            "SPACE HELM",
                            $"Dock with {lockLabel}",
                            dockCmd,
                            () => OnCommandRequested?.Invoke(dockCmd),
                            $"dock capture grapple {lockLabel}"));
                    }
                    if (canMove && _space.CanTowContact(safeLockId))
                    {
                        string towCmd = TacSimSpaceCombatTactics.BuildSalvageTowCommand(safeLockId, release: false);
                        _allEntries.Add(new PaletteEntry(
                            "SPACE SALVAGE",
                            $"Attach Salvage Tow: {lockLabel}",
                            towCmd,
                            () => OnCommandRequested?.Invoke(towCmd),
                            $"tow salvage derelict grapple {lockLabel}"));
                    }
                }
                if (canMove && !string.IsNullOrEmpty(_space.ActiveTowTargetId))
                {
                    string relCmd = TacSimSpaceCombatTactics.BuildSalvageTowCommand(null, release: true);
                    _allEntries.Add(new PaletteEntry(
                        "SPACE SALVAGE",
                        $"Release Salvage Tow ({_space.ActiveTowTargetId})",
                        relCmd,
                        () => OnCommandRequested?.Invoke(relCmd),
                        $"tow salvage release drop {_space.ActiveTowTargetId}"));
                }

                if (canMove && _space.HasProgradeVector && (!_space.HasShipSpeed || _space.ShipSpeedMps >= 5f))
                {
                    string proCmd = TacSimSpaceCombatTactics.BuildProgradeSlewCommand(_space.ProgradeBearingDeg, _space.ProgradePitchDeg, retrograde: false);
                    string retroCmd = TacSimSpaceCombatTactics.BuildProgradeSlewCommand(_space.ProgradeBearingDeg, _space.ProgradePitchDeg, retrograde: true);
                    _allEntries.Add(new PaletteEntry("SPACE HELM", "Align Prograde [O]", proCmd, () => OnCommandRequested?.Invoke(proCmd), "prograde align attitude slew nose"));
                    _allEntries.Add(new PaletteEntry("SPACE HELM", "Flip Retrograde [B]", retroCmd, () => OnCommandRequested?.Invoke(retroCmd), "retrograde flip brake attitude slew"));
                }
                if (canMove && !_space.IsInActiveSpaceBubble())
                    _allEntries.Add(new PaletteEntry("SPACE HELM", "Decouple Inertial Flight [U]", "+helm/decouple", () => OnCommandRequested?.Invoke("+helm/decouple"), "decouple newtonian drift free flight"));

                int laserMountCount = 0;
                for (int mi = 0; mi < _space.FireMounts.Count; mi++)
                {
                    if (string.Equals(_space.FireMounts[mi].Family, "laser", StringComparison.OrdinalIgnoreCase))
                        laserMountCount++;
                }
                if (canSensors)
                    _allEntries.Add(new PaletteEntry("SPACE", "Tactical Sensor Scan [R]", "+tac/scan", () => OnCommandRequested?.Invoke("+tac/scan"), "scan ping radar contacts"));
                // The server takes the point-defense modes only in a combat bubble, and free flight only outside one.
                if (canFire && _space.BubbleActionsAllowed)
                {
                    if (_space.FireMounts.Count == 0 || laserMountCount > 0)
                        _allEntries.Add(new PaletteEntry("SPACE", "Laser Offense Mode", "+tac/pdc offense", () => OnCommandRequested?.Invoke("+tac/pdc offense"), "laser offense attack fire mode pdc"));
                    _allEntries.Add(new PaletteEntry("SPACE", "PDC Manual Mode [P]", "+tac/pdc manual", () => OnCommandRequested?.Invoke("+tac/pdc manual"), "pdc manual defense control"));
                    _allEntries.Add(new PaletteEntry("SPACE", "All Lasers Point Defense", "+tac/pdc point", () => OnCommandRequested?.Invoke("+tac/pdc point"), "pdc point defense intercept torpedoes"));
                    _allEntries.Add(new PaletteEntry("SPACE", "PDC Auto Mode [Shift+P]", "+tac/pdc auto", () => OnCommandRequested?.Invoke("+tac/pdc auto"), "pdc auto defense"));
                }
                string nextEmcon = TacSimSpaceCombatTactics.NextSpaceEmconPosture(_space.EmconPosture);
                string emconCmd = $"+helm/emcon {nextEmcon}";
                if (canSensors)
                    _allEntries.Add(new PaletteEntry("SPACE", $"Cycle EMCON to {nextEmcon.ToUpperInvariant()}", emconCmd, () => OnCommandRequested?.Invoke(emconCmd), $"emcon stealth radar {nextEmcon}"));
                if (canMove && _space.ThrottlePermille > 0)
                {
                    _allEntries.Add(new PaletteEntry("SPACE HELM", "Cut Torch Thrust (0%)", "+helm/thrust 0", () => OnCommandRequested?.Invoke("+helm/thrust 0"), "cut stop thrust brake zero"));
                }

                string curSeat = (_space.ActiveBridgeSeat ?? string.Empty).Trim().ToLowerInvariant();
                var seatSpecs = new (string token, string title)[]
                {
                    ("command", "Command"),
                    ("helm", "Helm"),
                    ("tactical", "Tactical"),
                    ("ew", "EW / Sensors"),
                    ("engineering", "Engineering"),
                    ("flight_ops", "Flight Ops"),
                };
                for (int si = 0; si < seatSpecs.Length; si++)
                {
                    string tok = seatSpecs[si].token;
                    if (tok == curSeat) continue;
                    string seatCmd = $"+helm/station {tok}";
                    _allEntries.Add(new PaletteEntry(
                        "BRIDGE SEAT",
                        $"Claim Bridge Station: {seatSpecs[si].title}",
                        seatCmd,
                        () => OnCommandRequested?.Invoke(seatCmd),
                        $"bridge station seat claim {tok} {seatSpecs[si].title.ToLowerInvariant()}"));
                }
                }
                if (_space.BridgeSeatAssigned)
                {
                    _allEntries.Add(new PaletteEntry(
                        "BRIDGE SEAT",
                        "Vacate Bridge Station",
                        "+helm/station off",
                        () => OnCommandRequested?.Invoke("+helm/station off"),
                        $"bridge station seat vacate leave off {_space.ActiveBridgeSeat}"));
                }
            }

            // 0b. Live Active & Available Quest Quick Actions
            bool aboardShipStage = _activeStage == TacSimActiveStage.ShipInteriorWalk || _activeStage == TacSimActiveStage.ShipHelmSeated;
            bool spaceHullWreckedGlobal = _space != null && _space.IsHullWrecked;
            bool spaceDockingActiveGlobal = _space != null && _space.IsDockingActive;
            bool palettePlanBlocked = spaceHullWreckedGlobal || spaceDockingActiveGlobal;
            bool paletteAshoreBlocked = aboardShipStage && (spaceHullWreckedGlobal || spaceDockingActiveGlobal || (_trade != null && _trade.HasActiveVoyage));
            bool IsBlockedShipCommand(string rawCmd)
            {
                if (string.IsNullOrWhiteSpace(rawCmd)) return false;
                string c = rawCmd.Trim().ToLowerInvariant();
                if (palettePlanBlocked &&
                    (c.StartsWith("+ship/plan", StringComparison.Ordinal) ||
                     c.StartsWith("+ship/undock", StringComparison.Ordinal) ||
                     c.StartsWith("+ship/order depart", StringComparison.Ordinal)))
                    return true;
                if (paletteAshoreBlocked &&
                    (c == "+ship/leave" ||
                     c.StartsWith("+ship/leave ", StringComparison.Ordinal) ||
                     c.StartsWith("+market/", StringComparison.Ordinal)))
                    return true;
                if (aboardShipStage && (spaceHullWreckedGlobal || spaceDockingActiveGlobal) &&
                    (c.StartsWith("+tv/bay", StringComparison.Ordinal) ||
                     c == "sim" ||
                     c.StartsWith("sim ", StringComparison.Ordinal)))
                    return true;
                return false;
            }

            if (_quests != null && _quests.LatestPanel != null)
            {
                var qp = _quests.LatestPanel;
                var tracked = _quests.GetTrackedActiveQuest();

                // Order active quests by urgency (recover rig / can finish -> ready -> can verify -> in-progress; tracked first among equals)
                var orderedActive = new List<MushActiveQuest>(qp.Active);
                orderedActive.Sort((a, b) =>
                {
                    int ua = (QuestNeedsRigRecovery(a) || a.CanFinishNow) ? 0 : (a.ReadyToFinish ? 1 : (a.CanCheckNow ? 2 : 3));
                    int ub = (QuestNeedsRigRecovery(b) || b.CanFinishNow) ? 0 : (b.ReadyToFinish ? 1 : (b.CanCheckNow ? 2 : 3));
                    if (ua != ub) return ua.CompareTo(ub);
                    int ta = (tracked != null && a.Key == tracked.Key) ? 0 : 1;
                    int tb = (tracked != null && b.Key == tracked.Key) ? 0 : 1;
                    return ta.CompareTo(tb);
                });

                // 1. Surface immediate 1-click Finish / Verify actions across ALL active quests
                //    (guarding Step 6 when 0t mined ore is stowed -> surface +tv/1 recover go instead)
                bool pushedRecoverRigCmd = false;
                for (int i = 0; i < orderedActive.Count; i++)
                {
                    var q = orderedActive[i];
                    string stepSfx = FormatQuestStepSuffix(q.Key);
                    if (QuestNeedsRigRecovery(q))
                    {
                        if (!pushedRecoverRigCmd)
                        {
                            pushedRecoverRigCmd = true;
                            string oreLabel = TacSimQuestJournal.TryGetSurfaceMiningStatusForQuest(q, out var qm)
                                ? (qm.TargetOreSlug ?? "carbon_ore").Replace('_', ' ')
                                : "carbon ore";
                            _allEntries.Add(new PaletteEntry(
                                "QUEST STEP",
                                $"Recover Rig First [RECOVER RIG FIRST]{stepSfx}",
                                $"+tv/1 recover go — Stow mined {oreLabel} in ship hold before turning in",
                                () => OnPrefillCommandRequested?.Invoke("+tv/1 recover go"),
                                $"quest recover rig first {oreLabel} +tv/1 recover go mined ore {q.Title}"));
                        }
                    }
                    else if (q.CanFinishNow && !string.IsNullOrEmpty(q.FinishCmd))
                    {
                        string finishCmd = q.FinishCmd;
                        _allEntries.Add(new PaletteEntry(
                            "QUEST STEP",
                            $"Finish Now: {q.Title}{stepSfx}",
                            finishCmd,
                            () => OnCommandRequested?.Invoke(finishCmd),
                            $"quest finish complete turnin now {q.Title} {finishCmd}"));
                    }
                    else if (q.CanCheckNow && !string.IsNullOrEmpty(q.CheckCmd))
                    {
                        string checkCmd = q.CheckCmd;
                        _allEntries.Add(new PaletteEntry(
                            "QUEST STEP",
                            $"Verify Now: {q.Title}{stepSfx}",
                            checkCmd,
                            () => OnCommandRequested?.Invoke(checkCmd),
                            $"quest verify check now {q.Title} {checkCmd}"));
                    }
                }

                // 2. Active quest dialogs & locally resolved 3D Wayfinder trails
                for (int i = 0; i < orderedActive.Count; i++)
                {
                    var q = orderedActive[i];
                    string qKey = q.Key;
                    string stepSfx = FormatQuestStepSuffix(qKey);
                    bool needsRec = QuestNeedsRigRecovery(q);
                    bool ready = (q.CanFinishNow || q.ReadyToFinish) && !needsRec;
                    string dlgTitle = needsRec
                        ? $"Quest Dialog [!]: {q.Title}{stepSfx}"
                        : (ready ? $"Complete Quest [?]: {q.Title}{stepSfx}" : $"Quest Dialog: {q.Title}{stepSfx}");
                    string rTag = FormatQuestReadinessTag(q);
                    string baseSub = !string.IsNullOrEmpty(q.NextStep) ? q.NextStep : $"Turn in to {q.TurnInName}";
                    string dlgSub = !string.IsNullOrEmpty(rTag) ? $"{rTag} {baseSub}" : baseSub;
                    _allEntries.Add(new PaletteEntry(
                        "QUEST",
                        dlgTitle,
                        dlgSub,
                        () => _quests?.OpenQuestDialogByKey(qKey),
                        $"quest active objective dialog {q.Title} {q.TurnInName} {q.NextRoomName}"));

                    bool isTracked = tracked != null && q.Key == tracked.Key;
                    bool needsOrigin = isTracked && _quests.NeedsOriginPortProcurement(_trade);
                    bool needsExp = isTracked && _quests.NeedsSurfaceExpeditionBoarding();
                    string rawRoom = _quests != null ? _quests.ResolveObjectiveRoomEntry(q) : q.NextRoomEntry;
                    string targetRoom = rawRoom;
                    bool redirectedFromServerRoom = !string.Equals(rawRoom, q.NextRoomEntry, StringComparison.OrdinalIgnoreCase);
                    string destLabel = (!redirectedFromServerRoom && !string.IsNullOrEmpty(q.NextRoomName)) ? q.NextRoomName : rawRoom;
                    bool isBoarding = false;
                    if (_station?.Pack != null &&
                        (!string.IsNullOrEmpty(rawRoom) || needsExp) &&
                        _station.TryResolveLocalQuestRoom(rawRoom, needsOrigin, needsExp, out string localRoom, out isBoarding))
                    {
                        bool redirected = redirectedFromServerRoom || !string.Equals(localRoom, rawRoom, StringComparison.OrdinalIgnoreCase);
                        targetRoom = localRoom;
                        if ((redirected || string.IsNullOrEmpty(q.NextRoomName)) &&
                            _station.Pack.Rooms.TryGetValue(localRoom, out var roomDef) &&
                            !string.IsNullOrEmpty(roomDef.Name))
                        {
                            destLabel = roomDef.Name;
                        }
                    }

                    if (!string.IsNullOrEmpty(targetRoom))
                    {
                        string trailTitle = isBoarding
                            ? $"Wayfinder to Board Ship: {destLabel}"
                            : $"Wayfinder to Quest Objective: {destLabel}";
                        _allEntries.Add(new PaletteEntry(
                            "QUEST TRAIL",
                            trailTitle,
                            !string.IsNullOrEmpty(q.NextStep) ? $"{q.Title} — {q.NextStep}" : q.Title,
                            () => OnPlotStationRoomRequested?.Invoke(targetRoom),
                            $"quest trail wayfinder route navigate objective board {q.Title} {destLabel} {q.NextStep}"));
                    }
                }

                // 3. Available quest dialogs & 1-click Accept Now shortcuts (guided offers first)
                var orderedAvail = new List<MushAvailableQuest>(qp.Available);
                orderedAvail.Sort((a, b) =>
                {
                    int ga = IsGuidedQuest(a.Key, a.Category) ? 0 : 1;
                    int gb = IsGuidedQuest(b.Key, b.Category) ? 0 : 1;
                    return ga.CompareTo(gb);
                });
                for (int i = 0; i < orderedAvail.Count; i++)
                {
                    var av = orderedAvail[i];
                    string giverId = av.GiverId;
                    string qKey = av.Key;
                    string stepSfx = FormatQuestStepSuffix(qKey);
                    _allEntries.Add(new PaletteEntry(
                        "QUEST [!]",
                        $"Accept Quest [!]: {av.Title}{stepSfx}",
                        $"Offered by {av.GiverName}",
                        () =>
                        {
                            if (_quests != null && !_quests.OpenNpcQuestDialog(giverId))
                                _quests.OpenQuestDialogByKey(qKey);
                        },
                        $"quest available accept offer npc {av.Title} {av.GiverName}"));

                    if (!string.IsNullOrEmpty(av.AcceptCmd))
                    {
                        string acceptCmd = av.AcceptCmd;
                        _allEntries.Add(new PaletteEntry(
                            "QUEST STEP",
                            $"Accept Now: {av.Title}{stepSfx}",
                            $"{acceptCmd} — {av.GiverName}",
                            () => OnCommandRequested?.Invoke(acceptCmd),
                            $"quest accept now offer {av.Title} {av.GiverName} {acceptCmd}"));
                    }
                }

                if (tracked != null)
                {
                    string pushedSuggestedCmd = string.Empty;
                    string routeCmdTrimmed = string.Empty;
                    string trackedStepSfx = FormatQuestStepSuffix(tracked.Key);
                    string trackedTag = FormatQuestReadinessTag(tracked);
                    string tagPfx = !string.IsNullOrEmpty(trackedTag) ? $"{trackedTag} " : string.Empty;
                    if (_quests.TrackerRouteHops > 0 && !string.IsNullOrEmpty(_quests.TrackerRouteCommand))
                    {
                        string rCmd = _quests.TrackerRouteCommand;
                        if (!(aboardShipStage && (spaceHullWreckedGlobal || spaceDockingActiveGlobal)) && !IsBlockedShipCommand(rCmd))
                        {
                            routeCmdTrimmed = rCmd.Trim();
                            string rRoom = _quests.TrackerRouteRoomName;
                            int rHops = _quests.TrackerRouteHops;
                            string rTitle = FormatQuestRouteTitle(rCmd, rRoom, rHops);
                            string hopWord = rHops == 1 ? "hop" : "hops";
                            _allEntries.Add(new PaletteEntry(
                                "QUEST ROUTE",
                                $"{rTitle}{trackedStepSfx}",
                                $"{tagPfx}{rHops} {hopWord} · {rCmd}",
                                () => OnCommandRequested?.Invoke(rCmd),
                                $"quest route walk board ashore vehicle bay {rRoom} {rCmd} {tracked.Title}"));
                        }
                    }
                    if (_quests.TryGetStowageAwareSuggestedCommand(tracked, out string sugLbl, out string sugCmd))
                    {
                        string cmdCopy = sugCmd;
                        string sugTrimmed = (cmdCopy ?? string.Empty).Trim();
                        bool dupRoute = !string.IsNullOrEmpty(routeCmdTrimmed) &&
                                        string.Equals(sugTrimmed, routeCmdTrimmed, StringComparison.OrdinalIgnoreCase);
                        bool dupFinish = tracked.CanFinishNow &&
                                         !QuestNeedsRigRecovery(tracked) &&
                                         string.Equals(sugTrimmed, (tracked.FinishCmd ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
                        bool dupCheck = tracked.CanCheckNow &&
                                        string.Equals(sugTrimmed, (tracked.CheckCmd ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase);
                        bool dupRecover = pushedRecoverRigCmd &&
                                          string.Equals(sugTrimmed, "+tv/1 recover go", StringComparison.OrdinalIgnoreCase);
                        if (!dupRoute && !dupFinish && !dupCheck && !dupRecover && !IsBlockedShipCommand(sugTrimmed))
                        {
                            pushedSuggestedCmd = sugTrimmed;
                            string sub = !string.IsNullOrEmpty(tracked.NextStep)
                                ? $"{tagPfx}{cmdCopy} — {tracked.NextStep}"
                                : $"{tagPfx}{cmdCopy}";
                            _allEntries.Add(new PaletteEntry(
                                "QUEST STEP",
                                $"Next: {sugLbl}{trackedStepSfx}",
                                sub,
                                () => OnPrefillCommandRequested?.Invoke(cmdCopy),
                                $"quest next step action {sugLbl} {cmdCopy} {tracked.Title}"));
                        }
                    }

                    if (TacSimQuestJournal.TryGetSurfaceMiningStatusForQuest(tracked, out var mining))
                    {
                        if (!mining.MineDone)
                        {
                            if (!string.Equals(pushedSuggestedCmd, "+chart/ground", StringComparison.OrdinalIgnoreCase))
                            {
                                string oreLabel = (mining.TargetOreSlug ?? "carbon_ore").Replace('_', ' ');
                                _allEntries.Add(new PaletteEntry(
                                    "QUEST GROUND",
                                    $"Ground Chart: {oreLabel} ({mining.RecommendedFamily})",
                                    "+chart/ground — Pick a Ceres landing site (Freeport Commons / Ahuna Flank)",
                                    () => OnPrefillCommandRequested?.Invoke("+chart/ground"),
                                    $"quest ground chart mining {oreLabel} {mining.RecommendedFamily} +chart/ground"));
                            }
                        }
                        else
                        {
                            string miningHold = string.Empty;
                            bool hasMiningHold = _quests.TryGetQuestHoldReadinessSummary(tracked, out miningHold, out _);
                            if (hasMiningHold && miningHold.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal))
                            {
                                if (!pushedRecoverRigCmd && !string.Equals(pushedSuggestedCmd, "+tv/1 recover go", StringComparison.OrdinalIgnoreCase))
                                {
                                    string oreLabel = (mining.TargetOreSlug ?? "carbon_ore").Replace('_', ' ');
                                    _allEntries.Add(new PaletteEntry(
                                        "QUEST STEP",
                                        $"Recover Rig First [RECOVER RIG FIRST]{trackedStepSfx}",
                                        $"+tv/1 recover go — Stow mined {oreLabel} in ship hold before returning to port",
                                        () => OnPrefillCommandRequested?.Invoke("+tv/1 recover go"),
                                        $"quest recover rig first {oreLabel} +tv/1 recover go mined ore"));
                                }
                            }
                            else if (!tracked.CanFinishNow && !tracked.TurnInHere)
                            {
                                string retPortId = string.Empty;
                                string retLabel = string.Empty;
                                if (_quests.TryGetActiveDestinationPort(out var retDest))
                                {
                                    retPortId = retDest.PortId;
                                    retLabel = retDest.PortLabel;
                                }
                                else
                                {
                                    string roomEntry = tracked.NextRoomEntry;
                                    if (string.IsNullOrEmpty(roomEntry))
                                    {
                                        for (int cIdx = tracked.Checkpoints.Count - 1; cIdx >= 0; cIdx--)
                                        {
                                            if (!string.IsNullOrEmpty(tracked.Checkpoints[cIdx].RoomEntry))
                                            {
                                                roomEntry = tracked.Checkpoints[cIdx].RoomEntry;
                                                break;
                                            }
                                        }
                                    }
                                    string slug = TacSimQuestJournal.InferStationPortFromRoomEntry(roomEntry);
                                    if (!string.IsNullOrEmpty(slug))
                                    {
                                        retPortId = slug;
                                        retLabel = string.Equals(slug, "ceres", StringComparison.OrdinalIgnoreCase)
                                            ? "Ceres Freeport"
                                            : string.Equals(slug, "stickney", StringComparison.OrdinalIgnoreCase)
                                                ? "Stickney Yards"
                                                : slug;
                                    }
                                }
                                if (!string.IsNullOrEmpty(retPortId) && !palettePlanBlocked)
                                {
                                    string planCmd = $"+ship/plan {retPortId}";
                                    if (!string.Equals(pushedSuggestedCmd, planCmd, StringComparison.OrdinalIgnoreCase))
                                    {
                                        string turnIn = !string.IsNullOrEmpty(tracked.TurnInName) ? tracked.TurnInName : retLabel;
                                        string oreBadge = (hasMiningHold && miningHold.StartsWith("[ORE HOLD READY]", StringComparison.Ordinal))
                                            ? " [ORE HOLD READY]"
                                            : string.Empty;
                                        _allEntries.Add(new PaletteEntry(
                                            "QUEST SAIL",
                                            $"Return -> {retLabel}{oreBadge}",
                                            $"{planCmd} — Return to {turnIn} with mined ore",
                                            () => OnPrefillCommandRequested?.Invoke(planCmd),
                                            $"quest return sail plan {retPortId} {retLabel} {planCmd} mined ore"));
                                    }
                                }
                            }
                        }
                    }

                    if (qp.Active.Count > 1)
                    {
                        int curIdx = 0;
                        for (int i = 0; i < qp.Active.Count; i++)
                        {
                            if (qp.Active[i].Key == tracked.Key) { curIdx = i; break; }
                        }
                        var nextQ = qp.Active[(curIdx + 1) % qp.Active.Count];
                        _allEntries.Add(new PaletteEntry(
                            "QUEST CYCLE",
                            $"Cycle Tracked Quest ({curIdx + 1}/{qp.Active.Count})",
                            $"Switch HUD tracker to {nextQ.Title}",
                            () => _quests?.CycleTrackedQuest(),
                            $"quest cycle switch tracked next {nextQ.Title}"));
                    }
                }
                else if (_quests.TryGetNextGuidedOffer(out var nextGuided))
                {
                    string nextStepSfx = $" [Step {nextGuided.Step}/7]";
                    if (_quests.TrackerRouteHops > 0 && !string.IsNullOrEmpty(_quests.TrackerRouteCommand))
                    {
                        string rCmd = _quests.TrackerRouteCommand;
                        if (!(aboardShipStage && (spaceHullWreckedGlobal || spaceDockingActiveGlobal)) && !IsBlockedShipCommand(rCmd))
                        {
                            string rRoom = _quests.TrackerRouteRoomName;
                            int rHops = _quests.TrackerRouteHops;
                            string rTitle = FormatQuestRouteTitle(rCmd, rRoom, rHops);
                            string hopWord = rHops == 1 ? "hop" : "hops";
                            _allEntries.Add(new PaletteEntry(
                                "QUEST ROUTE",
                                $"{rTitle}{nextStepSfx}",
                                $"{rHops} {hopWord} to {nextGuided.GiverRoomName} · {rCmd}",
                                () => OnCommandRequested?.Invoke(rCmd),
                                $"quest route walk board ashore vehicle bay {rRoom} {nextGuided.GiverRoomName} {rCmd} next guided"));
                        }
                    }

                    string curPort = _station != null
                        ? TacSimQuestJournal.InferStationPortFromRoomEntry(_station.ActiveRoomEntryId)
                        : null;
                    if (string.IsNullOrEmpty(curPort) && _trade != null)
                        curPort = !string.IsNullOrEmpty(_trade.AboardDockedPortHint) ? _trade.AboardDockedPortHint : _trade.ActiveVenue;
                    if (!palettePlanBlocked && _quests.TryGetNextGuidedOfferDestination(curPort, out var nextDest))
                    {
                        string planCmd = $"+ship/plan {nextDest.PortId}";
                        string pfPrefix = _quests.TryGetNextGuidedOfferPreflightSummary(curPort, out string pfSum, out _)
                            ? $"{pfSum} · "
                            : string.Empty;
                        _allEntries.Add(new PaletteEntry(
                            "QUEST SAIL",
                            $"Sail -> {nextDest.PortLabel}{nextStepSfx}",
                            $"{pfPrefix}{planCmd} — {nextDest.QuestTitle}",
                            () => OnPrefillCommandRequested?.Invoke(planCmd),
                            $"quest sail plan {nextDest.PortId} {nextDest.PortLabel} next guided"));
                    }

                    if (!string.IsNullOrEmpty(nextGuided.GiverRoomEntry))
                    {
                        string targetRoom = nextGuided.GiverRoomEntry;
                        string destLabel = nextGuided.GiverRoomName;
                        if (_station?.Pack != null &&
                            _station.TryResolveLocalQuestRoom(nextGuided.GiverRoomEntry, false, false, out string localRoom, out _))
                        {
                            bool redirected = !string.Equals(localRoom, nextGuided.GiverRoomEntry, StringComparison.OrdinalIgnoreCase);
                            targetRoom = localRoom;
                            if ((redirected || string.IsNullOrEmpty(nextGuided.GiverRoomName)) &&
                                _station.Pack.Rooms.TryGetValue(localRoom, out var roomDef) &&
                                !string.IsNullOrEmpty(roomDef.Name))
                            {
                                destLabel = roomDef.Name;
                            }
                        }
                        _allEntries.Add(new PaletteEntry(
                            "QUEST TRAIL",
                            $"Wayfinder to Next Guided ({nextGuided.Step}/7): {destLabel}",
                            $"Speak with {nextGuided.GiverLabel} ({nextGuided.LocationLabel})",
                            () => OnPlotStationRoomRequested?.Invoke(targetRoom),
                            $"quest trail wayfinder route navigate next guided {destLabel} {nextGuided.GiverRoomName} {nextGuided.GiverLabel}"));
                    }

                    _allEntries.Add(new PaletteEntry(
                        "QUEST [!]",
                        $"Next Guided ({nextGuided.Step}/7): {nextGuided.ShortLabel}",
                        $"Speak with {nextGuided.GiverLabel} ({nextGuided.GiverRoomName})",
                        () => _quests?.SetOpen(true, QuestJournalTab.Quests),
                        $"quest next guided tour offer {nextGuided.ShortLabel} {nextGuided.GiverLabel} {nextGuided.GiverRoomName}"));
                }
                else if (qp.Available.Count == 0 &&
                         _quests.TryGetGuidedTourProgress(out int tourDone, out int tourTotal, out _, out bool allTourDone) &&
                         allTourDone)
                {
                    _allEntries.Add(new PaletteEntry(
                        "QUEST MASTER",
                        $"★ Corridor Captain ({tourDone}/{tourTotal}) — Jobs Board",
                        "+market/jobs — Browse corridor freight & mining contracts",
                        () => OnPrefillCommandRequested?.Invoke("+market/jobs"),
                        "quest corridor captain jobs board market +market/jobs guided tour complete"));
                }
            }

            // 0c. Wave 190: Live Commercial, Supply & Corridor Smart Actions (works even without an active quest)
            if (_trade != null && !string.IsNullOrEmpty(_trade.ShipHullId))
            {
                bool aboardShipForCorridor = _activeStage == TacSimActiveStage.ShipInteriorWalk || _activeStage == TacSimActiveStage.ShipHelmSeated;
                bool HasQuestCommandAlready(string cmdNeedle)
                {
                    for (int qi = 0; qi < _allEntries.Count; qi++)
                    {
                        var qe = _allEntries[qi];
                        if (qe.Category.StartsWith("QUEST", StringComparison.Ordinal) &&
                            qe.Subtitle != null &&
                            qe.Subtitle.IndexOf(cmdNeedle, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return true;
                        }
                    }
                    return false;
                }

                if (_trade.HasActiveVoyage)
                {
                    string destName = !string.IsNullOrWhiteSpace(_trade.VoyageDestination) ? _trade.VoyageDestination : "Corridor";
                    string etaTxt = _trade.FormatCompactVoyageEta();
                    string etaPart = !string.IsNullOrEmpty(etaTxt) ? $" ({etaTxt})" : string.Empty;
                    string haulPart = _trade.TryEstimateDestinationCargoPayout(destName, out var haulPay)
                        ? $" · Hauling {haulPay.ItemSummary} (~{haulPay.EstimatedGrossMinor / 100}cr)"
                        : string.Empty;
                    _allEntries.Add(new PaletteEntry(
                        "VOYAGE",
                        $"Voyage -> {destName}{etaPart}",
                        $"+ship/orders{haulPart}",
                        () => OnCommandRequested?.Invoke("+ship/orders"),
                        $"voyage transit eta orders cargo {destName}"));
                }
                else
                {
                    string curPortRaw = aboardShipForCorridor
                        ? (!string.IsNullOrEmpty(_trade.AboardDockedPortHint)
                            ? _trade.AboardDockedPortHint
                            : (!string.IsNullOrEmpty(_trade.ShipDockedPort) ? _trade.ShipDockedPort : _trade.ActiveVenue))
                        : (!string.IsNullOrEmpty(_trade.ActiveVenue)
                            ? _trade.ActiveVenue
                            : (_station != null ? TacSimQuestJournal.InferStationPortFromRoomEntry(_station.ActiveRoomEntryId) : null));
                    if (string.IsNullOrEmpty(curPortRaw))
                        curPortRaw = !string.IsNullOrEmpty(_trade.AboardDockedPortHint)
                            ? _trade.AboardDockedPortHint
                            : (!string.IsNullOrEmpty(_trade.ShipDockedPort)
                                ? _trade.ShipDockedPort
                                : (_station != null ? TacSimQuestJournal.InferStationPortFromRoomEntry(_station.ActiveRoomEntryId) : null));
                    string curPort = string.Empty;
                    if (!string.IsNullOrWhiteSpace(curPortRaw))
                    {
                        string low = curPortRaw.Trim().ToLowerInvariant();
                        curPort = (low.Contains("stickney") || low == "phobos")
                            ? "stickney"
                            : ((low.Contains("ceres") || low.Contains("freeport")) ? "ceres" : low);
                    }

                    if (!string.IsNullOrEmpty(curPort) &&
                        _trade.TryEstimateDestinationCargoPayout(curPort, out var localPay) &&
                        localPay.EstimatedGrossMinor > 0)
                    {
                        long cr = localPay.EstimatedGrossMinor / 100;
                        if (aboardShipForCorridor)
                        {
                            if (!paletteAshoreBlocked && !HasQuestCommandAlready("+ship/leave"))
                            {
                                _allEntries.Add(new PaletteEntry(
                                    "TRADE",
                                    $"Step Ashore — Sell ~{cr}cr",
                                    $"{localPay.ItemSummary} at {localPay.DestinationLabel} Exchange (+ship/leave)",
                                    () => OnCommandRequested?.Invoke("+ship/leave"),
                                    $"sell cargo payday ashore exchange {localPay.DestinationLabel} {localPay.ItemSummary}"));
                            }
                        }
                        else
                        {
                            _allEntries.Add(new PaletteEntry(
                                "TRADE",
                                $"Sell Cargo (~{cr}cr) at Exchange",
                                _trade.HasMarketBulletin
                                    ? $"{localPay.ItemSummary} — Funded bids in the daily bulletin at {localPay.DestinationLabel} Exchange"
                                    : $"{localPay.ItemSummary} — Reference prices at {localPay.DestinationLabel} Exchange, no bid was read",
                                () => OnCommandRequested?.Invoke("ui:open_exchange"),
                                $"sell cargo payday exchange market {localPay.DestinationLabel} {localPay.ItemSummary}"));
                        }
                    }

                    string destCode = !string.IsNullOrWhiteSpace(_trade.SelectedDestinationPort)
                        ? _trade.SelectedDestinationPort.Trim().ToLowerInvariant()
                        : "stickney";
                    if (!string.IsNullOrEmpty(curPort) &&
                        string.Equals(destCode, curPort, StringComparison.OrdinalIgnoreCase))
                    {
                        destCode = string.Equals(curPort, "stickney", StringComparison.OrdinalIgnoreCase) ? "ceres" : "stickney";
                    }
                    var route = _solarMap?.CurrentFrame?.FindRouteForBodyOrPort(destCode);
                    var passage = route != null ? (_trade.HoldMassTonnes > 0 ? (route.Loaded ?? route.Empty) : (route.Empty ?? route.Loaded)) : null;
                    if (passage != null && (passage.BurnTonnes > 0.0 || passage.CrewDays > 0.0))
                    {
                        string destLabel = !string.IsNullOrWhiteSpace(route.To)
                            ? route.To
                            : TacSimTradeAndShipState.FormatArrivalPortDisplayName(destCode);
                        int needFuelT = passage.BurnTonnes > 0.0 ? Mathf.CeilToInt((float)passage.BurnTonnes) : 0;
                        int needStoresD = passage.CrewDays > 0.0 ? Mathf.CeilToInt((float)passage.CrewDays) : 0;
                        int haveFuelT = Mathf.Max(0, _trade.TankTonnes);
                        int haveStoresD = Mathf.Max(0, _trade.StoresCrewDays);
                        bool lowFuel = needFuelT > 0 && haveFuelT < needFuelT;
                        bool lowStores = needStoresD > 0 && haveStoresD < needStoresD;
                        string realEta = passage.TotalSeconds > 0.0
                            ? TacSimTradeAndShipState.FormatRealTransitDuration(passage.TotalSeconds)
                            : string.Empty;
                        string etaSummary = !string.IsNullOrEmpty(realEta)
                            ? realEta
                            : (passage.TotalSeconds > 0.0 ? $"~{passage.TotalSeconds / 86400.0:0.0}d" : string.Empty);

                        if (lowFuel || lowStores)
                        {
                            var defs = new List<string>(2);
                            if (lowFuel) defs.Add($"+{needFuelT - haveFuelT}t fuel");
                            if (lowStores) defs.Add($"+{needStoresD - haveStoresD}d stores");
                            string defText = string.Join(", ", defs);
                            string etaParen = !string.IsNullOrEmpty(etaSummary) ? $" ({etaSummary})" : string.Empty;
                            if (aboardShipForCorridor)
                            {
                                if (!paletteAshoreBlocked && !HasQuestCommandAlready("+ship/leave"))
                                {
                                    _allEntries.Add(new PaletteEntry(
                                        "SUPPLY",
                                        $"Step Ashore — Resupply ({defText})",
                                        $"Fuel {haveFuelT}/{needFuelT}t · Stores {haveStoresD}/{needStoresD}d for {destLabel}{etaParen} · +ship/leave",
                                        () => OnCommandRequested?.Invoke("+ship/leave"),
                                        $"fuel refuel stores provisions resupply supply exchange ashore {destLabel}"));
                                }
                            }
                            else
                            {
                                _allEntries.Add(new PaletteEntry(
                                    "SUPPLY",
                                    $"Top Up Supplies ({defText}) at Exchange",
                                    $"Fuel {haveFuelT}/{needFuelT}t · Stores {haveStoresD}/{needStoresD}d for {destLabel}{etaParen}",
                                    () => OnCommandRequested?.Invoke("ui:open_exchange"),
                                    $"fuel refuel stores provisions resupply supply exchange market {destLabel}"));
                            }
                        }
                        else if (!palettePlanBlocked)
                        {
                            string planCmd = $"+ship/plan {destCode}";
                            if (!HasQuestCommandAlready(planCmd))
                            {
                                string payPart = _trade.TryEstimateDestinationCargoPayout(destCode, out var destPay)
                                    ? $" · Cargo ~{destPay.EstimatedGrossMinor / 100}cr ({destPay.ItemSummary})"
                                    : string.Empty;
                                string etaParen = !string.IsNullOrEmpty(etaSummary) ? $" ({etaSummary})" : string.Empty;
                                _allEntries.Add(new PaletteEntry(
                                    "CORRIDOR",
                                    $"Sail -> {destLabel}{etaParen}",
                                    // The chart plans an empty hull: only the plan can clear her (B-027).
                                    $"Empty hull: Fuel {haveFuelT}/{needFuelT}t · Stores {haveStoresD}/{needStoresD}d{payPart} · {planCmd}",
                                    () => OnPrefillCommandRequested?.Invoke(planCmd),
                                    $"sail plan depart corridor route eta {destCode} {destLabel}"));
                            }
                        }
                    }
                }
            }

            // 1. UI Windows & Quick Controls
            _allEntries.Add(new PaletteEntry("UI", "Open Pilot & Vessel Dossier [C]", "Avatar swap, cargo, space fit & ground rigs", () => OnUiActionRequested?.Invoke("ui:sheet")));
            _allEntries.Add(new PaletteEntry("UI", "Open Solar System Holo-Orrery [M]", "2D/3D heliocentric navigation chart", () => OnUiActionRequested?.Invoke("ui:solar_map")));
            _allEntries.Add(new PaletteEntry("UI", "Open Planetary Ground Survey Chart [G]", "Live body.ground mineral wash & landing sites", () => OnUiActionRequested?.Invoke("ui:ground_chart")));
            _allEntries.Add(new PaletteEntry("UI", "Open Nav Directory & Room Roster [N]", "3D wayfinder directory, cast & active ops", () => OnUiActionRequested?.Invoke("ui:ops_dir")));
            _allEntries.Add(new PaletteEntry("UI", "Open Social, Online Pilots, IC Mail & Channels [O]", "Live WHO roster, @mail inbox/compose & comsys channels", () => OnUiActionRequested?.Invoke("ui:social")));
            _allEntries.Add(new PaletteEntry("UI", "Open Mission, Passage, Survey & Claims Journal [J]", "Active quests, passages, surveys, claims & HUD objective pin", () => OnUiActionRequested?.Invoke("ui:journal")));
            _allEntries.Add(new PaletteEntry("UI", "Open RP Scene Tracker & Signal Contacts Intel [L]", "Active timestop scene turn order, recap & light-delay signal contacts", () => OnUiActionRequested?.Invoke("ui:scene_intel")));
            _allEntries.Add(new PaletteEntry("UI", "Open Controls, Keybinds & Macros [F1]", "Keybind reference & F5-F8 custom macros", () => OnUiActionRequested?.Invoke("ui:keybinds")));
            _allEntries.Add(new PaletteEntry("UI", "Open Port Commodity Exchange", "Live market book, cargo gauges & trade", () => OnCommandRequested?.Invoke("ui:open_exchange")));
            _allEntries.Add(new PaletteEntry("UI", "Open Sailing Plan Builder", "Plot corridor fuel burn & departure orders", () => OnCommandRequested?.Invoke("ui:open_sailing")));
            _allEntries.Add(new PaletteEntry("UI", "Open Display, Audio & Camera Options", "Window size, UI scale, audio mixer, camera FOV & HUD density", () => OnUiActionRequested?.Invoke("ui:options")));
            _allEntries.Add(new PaletteEntry("UI", "Toggle Cinematic HUD Mode [F9]", "Hide/restore non-essential HUD chrome for clean immersion", () => OnUiActionRequested?.Invoke("ui:toggle_cinematic_hud")));
            _allEntries.Add(new PaletteEntry("UI", "Cycle Orbital / Vehicle Camera [V]", "Switch Bridge / Chase / Tactical High-Orbit", () => OnUiActionRequested?.Invoke("ui:cycle_cam")));
            _allEntries.Add(new PaletteEntry("UI", "Cycle 3D Bridge Holo-Table Mode", "Toggle Auto / Solar System / Local Tactical Bubble", () => OnUiActionRequested?.Invoke("ui:cycle_holo")));
            _allEntries.Add(new PaletteEntry("UI", "Toggle Tactical Overview Drawer [T]", "Live range-sorted space contacts, surface ore pockets & arena targets", () => OnUiActionRequested?.Invoke("ui:toggle_overview")));
            _allEntries.Add(new PaletteEntry("UI", "Clear 3D Wayfinder Trail", "Hide active holographic floor ribbon", () => OnUiActionRequested?.Invoke("ui:clear_wayfinder")));

            // 2. Live 3D Station Rooms & Ship Compartments (Wayfinder Fast-Trail)
            bool aboardShip = _activeStage == TacSimActiveStage.ShipInteriorWalk || _activeStage == TacSimActiveStage.ShipHelmSeated;
            if (aboardShip && _ship?.Template != null)
            {
                foreach (var comp in _ship.Template.Compartments.Values)
                {
                    if (string.Equals(comp.Id, _ship.ActiveCompartmentId, StringComparison.OrdinalIgnoreCase)) continue;
                    string cid = comp.Id;
                    string cname = string.IsNullOrWhiteSpace(comp.Name) ? cid.ToUpperInvariant() : comp.Name;
                    _allEntries.Add(new PaletteEntry("SHIP TRAIL", $"Walk to {cname}", $"Plot 3D ship deck trail ({cid})", () => OnPlotShipCompartmentRequested?.Invoke(cid)));
                }
            }
            else if (_station?.Pack != null)
            {
                foreach (var room in _station.Pack.Rooms.Values)
                {
                    if (string.Equals(room.EntryId, _station.ActiveRoomEntryId, StringComparison.OrdinalIgnoreCase)) continue;
                    if (_station.FindExitPath(_station.ActiveRoomEntryId, room.EntryId).Count == 0) continue;
                    string rid = room.EntryId;
                    string rname = string.IsNullOrWhiteSpace(room.Name) ? rid : room.Name;
                    _allEntries.Add(new PaletteEntry("3D TRAIL", $"Walk to {rname}", $"Floor {room.FloorIndex + 1} · Plot 3D wayfinder trail", () => OnPlotStationRoomRequested?.Invoke(rid)));
                }
            }

            // 3. Verified Registered mushd Gameplay Commands
            AddCmd(curatedVerbs, "OPS", "Quests & Local Favors", "+quest");
            AddCmd(curatedVerbs, "OPS", "Passenger Fares & Bookings", "+passage");
            AddCmd(curatedVerbs, "OPS", "Survey Commissions", "+survey");
            AddCmd(curatedVerbs, "OPS", "Mining Claims Registry", "+claim/list");
            AddCmd(curatedVerbs, "OPS", "Haul Contracts", "+haul");
            AddCmd(curatedVerbs, "OPS", "Escort Contracts", "+escort");
            AddCmd(curatedVerbs, "OPS", "Open Job Tickets", "+jobs");
            AddCmd(curatedVerbs, "SHIP", "Ship Status & Telemetry", "+ship");
            AddCmd(curatedVerbs, "SHIP", "Cargo Hold Manifest", "+ship/hold");
            AddCmd(curatedVerbs, "SHIP", "Active Sailing Orders", "+ship/orders");
            AddCmd(curatedVerbs, "SHIP", "Co-op Charter Status", "+coop");
            AddCmd(curatedVerbs, "SHIP", "Co-op Financial Ledger", "+coop/statement");
            AddCmd(curatedVerbs, "SHIP", "Available Credits", "+credit");
            AddCmd(curatedVerbs, "SHIP", "Prospecting Licence", "+license");
            AddCmd(curatedVerbs, "SHIP", "Market Listings", "+market/list");
            AddCmd(curatedVerbs, "SPACE", "Helm Status", "+helm/status");
            AddCmd(curatedVerbs, "SPACE", "Tactical Sensor Scan", "+tac/scan");
            AddCmd(curatedVerbs, "SPACE", "Tactical Weapon Mounts", "+tac/status");
            AddCmd(curatedVerbs, "INTEL", "Signal Propagation Contacts", "+contacts");
            AddCmd(curatedVerbs, "INTEL", "Active Tactical Orders", "+orders");
            AddCmd(curatedVerbs, "RP", "Active Scene & Turn Order", "+scene");
            AddCmd(curatedVerbs, "RP", "Scene Narrative Recap", "+recap");
            AddCmd(curatedVerbs, "RP", "Start Room Timestop Scene", "+timestop");
            AddCmd(curatedVerbs, "SPACE", "Ping Asteroid Cluster", "+mine/ping");
            AddCmd(curatedVerbs, "SPACE", "Solar Ephemeris Table", "+chart");
            AddCmd(curatedVerbs, "SPACE", "Planetary Ground Survey", "+chart/ground");
            AddCmd(curatedVerbs, "WORLD", "Step Out of Character", "+ooc");
            AddCmd(curatedVerbs, "WORLD", "Return In Character", "+ic");
            AddCmd(curatedVerbs, "ARENA", "Simulator Match History (Replay IDs)", "sim history");
            AddCmd(curatedVerbs, "WORLD", "Online Pilots", "WHO");
            AddCmd(curatedVerbs, "WORLD", "Look Around", "look");

            // 4. Corridor Solar Ports
            for (int i = 0; i < CorridorPorts.Length; i++)
            {
                string slug = CorridorPorts[i].slug;
                string label = CorridorPorts[i].label;
                _allEntries.Add(new PaletteEntry("SOLAR PORT", $"Chart & Plan: {label}", $"Inspect {slug} in Solar Orrery [M]", () => OnInspectSolarPortRequested?.Invoke(slug)));
            }

            // 4b. Staff Content Studio & Builder Workbench (`[Shift+F8]`)
            _allEntries.Add(new PaletteEntry(
                "STUDIO",
                "Open Content Studio [Shift+F8]",
                "Visual editor for stations, NPCs, storefronts, ships, units, components & PR workspace",
                () => TacSimContentStudioModal.ActiveInstance?.SetStudioOpen(true),
                "content studio editor builder station layout npc storefront ship unit component pr json f8"));
            _allEntries.Add(new PaletteEntry(
                "STUDIO",
                "Studio: Edit Current Room Layout",
                "Jump directly to the station blueprint for the room you are standing in",
                () => TacSimContentStudioModal.ActiveInstance?.OpenToCurrentRoom(),
                "content studio edit current room station blueprint layout deck exit here"));
            _allEntries.Add(new PaletteEntry(
                "STUDIO",
                "Studio: Edit Nearby NPC",
                "Jump directly to NPC Studio for an NPC in the current room",
                () => TacSimContentStudioModal.ActiveInstance?.OpenToNearbyNpc(),
                "content studio edit nearby npc cast crew passenger storefront"));
            _allEntries.Add(new PaletteEntry(
                "STUDIO",
                "Studio: Integrity Audit & PR Workspace",
                "Inspect cross-pack integrity, live-world drift, diffs & open GitHub PRs",
                () => TacSimContentStudioModal.ActiveInstance?.OpenToWorkspace(),
                "content studio audit drift workspace diff pr github"));

            // 5. Live Role-Authorized Server Commands (`commands.list` panel hydration)
            for (int i = 0; i < _serverCommands.Count; i++)
            {
                var sc = _serverCommands[i];
                if (curatedVerbs.Contains(sc.Name)) continue;

                string verb = sc.Name;
                bool takesArgs = CommandTakesArguments(sc.Usage, verb);
                string title = !string.IsNullOrEmpty(sc.Usage) ? sc.Usage : verb;
                if (title.Length > 48) title = title.Substring(0, 48) + "…";
                string sub = !string.IsNullOrEmpty(sc.Summary)
                    ? sc.Summary
                    : (takesArgs ? "Pre-fill command in chat input" : "Execute live server command");
                if (sub.Length > 68) sub = sub.Substring(0, 68) + "…";

                _allEntries.Add(new PaletteEntry(
                    takesArgs ? "SRV FILL" : "SRV CMD",
                    title,
                    sub,
                    takesArgs
                        ? (Action)(() => OnPrefillCommandRequested?.Invoke(verb + " "))
                        : (Action)(() => OnCommandRequested?.Invoke(verb)),
                    sc.ExtraKeywords));
            }
        }

        private void AddCmd(HashSet<string> curatedVerbs, string cat, string title, string cmd)
        {
            curatedVerbs?.Add(cmd);
            _allEntries.Add(new PaletteEntry(cat, title, cmd, () => OnCommandRequested?.Invoke(cmd)));
        }

        public void SetQuery(string query)
        {
            _filteredIndices.Clear();
            var scored = new List<(int idx, int score, bool loose)>(_allEntries.Count);
            for (int i = 0; i < _allEntries.Count; i++)
            {
                int s = ScoreFuzzyMatch(_allEntries[i].SearchBlob, _allEntries[i].Title.ToLowerInvariant(), query, out bool loose);
                if (s >= 0)
                    scored.Add((i, s, loose));
            }
            scored.Sort((a, b) =>
            {
                int c = a.loose.CompareTo(b.loose);
                if (c == 0) c = b.score.CompareTo(a.score);
                return c != 0 ? c : a.idx.CompareTo(b.idx);
            });
            for (int i = 0; i < scored.Count; i++)
                _filteredIndices.Add(scored[i].idx);

            // The typed line can always be sent: the last row in sight, or the first when no entry holds its words.
            string typed = (query ?? string.Empty).Trim();
            if (typed.Length > 0 && !MushProtocol.ContainsControlChars(typed))
            {
                _typedEntry = new PaletteEntry("SEND", $"Send as typed: {typed}", "Send this line to the server", () => OnCommandRequested?.Invoke(typed));
                bool held = scored.Count > 0 && !scored[0].loose;
                _filteredIndices.Insert(held ? Mathf.Min(scored.Count, MaxVisibleRows - 1) : 0, SendAsTyped);
            }

            _selectedCursor = _filteredIndices.Count > 0 ? 0 : -1;
            RefreshRowVisuals();
        }

        public void MoveSelection(int delta)
        {
            int count = Mathf.Min(MaxVisibleRows, _filteredIndices.Count);
            if (count <= 0)
            {
                _selectedCursor = -1;
                RefreshRowVisuals();
                return;
            }
            _selectedCursor = ((_selectedCursor < 0 ? 0 : _selectedCursor) + delta % count + count) % count;
            RefreshRowVisuals();
        }

        public bool ExecuteSelected()
        {
            if (_selectedCursor >= 0 && _selectedCursor < _filteredIndices.Count && _selectedCursor < MaxVisibleRows)
            {
                var entry = FilteredEntry(_selectedCursor);
                SetOpen(false);
                entry.Execute?.Invoke();
                return true;
            }
            return false;
        }

        private void Update()
        {
            if (!IsOpen) return;
            if (Input.GetKeyDown(KeyCode.DownArrow))
                MoveSelection(+1);
            else if (Input.GetKeyDown(KeyCode.UpArrow))
                MoveSelection(-1);
        }

        private void RefreshRowVisuals()
        {
            int shown = Mathf.Min(MaxVisibleRows, _filteredIndices.Count);
            for (int i = 0; i < _rowPool.Count; i++)
            {
                var row = _rowPool[i];
                if (i < shown)
                {
                    var e = FilteredEntry(i);
                    row.MatchedIndex = _filteredIndices[i];
                    bool selected = i == _selectedCursor;
                    row.Background.color = selected
                        ? new Color(0.16f, 0.44f, 0.62f, 0.98f)
                        : new Color(0.06f, 0.11f, 0.17f, 0.90f);
                    string catColor;
                    if (e.Category.StartsWith("QUEST", StringComparison.Ordinal))
                    {
                        bool isRecover = (e.Title != null && e.Title.IndexOf("[RECOVER RIG FIRST]", StringComparison.Ordinal) >= 0) ||
                                         (e.Subtitle != null && e.Subtitle.IndexOf("[RECOVER RIG FIRST]", StringComparison.Ordinal) >= 0);
                        bool isReady = !isRecover && (
                            (e.Title != null && (e.Title.StartsWith("Finish Now:", StringComparison.Ordinal) ||
                                                 e.Title.StartsWith("Verify Now:", StringComparison.Ordinal) ||
                                                 e.Title.StartsWith("Complete Quest [?]:", StringComparison.Ordinal) ||
                                                 e.Title.IndexOf("[ORE HOLD READY]", StringComparison.Ordinal) >= 0)) ||
                            (e.Subtitle != null && (e.Subtitle.IndexOf("[ORE HOLD READY]", StringComparison.Ordinal) >= 0 ||
                                                    e.Subtitle.IndexOf("[READY]", StringComparison.Ordinal) >= 0 ||
                                                    e.Subtitle.IndexOf("[HOLD READY]", StringComparison.Ordinal) >= 0)));
                        catColor = isRecover ? "#FF7766" : (isReady ? "#66FFAA" : "#FFDD55");
                    }
                    else
                    {
                        catColor = (e.Category == "3D TRAIL" || e.Category == "SHIP TRAIL" || e.Category == "TRADE" || e.Category == "CORRIDOR" ? "#66FFAA"
                                  : (e.Category == "SUPPLY" ? "#FFD166"
                                  : (e.Category == "VOYAGE" ? "#77DDFF"
                                  : (e.Category == "SOLAR PORT" ? "#FFCC66"
                                  : (e.Category == "SPACE" ? "#FF8866"
                                  : (e.Category == "SRV FILL" ? "#DDBBFF"
                                  : (e.Category == "SRV CMD" ? "#77EEBB" : "#66CCFF")))))));
                    }
                    row.Label.text = $"<color={catColor}>[{e.Category}]</color> <b>{MushProtocol.EscapeUnityRichText(e.Title)}</b>  <color=#88AAC8>— {MushProtocol.EscapeUnityRichText(e.Subtitle)}</color>";
                    row.Root.SetActive(true);
                }
                else
                {
                    row.MatchedIndex = -1;
                    row.Root.SetActive(false);
                }
            }

            if (_footerText != null)
            {
                string srvNote = _serverCommands.Count > 0 ? $" (+{_serverCommands.Count} live cmds)" : string.Empty;
                int matches = FilteredMatchCount;
                _footerText.text = matches > 0
                    ? $"Showing {Mathf.Min(shown, matches)} of {matches} matches{srvNote}  |  [Up/Down] Select  [Enter] Execute  [Esc] Close"
                    : "No preset match — press [Enter] to send directly to mushd, or [Esc] to close";
            }
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg);
            return go;
        }

        private Text CreateText(Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = _font;
            t.text = content;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.supportRichText = false;
            t.raycastTarget = false;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: false);
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(go.transform, label, 11, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
            return btn;
        }

        private InputField CreateInputField(Transform parent, string placeholder, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var go = CreatePanel(parent, "PaletteSearchInput", aMin, aMax, oMin, oMax, new Color(0.08f, 0.14f, 0.22f, 0.96f));
            TacSimUiTheme.ApplyInputChrome(go.GetComponent<Image>(), new Color(0.08f, 0.14f, 0.22f, 0.96f));
            var input = TacSimTextFields.AddTo(go);
            var ph = CreateText(go.transform, placeholder, 13, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.55f, 0.68f, 0.78f));
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
            var val = CreateText(go.transform, string.Empty, 14, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
            SetRect(val.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
            input.placeholder = ph;
            input.textComponent = val;
            return input;
        }

        private static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }
    }
}
