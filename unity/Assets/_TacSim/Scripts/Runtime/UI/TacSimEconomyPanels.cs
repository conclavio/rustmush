using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public enum TradeTerminalTab
    {
        Exchange = 0,
        History = 1,
        Jobs = 2,
        Industry = 3,
        Sailing = 4,
        // `tools/tacsim-shot` reads the number, so a new one comes last. The order on the screen is that of the terminal.
        Money = 5
    }

    /// <summary>
    /// Doc 48 (`EX.1`–`EX.8`, `PL.1`–`PL.9`) diegetic uGUI sub-panels inside the Port Terminal:
    /// 1. 24-Week Price History Sparklines, Public Depth, Debts, Listings &amp; Orders (`port.finance`)
    /// 2. Open Jobs, Haulage, Escort, Survey, Retrieval &amp; Crew Terms (`port.jobs`, `port.fleet`, `port.operations`)
    /// The works, the yard and the bay have a desk of their own (<see cref="TacSimWorksTab"/>).
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {

        private static readonly (string code, string label)[] HistoryAndHaulGoods =
        {
            ("volatiles", "Volatiles"),
            ("metals", "Metals"),
            ("structural_alloys", "Alloys"),
            ("industrial_parts", "Parts"),
            ("carbon_feedstock", "Carbon"),
            ("instrument_boards", "Boards"),
            ("propellant", "Fuel"),
            ("provisions", "Stores"),
            // Wave NY: Raw ores & munitions (`crates/tacsim/content/market/goods.json`)
            ("metal_ore", "Metal Ore"),
            ("ice_ore", "Ice Ore"),
            ("carbon_ore", "Carbon Ore"),
            ("strategic_ore", "Strat Ore"),
            ("ammo_ap_30", "30mm AP"),
            ("ammo_he_105", "105mm HE"),
            ("ammo_ball_762", "7.62mm"),
            ("ammo_missile", "AT Msl"),
            ("pd_box", "PD Box"),
            ("spinal_round", "Spinal"),
            ("torpedo", "Torpedo"),
            ("decoy_canister", "Decoy")
        };

        // Review B-158 / B-175: Only strip actual Unity rich-text tags — never delete server command placeholders like `<hull>` or `<qty>`.
        private static readonly Regex RxTagStrip = new Regex(@"</?(?:color(?:=[^>]*)?|b|i|size(?:=[^>]*)?|material(?:=[^>]*)?|quad(?:\s+[^>]*)?)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxHullDbref = new Regex(@"^#[1-9]\d*$", RegexOptions.Compiled);

        private readonly Font _font;
        private readonly Action<string> _emitCommand;
        /// <summary>Puts words in the input line for the player to finish, and sends nothing.</summary>
        public Action<string> FillInputLine { get; set; }
        private readonly Func<string> _resolveSelectedPort;
        private readonly Func<string> _resolveActiveHullRef;
        private readonly Func<string> _resolveEscortHullRef;
        private readonly Func<TacSimTradeAndShipState> _resolveTradeState;
        public GameObject JobsTabBody { get; private set; }
        public string SelectedHaulGood { get; private set; } = "volatiles";

        private int _selectedHaulGoodIndex;

        /// <summary>The run of a button that sends several commands. The server takes one act of a player at a time.</summary>
        public TacSimBatchCommandQueue BatchQueue { get; } = new TacSimBatchCommandQueue();

        // Review B-84: Shipped commercial market venues (`crates/tacsim/content/lane/ceres_phobos.json`).
        private static readonly (string code, string label)[] DepthVenues =
        {
            ("", "Here"),
            ("ceres", "Ceres"),
            ("stickney", "Stickney"),
            ("luna", "Aitken (Luna)"),
            ("deimos", "Voltaire (Deimos)"),
            ("isidis", "Isidis"),
            ("titan", "Ligeia (Titan)")
        };
        private int _selectedJobsVenueIndex;
        private string _selectedJobsFilterKind = string.Empty;
        private Button _jobsVenueBtn;
        private Text _jobsVenueBtnLbl;
        private Button _jobsCrewFilterBtn;
        public string SelectedJobsVenue => DepthVenues[_selectedJobsVenueIndex].code;

        private Transform _jobCardsRoot;
        private GameObject _jobCardsPanel;
        private Button _jobsTakeableFilterBtn;
        private Image _jobsTakeableFilterBtnImg;
        private Text _jobsTakeableFilterBtnLbl;
        private bool _jobsTakeableOnly;
        private GameObject _haulReadinessStrip;
        private Image _haulReadinessStripBg;
        private Text _haulReadinessLabel;
        private Button _haulReadinessFixBtn;
        private Text _haulReadinessFixBtnLbl;
        private Button _postHaulBtn;
        private string _haulReadinessQuickFixCmd = string.Empty;
        private TacSimTradeAndShipState.HaulPostReadiness _latestHaulReadiness;
        private bool _hasLatestHaulReadiness;
        private Text _jobsOutputText;
        private RectTransform _jobsViewportRect;
        private GameObject _jobsQuestBanner;
        private Image _jobsQuestBannerBg;
        private Text _jobsQuestLabel;
        private Text _jobsQuestBtnLabel;
        private string _jobsQuestFilterKind = string.Empty;
        private string _jobsQuestReadyCommand = string.Empty;
        private bool _jobsQuestIsWayfinder;
        private bool _jobsQuestClosesTradeModal;
        private string _salvageContestGround = "recovery";
        private InputField _salvageTargetInput;
        private InputField _salvageWhoOrPortInput;
        private InputField _salvageFeeInput;
        /// <summary>The button of the quest over the jobs leads to the next room of the tracked quest.</summary>
        public event Action OnQuestWayfinderRequested;
        public event Action OnQuestTurnInDispatched;
        /// <summary>The pilot's condition has its desk in the character sheet.</summary>
        public event Action OnConditionRequested;
        /// <summary>The player changed what is on the board. Its rows have no number, so no hint tells of it.</summary>
        public event Action OnBoardRefreshRequested;

        private Text _haulGoodBtnLabel;
        private InputField _jobIdInput;
        private InputField _haulQtyInput;
        private InputField _haulFeeInput;
        private InputField _haulDeclaredValueInput;
        private InputField _haulAsOrgInput;
        private InputField _haulIntoOrgInput;
        private int _escortModeIndex;
        private int _escortFieldSiteIndex;
        private Text _escortModeBtnLabel;
        private Text _escortFieldBtnLabel;
        private static readonly string[] EscortPostModes = { "passage", "haul", "field" };
        public string SelectedEscortMode => EscortPostModes[Mathf.Clamp(_escortModeIndex, 0, EscortPostModes.Length - 1)];
        public string SelectedEscortFieldSite => TacSimEconomyParsers.EscortFieldSites[Mathf.Clamp(_escortFieldSiteIndex, 0, TacSimEconomyParsers.EscortFieldSites.Length - 1)];
        public void SetHaulOptionsForTests(int declaredValueCredits, string asOrg = "", string intoOrg = "")
        {
            if (_haulDeclaredValueInput != null)
                _haulDeclaredValueInput.text = declaredValueCredits > 0 ? declaredValueCredits.ToString(System.Globalization.CultureInfo.InvariantCulture) : string.Empty;
            if (_haulAsOrgInput != null)
                _haulAsOrgInput.text = asOrg ?? string.Empty;
            if (_haulIntoOrgInput != null)
                _haulIntoOrgInput.text = intoOrg ?? string.Empty;
        }
        public void SetEscortModeForTests(string mode, string fieldSite = "", string haulJobId = "", string asOrg = "")
        {
            string m = (mode ?? "passage").Trim().ToLowerInvariant();
            int idx = Array.IndexOf(EscortPostModes, m);
            _escortModeIndex = idx >= 0 ? idx : 0;
            if (!string.IsNullOrWhiteSpace(fieldSite))
            {
                int fIdx = Array.IndexOf(TacSimEconomyParsers.EscortFieldSites, fieldSite.Trim().ToLowerInvariant());
                if (fIdx >= 0) _escortFieldSiteIndex = fIdx;
            }
            if (!string.IsNullOrWhiteSpace(haulJobId) && _jobIdInput != null)
                _jobIdInput.text = haulJobId.Trim();
            if (asOrg != null && _haulAsOrgInput != null)
                _haulAsOrgInput.text = asOrg.Trim();
            RefreshEscortModeLabels();
        }
        private void RefreshEscortModeLabels()
        {
            if (_escortModeBtnLabel != null)
            {
                string m = SelectedEscortMode;
                _escortModeBtnLabel.text = m == "haul" ? "Escort: Haul" : (m == "field" ? "Escort: Field" : "Escort: Port");
            }
            if (_escortFieldBtnLabel != null)
                _escortFieldBtnLabel.text = $"Site: {SelectedEscortFieldSite}";
        }
        private int ResolveHaulDeclaredValueCredits()
        {
            if (_haulDeclaredValueInput != null && int.TryParse((_haulDeclaredValueInput.text ?? string.Empty).Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int v) && v > 0)
                return v;
            return 0;
        }
        public bool TriggerPostHaulWaveODForTests(bool commit) => Emit(HaulPostCommand(commit));

        private string HaulPostCommand(bool commit)
        {
            string asOrg = _haulAsOrgInput != null ? _haulAsOrgInput.text.Trim() : string.Empty;
            if (HaulWordProblem().Length > 0)
                return string.Empty;
            if (string.IsNullOrEmpty(asOrg) && _hasLatestHaulReadiness && !_latestHaulReadiness.IsReady)
                return string.Empty;
            string dest = _resolveSelectedPort?.Invoke() ?? string.Empty;
            int qty = ResolveHaulQuantity();
            int fee = ResolveHaulOrEscortFee(250);
            int declared = ResolveHaulDeclaredValueCredits();
            string intoOrg = _haulIntoOrgInput != null ? _haulIntoOrgInput.text.Trim() : string.Empty;
            return TacSimEconomyParsers.FormatHaulPostCommand(qty, SelectedHaulGood, dest, fee, commit, declared, asOrg, intoOrg);
        }
        public bool TriggerPostEscortWaveODForTests(bool commit) => Emit(EscortPostCommand(commit));

        private string EscortPostCommand(bool commit)
        {
            string mode = SelectedEscortMode;
            string hull = ResolveEscortHullDbref();
            // The form of the escort has no place to pick a port, so it keeps this one until it is built anew.
            string dest = _resolveSelectedPort?.Invoke() is { Length: > 0 } picked ? picked : "stickney";
            int fee = ResolveHaulOrEscortFee(300);
            string haulJob = _jobIdInput != null ? _jobIdInput.text.Trim() : string.Empty;
            string asOrg = _haulAsOrgInput != null ? _haulAsOrgInput.text.Trim() : string.Empty;
            return TacSimEconomyParsers.FormatEscortPostByModeCommand(mode, hull, dest, SelectedEscortFieldSite, haulJob, fee, commit, asOrg);
        }

        private bool Emit(string cmd)
        {
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }
        public string CycleJobsVenueForTests()
        {
            _selectedJobsVenueIndex = (_selectedJobsVenueIndex + 1) % DepthVenues.Length;
            if (_jobsVenueBtnLbl != null)
                _jobsVenueBtnLbl.text = $"Board: {DepthVenues[_selectedJobsVenueIndex].label}";
            AskBoard();
            return SelectedJobsVenue;
        }
        public bool SetJobsVenueForTests(string venueCode, string kind = null)
        {
            if (kind != null) _selectedJobsFilterKind = kind.Trim().ToLowerInvariant();
            string want = (venueCode ?? string.Empty).Trim().ToLowerInvariant();
            for (int i = 0; i < DepthVenues.Length; i++)
            {
                if (string.Equals(DepthVenues[i].code, want, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedJobsVenueIndex = i;
                    if (_jobsVenueBtnLbl != null)
                        _jobsVenueBtnLbl.text = $"Board: {DepthVenues[i].label}";
                    AskBoard();
                    return true;
                }
            }
            return false;
        }
        public bool TriggerJobsCrewFilterForTests()
        {
            if (_jobsCrewFilterBtn == null) return false;
            _jobsCrewFilterBtn.onClick.Invoke();
            return true;
        }

        /// <summary>True, and the player is told so, while a run of commands is on its way and nothing else can go out.</summary>
        private bool WaitsForRun()
        {
            if (!BatchQueue.IsInFlight && _resolveTradeState?.Invoke()?.IsRunOut != true) return false;
            ShowConfirmText("Not sent: the commands before this one are still on their way. Try again in a moment.");
            return true;
        }

        /// <summary>
        /// Sends the commands of one press. Each waits until the one before it is done.
        /// </summary>
        private void SendInTurn(string batch)
        {
            if (WaitsForRun()) return;
            var commands = batch.Split('\n');
            if (commands.Length == 1)
            {
                _emitCommand?.Invoke(commands[0]);
                return;
            }
            // The board was asked for with the first command, and the others changed it after that.
            BatchQueue.Enqueue(commands, cmd => _emitCommand?.Invoke(cmd), _ => OnBoardRefreshRequested?.Invoke());
        }

        /// <summary>Writes to the output box of the tab the player looks at.</summary>
        private void ShowConfirmText(string text)
        {
            Text output = IsShown(HistoryTabBody) ? _historyOutputText : _jobsOutputText;
            if (output != null)
                output.text = $"<color=#FFCC66>{MushProtocol.EscapeUnityRichText(text)}</color>";
        }
        public bool IsHaulReadinessStripVisible => _haulReadinessStrip != null && _haulReadinessStrip.activeSelf;
        public string HaulReadinessSummarySnapshot => _haulReadinessLabel != null ? _haulReadinessLabel.text : string.Empty;
        public string HaulReadinessBlockerKindSnapshot => _hasLatestHaulReadiness ? _latestHaulReadiness.BlockerKind : string.Empty;
        public string HaulReadinessQuickFixCommandSnapshot => _haulReadinessQuickFixCmd;
        public string HaulReadinessQuickFixLabelSnapshot => _haulReadinessFixBtnLbl != null ? _haulReadinessFixBtnLbl.text : string.Empty;
        public bool IsPostHaulButtonInteractable => _postHaulBtn == null || _postHaulBtn.interactable;
        public bool TriggerHaulReadinessQuickFixForTests()
        {
            if (string.IsNullOrEmpty(_haulReadinessQuickFixCmd)) return false;
            _emitCommand?.Invoke(_haulReadinessQuickFixCmd);
            return true;
        }
        public void SetHaulDraftInputsForTests(int qty, int feeCr)
        {
            if (_haulQtyInput != null && qty > 0)
                _haulQtyInput.text = qty.ToString(CultureInfo.InvariantCulture);
            if (_haulFeeInput != null && feeCr > 0)
                _haulFeeInput.text = feeCr.ToString(CultureInfo.InvariantCulture);
            RefreshJobsHaulReadiness();
        }

        public bool IsJobsTakeableOnly => _jobsTakeableOnly;
        public void SetJobsTakeableOnlyForTests(bool takeableOnly)
        {
            _jobsTakeableOnly = takeableOnly;
            RefreshJobsTakeableFilterVisuals();
            DrawJobs();
        }
        private void RefreshJobsTakeableFilterVisuals()
        {
            if (_jobsTakeableFilterBtnImg != null)
                _jobsTakeableFilterBtnImg.color = _jobsTakeableOnly ? new Color(0.14f, 0.56f, 0.40f) : new Color(0.18f, 0.30f, 0.40f);
            if (_jobsTakeableFilterBtnLbl != null) _jobsTakeableFilterBtnLbl.text = _jobsTakeableOnly ? "Takeable: ON" : "Takeable Only";
        }

        private static string WordProblem(InputField box, string label, string whatToType) =>
            box == null ? string.Empty : TacSimEconomyParsers.OptionWordProblem(label, box.text, whatToType);

        private static string FirstProblem(params string[] problems) =>
            Array.Find(problems, p => !string.IsNullOrEmpty(p)) ?? string.Empty;

        private string HaulWordProblem() => FirstProblem(
            WordProblem(_haulAsOrgInput, "As org", TacSimEconomyParsers.OrgWordHint),
            WordProblem(_haulIntoOrgInput, "Into org", TacSimEconomyParsers.OrgWordHint),
            string.IsNullOrWhiteSpace(_haulIntoOrgInput?.text) || !string.IsNullOrWhiteSpace(_haulAsOrgInput?.text)
                ? string.Empty
                : "Into org needs As org: only an organization's haul goes to an organization.",
            string.IsNullOrEmpty(_resolveSelectedPort?.Invoke()) ? "Pick the port where it goes under Sailing plan." : string.Empty);
        public bool IsJobsQuestBannerVisible => _jobsQuestBanner != null && _jobsQuestBanner.activeSelf;
        public string JobsQuestBannerTextForTests => _jobsQuestLabel != null ? _jobsQuestLabel.text : string.Empty;
        public string JobsQuestButtonLabelForTests => _jobsQuestBtnLabel != null ? _jobsQuestBtnLabel.text : string.Empty;
        public Color JobsQuestBannerColorSnapshot => _jobsQuestBannerBg != null ? _jobsQuestBannerBg.color : Color.clear;

        public bool TriggerJobsQuestFilterForTests()
        {
            if (!IsJobsQuestBannerVisible) return false;
            if (_jobsQuestIsWayfinder)
            {
                OnQuestWayfinderRequested?.Invoke();
                return true;
            }
            if (!string.IsNullOrEmpty(_jobsQuestReadyCommand))
            {
                _emitCommand?.Invoke(_jobsQuestReadyCommand);
                if (_jobsQuestClosesTradeModal)
                    OnQuestTurnInDispatched?.Invoke();
                return true;
            }
            if (string.IsNullOrEmpty(_jobsQuestFilterKind)) return false;
            ShowJobsOf(_jobsQuestFilterKind);
            return true;
        }

        public bool TriggerSalvageContestForTests(string hullRef, string ground = "", bool confirm = true)
        {
            string cmd = TacSimEconomyParsers.FormatSalvageContestCommand(hullRef, ground, confirm);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }

        public bool TriggerSalvageRetrieveForTests(string hullRef, string destPort = "", int? feeCredits = null, bool confirm = true)
        {
            string cmd = TacSimEconomyParsers.FormatSalvageRetrieveCommand(hullRef, destPort, feeCredits, confirm);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }

        public bool TriggerSalvageAuthorizeForTests(string targetRef, string who, long? untilSec = null, bool confirm = true)
        {
            string cmd = TacSimEconomyParsers.FormatSalvageAuthorizeCommand(targetRef, who, untilSec, confirm);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }

        public bool TriggerSalvageConsentForTests(string siteBlock, string refuseWho = "", bool confirm = true)
        {
            string cmd = string.IsNullOrWhiteSpace(refuseWho)
                ? TacSimEconomyParsers.FormatSalvageAskConsentCommand(siteBlock, confirm)
                : TacSimEconomyParsers.FormatSalvageRefuseConsentCommand(siteBlock, refuseWho, confirm);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }

        public bool TriggerSalvageReportForTests(string hullRef, string recipient, bool confirm = true)
        {
            string cmd = TacSimEconomyParsers.FormatSalvageReportCommand(hullRef, recipient, confirm);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }

        public void ApplyQuestGuidance(
            string tradeCommoditySlug,
            string tradeQuestTitle,
            string questDestPortLabel = null,
            bool hasSurfaceMiningQuest = false,
            string questStepTag = null,
            string readyTurnInSummary = null,
            string readyTurnInCommand = null,
            bool readyTurnInWayfinder = false,
            bool guidedTourMastered = false,
            string recoverRigSummary = null,
            string readyTurnInStepTag = null)
        {
            string stepSuffix = string.IsNullOrWhiteSpace(questStepTag) ? string.Empty : $" {questStepTag.Trim()}";
            string readyStepSuffix = readyTurnInStepTag != null
                ? (string.IsNullOrWhiteSpace(readyTurnInStepTag) ? string.Empty : $" {readyTurnInStepTag.Trim()}")
                : stepSuffix;

            GuideHistory(tradeCommoditySlug, tradeQuestTitle, stepSuffix);

            bool jobsRecoverRig = !string.IsNullOrWhiteSpace(recoverRigSummary);
            bool jobsCanFinishHere = !jobsRecoverRig &&
                                     !string.IsNullOrWhiteSpace(readyTurnInSummary) &&
                                     !string.IsNullOrWhiteSpace(readyTurnInCommand);
            bool jobsHasFilter = !jobsRecoverRig && !jobsCanFinishHere && (hasSurfaceMiningQuest || !string.IsNullOrWhiteSpace(questDestPortLabel));
            bool jobsRemoteReady = !jobsRecoverRig && !jobsCanFinishHere && !jobsHasFilter && !string.IsNullOrWhiteSpace(readyTurnInSummary);
            bool jobsMastery = !jobsRecoverRig && !jobsCanFinishHere && !jobsHasFilter && !jobsRemoteReady && guidedTourMastered;
            bool showJobs = jobsRecoverRig || jobsCanFinishHere || jobsHasFilter || jobsRemoteReady || jobsMastery;

            _jobsQuestFilterKind = string.Empty;
            _jobsQuestReadyCommand = string.Empty;
            _jobsQuestIsWayfinder = false;
            _jobsQuestClosesTradeModal = false;
            if (_jobsQuestBanner != null)
            {
                _jobsQuestBanner.SetActive(showJobs);
                if (jobsRecoverRig)
                {
                    _jobsQuestReadyCommand = TacSimRecoverRig.Command;
                    _jobsQuestClosesTradeModal = true;
                    if (_jobsQuestLabel != null)
                        _jobsQuestLabel.text = $"{recoverRigSummary.Trim()}{stepSuffix}";
                    if (_jobsQuestBtnLabel != null)
                        _jobsQuestBtnLabel.text = "RECOVER RIG";
                    if (_jobsQuestBannerBg != null)
                        _jobsQuestBannerBg.color = new Color(0.34f, 0.10f, 0.10f, 0.96f);
                }
                else if (jobsCanFinishHere)
                {
                    _jobsQuestReadyCommand = readyTurnInCommand.Trim();
                    _jobsQuestClosesTradeModal = true;
                    if (_jobsQuestLabel != null)
                        _jobsQuestLabel.text = $"{readyTurnInSummary.Trim()}{readyStepSuffix}";
                    if (_jobsQuestBtnLabel != null)
                        _jobsQuestBtnLabel.text = "TURN IN (?)";
                    if (_jobsQuestBannerBg != null)
                        _jobsQuestBannerBg.color = new Color(0.08f, 0.34f, 0.22f, 0.94f);
                }
                else if (jobsHasFilter)
                {
                    _jobsQuestFilterKind = hasSurfaceMiningQuest ? "survey" : "haul";
                    if (_jobsQuestLabel != null)
                    {
                        _jobsQuestLabel.text = hasSurfaceMiningQuest
                            ? $"[QUEST] Surface Survey Commissions — check open Ceres survey contracts{stepSuffix}"
                            : $"[QUEST] Corridor Haulage -> {questDestPortLabel.Trim()} — stack bonus freight{stepSuffix}";
                    }
                    if (_jobsQuestBtnLabel != null)
                        _jobsQuestBtnLabel.text = hasSurfaceMiningQuest ? "Filter Surveys" : "Filter Haulage";
                    if (_jobsQuestBannerBg != null)
                        _jobsQuestBannerBg.color = new Color(0.32f, 0.24f, 0.08f, 0.94f);
                }
                else if (jobsRemoteReady)
                {
                    _jobsQuestIsWayfinder = readyTurnInWayfinder;
                    _jobsQuestClosesTradeModal = true;
                    if (_jobsQuestLabel != null)
                        _jobsQuestLabel.text = $"{readyTurnInSummary.Trim()}{readyStepSuffix}";
                    if (_jobsQuestBtnLabel != null)
                        _jobsQuestBtnLabel.text = "WAYFINDER";
                    if (_jobsQuestBannerBg != null)
                        _jobsQuestBannerBg.color = new Color(0.32f, 0.24f, 0.08f, 0.94f);
                }
                else if (jobsMastery)
                {
                    _jobsQuestFilterKind = "haul";
                    if (_jobsQuestLabel != null)
                        _jobsQuestLabel.text = $"[★ CORRIDOR CAPTAIN {TacSimQuestJournal.StepOf(TacSimQuestJournal.TourSteps)}] Guided Tour Complete — Open corridor freight & survey contracts unlocked";
                    if (_jobsQuestBtnLabel != null)
                        _jobsQuestBtnLabel.text = "Browse Haulage";
                    if (_jobsQuestBannerBg != null)
                        _jobsQuestBannerBg.color = new Color(0.08f, 0.34f, 0.22f, 0.94f);
                }
            }
            UpdateJobsVerticalLayout();
        }

        /// <summary>The second press of every button in these tabs that spends or ends something.</summary>
        private readonly TacSimSecondPress _twice;
        /// <summary>
        /// True while a first press on a card sends its preview. The reply is added to the tab, because the card
        /// that asks for the second press is drawn from the lines already there.
        /// </summary>
        public bool IsAskingForPreview { get; private set; }
        private bool _askedOnCard;

        /// <summary>The preview of a card comes after the lines the card is drawn from: show the end of the reply.</summary>
        private void ShowPreviewOfCard(Text output, RectTransform viewport)
        {
            if (!_askedOnCard || !_twice.Waits || output == null || viewport == null) return;
            LayoutRebuilder.ForceRebuildLayoutImmediate(output.rectTransform);
            viewport.GetComponent<ScrollRect>().verticalNormalizedPosition = 0f;
        }
        public bool WaitsForSecondPress => _twice.Waits;

        public static bool IsValidHullDbref(string candidate)
        {
            return !string.IsNullOrWhiteSpace(candidate) && RxHullDbref.IsMatch(candidate.Trim());
        }

        public void SetSelectedHaulGood(string goodCode)
        {
            if (string.IsNullOrWhiteSpace(goodCode)) return;
            string trimmed = goodCode.Trim();
            SelectedHaulGood = trimmed;
            for (int i = 0; i < HistoryAndHaulGoods.Length; i++)
            {
                if (string.Equals(HistoryAndHaulGoods[i].code, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedHaulGoodIndex = i;
                    break;
                }
            }
            if (_haulGoodBtnLabel != null)
                _haulGoodBtnLabel.text = $"Good: {ShortName(HistoryAndHaulGoods, SelectedHaulGood)}";
            RefreshJobsHaulReadiness();
        }

        public void DisarmConfirm()
        {
            _twice.Disarm();
        }

        private static long ResolveBestLocalAskMinor(TacSimTradeAndShipState trade, string goodSlug)
        {
            if (trade == null || trade.Listings == null || string.IsNullOrWhiteSpace(goodSlug)) return 0L;
            string want = goodSlug.Trim().ToLowerInvariant();
            if (want.StartsWith("tacsim:", StringComparison.Ordinal)) want = want.Substring("tacsim:".Length);
            long best = 0L;
            for (int i = 0; i < trade.Listings.Count; i++)
            {
                var row = trade.Listings[i];
                if (row == null || row.IsWantedBid || row.Quantity <= 0 || row.UnitPriceMinor <= 0L) continue;
                string code = (row.GoodCode ?? string.Empty).Trim().ToLowerInvariant();
                if (code.StartsWith("tacsim:", StringComparison.Ordinal)) code = code.Substring("tacsim:".Length);
                if (!string.Equals(code, want, StringComparison.Ordinal)) continue;
                if (best <= 0L || row.UnitPriceMinor < best) best = row.UnitPriceMinor;
            }
            return best;
        }

        /// <summary>Every input field with the text it starts with, so that none keeps its words for the next character.</summary>
        private readonly List<(InputField input, string text)> _inputDefaults = new List<(InputField, string)>();

        public void ResetSessionState()
        {
            DisarmConfirm();
            _inputDefaults.RemoveAll(entry => entry.input == null);
            foreach (var (input, text) in _inputDefaults) input.text = text;
            _typedOnCards.Clear();
            _salvageContestGround = "recovery";
            _escortModeIndex = 0;
            _escortFieldSiteIndex = 0;
            RefreshEscortModeLabels();
            _selectedJobsFilterKind = string.Empty;
            _selectedJobsVenueIndex = 0;
            if (_jobsVenueBtnLbl != null) _jobsVenueBtnLbl.text = "Board: Here";
            SetSelectedHaulGood("volatiles");
            ApplyQuestGuidance(string.Empty, string.Empty);
            _drawnViews.Clear();
            ForgetJobs();
            ForgetMoney();
            ForgetHistory();
            ClearCardsContainer(_jobCardsRoot, _jobCardsPanel);
            _jobsTakeableOnly = false;
            RefreshJobsTakeableFilterVisuals();
            if (_jobsOutputText != null) _jobsOutputText.text = "Ready.";
            if (_jobIdInput != null) _jobIdInput.text = string.Empty;
            if (_haulQtyInput != null) _haulQtyInput.text = "10";
            if (_haulFeeInput != null) _haulFeeInput.text = "250";
            BatchQueue.Stop(null);
            _hasLatestHaulReadiness = false;
            _latestHaulReadiness = default;
            _haulReadinessQuickFixCmd = string.Empty;
            if (_haulReadinessStrip != null) _haulReadinessStrip.SetActive(false);
            if (_haulReadinessLabel != null) _haulReadinessLabel.text = string.Empty;
            if (_haulReadinessFixBtn != null) _haulReadinessFixBtn.gameObject.SetActive(false);
            if (_postHaulBtn != null) _postHaulBtn.interactable = false;
            UpdateJobsVerticalLayout();
            UpdateHistoryVerticalLayout();
        }

        public TacSimEconomyPanels(
            Font font,
            Action<string> emitCommand,
            Func<string> resolveSelectedPort,
            Func<string> resolveActiveHullRef,
            Func<string> resolveEscortHullRef = null,
            Func<TacSimTradeAndShipState> resolveTradeState = null)
        {
            _font = font;
            _emitCommand = emitCommand;
            _resolveSelectedPort = resolveSelectedPort;
            _resolveActiveHullRef = resolveActiveHullRef;
            _resolveEscortHullRef = resolveEscortHullRef;
            _resolveTradeState = resolveTradeState;
            _twice = new TacSimSecondPress(() => IsShown(HistoryTabBody) || IsShown(JobsTabBody));
        }

        private static bool IsShown(GameObject tab) => tab != null && tab.activeInHierarchy;

        /// <summary>How large the body of a tab is. The window says it, and what is longer scrolls in its pane.</summary>
        internal float BodyHeight { get; private set; } = 663f;
        private float _bodyWidth = 1066f;

        internal void SizeTo(float width, float height)
        {
            if (_bodyWidth == width && BodyHeight == height) return;
            (_bodyWidth, BodyHeight) = (width, height);
            UpdateHistoryVerticalLayout();
            UpdateJobsVerticalLayout();
        }

        /// <summary>
        /// The box for the server's words at the foot of a tab: two lines at least, and on Jobs three, since the answer to a first press there
        /// (what a retrieval would cost) comes while the box may not grow. It is as high as its words, up to a fifth of the tab, and scrolls
        /// from there on. The lists have all the rest.
        /// </summary>
        internal const float LeastReply = 40f, LeastJobsReply = 56f, MostReply = 0.2f;
        /// <summary>Between the box and the list over it.</summary>
        private const float OverReply = 4f;
        private readonly Dictionary<Text, float> _replyHeights = new Dictionary<Text, float>();
        private readonly Dictionary<Text, (string Words, float Width, float Scale, float Height)> _replyMeasured = new Dictionary<Text, (string, float, float, float)>();

        /// <summary>
        /// How high the box for the server's words is now. A row never moves under the mouse for it: the box takes its room from the lower end
        /// of the list over it, it stays as it is while a first press waits, and it gives back no more than that list can take without
        /// scrolling its rows down.
        /// </summary>
        private float ReplyHeight(Text says, float least, GameObject over)
        {
            if (says == null) return least;
            float most = Mathf.Max(least, Mathf.Floor(BodyHeight * MostReply));
            float now = Mathf.Clamp(_replyHeights.TryGetValue(says, out float was) ? was : least, least, most);
            if (!_twice.Waits)
            {
                float needs = Mathf.Clamp(WordsHeight(says) + 8f, least, most);
                now = needs >= now ? needs : Mathf.Max(needs, now - RoomBelow(over));
            }
            return _replyHeights[says] = now;
        }

        private float WordsHeight(Text says)
        {
            // The words stand 12 from both ends of their box (`MakeScrolling`).
            float width = _bodyWidth - 24f, scale = says.pixelsPerUnit;
            if (_replyMeasured.TryGetValue(says, out var last) && last.Words == says.text && last.Width == width && last.Scale == scale) return last.Height;
            string words = says.text;
            float height = says is TacSimText ours ? ours.Measure(ours.Drawn, says.fontSize, width).y : 0f;
            if (height <= 1f)
            {
                // Without an engine nothing tells the height.
                height = TacSimKitWords.Lines(says, TacSimButtonWords.Plain(words), width) * says.fontSize * TacSimFonts.BuiltInLine;
                says.text = words;
            }
            _replyMeasured[says] = (words, width, scale, height);
            return height;
        }

        /// <summary>How much higher the list in this panel can get before its rows move down. One that stands at its start never moves them.</summary>
        private static float RoomBelow(GameObject panel)
        {
            var scroll = panel != null ? panel.GetComponentInChildren<ScrollRect>() : null;
            if (scroll == null || scroll.content.anchoredPosition.y <= 0.5f) return float.MaxValue;
            return Mathf.Max(0f, scroll.content.rect.height - scroll.viewport.rect.height - scroll.content.anchoredPosition.y);
        }

        /// <summary>Gives a list all the height from <paramref name="top"/> down to the box for the server's words.</summary>
        private static void Stretch(GameObject list, float top, float reply) =>
            SetRect(list.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(0f, reply + OverReply), new Vector2(0f, top));

        /// <summary>Puts the box at the foot of the tab, or lets it have all the room under <paramref name="top"/> when there is no list.</summary>
        private static void PlaceReply(RectTransform box, bool hasList, float height, float top)
        {
            if (box == null) return;
            if (hasList) SetRect(box, Vector2.zero, new Vector2(1f, 0f), Vector2.zero, new Vector2(0f, height));
            else SetRect(box, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, top - 2f));
        }

        private void UpdateJobsVerticalLayout()
        {
            float y = -132f;
            if (_haulReadinessStrip != null && _haulReadinessStrip.activeSelf)
            {
                var rt = _haulReadinessStrip.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 36f), new Vector2(0f, y));
                y -= 40f;
            }
            if (_jobsQuestBanner != null && _jobsQuestBanner.activeSelf)
            {
                var rt = _jobsQuestBanner.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 38f), new Vector2(0f, y));
                y -= 42f;
            }
            bool jobs = _jobCardsPanel != null && _jobCardsPanel.activeSelf;
            float reply = ReplyHeight(_jobsOutputText, LeastJobsReply, jobs ? _jobCardsPanel : null);
            if (jobs) Stretch(_jobCardsPanel, y, reply);
            PlaceReply(_jobsViewportRect, jobs, reply, y);
        }

        public void RefreshJobsHaulReadiness(TacSimTradeAndShipState tradeState = null)
        {
            var trade = tradeState ?? (_resolveTradeState != null ? _resolveTradeState() : null);
            if (_haulReadinessStrip == null || _haulReadinessLabel == null) return;
            if (trade == null)
            {
                _hasLatestHaulReadiness = false;
                _latestHaulReadiness = default;
                _haulReadinessQuickFixCmd = string.Empty;
                _haulReadinessStrip.SetActive(false);
                _haulReadinessLabel.text = string.Empty;
                if (_haulReadinessFixBtn != null) _haulReadinessFixBtn.gameObject.SetActive(false);
                if (_postHaulBtn != null) _postHaulBtn.interactable = true;
                UpdateJobsVerticalLayout();
                return;
            }

            string dest = _resolveSelectedPort?.Invoke() ?? string.Empty;
            int qty = ResolveHaulQuantity();
            int fee = ResolveHaulOrEscortFee(250);
            string asOrg = _haulAsOrgInput != null ? _haulAsOrgInput.text.Trim() : string.Empty;
            string wordProblem = HaulWordProblem();
            if (asOrg.Length > 0 || dest.Length == 0)
            {
                // The goods and the fee are the organization's, so the player's own locker and balance say nothing.
                _hasLatestHaulReadiness = false;
                _latestHaulReadiness = default;
                _haulReadinessQuickFixCmd = string.Empty;
                _haulReadinessLabel.text = wordProblem.Length > 0
                    ? $"<color=#FFAA55><b>[HAUL BLOCKED]</b></color> {MushProtocol.EscapeUnityRichText(wordProblem)}"
                    : $"<color=#55EEAA><b>[HAUL FOR {MushProtocol.EscapeUnityRichText(asOrg)}]</b></color> {qty}t {SelectedHaulGood} from its vault here, {fee}cr from its account. The server checks both.";
                if (_haulReadinessFixBtn != null) _haulReadinessFixBtn.gameObject.SetActive(false);
                if (_postHaulBtn != null) _postHaulBtn.interactable = wordProblem.Length == 0;
                _haulReadinessStrip.SetActive(true);
                UpdateJobsVerticalLayout();
                return;
            }
            if (!trade.TryEvaluateHaulPostReadiness(qty, SelectedHaulGood, dest, fee, out var r))
            {
                _hasLatestHaulReadiness = false;
                _latestHaulReadiness = default;
                _haulReadinessQuickFixCmd = string.Empty;
                _haulReadinessStrip.SetActive(false);
                _haulReadinessLabel.text = string.Empty;
                if (_haulReadinessFixBtn != null) _haulReadinessFixBtn.gameObject.SetActive(false);
                // Review B-140: Keep Haul Post gate closed when inputs are empty or invalid.
                if (_postHaulBtn != null) _postHaulBtn.interactable = false;
                UpdateJobsVerticalLayout();
                return;
            }

            _hasLatestHaulReadiness = true;
            _latestHaulReadiness = r;
            _haulReadinessQuickFixCmd = r.QuickFixCommand ?? string.Empty;

            bool hasFix = !string.IsNullOrEmpty(_haulReadinessQuickFixCmd);
            string badge = r.IsReady
                ? "<color=#55EEAA><b>[HAUL READY]</b></color>"
                : "<color=#FFAA55><b>[HAUL BLOCKED]</b></color>";

            var sb = new StringBuilder(220);
            sb.Append(badge);
            sb.Append(' ');
            sb.Append(MushProtocol.EscapeUnityRichText(r.StatusText));
            sb.Append(string.Format(
                CultureInfo.InvariantCulture,
                "  ·  Fee {0}cr ({1:0.0}cr/t)",
                r.FeeCr,
                r.FeePerTonneCr));
            if (r.EstHaulerBondMinor > 0L)
            {
                sb.Append(string.Format(
                    CultureInfo.InvariantCulture,
                    "  ·  25% Bond ~{0:0.00}cr (Val ~{1:0.00}cr)",
                    r.EstHaulerBondMinor / 100m,
                    r.EstCargoValueMinor / 100m));
            }
            if (r.EstDestProceedsMinor > 0L)
            {
                string netCol = r.EstNetAfterFeeMinor >= 0L ? "#66EEAA" : "#FF8877";
                sb.Append(string.Format(
                    CultureInfo.InvariantCulture,
                    "  ·  {0} Bid ~{1:0.00}cr (<color={2}>Net {3:+0.00;-0.00;0.00}cr</color>)",
                    MushProtocol.EscapeUnityRichText(r.DestPortName),
                    r.EstDestProceedsMinor / 100m,
                    netCol,
                    r.EstNetAfterFeeMinor / 100m));
            }

            _haulReadinessLabel.text = sb.ToString();
            SetRect(_haulReadinessLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(hasFix ? -184f : -12f, -2f));
            if (_haulReadinessStripBg != null)
            {
                _haulReadinessStripBg.color = r.IsReady
                    ? new Color(0.05f, 0.16f, 0.20f, 0.96f)
                    : new Color(0.24f, 0.12f, 0.08f, 0.96f);
            }
            if (_haulReadinessFixBtn != null)
            {
                _haulReadinessFixBtn.gameObject.SetActive(hasFix);
                if (hasFix && _haulReadinessFixBtnLbl != null)
                    _haulReadinessFixBtnLbl.text = r.QuickFixLabel;
            }
            if (_postHaulBtn != null)
                _postHaulBtn.interactable = r.IsReady && wordProblem.Length == 0;

            _haulReadinessStrip.SetActive(true);
            UpdateJobsVerticalLayout();
        }

        // ---- What the older tab 24-week history, and the money in it, put in from files of their own. Without the file there is nothing.

        partial void BuildHistory(Transform parent);
        partial void FollowHistory(PortFeedStore feeds, bool isOpen);
        partial void ReadHistory(bool trade);
        partial void HistoryRoomChanged();
        partial void GuideHistory(string commoditySlug, string questTitle, string stepSuffix);
        partial void ShowHistoryLog(string lines);
        partial void UpdateHistoryVerticalLayout();
        partial void ForgetHistory();
        partial void FollowMoney(PortFeedStore feeds, bool isOpen);
        partial void ReadMoney();
        partial void MoneyRoomChanged();
        partial void ForgetMoney();

        public void BuildSubPanels(Transform tradePanelTransform)
        {
            BuildHistory(tradePanelTransform);
            BuildJobsTab(tradePanelTransform);
        }

        /// <summary>
        /// The page in `docs/help` that holds the rules of a trade tab. Rules text is written once, there
        /// (Q-53-3). The web's twin is `tradeHelp.ts`.
        /// </summary>
        public static string HelpPageFor(TradeTerminalTab tab) => tab switch
        {
            TradeTerminalTab.History => "exchange",
            TradeTerminalTab.Jobs => "exchange",
            TradeTerminalTab.Money => "exchange",
            TradeTerminalTab.Industry => "works",
            TradeTerminalTab.Sailing => "orders",
            _ => "trade",
        };

        public static string StripRichTags(string line)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;
            string stripped = RxTagStrip.Replace(line, string.Empty);
            // Restore angle-bracket server placeholders escaped by `MushProtocol.EscapeUnityRichText` (`‹hull›` -> `<hull>`).
            if (stripped.IndexOf('‹') >= 0 || stripped.IndexOf('›') >= 0)
                stripped = stripped.Replace('‹', '<').Replace('›', '>');
            return stripped;
        }

        /// <summary>Shows the lines of the tab's log at the foot of the tab. Nothing is read from them.</summary>
        /// <param name="opens">The player has just opened the tab: nothing of it was on the screen, so the box for the words can take any height.</param>
        public void ShowTabLog(TradeTerminalTab tab, IReadOnlyList<string> log, bool opens = false)
        {
            if (opens) _replyHeights.Clear();
            string joined = log.Count > 0 ? string.Join("\n", log) : "Ready.";

            if (tab == TradeTerminalTab.History) ShowHistoryLog(joined);
            else if (tab == TradeTerminalTab.Jobs)
            {
                if (_jobsOutputText != null) _jobsOutputText.text = joined;
                UpdateJobsVerticalLayout();
                ShowPreviewOfCard(_jobsOutputText, _jobsViewportRect);
            }
        }

        private string ResolveEscortHullDbref()
        {
            string escortCandidate = _resolveEscortHullRef != null ? _resolveEscortHullRef() : null;
            if (IsValidHullDbref(escortCandidate))
                return escortCandidate.Trim();
            string candidate = _resolveActiveHullRef != null ? _resolveActiveHullRef() : null;
            return IsValidHullDbref(candidate) ? candidate.Trim() : null;
        }

        private int ResolveHaulQuantity()
        {
            if (_haulQtyInput != null && int.TryParse(_haulQtyInput.text.Trim(), out int q) && q > 0)
                return q;
            return 10;
        }

        private int ResolveHaulOrEscortFee(int defaultFee)
        {
            if (_haulFeeInput != null && int.TryParse(_haulFeeInput.text.Trim(), out int f) && f > 0)
                return f;
            return defaultFee;
        }

        private Button CreateConfirmButton(
            Transform parent,
            string label,
            string confirmLabel,
            Color bg,
            Action onFirstClickPreview,
            Func<string> sends,
            Action onSent = null,
            Func<string> names = null)
        {
            // What the second press confirms beside the command. A change of it asks again.
            string Names() => names != null ? names() : label;
            Text lblRef = null;
            Button btn = null;
            bool onCard = _jobCardsRoot != null && parent.IsChildOf(_jobCardsRoot);
            void Show(bool armed)
            {
                if (lblRef != null) lblRef.text = armed ? confirmLabel : label;
                TacSimKitLook.Dress(btn, armed, false, () => _twice.TimeLeft);
            }
            btn = CreateButton(parent, label, bg, () =>
            {
                string cmd = sends();
                if (WaitsForRun()) return;
                if (_twice.Press(cmd, Names(), Show))
                {
                    SendInTurn(cmd);
                    onSent?.Invoke();
                }
                else if (onFirstClickPreview != null)
                {
                    _askedOnCard = onCard;
                    IsAskingForPreview = onCard;
                    try { onFirstClickPreview(); }
                    finally { IsAskingForPreview = false; }
                }
                else if (!string.IsNullOrEmpty(cmd))
                    ShowConfirmText($"Press again to send: {cmd.Replace("\n", ", ")}");
            });
            lblRef = btn.GetComponentInChildren<Text>();
            if (_twice.Waits) _twice.Redrawn(sends(), Names(), Show);
            return btn;
        }

        /// <summary>A command for the number that the player typed. Without a number there is none (53a B-270).</summary>
        private static string WithNumber(string verb, InputField box)
        {
            string number = box != null ? box.text.Trim() : string.Empty;
            return number.Length > 0 ? $"{verb} {number}" : string.Empty;
        }

        private void BuildJobsTab(Transform parent)
        {
            JobsTabBody = CreatePanel(parent, "JobsTabBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -154f), Color.clear);

            var filterRow = CreateRow(JobsTabBody.transform, "JobsFilterRow", -38f, 0f);
            CreateButton(filterRow, "All Jobs", new Color(0.16f, 0.44f, 0.56f), () => ShowJobsOf(string.Empty));
            CreateButton(filterRow, "Haulage", new Color(0.16f, 0.38f, 0.48f), () => ShowJobsOf("haul"));
            _jobsTakeableFilterBtn = CreateButton(filterRow, "Takeable Only", new Color(0.18f, 0.30f, 0.40f), () => SetJobsTakeableOnlyForTests(!_jobsTakeableOnly));
            _jobsTakeableFilterBtnImg = _jobsTakeableFilterBtn.GetComponent<Image>();
            _jobsTakeableFilterBtnLbl = _jobsTakeableFilterBtn.GetComponentInChildren<Text>();
            CreateButton(filterRow, "Escort", new Color(0.46f, 0.26f, 0.18f), () => ShowJobsOf("escort"));
            CreateButton(filterRow, "Survey", new Color(0.18f, 0.42f, 0.34f), () => ShowJobsOf("survey"));
            CreateButton(filterRow, "Retrieval", new Color(0.38f, 0.32f, 0.16f), () => ShowJobsOf("retrieval"));
            CreateButton(filterRow, "Passage", new Color(0.28f, 0.28f, 0.48f), () => ShowJobsOf("passage"));
            _jobsCrewFilterBtn = CreateButton(filterRow, "Crew Jobs", new Color(0.22f, 0.42f, 0.52f), () => ShowJobsOf("crew"));
            _jobsVenueBtn = CreateButton(filterRow, "Board: Here", new Color(0.14f, 0.28f, 0.40f), () => CycleJobsVenueForTests());
            _jobsVenueBtnLbl = _jobsVenueBtn.GetComponentInChildren<Text>();
            CreateButton(filterRow, "Refresh Jobs", new Color(0.16f, 0.36f, 0.48f), RefreshJobs);
            CreateButton(filterRow, "Medical", new Color(0.36f, 0.26f, 0.42f), () => OnConditionRequested?.Invoke());

            var paramsRow = CreateRow(JobsTabBody.transform, "JobsParamsRow", -82f, -44f);
            // The job box starts empty: a placeholder id such as "1" matches no real job.
            _jobIdInput = CreateMiniInput(paramsRow, "Job #", string.Empty);
            var haulGoodBtn = CreateButton(paramsRow, $"Good: {ShortName(HistoryAndHaulGoods, SelectedHaulGood)}", new Color(0.16f, 0.34f, 0.42f), () =>
            {
                _selectedHaulGoodIndex = (_selectedHaulGoodIndex + 1) % HistoryAndHaulGoods.Length;
                SetSelectedHaulGood(HistoryAndHaulGoods[_selectedHaulGoodIndex].code);
            });
            _haulGoodBtnLabel = haulGoodBtn.GetComponentInChildren<Text>();
            _haulQtyInput = CreateMiniInput(paramsRow, "Qty t", "10");
            _haulQtyInput.onValueChanged.AddListener(_ => RefreshJobsHaulReadiness());
            _haulFeeInput = CreateMiniInput(paramsRow, "Fee cr", "250");
            _haulFeeInput.onValueChanged.AddListener(_ => RefreshJobsHaulReadiness());
            _haulDeclaredValueInput = CreateMiniInput(paramsRow, "Value cr", string.Empty);
            _haulAsOrgInput = CreateMiniInput(paramsRow, "As org", string.Empty);
            _haulAsOrgInput.onValueChanged.AddListener(_ => RefreshJobsHaulReadiness());
            _haulIntoOrgInput = CreateMiniInput(paramsRow, "Into org", string.Empty);
            _haulIntoOrgInput.onValueChanged.AddListener(_ => RefreshJobsHaulReadiness());
            var escortModeBtn = CreateButton(paramsRow, "Escort: Port", new Color(0.36f, 0.24f, 0.20f), () =>
            {
                _escortModeIndex = (_escortModeIndex + 1) % EscortPostModes.Length;
                RefreshEscortModeLabels();
            });
            _escortModeBtnLabel = escortModeBtn.GetComponentInChildren<Text>();
            var escortFieldBtn = CreateButton(paramsRow, $"Site: {SelectedEscortFieldSite}", new Color(0.24f, 0.30f, 0.42f), () =>
            {
                _escortFieldSiteIndex = (_escortFieldSiteIndex + 1) % TacSimEconomyParsers.EscortFieldSites.Length;
                RefreshEscortModeLabels();
            });
            _escortFieldBtnLabel = escortFieldBtn.GetComponentInChildren<Text>();

            var actRow = CreateRow(JobsTabBody.transform, "JobsActRow", -126f, -88f);
            _postHaulBtn = CreateConfirmButton(
                actRow,
                "Post Haul",
                "CONFIRM POST",
                new Color(0.22f, 0.42f, 0.48f),
                onFirstClickPreview: () =>
                {
                    if (!TriggerPostHaulWaveODForTests(commit: false))
                    {
                        if (_jobsOutputText != null)
                            _jobsOutputText.text = $"<color=#FFAA55>Cannot post haul: {MushProtocol.EscapeUnityRichText(FirstProblem(HaulWordProblem(), _latestHaulReadiness.StatusText))}</color>";
                    }
                },
                sends: () => HaulPostCommand(commit: true),
                onSent: RefreshJobs);
            CreateConfirmButton(
                actRow,
                "Post Escort",
                "CONFIRM ESCRT",
                new Color(0.46f, 0.26f, 0.20f),
                onFirstClickPreview: () =>
                {
                    if (!TriggerPostEscortWaveODForTests(commit: false))
                    {
                        string problem = WordProblem(_haulAsOrgInput, "As org", TacSimEconomyParsers.OrgWordHint);
                        if (_jobsOutputText != null)
                            _jobsOutputText.text = problem.Length > 0
                                ? $"<color=#FFAA55>Cannot post escort: {problem}</color>"
                                : SelectedEscortMode == "haul"
                                ? "<color=#FFAA55>Cannot post haul escort: enter a valid haul Job # first.</color>"
                                : "<color=#FFAA55>Cannot post escort: no active vessel detected. Refresh vessel status while docked first.</color>";
                    }
                },
                sends: () => EscortPostCommand(commit: true),
                onSent: RefreshJobs);

            _haulReadinessStrip = CreatePanel(JobsTabBody.transform, "HaulPostReadinessStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -168f), new Vector2(0f, -132f), new Color(0.05f, 0.16f, 0.20f, 0.96f));
            _haulReadinessStripBg = _haulReadinessStrip.GetComponent<Image>();
            CreatePanel(_haulReadinessStrip.transform, "HaulReadinessAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.32f, 0.88f, 0.72f, 1f));
            _haulReadinessLabel = CreateText(_haulReadinessStrip.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            _haulReadinessLabel.supportRichText = true;
            _haulReadinessLabel.resizeTextForBestFit = true;
            _haulReadinessLabel.resizeTextMinSize = 9;
            _haulReadinessLabel.resizeTextMaxSize = 11;
            SetRect(_haulReadinessLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-184f, -2f));
            _haulReadinessFixBtn = CreateButton(_haulReadinessStrip.transform, "OPEN LOCKER", new Color(0.16f, 0.52f, 0.36f), () => TriggerHaulReadinessQuickFixForTests());
            _haulReadinessFixBtnLbl = _haulReadinessFixBtn.GetComponentInChildren<Text>();
            if (_haulReadinessFixBtnLbl != null) _haulReadinessFixBtnLbl.fontSize = 10;
            SetRect(_haulReadinessFixBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-176f, 4f), new Vector2(-8f, -4f));
            _haulReadinessFixBtn.gameObject.SetActive(false);
            _haulReadinessStrip.SetActive(false);

            _jobsQuestBanner = CreatePanel(JobsTabBody.transform, "JobsQuestBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -170f), new Vector2(0f, -132f), new Color(0.32f, 0.24f, 0.08f, 0.94f));
            _jobsQuestBannerBg = _jobsQuestBanner.GetComponent<Image>();
            _jobsQuestLabel = CreateText(_jobsQuestBanner.transform, "[QUEST] Jobs", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.93f, 0.68f));
            SetRect(_jobsQuestLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-176f, -2f));
            var jqBtn = CreateButton(_jobsQuestBanner.transform, "Filter Jobs", new Color(0.56f, 0.39f, 0.10f), () => TriggerJobsQuestFilterForTests());
            _jobsQuestBtnLabel = jqBtn.GetComponentInChildren<Text>();
            SetRect(jqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-168f, 4f), new Vector2(-8f, -4f));
            _jobsQuestBanner.SetActive(false);

            _jobCardsPanel = BuildCardSection(JobsTabBody.transform, "JobCardsPanel", -286f, -134f, out _jobCardsRoot);
            _jobCardsPanel.SetActive(false);

            _jobsOutputText = BuildScrollOutput(JobsTabBody.transform, "JobsViewport", -134f, out _jobsViewportRect);
            JobsTabBody.SetActive(false);
        }

        private static string ShortName((string code, string label)[] goods, string code) =>
            goods.FirstOrDefault(good => good.code == code).label ?? code;

        /// <summary>Pixels a wheel notch moves a list, as in the other panels.</summary>
        internal const float ScrollSpeed = 28f;

        private GameObject BuildCardSection(Transform parent, string name, float yMin, float yMax, out Transform contentRoot)
        {
            var panel = CreatePanel(parent, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, yMin), new Vector2(0f, yMax), new Color(0.03f, 0.08f, 0.14f, 0.96f));
            panel.AddComponent<RectMask2D>();
            var sr = TacSimScroll.AddTo(panel);
            sr.scrollSensitivity = ScrollSpeed;
            var contentGo = new GameObject("CardsContent", typeof(RectTransform));
            contentGo.transform.SetParent(panel.transform, false);
            var crt = contentGo.GetComponent<RectTransform>();
            crt.anchorMin = new Vector2(0f, 1f);
            crt.anchorMax = new Vector2(1f, 1f);
            crt.pivot = new Vector2(0.5f, 1f);
            crt.offsetMin = new Vector2(6f, 0f);
            crt.offsetMax = new Vector2(-6f, 0f);
            var vlg = contentGo.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(4, 4, 6, 6);
            vlg.childControlWidth = true;
            // A card's height is in its layout element, which the group reads only when it controls the height (53a B-099).
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            var csf = contentGo.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            sr.viewport = panel.GetComponent<RectTransform>();
            sr.content = crt;
            sr.horizontal = false;
            sr.vertical = true;
            contentRoot = crt;
            return panel;
        }

        private static void ClearCardsContainer(Transform root, GameObject panel)
        {
            if (root != null)
            {
                for (int i = root.childCount - 1; i >= 0; i--)
                    UnityEngine.Object.DestroyImmediate(root.GetChild(i).gameObject);
            }
            if (panel != null) panel.SetActive(false);
        }
        /// <summary>The views that the tab was last drawn from.</summary>
        private readonly Dictionary<string, PortSectionView> _drawnViews = new Dictionary<string, PortSectionView>(StringComparer.Ordinal);

        /// <summary>Asks for the sections that the open tab shows. It may run in every frame.</summary>
        public void FollowFeeds(PortFeedStore feeds, TradeTerminalTab? tab)
        {
            _feedsHere = feeds;
            FollowHistory(feeds, tab == TradeTerminalTab.History);
            FollowMoney(feeds, tab == TradeTerminalTab.History);
            FollowJobs(tab == TradeTerminalTab.Jobs, feeds);
        }

        private bool Fresh(PortFeedPane feed, string section, string key)
        {
            var view = feed.View(section);
            if (_drawnViews.TryGetValue(key, out var drawn) && ReferenceEquals(drawn, view)) return false;
            _drawnViews[key] = view;
            return true;
        }

        /// <summary>Where cargo can be brought to, and where a thing can be put, goes by where the player stands, and no hint says that they came to another room.</summary>
        public void ApplyRoom(string roomId)
        {
            if (roomId == _roomId) return;
            _roomId = roomId;
            MoneyRoomChanged();
            HistoryRoomChanged();
        }
        private string _roomId;

        /// <summary>Takes in what the feeds have brought, and draws the open tab again when something in it is new.</summary>
        /// <param name="trade">Whether there is something new of `port.trade` too.</param>
        public void ReadFeeds(bool trade = false)
        {
            ReadMoney();
            ReadHistory(trade);
            bool jobs = false;
            foreach (var (feed, section, sent) in JobSections)
            {
                if (!Fresh(feed, section, "jobs " + section)) continue;
                sent.Settle(feed.View(section));
                jobs = true;
            }
            if (jobs) DrawJobs();
        }

        private PortFeedStore _feedsHere;

        private GameObject CreateCardRow(Transform parent, string name, Color bg, float height)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(LayoutElement));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg);
            var le = go.GetComponent<LayoutElement>();
            le.preferredHeight = height;
            le.minHeight = height;
            return go;
        }

        private Transform CreateRow(Transform parent, string name, float yMin, float yMax)
        {
            var go = CreatePanel(parent, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, yMin), new Vector2(0f, yMax), Color.clear);
            var hlg = go.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            return go.transform;
        }

        private Text BuildScrollOutput(Transform parent, string name, float topInset)
        {
            return BuildScrollOutput(parent, name, topInset, out _);
        }

        private Text BuildScrollOutput(Transform parent, string name, float topInset, out RectTransform viewportRect)
        {
            var vp = CreatePanel(parent, name, new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, topInset), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            viewportRect = vp.GetComponent<RectTransform>();
            var txt = CreateText(vp.transform, "Ready.", 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 1f));
            MakeScrolling(vp, txt);
            return txt;
        }

        /// <summary>Makes a text that is longer than its viewport scroll in it.</summary>
        internal static void MakeScrolling(GameObject viewport, Text txt)
        {
            LetGrow(txt);
            MakeScrolling(viewport, txt.rectTransform);
        }

        /// <summary>Makes a text wrap at its width and be as high as its lines.</summary>
        internal static void LetGrow(Text txt)
        {
            txt.supportRichText = true;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
        }

        internal static void MakeScrolling(GameObject viewport, RectTransform content)
        {
            viewport.AddComponent<RectMask2D>();
            var sr = TacSimScroll.AddTo(viewport);
            sr.scrollSensitivity = ScrollSpeed;
            var csf = content.gameObject.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = new Vector2(12f, 0f);
            content.offsetMax = new Vector2(-12f, 0f);

            sr.viewport = viewport.GetComponent<RectTransform>();
            sr.content = content;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
        }

        /// <summary>What the player typed into the boxes of the cards, which are drawn again when their data changes.</summary>
        private readonly Dictionary<string, string> _typedOnCards = new Dictionary<string, string>();

        /// <summary>Boxes with one placeholder on many cards each need a <paramref name="key"/> of their own.</summary>
        private InputField CreateCardInput(Transform parent, string placeholder, string defaultVal, string key = null)
        {
            key ??= placeholder;
            var input = CreateMiniInput(parent, placeholder, defaultVal);
            if (_typedOnCards.TryGetValue(key, out string typed)) input.text = typed;
            input.onValueChanged.AddListener(text => _typedOnCards[key] = text);
            return input;
        }

        private InputField CreateMiniInput(Transform parent, string placeholder, string defaultVal)
        {
            var go = CreatePanel(parent, "Input_" + placeholder, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.08f, 0.13f, 0.20f, 0.95f));
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = 76f;
            le.flexibleWidth = 0.35f;

            var input = TacSimTextFields.AddTo(go);
            var ph = CreateText(go.transform, placeholder, 12, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.5f, 0.62f, 0.72f));
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
            var val = CreateText(go.transform, defaultVal, 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(val.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
            input.placeholder = ph;
            input.textComponent = val;
            input.text = defaultVal;
            _inputDefaults.Add((input, defaultVal));
            return input;
        }

        private static GameObject CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), anchorMin, anchorMax, offsetMin, offsetMax);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg);
            return go;
        }

        private Text CreateText(Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            var t = TacSimFonts.CreateText(parent, "Text", _font, content, size, style, align, color);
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

            var txt = CreateText(go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
            return btn;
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
