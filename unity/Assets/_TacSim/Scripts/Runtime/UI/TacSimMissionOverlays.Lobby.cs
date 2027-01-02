using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.Surface;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The window of the simulator: teams, machines, drills, the last matches and the debrief.</summary>
    public sealed partial class TacSimMissionOverlays
    {
        // Diegetic OOC Simulator & Onboard Ship Engineering Simulator Modal (`room.simulator_lobby` / `interior:engineering`)
        private GameObject _arenaLobbyModal;
        private Text _arenaLobbyTitleText;
        private Text _arenaLobbyRelayText;
        private Text _arenaLobbySummaryText;
        private Text _arenaLobbyChassisSpecText;
        private Text _arenaLobbyLiveRosterText;
        private Text _arenaLobbyTournamentText;
        private GameObject _arenaLobbyCareerBar;
        private Text _arenaLobbyCareerText;
        private Button _arenaLobbyRecommendedBtn;
        private Text _arenaLobbyRecommendedBtnLabel;
        private string _recommendedDrillId = string.Empty;
        private string _selectedTournamentFilter = string.Empty;
        private TournamentBoardScope _selectedTournamentScope = TournamentBoardScope.All;
        private Button _tournamentScopeBtn;
        private Text _tournamentScopeBtnLabel;
        private readonly List<(string id, Image bg)> _tournamentFilterTabs = new List<(string id, Image bg)>();
        private GameObject _simHistoryPanel;
        private Text _simHistoryTitle;
        private RectTransform _simHistoryRows;
        private Text _simHistoryLine;
        private GameObject _arenaLobbyDebriefBox;
        private Image _arenaLobbyDebriefAccent;
        private Text _arenaLobbyDebriefText;
        private Button _arenaLobbyReflyBtn;
        private Button _arenaLobbyNextDrillBtn;
        private Text _arenaLobbyNextDrillLabel;
        private Button _arenaLobbyCopyReceiptBtn;
        private Text _arenaLobbyCopyReceiptLabel;
        private Button _arenaLobbyShareReceiptBtn;
        private Button _arenaLobbyStartBtn;
        private Text _arenaLobbyStartBtnLabel;
        private GameObject _arenaLobbyWalkRedBtn;
        private GameObject _arenaLobbyWalkBlueBtn;
        private GameObject _arenaLobbyBoardBtn;
        private GameObject _arenaLobbyRangeBtn;
        private Button _arenaLobbyRangeButton;
        private GameObject _arenaLobbyReturnIcBtn;
        private readonly List<Image> _teamBtnImages = new List<Image>();
        private readonly List<Image> _unitBtnImages = new List<Image>();
        private readonly List<Image> _aiFillBtnImages = new List<Image>();
        private readonly List<Button> _aiFillButtons = new List<Button>();
        private readonly List<Button> _arenaLobbyDrillButtons = new List<Button>();
        private readonly List<(Button btn, Text label, int rawCount, string mode, string defaultLabel)> _lobbyQuickPresets =
            new List<(Button, Text, int, string, string)>();
        private readonly List<Image> _aiClassBtnImages = new List<Image>();
        private readonly List<Button> _aiClassButtons = new List<Button>();
        private readonly List<Image> _modeBtnImages = new List<Image>();
        private readonly List<Button> _modeButtons = new List<Button>();
        private int _selectedLobbyAiClassIdx = -1;
        private int _selectedLobbyAiMindIdx;
        private int _selectedLobbyOwnMindIdx = -1;
        private Button _lobbyAiMindCycleBtn;
        private Text _lobbyAiMindCycleLabel;
        private Button _lobbyLeaveBtn, _lobbyConcedeBtn, _lobbyAbortBtn;
        private Button _lobbyOwnMindCycleBtn;
        private Text _lobbyOwnMindCycleLabel;
        /// <summary>A match or a run in the list over the console, with a button for its replay.</summary>
        private sealed class SimHistorySlot
        {
            public GameObject Root;
            public Text Label;
            public Button Replay;
            public string Command;
        }

        private readonly List<SimHistorySlot> _simHistoryPool = new List<SimHistorySlot>();
        private readonly PortFeedPane _simHistoryFeed = new PortFeedPane(TacSimSimHistory.Feed, TacSimSimHistory.Section);

        private const string DefaultLobbyRosterHint =
            "Walk north into <b>Red Room</b> or south into <b>Blue Room</b> after <b>SIM START</b>, then press <b>[E]</b> on your pod (or click <b>BOARD POD</b>)!";

        public bool IsLobbyModalOpen => _arenaLobbyModal != null && _arenaLobbyModal.activeSelf;

        // ---- DIEGETIC OOC SIMULATOR SELECTOR CONSOLE MODAL (PURE LIVE MUSHD VERBS) ----

        private void BuildArenaLobbyModal(Transform parent)
        {
            _simHistoryPool.Clear();
            _arenaLobbyModal = CreatePanel(parent, "OocArenaLobbyModal", new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.5f), new Vector2(-470f, -401f), new Vector2(470f, 401f), new Color(0.04f, 0.07f, 0.12f, 0.99f));
            var lobbyHdrBar = CreatePanel(_arenaLobbyModal.transform, "ArenaLobbyHeaderChrome", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -60f), new Vector2(-8f, -4f), new Color(0.06f, 0.12f, 0.20f, 0.96f));
            TacSimUiTheme.ApplyHeaderChrome(lobbyHdrBar.GetComponent<Image>(), new Color(0.06f, 0.12f, 0.20f, 0.96f));

            _arenaLobbyTitleText = CreateTxt(_arenaLobbyModal.transform, "OOC SIMULATOR SELECTOR CONSOLE — RED vs BLUE", 19, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.58f, 0.48f));
            SetRect(_arenaLobbyTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -40f), new Vector2(-130f, -6f));

            _arenaLobbyRelayText = CreateTxt(_arenaLobbyModal.transform, "Hull-isolated combat simulation & Co-op Async Tournaments", 11, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.64f, 0.86f, 0.96f));
            _arenaLobbyRelayText.supportRichText = true;
            SetRect(_arenaLobbyRelayText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -58f), new Vector2(-130f, -38f));

            var closeBtn = CreateBtn(_arenaLobbyModal.transform, "CLOSE [ESC]", new Color(0.42f, 0.16f, 0.18f), () => _arenaLobbyModal.SetActive(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-120f, -44f), new Vector2(-16f, -10f));

            // Row 0 (Wave 196): 1-Click Async Sim Tournament Drills (works instantly from Engineering while in transit!)
            _arenaLobbyDrillButtons.Clear();
            var drillRow = CreateRow(_arenaLobbyModal.transform, "AsyncTournamentDrillsRow", -102f, -64f);
            _arenaLobbyDrillButtons.Add(CreateBtn(drillRow, "DRILL: GUNNERY (1v3)", new Color(0.16f, 0.46f, 0.56f), () => LaunchTournamentDrill("gunnery")));
            _arenaLobbyDrillButtons.Add(CreateBtn(drillRow, "DRILL: GAUNTLET (1v2)", new Color(0.20f, 0.42f, 0.58f), () => LaunchTournamentDrill("gauntlet")));
            _arenaLobbyDrillButtons.Add(CreateBtn(drillRow, "DRILL: HOLD FORD (2v2)", new Color(0.42f, 0.34f, 0.14f), () => LaunchTournamentDrill("ford_hold")));
            _arenaLobbyDrillButtons.Add(CreateBtn(drillRow, "DRILL: BIPED DUEL (1v1)", new Color(0.28f, 0.44f, 0.28f), () => LaunchTournamentDrill("biped_duel")));
            CreateBtn(drillRow, "LEADERBOARD", new Color(0.24f, 0.28f, 0.42f), () => OnCommandRequested?.Invoke("sim tournament"));

            // Row 0b (Wave 205): Onboard Sim Career Medal Cabinet & 1-Click Next Recommended Drill CTA
            _arenaLobbyCareerBar = CreatePanel(_arenaLobbyModal.transform, "LobbySimCareerCabinetBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -140f), new Vector2(-20f, -106f), new Color(0.06f, 0.11f, 0.18f, 0.96f));
            CreatePanel(_arenaLobbyCareerBar.transform, "CareerAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.35f, 0.92f, 1.0f, 0.95f));
            _arenaLobbyCareerText = CreateTxt(_arenaLobbyCareerBar.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.88f, 0.96f, 1f));
            _arenaLobbyCareerText.supportRichText = true;
            SetRect(_arenaLobbyCareerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-276f, -2f));
            _arenaLobbyRecommendedBtn = CreateBtn(_arenaLobbyCareerBar.transform, "Launch Next Drill", new Color(0.48f, 0.36f, 0.12f), () =>
            {
                if (!string.IsNullOrEmpty(_recommendedDrillId))
                    LaunchTournamentDrill(_recommendedDrillId);
            });
            SetRect(_arenaLobbyRecommendedBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-268f, 4f), new Vector2(-8f, -4f));
            _arenaLobbyRecommendedBtnLabel = _arenaLobbyRecommendedBtn.GetComponentInChildren<Text>();
            if (_arenaLobbyRecommendedBtnLabel != null) _arenaLobbyRecommendedBtnLabel.fontSize = 11;
            _arenaLobbyCareerBar.SetActive(false);

            // Async Tournament Filterable Leaderboard Card (Wave 197)
            _tournamentFilterTabs.Clear();
            var tourBox = CreatePanel(_arenaLobbyModal.transform, "AsyncTournamentBoardBox", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -262f), new Vector2(-20f, -144f), new Color(0.05f, 0.09f, 0.14f, 0.96f));
            CreatePanel(tourBox.transform, "TourAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(1.0f, 0.76f, 0.24f, 0.95f));
            var tabBar = CreatePanel(tourBox.transform, "TournamentFilterTabRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -30f), new Vector2(-10f, -4f), Color.clear);
            var tabHlg = tabBar.AddComponent<HorizontalLayoutGroup>();
            tabHlg.spacing = 6f;
            tabHlg.childControlWidth = true;
            tabHlg.childControlHeight = true;
            tabHlg.childForceExpandWidth = true;
            (string id, string label)[] tourTabs =
            {
                (string.Empty, "ALL LEADERS"),
                ("gunnery", "GUNNERY"),
                ("gauntlet", "GAUNTLET"),
                ("ford_hold", "HOLD FORD"),
                ("biped_duel", "BIPED DUEL")
            };
            for (int t = 0; t < tourTabs.Length; t++)
            {
                string filterId = tourTabs[t].id;
                var tb = CreateBtn(tabBar.transform, tourTabs[t].label, new Color(0.14f, 0.22f, 0.34f), () => SelectTournamentLeaderboardFilter(filterId));
                var tLbl = tb.GetComponentInChildren<Text>();
                if (tLbl != null) tLbl.fontSize = 10;
                _tournamentFilterTabs.Add((filterId, tb.GetComponent<Image>()));
            }
            _tournamentScopeBtn = CreateBtn(tabBar.transform, "SCOPE: All Hulls", new Color(0.16f, 0.30f, 0.38f), CycleTournamentScopeFilter);
            _tournamentScopeBtnLabel = _tournamentScopeBtn.GetComponentInChildren<Text>();
            if (_tournamentScopeBtnLabel != null) _tournamentScopeBtnLabel.fontSize = 10;
            _arenaLobbyTournamentText = CreateTxt(tourBox.transform, "<color=#FFCC55><b>ASYNC TOURNAMENTS:</b></color> Launch any standardized drill above — deterministic ledger digests rank across all vessels.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 1f));
            _arenaLobbyTournamentText.supportRichText = true;
            SetRect(_arenaLobbyTournamentText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 6f), new Vector2(-10f, -34f));

            // Row 1: Claim Team Slot (`SIM TEAM red|blue`)
            var teamRow = CreateRow(_arenaLobbyModal.transform, "TeamRow", -308f, -268f);
            var redBtn = CreateBtn(teamRow, "CLAIM RED TEAM SLOT (SIM TEAM RED)", new Color(0.68f, 0.18f, 0.18f), () =>
            {
                if (_arena != null) _arena.SelectedLobbyTeam = "red";
                RefreshLobbySelectionHighlights();
                OnCommandRequested?.Invoke("sim team red");
            });
            var blueBtn = CreateBtn(teamRow, "CLAIM BLUE TEAM SLOT (SIM TEAM BLUE)", new Color(0.16f, 0.42f, 0.78f), () =>
            {
                if (_arena != null) _arena.SelectedLobbyTeam = "blue";
                RefreshLobbySelectionHighlights();
                OnCommandRequested?.Invoke("sim team blue");
            });
            _teamBtnImages.Add(redBtn.GetComponent<Image>());
            _teamBtnImages.Add(blueBtn.GetComponent<Image>());

            // Row 2: Select Unit Chassis (`SIM UNIT <type>`)
            var unitRow = CreateRow(_arenaLobbyModal.transform, "UnitRow", -356f, -314f);
            (string id, string label)[] units =
            {
                ("line_tank", "Line Tank"),
                ("line_tank_laser", "Laser Tank"),
                ("heavy_mk1", "Heavy Mk1"),
                ("biped_mk1", "Biped Mk1"),
                ("biped_mk2", "Biped Mk2"),
                ("scout_mk1", "Scout Mk1")
            };
            for (int i = 0; i < units.Length; i++)
            {
                string uId = units[i].id;
                var ub = CreateBtn(unitRow, units[i].label, new Color(0.14f, 0.25f, 0.36f), () =>
                {
                    if (_arena != null) _arena.SelectedLobbyUnit = uId;
                    RefreshLobbySelectionHighlights();
                    OnCommandRequested?.Invoke($"sim unit {uId}");
                });
                _unitBtnImages.Add(ub.GetComponent<Image>());
            }

            // Chassis Tactical Dossier Strip (authentic specs from crates/tacsim/content/units/*.json)
            var specCard = CreatePanel(_arenaLobbyModal.transform, "LobbyChassisSpecCard", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -402f), new Vector2(-20f, -362f), new Color(0.05f, 0.10f, 0.16f, 0.96f));
            CreatePanel(specCard.transform, "SpecAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.32f, 0.88f, 1.0f, 0.95f));
            _arenaLobbyChassisSpecText = CreateTxt(specCard.transform, ResolveChassisTacticalSpecs("line_tank"), 12, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.84f, 0.94f, 1f));
            _arenaLobbyChassisSpecText.supportRichText = true;
            SetRect(_arenaLobbyChassisSpecText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-10f, -2f));

            // Row 3: AI Wingman Fill (`SIM AI <n>`)
            // Visual order: 1v1, 2v2, 3v3 (shown on 3v3 ship bays), 4v4, 6v6; list indices stay [1, 2, 4, 6, 3].
            var aiRow = CreateRow(_arenaLobbyModal.transform, "AiFillRow", -450f, -408f);
            (int count, string label)[] aiFills =
            {
                (1, "SIM AI 1 (1v1)"),
                (2, "SIM AI 2 (2v2)"),
                (3, "SIM AI 3 (3v3)"),
                (4, "SIM AI 4 (4v4)"),
                (6, "SIM AI 6 (6v6 FULL)")
            };
            Button aiThreeBtn = null;
            for (int i = 0; i < aiFills.Length; i++)
            {
                int n = aiFills[i].count;
                var ab = CreateBtn(aiRow, aiFills[i].label, new Color(0.14f, 0.25f, 0.36f), () =>
                {
                    if (_arena != null) _arena.SelectedLobbyAiCount = n;
                    RefreshLobbySelectionHighlights();
                    OnCommandRequested?.Invoke($"sim ai {n}");
                });
                if (n == 3)
                {
                    aiThreeBtn = ab;
                }
                else
                {
                    _aiFillButtons.Add(ab);
                    _aiFillBtnImages.Add(ab.GetComponent<Image>());
                }
            }
            if (aiThreeBtn != null)
            {
                _aiFillButtons.Add(aiThreeBtn);
                _aiFillBtnImages.Add(aiThreeBtn.GetComponent<Image>());
            }
            var mindCycleBtn = CreateBtn(aiRow, "AI MIND: LINE", new Color(0.20f, 0.30f, 0.44f), () =>
            {
                _selectedLobbyAiMindIdx = (_selectedLobbyAiMindIdx + 1) % TacSimGroundCombatTactics.SimDoctrineProfiles.Length;
                string prof = TacSimGroundCombatTactics.SimDoctrineProfiles[_selectedLobbyAiMindIdx];
                if (_lobbyAiMindCycleLabel != null)
                    _lobbyAiMindCycleLabel.text = $"AI MIND: {prof.ToUpperInvariant()}";
                OnCommandRequested?.Invoke(TacSimGroundCombatTactics.BuildSimMindProfileCommand(prof, forAiFill: true));
            });
            _lobbyAiMindCycleBtn = mindCycleBtn;
            _lobbyAiMindCycleLabel = mindCycleBtn.GetComponentInChildren<Text>();
            _lobbyOwnMindCycleBtn = CreateBtn(aiRow, "MY MIND: DEFAULT", new Color(0.18f, 0.32f, 0.38f), () =>
            {
                var profs = TacSimGroundCombatTactics.SimDoctrineProfiles;
                _selectedLobbyOwnMindIdx++;
                if (_selectedLobbyOwnMindIdx >= profs.Length)
                {
                    _selectedLobbyOwnMindIdx = -1;
                    if (_lobbyOwnMindCycleLabel != null)
                        _lobbyOwnMindCycleLabel.text = "MY MIND: DEFAULT";
                    OnCommandRequested?.Invoke(TacSimGroundCombatTactics.BuildSimMindProfileCommand("none", forAiFill: false));
                }
                else
                {
                    string prof = profs[_selectedLobbyOwnMindIdx];
                    if (_lobbyOwnMindCycleLabel != null)
                        _lobbyOwnMindCycleLabel.text = $"MY MIND: {prof.ToUpperInvariant()}";
                    OnCommandRequested?.Invoke(TacSimGroundCombatTactics.BuildSimMindProfileCommand(prof, forAiFill: false));
                }
            });
            _lobbyOwnMindCycleLabel = _lobbyOwnMindCycleBtn.GetComponentInChildren<Text>();

            // Row 4: Match Rule (`SIM MODE skirmish|hold`)
            _modeButtons.Clear();
            var modeRow = CreateRow(_arenaLobbyModal.transform, "ModeRow", -496f, -456f);
            (string mode, string label)[] modes =
            {
                ("skirmish", "SIM MODE SKIRMISH (ELIMINATION)"),
                ("hold", "SIM MODE HOLD (OBJECTIVE ZONE)")
            };
            for (int i = 0; i < modes.Length; i++)
            {
                string md = modes[i].mode;
                var mdb = CreateBtn(modeRow, modes[i].label, new Color(0.14f, 0.25f, 0.36f), () =>
                {
                    if (IsLobbyLaunchBlocked()) return;
                    if (_arena != null) _arena.SelectedLobbyMode = md;
                    RefreshLobbySelectionHighlights();
                    OnCommandRequested?.Invoke($"sim mode {md}");
                });
                _modeButtons.Add(mdb);
                _modeBtnImages.Add(mdb.GetComponent<Image>());
            }

            // Row 4b: 1-Click Quick Match Presets & AI Core Class Cap (`sim ai class 0|I|II|III`)
            _lobbyQuickPresets.Clear();
            _aiClassButtons.Clear();
            var quickRow = CreateRow(_arenaLobbyModal.transform, "LobbyQuickPresetsRow", -536f, -502f);
            (int rawCount, string mode, string label, Color bg)[] quickSpecs =
            {
                (1, "skirmish", "1v1 DUEL", new Color(0.22f, 0.34f, 0.46f)),
                (4, "skirmish", "4v4 SKIRMISH", new Color(0.24f, 0.40f, 0.38f)),
                (6, "hold", "6v6 HOLD", new Color(0.46f, 0.32f, 0.14f))
            };
            for (int q = 0; q < quickSpecs.Length; q++)
            {
                int qCount = quickSpecs[q].rawCount;
                string qMode = quickSpecs[q].mode;
                string qDef = quickSpecs[q].label;
                var qb = CreateBtn(quickRow, qDef, quickSpecs[q].bg, () => ApplyLobbyQuickPreset(qCount, qMode));
                _lobbyQuickPresets.Add((qb, qb.GetComponentInChildren<Text>(), qCount, qMode, qDef));
            }
            string[] aiClassTiers = { "0", "I", "II", "III" };
            for (int c = 0; c < aiClassTiers.Length; c++)
            {
                int tierIdx = c;
                string tier = aiClassTiers[c];
                var cb = CreateBtn(quickRow, $"AI CLASS {tier}", new Color(0.16f, 0.24f, 0.34f), () =>
                {
                    if (IsLobbyLaunchBlocked()) return;
                    _selectedLobbyAiClassIdx = tierIdx;
                    HighlightPillGroup(_aiClassBtnImages, _selectedLobbyAiClassIdx, new Color(0.24f, 0.62f, 0.84f));
                    OnCommandRequested?.Invoke(TacSimGroundCombatTactics.BuildSimAiClassCommand(tier));
                });
                _aiClassButtons.Add(cb);
                _aiClassBtnImages.Add(cb.GetComponent<Image>());
            }

            // Live Centre / Bay Status, Ready Checklist & Claimed Slots Readout
            _arenaLobbySummaryText = CreateTxt(_arenaLobbyModal.transform, "", 12, FontStyle.Normal, TextAnchor.MiddleCenter, new Color(0.86f, 0.94f, 1f));
            _arenaLobbySummaryText.supportRichText = true;
            SetRect(_arenaLobbySummaryText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -578f), new Vector2(-20f, -542f));

            _arenaLobbyLiveRosterText = CreateTxt(_arenaLobbyModal.transform, DefaultLobbyRosterHint, 12, FontStyle.Normal, TextAnchor.MiddleCenter, new Color(0.68f, 0.90f, 0.84f));
            _arenaLobbyLiveRosterText.supportRichText = true;
            SetRect(_arenaLobbyLiveRosterText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -624f), new Vector2(-20f, -580f));

            // Row 5: Start Boarding & Enter Pod Bays (adapts cleanly for Onboard Ship Engineering vs OOC Centre)
            var startRow = CreateRow(_arenaLobbyModal.transform, "SimStartAndBayRow", -676f, -630f);
            _arenaLobbyStartBtn = CreateBtn(startRow, "OPEN PODS (SIM START)", new Color(0.16f, 0.54f, 0.36f), () =>
            {
                if (IsLobbyLaunchBlocked())
                    return;
                if (_arena != null && _arena.IsShipSimBay)
                    _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("sim start");
            });
            _arenaLobbyStartBtnLabel = _arenaLobbyStartBtn.GetComponentInChildren<Text>();
            _arenaLobbyRangeButton = CreateBtn(startRow, "TARGET RANGE (3 TARGETS)", new Color(0.48f, 0.36f, 0.14f), () =>
            {
                if (IsLobbyLaunchBlocked())
                    return;
                _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("sim range 3");
                OnCommandRequested?.Invoke("sim start");
            });
            _arenaLobbyRangeBtn = _arenaLobbyRangeButton.gameObject;
            _arenaLobbyRangeBtn.SetActive(false);
            _arenaLobbyWalkRedBtn = CreateBtn(startRow, "WALK TO RED BAY", new Color(0.56f, 0.18f, 0.20f), () =>
            {
                _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("ui:walk_to room.sim_red");
            }).gameObject;
            _arenaLobbyWalkBlueBtn = CreateBtn(startRow, "WALK TO BLUE BAY", new Color(0.16f, 0.38f, 0.68f), () =>
            {
                _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("ui:walk_to room.sim_blue");
            }).gameObject;
            _arenaLobbyBoardBtn = CreateBtn(startRow, "BOARD POD (BOARD)", new Color(0.52f, 0.34f, 0.12f), () =>
            {
                _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("board");
            }).gameObject;

            // Row 6: Centre / Bay Management, Match History, Debrief & Return IC
            var mgmtRow = CreateRow(_arenaLobbyModal.transform, "SimMgmtRow", -726f, -682f);
            CreateBtn(mgmtRow, "STATUS", new Color(0.16f, 0.28f, 0.40f), () => OnCommandRequested?.Invoke("sim status"));
            CreateBtn(mgmtRow, "HISTORY", new Color(0.24f, 0.36f, 0.48f), () => ShowSimHistory(true));
            CreateBtn(mgmtRow, "DEBRIEF", new Color(0.22f, 0.38f, 0.44f), () => OnCommandRequested?.Invoke("sim report"));
            _lobbyLeaveBtn = CreateBtn(mgmtRow, "LEAVE", new Color(0.38f, 0.24f, 0.20f), () => OnCommandRequested?.Invoke("sim leave"));
            Button concedeBtn = null;
            concedeBtn = CreateBtn(mgmtRow, "CONCEDE", new Color(0.44f, 0.26f, 0.14f), () =>
            {
                if (_twice.Press("sim concede", string.Empty, concedeBtn, "CONCEDE", "CONFIRM CONCEDE")) OnCommandRequested?.Invoke("sim concede");
            });
            _lobbyConcedeBtn = concedeBtn;
            Button abortBtn = null;
            abortBtn = CreateBtn(mgmtRow, "ABORT", new Color(0.46f, 0.18f, 0.20f), () =>
            {
                if (_twice.Press("sim abort", string.Empty, abortBtn, "ABORT", "CONFIRM ABORT")) OnCommandRequested?.Invoke("sim abort");
            });
            _lobbyAbortBtn = abortBtn;
            _arenaLobbyReturnIcBtn = CreateBtn(mgmtRow, "RETURN IC (+ic)", new Color(0.16f, 0.40f, 0.36f), () =>
            {
                _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke("+ic");
            }).gameObject;

            // Row 7 (Wave 200): Onboard Engineering Sim After-Action Debrief, PB Badge & 1-Click Rematch / Next Drill
            _arenaLobbyDebriefBox = CreatePanel(_arenaLobbyModal.transform, "LobbyShipSimDebriefBox", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(20f, -792f), new Vector2(-20f, -732f), new Color(0.06f, 0.11f, 0.17f, 0.97f));
            var debriefAccentGo = CreatePanel(_arenaLobbyDebriefBox.transform, "DebriefAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(4f, 0f), new Color(1.0f, 0.80f, 0.28f, 0.98f));
            _arenaLobbyDebriefAccent = debriefAccentGo.GetComponent<Image>();
            _arenaLobbyDebriefText = CreateTxt(_arenaLobbyDebriefBox.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
            _arenaLobbyDebriefText.supportRichText = true;
            SetRect(_arenaLobbyDebriefText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(12f, 4f), new Vector2(-436f, -4f));

            var debriefBtns = CreatePanel(_arenaLobbyDebriefBox.transform, "DebriefActionButtons", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-428f, 10f), new Vector2(-10f, -10f), Color.clear);
            var dbHlg = debriefBtns.AddComponent<HorizontalLayoutGroup>();
            dbHlg.spacing = 5f;
            dbHlg.childControlWidth = true;
            dbHlg.childControlHeight = true;
            dbHlg.childForceExpandWidth = true;
            _arenaLobbyReflyBtn = CreateBtn(debriefBtns.transform, "RE-FLY DRILL", new Color(0.16f, 0.48f, 0.58f), () =>
            {
                if (_arena?.LastShipSimDebrief != null)
                    LaunchTournamentDrill(_arena.LastShipSimDebrief.DrillId);
            });
            var reflyLbl = _arenaLobbyReflyBtn.GetComponentInChildren<Text>();
            if (reflyLbl != null) reflyLbl.fontSize = 10;

            _arenaLobbyNextDrillBtn = CreateBtn(debriefBtns.transform, "NEXT DRILL", new Color(0.46f, 0.34f, 0.12f), () =>
            {
                if (_arena?.LastShipSimDebrief != null && !string.IsNullOrEmpty(_arena.LastShipSimDebrief.NextDrillId))
                    LaunchTournamentDrill(_arena.LastShipSimDebrief.NextDrillId);
            });
            _arenaLobbyNextDrillLabel = _arenaLobbyNextDrillBtn.GetComponentInChildren<Text>();
            if (_arenaLobbyNextDrillLabel != null) _arenaLobbyNextDrillLabel.fontSize = 10;

            _arenaLobbyCopyReceiptBtn = CreateBtn(debriefBtns.transform, "COPY RECEIPT", new Color(0.18f, 0.30f, 0.46f), CopyLastSimReceiptToClipboard);
            _arenaLobbyCopyReceiptLabel = _arenaLobbyCopyReceiptBtn.GetComponentInChildren<Text>();
            if (_arenaLobbyCopyReceiptLabel != null) _arenaLobbyCopyReceiptLabel.fontSize = 10;

            _arenaLobbyShareReceiptBtn = CreateBtn(debriefBtns.transform, "SHARE", new Color(0.20f, 0.40f, 0.32f), ShareLastSimReceiptToChat);
            var shareLbl = _arenaLobbyShareReceiptBtn.GetComponentInChildren<Text>();
            if (shareLbl != null) shareLbl.fontSize = 10;
            _arenaLobbyDebriefBox.SetActive(false);

            BuildSimHistory();
            _arenaLobbyModal.SetActive(false);
        }

        private bool IsLobbyShipHullWrecked() =>
            _arena != null && _arena.IsShipSimBay && _space != null && _space.IsHullWrecked;

        private bool IsLobbyLaunchBlocked() =>
            (_arena != null && string.Equals(_arena.LiveLobbyMatchState, "running", StringComparison.OrdinalIgnoreCase)) ||
            IsLobbyShipHullWrecked();

        private void LaunchTournamentDrill(string drillSlug)
        {
            if (string.IsNullOrWhiteSpace(drillSlug)) return;
            if (_arena == null || !_arena.IsShipSimBay) return;
            if (IsLobbyLaunchBlocked()) return;
            if (_arenaLobbyModal != null) _arenaLobbyModal.SetActive(false);
            OnCommandRequested?.Invoke($"sim drill {drillSlug}");
        }

        public enum TournamentBoardScope
        {
            All = 0,
            ThisHull = 1,
            MyBest = 2
        }

        public string SelectedTournamentFilter => _selectedTournamentFilter;
        public TournamentBoardScope SelectedTournamentScope => _selectedTournamentScope;
        public string TournamentScopeButtonLabelForTests => _tournamentScopeBtnLabel != null ? _tournamentScopeBtnLabel.text : string.Empty;
        public string TournamentLeaderboardSnapshot => _arenaLobbyTournamentText != null ? _arenaLobbyTournamentText.text : string.Empty;

        public void SelectTournamentLeaderboardFilter(string drillId)
        {
            _selectedTournamentFilter = drillId ?? string.Empty;
            RefreshTournamentLeaderboardDisplay();
        }

        public void SelectTournamentScopeFilter(TournamentBoardScope scope)
        {
            _selectedTournamentScope = scope;
            RefreshTournamentLeaderboardDisplay();
        }

        public void CycleTournamentScopeFilter()
        {
            _selectedTournamentScope = _selectedTournamentScope switch
            {
                TournamentBoardScope.All => TournamentBoardScope.ThisHull,
                TournamentBoardScope.ThisHull => TournamentBoardScope.MyBest,
                _ => TournamentBoardScope.All
            };
            RefreshTournamentLeaderboardDisplay();
        }

        public void ClickTournamentScopeForTests() => _tournamentScopeBtn?.onClick.Invoke();

        /// <summary>
        /// Wave 216: Formats a run's elapsed time against drill PAR target (`-X.Xs vs PAR`, `+X.Xs vs PAR`, or `ON PAR`).
        /// </summary>
        public static string FormatSimSplitPaceDelta(long elapsedMs, int targetSeconds)
        {
            if (targetSeconds <= 0 || elapsedMs <= 0) return string.Empty;
            long deltaMs = elapsedMs - targetSeconds * 1000L;
            if (Math.Abs(deltaMs) < 50L) return "ON PAR";
            double absSec = Math.Abs(deltaMs) / 1000.0;
            string sign = deltaMs < 0 ? "-" : "+";
            return string.Format(CultureInfo.InvariantCulture, "{0}{1:0.0}s vs PAR", sign, absSec);
        }

        /// <summary>
        /// Wave 216: Formats a pilot's score delta against the current drill #1 leader.
        /// </summary>
        public static string FormatSimLeaderGap(int myScore, int leaderScore)
        {
            if (myScore <= 0 || leaderScore <= 0) return string.Empty;
            if (myScore > leaderScore) return "Leads #1";
            if (myScore == leaderScore) return "Tied #1";
            return string.Format(CultureInfo.InvariantCulture, "-{0} to #1", leaderScore - myScore);
        }

        /// <summary>
        /// Wave 216: Filters tournament leaderboard rows by active scope (`All`, `ThisHull`, `MyBest`).
        /// </summary>
        public static List<TacSimTournamentRow> FilterTournamentRows(
            IReadOnlyList<TacSimTournamentRow> rows,
            TournamentBoardScope scope,
            string activeHullName,
            int myBestRank,
            int myBestScore)
        {
            var result = new List<TacSimTournamentRow>();
            if (rows == null || rows.Count == 0) return result;
            if (scope == TournamentBoardScope.All)
            {
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i] != null) result.Add(rows[i]);
                }
                return result;
            }
            string hullNeedle = (activeHullName ?? string.Empty).Trim();
            for (int i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row == null) continue;
                if (scope == TournamentBoardScope.ThisHull)
                {
                    if (!string.IsNullOrEmpty(hullNeedle) &&
                        !string.IsNullOrEmpty(row.HullName) &&
                        (string.Equals(row.HullName.Trim(), hullNeedle, StringComparison.OrdinalIgnoreCase) ||
                         row.HullName.IndexOf(hullNeedle, StringComparison.OrdinalIgnoreCase) >= 0))
                    {
                        result.Add(row);
                    }
                }
                else if (scope == TournamentBoardScope.MyBest)
                {
                    bool matchesRank = myBestRank > 0 && row.Rank == myBestRank;
                    bool matchesScore = myBestScore > 0 && row.Score == myBestScore;
                    if (matchesRank || matchesScore)
                        result.Add(row);
                }
            }
            return result;
        }

        private static string FormatTournamentScopeLabel(TournamentBoardScope scope)
        {
            return scope switch
            {
                TournamentBoardScope.ThisHull => "This Hull",
                TournamentBoardScope.MyBest => "My Best",
                _ => "All Hulls"
            };
        }

        public sealed class ShipSimCareerSummary
        {
            public int TotalDrills;
            public int ClearedDrills;
            public int AceCount;
            public int GoldCount;
            public int SilverCount;
            public int BronzeCount;
            public int CareerScore;
            public bool AllAce;
            public string RecommendedDrillId = string.Empty;
            public string RecommendedDrillTitle = string.Empty;
            public string RecommendedReason = string.Empty;
            public string RecommendedNextMedal = string.Empty;
            public string RecommendedActionLabel = string.Empty;
            public string MedalTallyText = string.Empty;
            public string PlainSummaryText = string.Empty;
        }

        public static string ClassifyShipSimMedal(int score, string explicitMedal)
        {
            if (!string.IsNullOrWhiteSpace(explicitMedal))
            {
                string trimmed = explicitMedal.Trim();
                if (string.Equals(trimmed, "Ace", StringComparison.OrdinalIgnoreCase)) return "Ace";
                if (string.Equals(trimmed, "Gold", StringComparison.OrdinalIgnoreCase)) return "Gold";
                if (string.Equals(trimmed, "Silver", StringComparison.OrdinalIgnoreCase)) return "Silver";
                if (string.Equals(trimmed, "Bronze", StringComparison.OrdinalIgnoreCase)) return "Bronze";
            }
            if (score >= 10500) return "Ace";
            if (score >= 9000) return "Gold";
            if (score >= 7500) return "Silver";
            if (score > 0) return "Bronze";
            return "None";
        }

        private static int MedalTierRank(string medal)
        {
            if (string.Equals(medal, "Ace", StringComparison.Ordinal)) return 4;
            if (string.Equals(medal, "Gold", StringComparison.Ordinal)) return 3;
            if (string.Equals(medal, "Silver", StringComparison.Ordinal)) return 2;
            if (string.Equals(medal, "Bronze", StringComparison.Ordinal)) return 1;
            return 0;
        }

        private static string NextMedalForTier(string medal)
        {
            if (string.Equals(medal, "Bronze", StringComparison.Ordinal)) return "Silver";
            if (string.Equals(medal, "Silver", StringComparison.Ordinal)) return "Gold";
            if (string.Equals(medal, "Gold", StringComparison.Ordinal)) return "Ace";
            return "Ace";
        }

        /// <summary>
        /// Wave 205: Computes the pilot's onboard simulator medal cabinet and deterministic
        /// next recommended drill (first uncleared drill -> lowest medal tier upgrade -> lowest-score Ace defense).
        /// </summary>
        public static ShipSimCareerSummary ComputeShipSimCareerSummary(IReadOnlyList<TacSimTournamentDrill> drills)
        {
            if (drills == null || drills.Count == 0) return null;

            var summary = new ShipSimCareerSummary { TotalDrills = drills.Count };
            TacSimTournamentDrill firstUncleared = null;
            TacSimTournamentDrill upgradeTarget = null;
            int upgradeRank = int.MaxValue;
            int upgradeScore = int.MaxValue;
            string upgradeMedal = string.Empty;
            TacSimTournamentDrill defendTarget = null;
            int defendScore = int.MaxValue;

            for (int i = 0; i < drills.Count; i++)
            {
                var d = drills[i];
                if (d == null || string.IsNullOrWhiteSpace(d.Id)) continue;
                int score = Math.Max(0, d.MyBestScore);
                string medal = ClassifyShipSimMedal(score, d.MyBestMedal);
                int rank = MedalTierRank(medal);
                if (score > 0 || rank > 0)
                {
                    summary.ClearedDrills++;
                    summary.CareerScore += score;
                    if (rank == 4) summary.AceCount++;
                    else if (rank == 3) summary.GoldCount++;
                    else if (rank == 2) summary.SilverCount++;
                    else if (rank == 1) summary.BronzeCount++;

                    if (rank < 4)
                    {
                        if (upgradeTarget == null || rank < upgradeRank || (rank == upgradeRank && score < upgradeScore))
                        {
                            upgradeTarget = d;
                            upgradeRank = rank;
                            upgradeScore = score;
                            upgradeMedal = medal;
                        }
                    }
                    else if (defendTarget == null || score < defendScore)
                    {
                        defendTarget = d;
                        defendScore = score;
                    }
                }
                else if (firstUncleared == null)
                {
                    firstUncleared = d;
                }
            }

            summary.AllAce = summary.TotalDrills > 0 && summary.AceCount == summary.TotalDrills;
            var tallyParts = new List<string>(4);
            if (summary.AceCount > 0) tallyParts.Add($"{summary.AceCount} Ace");
            if (summary.GoldCount > 0) tallyParts.Add($"{summary.GoldCount} Gold");
            if (summary.SilverCount > 0) tallyParts.Add($"{summary.SilverCount} Silver");
            if (summary.BronzeCount > 0) tallyParts.Add($"{summary.BronzeCount} Bronze");
            summary.MedalTallyText = tallyParts.Count > 0 ? string.Join(" · ", tallyParts) : "No medals yet";

            if (firstUncleared != null)
            {
                string title = string.IsNullOrWhiteSpace(firstUncleared.Title) ? firstUncleared.Id : firstUncleared.Title;
                summary.RecommendedDrillId = firstUncleared.Id;
                summary.RecommendedDrillTitle = title;
                summary.RecommendedReason = "Next Uncleared";
                summary.RecommendedNextMedal = "Bronze";
                summary.RecommendedActionLabel = $"Launch Next: {title}";
            }
            else if (upgradeTarget != null)
            {
                string title = string.IsNullOrWhiteSpace(upgradeTarget.Title) ? upgradeTarget.Id : upgradeTarget.Title;
                string nextMedal = NextMedalForTier(upgradeMedal);
                summary.RecommendedDrillId = upgradeTarget.Id;
                summary.RecommendedDrillTitle = title;
                summary.RecommendedReason = $"Upgrade {upgradeMedal} -> {nextMedal}";
                summary.RecommendedNextMedal = nextMedal;
                summary.RecommendedActionLabel = $"Chase {nextMedal}: {title}";
            }
            else if (defendTarget != null)
            {
                string title = string.IsNullOrWhiteSpace(defendTarget.Title) ? defendTarget.Id : defendTarget.Title;
                summary.RecommendedDrillId = defendTarget.Id;
                summary.RecommendedDrillTitle = title;
                summary.RecommendedReason = "All Ace · Defend";
                summary.RecommendedNextMedal = "Ace";
                summary.RecommendedActionLabel = $"Defend Ace: {title}";
            }

            summary.PlainSummaryText = summary.ClearedDrills > 0
                ? $"{summary.ClearedDrills}/{summary.TotalDrills} Cleared · {summary.MedalTallyText} · {summary.CareerScore} pts"
                : $"0/{summary.TotalDrills} Cleared · Run your first transit drill";
            return summary;
        }

        private void RefreshShipSimCareerBar()
        {
            if (_arenaLobbyCareerBar == null) return;
            var career = ComputeShipSimCareerSummary(_arena?.TournamentDrills);
            if (career == null)
            {
                _recommendedDrillId = string.Empty;
                _arenaLobbyCareerBar.SetActive(false);
                return;
            }

            _arenaLobbyCareerBar.SetActive(true);
            _recommendedDrillId = career.RecommendedDrillId ?? string.Empty;
            if (_arenaLobbyCareerText != null)
            {
                var medalRich = new List<string>(4);
                if (career.AceCount > 0) medalRich.Add($"<color=#55EEFF><b>{career.AceCount} Ace</b></color>");
                if (career.GoldCount > 0) medalRich.Add($"<color=#FFE066><b>{career.GoldCount} Gold</b></color>");
                if (career.SilverCount > 0) medalRich.Add($"<color=#D8E6F2><b>{career.SilverCount} Silver</b></color>");
                if (career.BronzeCount > 0) medalRich.Add($"<color=#E59A5C><b>{career.BronzeCount} Bronze</b></color>");
                string tallyPart = medalRich.Count > 0
                    ? string.Join(" · ", medalRich)
                    : "<color=#88AABB>No medals yet</color>";
                string scorePart = career.CareerScore > 0 ? $" · <color=#77FFAA><b>{career.CareerScore} pts</b></color>" : string.Empty;
                string headTag = career.AllAce
                    ? "<color=#55EEFF><b>★ ALL ACE CAREER:</b></color>"
                    : "<color=#FFCC55><b>SIM CAREER:</b></color>";
                _arenaLobbyCareerText.text = $"{headTag} <b>{career.ClearedDrills}/{career.TotalDrills} Cleared</b> · {tallyPart}{scorePart}";
            }

            if (_arenaLobbyRecommendedBtn != null)
            {
                bool hasRec = _arena.IsShipSimBay && !string.IsNullOrEmpty(_recommendedDrillId);
                _arenaLobbyRecommendedBtn.gameObject.SetActive(hasRec);
                _arenaLobbyRecommendedBtn.interactable = hasRec && !IsLobbyLaunchBlocked();
                if (hasRec && _arenaLobbyRecommendedBtnLabel != null)
                    _arenaLobbyRecommendedBtnLabel.text = career.RecommendedActionLabel;
            }
        }

        private static string FormatMedalRichTag(string medal)
        {
            if (string.IsNullOrWhiteSpace(medal) || string.Equals(medal, "None", StringComparison.OrdinalIgnoreCase))
                return string.Empty;
            string clean = MushProtocol.EscapeUnityRichText(medal.Trim());
            string hex;
            if (string.Equals(clean, "Ace", StringComparison.OrdinalIgnoreCase)) hex = "#55EEFF";
            else if (string.Equals(clean, "Gold", StringComparison.OrdinalIgnoreCase)) hex = "#FFE066";
            else if (string.Equals(clean, "Silver", StringComparison.OrdinalIgnoreCase)) hex = "#D8E6F2";
            else hex = "#E59A5C";
            return $" <color={hex}><b>[{clean}]</b></color>";
        }

        private void RefreshShipSimDebriefCard(bool shipBay)
        {
            if (_arenaLobbyDebriefBox == null) return;
            var d = shipBay ? _arena?.LastShipSimDebrief : null;
            if (d == null)
            {
                _arenaLobbyDebriefBox.SetActive(false);
                return;
            }

            _arenaLobbyDebriefBox.SetActive(true);
            bool isWin = string.Equals(d.Outcome, "win", StringComparison.OrdinalIgnoreCase);
            if (_arenaLobbyDebriefAccent != null)
            {
                _arenaLobbyDebriefAccent.color = d.IsNewPb
                    ? new Color(1.0f, 0.82f, 0.24f, 0.98f)
                    : (isWin ? new Color(0.28f, 0.86f, 1.0f, 0.95f) : new Color(0.95f, 0.45f, 0.36f, 0.95f));
            }

            string safeTitle = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(d.DrillTitle) ? d.DrillId : d.DrillTitle);
            string safeDigest = MushProtocol.EscapeUnityRichText(d.Digest ?? string.Empty);
            long totalS = Math.Max(0L, d.ElapsedMs / 1000L);
            string timeStr = $"{totalS / 60L:00}:{totalS % 60L:00}";
            string lagStr = d.RelayDelaySeconds > 0 ? $"+{d.RelayDelaySeconds}s lag" : "port LAN";
            string headline;
            if (d.IsNewPb)
            {
                string rankPart = d.Rank > 0 ? $" #{d.Rank}" : string.Empty;
                string deltaPart = d.PreviousBestScore > 0 && d.Score > d.PreviousBestScore
                    ? $" (+{d.Score - d.PreviousBestScore} pts)"
                    : string.Empty;
                headline = $"<color=#FFE066><b>★ NEW PERSONAL BEST{rankPart}{deltaPart}</b></color> — <b>{safeTitle}</b>";
            }
            else
            {
                string outCol = isWin ? "#77FFAA" : "#FF9988";
                string outTag = MushProtocol.EscapeUnityRichText((d.Outcome ?? "done").ToUpperInvariant());
                headline = $"<color={outCol}><b>LAST DRILL ({outTag})</b></color> — <b>{safeTitle}</b>";
            }

            if (_arenaLobbyDebriefText != null)
            {
                string medalTag = FormatMedalRichTag(d.Medal);
                string nextMedalPart = !string.IsNullOrEmpty(d.NextMedal) && d.NextMedalScore > d.Score
                    ? $" · <color=#99CCEE>+{d.NextMedalScore - d.Score} to {MushProtocol.EscapeUnityRichText(d.NextMedal)}</color>"
                    : string.Empty;
                string splitPacePart = string.Empty;
                if (_arena != null && _arena.TournamentDrills != null && !string.IsNullOrEmpty(d.DrillId))
                {
                    for (int i = 0; i < _arena.TournamentDrills.Count; i++)
                    {
                        var td = _arena.TournamentDrills[i];
                        if (td != null && string.Equals(td.Id, d.DrillId, StringComparison.OrdinalIgnoreCase))
                        {
                            string pace = FormatSimSplitPaceDelta(d.ElapsedMs, td.TargetSeconds);
                            if (!string.IsNullOrEmpty(pace))
                            {
                                string paceCol = pace.StartsWith("-", StringComparison.Ordinal) || pace == "ON PAR" ? "#66EEBB" : "#FFBB77";
                                splitPacePart = $" <color={paceCol}>({pace})</color>";
                            }
                            break;
                        }
                    }
                }
                _arenaLobbyDebriefText.text =
                    $"{headline}{medalTag}\n" +
                    $"<color=#77FFAA><b>{d.Score} pts</b></color>{nextMedalPart} · {timeStr}{splitPacePart} · {d.Kills} kills · {d.Hits}/{d.Shots} hits ({d.AccuracyPct}%) · {d.IntegrityPct}% hull · {safeDigest} <color=#88AABB>({lagStr})</color>";
            }

            bool debriefLaunchBlocked = IsLobbyLaunchBlocked();
            if (_arenaLobbyReflyBtn != null)
                _arenaLobbyReflyBtn.interactable = !debriefLaunchBlocked;
            if (_arenaLobbyNextDrillBtn != null)
            {
                bool hasNext = !string.IsNullOrEmpty(d.NextDrillId);
                _arenaLobbyNextDrillBtn.gameObject.SetActive(hasNext);
                _arenaLobbyNextDrillBtn.interactable = hasNext && !debriefLaunchBlocked;
                if (hasNext && _arenaLobbyNextDrillLabel != null)
                    _arenaLobbyNextDrillLabel.text = $"NEXT: {d.NextDrillId.Replace('_', ' ').ToUpperInvariant()}";
            }
            if (_arenaLobbyCopyReceiptLabel != null)
                _arenaLobbyCopyReceiptLabel.text = "COPY RECEIPT";
        }

        /// <summary>
        /// Wave 212: Formats a deterministic, shareable Onboard Ship Simulator run receipt
        /// including medal tier, score, elapsed clock, kills, accuracy, hull integrity, rank, and digest.
        /// </summary>
        public static string FormatShipSimRunReceipt(TacSimShipSimDebrief d)
        {
            if (d == null) return string.Empty;
            string title = !string.IsNullOrWhiteSpace(d.DrillTitle) ? d.DrillTitle.Trim() : (d.DrillId ?? "Drill");
            string medalPart = !string.IsNullOrWhiteSpace(d.Medal) &&
                               !string.Equals(d.Medal, "None", StringComparison.OrdinalIgnoreCase)
                ? $" ({d.Medal.Trim()})"
                : string.Empty;
            long totalS = Math.Max(0L, d.ElapsedMs / 1000L);
            string timeStr = $"{totalS / 60L:00}:{totalS % 60L:00}";
            string rankPart = d.Rank > 0 ? $" · #{d.Rank}" : string.Empty;
            string digestPart = !string.IsNullOrWhiteSpace(d.Digest) ? $" · digest:{d.Digest.Trim()}" : string.Empty;
            string lagPart = d.RelayDelaySeconds > 0 ? $" (+{d.RelayDelaySeconds}s lag)" : " (port LAN)";
            return $"[SIM] {title} · {d.Score} pts{medalPart} · {timeStr} · {d.Kills}K · {d.AccuracyPct}% acc · {d.IntegrityPct}% hull{rankPart}{digestPart}{lagPart}";
        }

        private void CopyLastSimReceiptToClipboard()
        {
            var d = _arena?.LastShipSimDebrief;
            if (d == null) return;
            string receipt = FormatShipSimRunReceipt(d);
            if (string.IsNullOrEmpty(receipt)) return;
            GUIUtility.systemCopyBuffer = receipt;
            if (_arenaLobbyCopyReceiptLabel != null)
                _arenaLobbyCopyReceiptLabel.text = "COPIED!";
            OnSimReceiptCopied?.Invoke(receipt);
        }

        private void ShareLastSimReceiptToChat()
        {
            var d = _arena?.LastShipSimDebrief;
            if (d == null) return;
            string receipt = FormatShipSimRunReceipt(d);
            if (string.IsNullOrEmpty(receipt)) return;
            if (_arenaLobbyModal != null)
                _arenaLobbyModal.SetActive(false);
            OnPrefillChatRequested?.Invoke($"say {receipt}");
        }

        public void ClickCopySimReceiptForTests() => _arenaLobbyCopyReceiptBtn?.onClick.Invoke();
        public void ClickShareSimReceiptForTests() => _arenaLobbyShareReceiptBtn?.onClick.Invoke();
        public string CopySimReceiptButtonLabelForTests => _arenaLobbyCopyReceiptLabel != null ? _arenaLobbyCopyReceiptLabel.text : string.Empty;

        private void RefreshTournamentLeaderboardDisplay()
        {
            for (int i = 0; i < _tournamentFilterTabs.Count; i++)
            {
                var tab = _tournamentFilterTabs[i];
                if (tab.bg == null) continue;
                bool active = string.Equals(tab.id, _selectedTournamentFilter, StringComparison.OrdinalIgnoreCase);
                tab.bg.color = active
                    ? new Color(0.54f, 0.38f, 0.10f, 0.98f)
                    : new Color(0.12f, 0.18f, 0.28f, 0.92f);
            }
            string scopeLabel = FormatTournamentScopeLabel(_selectedTournamentScope);
            if (_tournamentScopeBtnLabel != null)
                _tournamentScopeBtnLabel.text = $"SCOPE: {scopeLabel}";
            if (_tournamentScopeBtn != null)
            {
                var sImg = _tournamentScopeBtn.GetComponent<Image>();
                if (sImg != null)
                {
                    sImg.color = _selectedTournamentScope == TournamentBoardScope.All
                        ? new Color(0.16f, 0.30f, 0.38f, 0.94f)
                        : new Color(0.18f, 0.48f, 0.42f, 0.98f);
                }
            }

            if (_arenaLobbyTournamentText == null) return;
            if (_arena == null || _arena.TournamentDrills == null || _arena.TournamentDrills.Count == 0)
            {
                _arenaLobbyTournamentText.text = "<color=#FFCC55><b>ASYNC TOURNAMENTS:</b></color> A drill is a deterministic solo run — verified ledger digests rank across all ships.";
                return;
            }

            string activeHull = _arena.ShipSimHullName ?? string.Empty;
            var sb = new System.Text.StringBuilder(512);
            if (string.IsNullOrEmpty(_selectedTournamentFilter))
            {
                string scopeTag = _selectedTournamentScope == TournamentBoardScope.All
                    ? "(click a drill tab above for ranked entries)"
                    : $"[{scopeLabel}{(_selectedTournamentScope == TournamentBoardScope.ThisHull && !string.IsNullOrEmpty(activeHull) ? ": " + MushProtocol.EscapeUnityRichText(activeHull) : string.Empty)}]";
                sb.Append($"<color=#FFCC55><b>CO-OP ASYNC TOURNAMENT LEADERS</b></color> <color=#88AABB>{scopeTag}</color>");
                for (int i = 0; i < _arena.TournamentDrills.Count; i++)
                {
                    var d = _arena.TournamentDrills[i];
                    var filtered = FilterTournamentRows(d.Leaderboard, _selectedTournamentScope, activeHull, d.MyBestRank, d.MyBestScore);
                    if (_selectedTournamentScope == TournamentBoardScope.MyBest && d.MyBestScore <= 0 && filtered.Count == 0)
                        continue;

                    string dSlug = MushProtocol.EscapeUnityRichText((d.Id ?? string.Empty).ToUpperInvariant());
                    string title = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(d.Title) ? dSlug : d.Title);
                    sb.Append("\n");
                    if (filtered.Count > 0)
                    {
                        var top = filtered[0];
                        string pName = MushProtocol.EscapeUnityRichText(top.PilotName ?? string.Empty);
                        string hull = MushProtocol.EscapeUnityRichText(top.HullName ?? string.Empty);
                        string timeStr = TacSimArenaReplayModel.FormatClockText(top.ElapsedMs);
                        string pace = FormatSimSplitPaceDelta(top.ElapsedMs, d.TargetSeconds);
                        string pacePart = !string.IsNullOrEmpty(pace) ? $" ({pace})" : string.Empty;
                        sb.Append($"<b>{dSlug}</b> ({title}): #{top.Rank} {pName} <color=#88CCEE>({hull})</color> · <color=#77FFAA>{top.Score} pts</color> · {timeStr}{pacePart}");
                    }
                    else
                    {
                        string emptyMsg = _selectedTournamentScope == TournamentBoardScope.All
                            ? "No verified runs yet — set the pace!"
                            : $"No runs matching {scopeLabel} yet";
                        sb.Append($"<b>{dSlug}</b> ({title}): <color=#88AABB>{emptyMsg}</color>");
                    }
                    if (d.MyBestScore > 0)
                    {
                        string myMedal = FormatMedalRichTag(ClassifyShipSimMedal(d.MyBestScore, d.MyBestMedal));
                        int leaderScore = d.Leaderboard != null && d.Leaderboard.Count > 0 ? d.Leaderboard[0].Score : 0;
                        string gap = FormatSimLeaderGap(d.MyBestScore, leaderScore);
                        string gapPart = !string.IsNullOrEmpty(gap) ? $" · {gap}" : string.Empty;
                        sb.Append($" <color=#FFE066>[Your PB #{d.MyBestRank}: {d.MyBestScore}]{gapPart}</color>{myMedal}");
                    }
                }
            }
            else
            {
                TacSimTournamentDrill chosen = null;
                for (int i = 0; i < _arena.TournamentDrills.Count; i++)
                {
                    if (string.Equals(_arena.TournamentDrills[i].Id, _selectedTournamentFilter, StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = _arena.TournamentDrills[i];
                        break;
                    }
                }
                if (chosen == null)
                {
                    sb.Append("<color=#FFCC55><b>DRILL LEADERBOARD:</b></color> No telemetry yet for selected drill.");
                }
                else
                {
                    string title = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(chosen.Title) ? chosen.Id : chosen.Title);
                    string parStr = chosen.TargetSeconds > 0 ? $" · PAR {TacSimArenaReplayModel.FormatClockText(chosen.TargetSeconds * 1000L)}" : string.Empty;
                    int leaderScore = chosen.Leaderboard != null && chosen.Leaderboard.Count > 0 ? chosen.Leaderboard[0].Score : 0;
                    string gap = FormatSimLeaderGap(chosen.MyBestScore, leaderScore);
                    string gapPart = !string.IsNullOrEmpty(gap) ? $" · {gap}" : string.Empty;
                    string pbStr = chosen.MyBestScore > 0 ? $" · <color=#FFE066>YOUR PB #{chosen.MyBestRank} ({chosen.MyBestScore} pts){gapPart}</color>" : string.Empty;
                    string scopeHead = _selectedTournamentScope == TournamentBoardScope.All ? string.Empty : $" <color=#66EEBB>[{scopeLabel}]</color>";
                    sb.Append($"<color=#FFCC55><b>{title.ToUpperInvariant()}</b></color>{scopeHead}{parStr}{pbStr}");
                    var filtered = FilterTournamentRows(chosen.Leaderboard, _selectedTournamentScope, activeHull, chosen.MyBestRank, chosen.MyBestScore);
                    if (filtered.Count == 0)
                    {
                        string emptyMsg = _selectedTournamentScope == TournamentBoardScope.All
                            ? "No verified runs recorded yet." + (_arena.IsShipSimBay ? " Launch this drill above to post the first cryptographic digest!" : string.Empty)
                            : $"No verified runs matching {scopeLabel} yet. Switch scope{(_arena.IsShipSimBay ? " or launch this drill above" : string.Empty)}!";
                        sb.Append($"\n<color=#88AABB>{emptyMsg}</color>");
                    }
                    else
                    {
                        int rows = Math.Min(filtered.Count, 4);
                        for (int r = 0; r < rows; r++)
                        {
                            var row = filtered[r];
                            string pName = MushProtocol.EscapeUnityRichText(row.PilotName ?? string.Empty);
                            string hull = MushProtocol.EscapeUnityRichText(row.HullName ?? string.Empty);
                            string digest = MushProtocol.EscapeUnityRichText(row.Digest ?? string.Empty);
                            string timeStr = TacSimArenaReplayModel.FormatClockText(row.ElapsedMs);
                            string pace = FormatSimSplitPaceDelta(row.ElapsedMs, chosen.TargetSeconds);
                            string pacePart = !string.IsNullOrEmpty(pace) ? $" ({pace})" : string.Empty;
                            string lagStr = row.RelayDelaySeconds > 0 ? $"+{row.RelayDelaySeconds}s lag" : "port LAN";
                            string rankCol = row.Rank == 1 ? "#FFE066" : (row.Rank == 2 ? "#D8E6F2" : "#B8D0E4");
                            string rowMedal = FormatMedalRichTag(row.Medal);
                            sb.Append($"\n<color={rankCol}><b>#{row.Rank}</b> {pName}</color> ({hull}) · <color=#77FFAA>{row.Score} pts</color>{rowMedal} · {timeStr}{pacePart} · {digest} · <color=#88AABB>{lagStr}</color>");
                        }
                    }
                }
            }
            _arenaLobbyTournamentText.text = sb.ToString();
        }

        public bool IsArenaLobbyModalOpen => _arenaLobbyModal != null && _arenaLobbyModal.activeSelf;
        public string LobbyTitleSnapshot => _arenaLobbyTitleText != null ? _arenaLobbyTitleText.text : string.Empty;
        public string LobbyRelaySnapshot => _arenaLobbyRelayText != null ? _arenaLobbyRelayText.text : string.Empty;
        public string LobbyTournamentSnapshot => _arenaLobbyTournamentText != null ? _arenaLobbyTournamentText.text : string.Empty;
        public bool IsShipSimDebriefVisible => _arenaLobbyDebriefBox != null && _arenaLobbyDebriefBox.activeSelf;
        public string ShipSimDebriefSnapshot => _arenaLobbyDebriefText != null ? _arenaLobbyDebriefText.text : string.Empty;
        public TacSim.Arena.OocArenaController BoundArena => _arena;
        public bool IsLobbyCareerBarVisible => _arenaLobbyCareerBar != null && _arenaLobbyCareerBar.activeSelf;
        public string LobbyCareerSnapshot => _arenaLobbyCareerText != null ? _arenaLobbyCareerText.text : string.Empty;
        public string LobbyRecommendedDrillLabel => _arenaLobbyRecommendedBtnLabel != null ? _arenaLobbyRecommendedBtnLabel.text : string.Empty;
        public void ClickRecommendedDrillForTests() => _arenaLobbyRecommendedBtn?.onClick.Invoke();
        public void ClickDebriefReflyForTests() => _arenaLobbyReflyBtn?.onClick.Invoke();
        public void ClickDebriefNextDrillForTests() => _arenaLobbyNextDrillBtn?.onClick.Invoke();
        public void LaunchTournamentDrillForTests(string drillSlug) => LaunchTournamentDrill(drillSlug);

        public string LobbyChassisSpecSnapshot => _arenaLobbyChassisSpecText != null ? _arenaLobbyChassisSpecText.text : string.Empty;
        public string LobbySummarySnapshot => _arenaLobbySummaryText != null ? _arenaLobbySummaryText.text : string.Empty;
        public string LobbyOwnMindLabelSnapshot => _lobbyOwnMindCycleLabel != null ? _lobbyOwnMindCycleLabel.text : string.Empty;
        public string LobbyAiMindLabelSnapshot => _lobbyAiMindCycleLabel != null ? _lobbyAiMindCycleLabel.text : string.Empty;
        public void ClickLobbyOwnMindCycleForTests() => _lobbyOwnMindCycleBtn?.onClick.Invoke();
        public bool IsLobbyStartInteractable => _arenaLobbyStartBtn != null && _arenaLobbyStartBtn.interactable;
        public string LobbyStartButtonLabelForTests => _arenaLobbyStartBtnLabel != null ? _arenaLobbyStartBtnLabel.text : string.Empty;
        public bool IsLobbyRangeInteractable => _arenaLobbyRangeButton != null && _arenaLobbyRangeButton.interactable;
        public bool IsLobbyDrillsInteractable => _arenaLobbyDrillButtons.Count > 0 && _arenaLobbyDrillButtons[0] != null && _arenaLobbyDrillButtons[0].gameObject.activeSelf && _arenaLobbyDrillButtons[0].interactable;
        public bool IsLobbyRecommendedDrillInteractable => _arenaLobbyRecommendedBtn != null && _arenaLobbyRecommendedBtn.gameObject.activeSelf && _arenaLobbyRecommendedBtn.interactable;
        public bool IsLobbyDebriefReflyInteractable => _arenaLobbyReflyBtn != null && _arenaLobbyReflyBtn.interactable;
        public bool IsLobbyDebriefNextDrillInteractable => _arenaLobbyNextDrillBtn != null && _arenaLobbyNextDrillBtn.gameObject.activeSelf && _arenaLobbyNextDrillBtn.interactable;
        public bool IsLobbyModeInteractable => _modeButtons.Count > 0 && _modeButtons[0] != null && _modeButtons[0].interactable;
        public bool IsLobbyQuickPresetInteractable => _lobbyQuickPresets.Count > 0 && _lobbyQuickPresets[0].btn != null && _lobbyQuickPresets[0].btn.interactable;
        public bool IsLobbyAiClassInteractable => _aiClassButtons.Count > 0 && _aiClassButtons[0] != null && _aiClassButtons[0].gameObject.activeSelf && _aiClassButtons[0].interactable;
        public string GetLobbyQuickPresetLabelForTests(int index) =>
            (index >= 0 && index < _lobbyQuickPresets.Count && _lobbyQuickPresets[index].label != null)
                ? (_lobbyQuickPresets[index].label.text ?? string.Empty)
                : string.Empty;
        public bool IsLobbyAiFillInteractableForTests(int index)
        {
            if (index < 0 || index >= _aiFillButtons.Count || _aiFillButtons[index] == null)
                return false;
            return _aiFillButtons[index].interactable;
        }
        public bool IsLobbyAiFillVisibleForTests(int index)
        {
            if (index < 0 || index >= _aiFillButtons.Count || _aiFillButtons[index] == null)
                return false;
            return _aiFillButtons[index].gameObject.activeSelf;
        }

        public void ApplyLobbyQuickPreset(int aiCount, string mode)
        {
            if (IsLobbyLaunchBlocked()) return;
            int maxCap = (_arena != null && _arena.IsShipSimBay) ? Mathf.Max(1, _arena.ShipSimMaxAi) : 6;
            int safeCount = Mathf.Clamp(aiCount, 1, maxCap);
            string safeMode = string.Equals(mode, "hold", StringComparison.OrdinalIgnoreCase) ? "hold" : "skirmish";
            if (_arena != null)
            {
                _arena.SelectedLobbyAiCount = safeCount;
                _arena.SelectedLobbyMode = safeMode;
            }
            RefreshLobbySelectionHighlights();
            // B-318: the mode goes first, because the server refuses an AI fill while the center is a range.
            OnCommandRequested?.Invoke($"sim mode {safeMode}");
            OnCommandRequested?.Invoke($"sim ai {safeCount}");
        }

        public static string ResolveChassisTacticalSpecs(string unitId)
        {
            string key = (unitId ?? "line_tank").Trim().ToLowerInvariant().Replace("tacsim.unit.", string.Empty);
            switch (key)
            {
                case "line_tank_laser":
                    return "<color=#66EEFF><b>LASER TANK</b></color> — Front 400 / Turret 350 · Weapons: <b>105mm Cannon + Mk1 Laser + Coax MG</b> · Visual Mk1 · Thermal-managed energy/ballistic hunter.";
                case "heavy_mk1":
                    return "<color=#FFAA55><b>HEAVY MK1</b></color> — Front 700 / Turret 550 · Weapons: <b>105mm Cannon + Long-Range Missiles + Coax MG</b> · Visual Mk1 · Heavy breakthrough juggernaut.";
                case "biped_mk1":
                    return "<color=#77FFAA><b>BIPED MK1</b></color> — Torso 450 / Legs 260 · Weapons: <b>Arm 105mm Cannon + Coax MG</b> · Visual Mk1 · Agile all-terrain combat walker.";
                case "biped_mk2":
                    return "<color=#FF88EE><b>BIPED MK2</b></color> — Torso 520 / Legs 300 · Weapons: <b>105mm Cannon + Mk1 Laser + Coax MG</b> · <b>Thermal Mk1</b> · Heavy thermal-optics assault mech.";
                case "scout_mk1":
                    return "<color=#FFEE66><b>SCOUT MK1</b></color> — Front 200 / Turret 150 · Weapons: <b>30mm Autocannon + Coax MG</b> · Visual Mk1 · High-speed flanker & recon car.";
                default:
                    return "<color=#66EEFF><b>LINE TANK</b></color> — Front 400 / Turret 350 · Weapons: <b>105mm Cannon + Coax MG</b> · Visual Mk1 · Balanced main battle tank.";
            }
        }

        // ---- The last matches of the simulator, over the console (doc 53 unit CL.52) ----

        private void BuildSimHistory()
        {
            _simHistoryPanel = CreatePanel(_arenaLobbyModal.transform, "SimHistoryPanel", Vector2.zero, Vector2.one, new Vector2(12f, 12f), new Vector2(-12f, -64f), new Color(0.04f, 0.07f, 0.12f, 1f));
            _simHistoryTitle = CreateTxt(_simHistoryPanel.transform, string.Empty, 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1.0f, 0.80f, 0.36f));
            SetRect(_simHistoryTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -38f), new Vector2(-232f, -6f));
            var again = CreateBtn(_simHistoryPanel.transform, "REFRESH", new Color(0.16f, 0.36f, 0.48f), AskSimHistoryAgain);
            SetRect(again.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-224f, -38f), new Vector2(-120f, -6f));
            var back = CreateBtn(_simHistoryPanel.transform, "BACK", new Color(0.24f, 0.36f, 0.48f), () => ShowSimHistory(false));
            SetRect(back.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-114f, -38f), new Vector2(-10f, -6f));

            var list = CreatePanel(_simHistoryPanel.transform, "SimHistoryList", Vector2.zero, Vector2.one, new Vector2(4f, 8f), new Vector2(-4f, -46f), Color.clear);
            _simHistoryRows = TacSimReadingPane.AddColumn(list, 4f, rowsHaveOwnHeight: true);
            _simHistoryLine = CreateTxt(_simHistoryRows, string.Empty, 12, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.64f, 0.78f, 0.88f));
            _simHistoryLine.horizontalOverflow = HorizontalWrapMode.Wrap;
            _simHistoryLine.rectTransform.sizeDelta = new Vector2(0f, 36f);
            _simHistoryPanel.SetActive(false);
        }

        private void ShowSimHistory(bool visible)
        {
            if (_simHistoryPanel == null) return;
            _simHistoryPanel.SetActive(visible);
            RefreshSimHistory();
        }

        /// <summary>Asks for the list while it is on the screen. It runs in every frame.</summary>
        public void FollowFeeds(PortFeedStore feeds)
        {
            _simHistoryFeed.Follow(IsLobbyModalOpen && _simHistoryPanel.activeSelf, feeds);
            _rigsFeed.Follow(_surface != null && _surface.IsExcursionActive, feeds);
        }

        /// <summary>For the Refresh button, and for a player who has walked. No hint tells of a new match.</summary>
        public void AskSimHistoryAgain() => _simHistoryFeed.Refresh();

        public void RefreshSimHistory()
        {
            if (_simHistoryPanel == null || !_simHistoryPanel.activeSelf) return;
            var view = _simHistoryFeed.View(TacSimSimHistory.Section);
            _simHistoryTitle.text = TacSimSimHistory.TitleOf(view.Data).ToUpperInvariant();
            var rows = TacSimSimHistory.RowsOf(view.Data);
            while (_simHistoryPool.Count < rows.Count) _simHistoryPool.Add(NewSimHistorySlot());
            for (int i = 0; i < _simHistoryPool.Count; i++)
            {
                var slot = _simHistoryPool[i];
                slot.Root.SetActive(i < rows.Count);
                if (i >= rows.Count) continue;
                string reason = rows[i].Replay.Reason;
                slot.Command = rows[i].ReplayCommand;
                slot.Label.text = reason == null ? rows[i].Line : $"{rows[i].Line}\n<color=#A8B8C8>{MushProtocol.EscapeUnityRichText(reason)}</color>";
                slot.Root.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, reason == null ? 28f : 42f);
                slot.Replay.gameObject.SetActive(rows[i].Replay.Offered);
                slot.Replay.interactable = rows[i].Replay.Interactable;
            }
            string line = TacSimSimHistory.ListLine(view);
            _simHistoryLine.text = line ?? string.Empty;
            _simHistoryLine.gameObject.SetActive(line != null);
        }

        private SimHistorySlot NewSimHistorySlot()
        {
            var slot = new SimHistorySlot();
            slot.Root = CreatePanel(_simHistoryRows, "SimHistoryRow_" + _simHistoryPool.Count, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f));
            slot.Label = CreateTxt(slot.Root.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            slot.Label.supportRichText = true;
            SetRect(slot.Label.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-104f, -2f));
            slot.Replay = CreateBtn(slot.Root.transform, "REPLAY", new Color(0.24f, 0.34f, 0.48f), () =>
            {
                _arenaLobbyModal.SetActive(false);
                OnCommandRequested?.Invoke(slot.Command);
            });
            SetRect(slot.Replay.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 3f), new Vector2(-4f, -3f));
            return slot;
        }

        public void ShowArenaLobbyModal(bool visible)
        {
            if (_arenaLobbyModal == null) return;
            _arenaLobbyModal.SetActive(visible);
            ShowSimHistory(false);
            if (visible) RefreshLobbySelectionHighlights();
        }

        public void RefreshLobbySelectionHighlights()
        {
            if (_arena == null) return;
            bool shipBay = _arena.IsShipSimBay;
            if (_arenaLobbyTitleText != null)
            {
                if (shipBay)
                {
                    string rig = !string.IsNullOrWhiteSpace(_arena.ShipSimRigName) ? _arena.ShipSimRigName.ToUpperInvariant() : "ONBOARD ENGINEERING SIMULATOR";
                    string hull = !string.IsNullOrWhiteSpace(_arena.ShipSimHullName) ? $" — {_arena.ShipSimHullName.ToUpperInvariant()}" : string.Empty;
                    _arenaLobbyTitleText.text = $"{rig}{hull}";
                    _arenaLobbyTitleText.color = new Color(0.45f, 0.90f, 1.0f);
                }
                else
                {
                    _arenaLobbyTitleText.text = "OOC SIMULATOR SELECTOR CONSOLE — RED vs BLUE";
                    _arenaLobbyTitleText.color = new Color(1f, 0.58f, 0.48f);
                }
            }
            if (_arenaLobbyRelayText != null)
            {
                if (shipBay)
                {
                    string relay = !string.IsNullOrWhiteSpace(_arena.ShipSimRelaySummary)
                        ? _arena.ShipSimRelaySummary
                        : (_arena.ShipSimRelayDelaySeconds > 0
                            ? $"Under way — ~{_arena.ShipSimRelayDelaySeconds} IC s one-way light delay; pods run hull-isolated, tournament digests sync async."
                            : "Docked — local hull LAN (0 IC s relay to port).");
                    _arenaLobbyRelayText.text = $"<color=#77EECC>HULL-ISOLATED BAY ({_arena.ShipSimMaxPods} PODS · MAX {_arena.ShipSimMaxAi}v{_arena.ShipSimMaxAi} AI):</color> {MushProtocol.EscapeUnityRichText(relay)}";
                }
                else
                {
                    _arenaLobbyRelayText.text = "OOC Simulator Center terminal — full 6v6 arenas & tournament board. Drills launch from the simulator bay in your ship's Engineering.";
                }
            }
            bool IsLobbyState(string word) => string.Equals(_arena.LiveLobbyMatchState, word, StringComparison.OrdinalIgnoreCase);
            bool matchRunning = IsLobbyState("running");
            bool shipSimWrecked = IsLobbyShipHullWrecked();
            bool launchBlocked = matchRunning || shipSimWrecked;
            if (_arenaLobbyStartBtn != null)
                _arenaLobbyStartBtn.interactable = !launchBlocked;
            if (_arenaLobbyStartBtnLabel != null)
                _arenaLobbyStartBtnLabel.text = shipSimWrecked
                    ? "HULL WRECKED"
                    : (matchRunning
                        ? "MATCH RUNNING"
                        : (shipBay ? "JACK IN & LAUNCH (SIM START)" : "OPEN PODS (SIM START)"));
            if (_arenaLobbyRangeBtn != null) _arenaLobbyRangeBtn.SetActive(shipBay);
            if (_arenaLobbyRangeButton != null) _arenaLobbyRangeButton.interactable = !launchBlocked;
            for (int di = 0; di < _arenaLobbyDrillButtons.Count; di++)
            {
                if (_arenaLobbyDrillButtons[di] == null) continue;
                // B-471: the server flies a drill only in a ship's own simulator bay.
                _arenaLobbyDrillButtons[di].gameObject.SetActive(shipBay);
                _arenaLobbyDrillButtons[di].interactable = !launchBlocked;
            }
            for (int mi = 0; mi < _modeButtons.Count; mi++)
            {
                if (_modeButtons[mi] != null)
                    _modeButtons[mi].interactable = !launchBlocked;
            }
            for (int ci = 0; ci < _aiClassButtons.Count; ci++)
            {
                if (_aiClassButtons[ci] == null) continue;
                // The bay of a ship runs Standard Doctrine alone: the server refuses a class there, and sets no mind.
                _aiClassButtons[ci].gameObject.SetActive(!shipBay);
                _aiClassButtons[ci].interactable = !launchBlocked;
            }
            if (_lobbyAiMindCycleBtn != null) _lobbyAiMindCycleBtn.gameObject.SetActive(!shipBay);
            if (_lobbyOwnMindCycleBtn != null) _lobbyOwnMindCycleBtn.gameObject.SetActive(!shipBay);
            // A bay has a slot to give up from the first claim on, and a match to end only while one runs.
            bool claimed = matchRunning || IsLobbyState("selection") || IsLobbyState("boarding") || IsLobbyState("stopping");
            if (_lobbyLeaveBtn != null) _lobbyLeaveBtn.gameObject.SetActive(!shipBay || claimed);
            if (_lobbyConcedeBtn != null) _lobbyConcedeBtn.gameObject.SetActive(!shipBay || matchRunning);
            if (_lobbyAbortBtn != null) _lobbyAbortBtn.gameObject.SetActive(!shipBay || matchRunning);
            if (_arenaLobbyWalkRedBtn != null) _arenaLobbyWalkRedBtn.SetActive(!shipBay);
            if (_arenaLobbyWalkBlueBtn != null) _arenaLobbyWalkBlueBtn.SetActive(!shipBay);
            if (_arenaLobbyBoardBtn != null) _arenaLobbyBoardBtn.SetActive(!shipBay);
            if (_arenaLobbyReturnIcBtn != null) _arenaLobbyReturnIcBtn.SetActive(!shipBay);

            RefreshShipSimCareerBar();
            RefreshShipSimDebriefCard(shipBay);
            RefreshTournamentLeaderboardDisplay();

            int teamIdx = _arena.SelectedLobbyTeam.StartsWith("b", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            if (_teamBtnImages.Count >= 2)
            {
                _teamBtnImages[0].color = teamIdx == 0 ? new Color(0.92f, 0.24f, 0.22f) : new Color(0.32f, 0.14f, 0.15f);
                _teamBtnImages[1].color = teamIdx == 1 ? new Color(0.22f, 0.56f, 0.96f) : new Color(0.14f, 0.22f, 0.36f);
            }

            string[] uIds = { "line_tank", "line_tank_laser", "heavy_mk1", "biped_mk1", "biped_mk2", "scout_mk1" };
            int uIdx = Mathf.Max(0, Array.IndexOf(uIds, _arena.SelectedLobbyUnit));
            HighlightPillGroup(_unitBtnImages, uIdx, new Color(0.22f, 0.64f, 0.86f));

            if (_arenaLobbyChassisSpecText != null)
                _arenaLobbyChassisSpecText.text = ResolveChassisTacticalSpecs(_arena.SelectedLobbyUnit);

            int maxCap = shipBay ? Mathf.Max(1, _arena.ShipSimMaxAi) : 6;
            int[] aiCounts = { 1, 2, 4, 6, 3 };
            int aiIdx = Array.IndexOf(aiCounts, Mathf.Min(_arena.SelectedLobbyAiCount, maxCap));
            HighlightPillGroup(_aiFillBtnImages, aiIdx, new Color(0.22f, 0.64f, 0.86f));
            for (int i = 0; i < _aiFillButtons.Count && i < aiCounts.Length; i++)
            {
                bool isThreePill = aiCounts[i] == 3;
                bool showPill = shipBay ? aiCounts[i] <= maxCap : !isThreePill;
                if (_aiFillButtons[i] != null && _aiFillButtons[i].gameObject.activeSelf != showPill)
                    _aiFillButtons[i].gameObject.SetActive(showPill);
                bool allowed = showPill && aiCounts[i] <= maxCap && !launchBlocked;
                if (_aiFillButtons[i] != null) _aiFillButtons[i].interactable = allowed;
                if (!allowed && i < _aiFillBtnImages.Count && _aiFillBtnImages[i] != null)
                    _aiFillBtnImages[i].color = new Color(0.10f, 0.14f, 0.19f, 0.55f);
            }
            for (int q = 0; q < _lobbyQuickPresets.Count; q++)
            {
                var qp = _lobbyQuickPresets[q];
                if (qp.btn != null) qp.btn.interactable = !launchBlocked;
                if (qp.label == null) continue;
                int eff = Math.Min(qp.rawCount, maxCap);
                qp.label.text = eff < qp.rawCount
                    ? $"{eff}v{eff} {(string.Equals(qp.mode, "hold", StringComparison.OrdinalIgnoreCase) ? "HOLD" : "SKIRMISH")}"
                    : qp.defaultLabel;
            }

            int mdIdx = _arena.SelectedLobbyMode == "hold" ? 1 : 0;
            HighlightPillGroup(_modeBtnImages, mdIdx, new Color(0.22f, 0.64f, 0.86f));

            if (_arenaLobbySummaryText != null)
            {
                string tColor = teamIdx == 0 ? "#FF6655" : "#55AAFF";
                string mState = string.IsNullOrEmpty(_arena.LiveLobbyMatchState) ? "IDLE" : _arena.LiveLobbyMatchState.ToUpperInvariant();
                int sideN = Mathf.Clamp(_arena.SelectedLobbyAiCount, 1, maxCap);
                string nextStep = string.Equals(mState, "BOARDING", StringComparison.OrdinalIgnoreCase)
                    ? "<color=#66FFAA>WALK TO BAY & BOARD POD</color>"
                    : (string.Equals(mState, "RUNNING", StringComparison.OrdinalIgnoreCase)
                        ? "<color=#FFCC55>MATCH IN PROGRESS</color>"
                        : (shipBay
                            ? "<color=#88EEFF>CLICK A DRILL OR JACK IN (SIM START)</color>"
                            : "<color=#88EEFF>CLICK OPEN PODS (SIM START)</color>"));
                string prefix = shipBay ? "BAY" : "CENTER";
                _arenaLobbySummaryText.text =
                    $"{prefix}: <b>{MushProtocol.EscapeUnityRichText(mState)}</b>   |   CHECKLIST: " +
                    $"<color={tColor}><b>{MushProtocol.EscapeUnityRichText(_arena.SelectedLobbyTeam.ToUpperInvariant())}</b></color> · " +
                    $"<b>{MushProtocol.EscapeUnityRichText(_arena.SelectedLobbyUnit.ToUpperInvariant())}</b> · " +
                    $"<b>{sideN}v{sideN} {MushProtocol.EscapeUnityRichText(_arena.SelectedLobbyMode.ToUpperInvariant())}</b>  ->  {nextStep}";
            }

            if (_arenaLobbyLiveRosterText != null)
            {
                _arenaLobbyLiveRosterText.text = !string.IsNullOrEmpty(_arena.LiveLobbySlotSummary)
                    ? _arena.LiveLobbySlotSummary
                    : (shipBay
                        ? "Engineering pods clear — train solo against AI, run an Async Tournament drill, or invite shipmates standing in Engineering."
                        : DefaultLobbyRosterHint);
            }
        }
    }
}
