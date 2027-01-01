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
        Sailing = 4
    }

    public sealed class ParsedPriceHistoryRow
    {
        public string When = string.Empty;
        public string AskText = string.Empty;
        public string BidText = string.Empty;
        public double? AskMajor;
        public double? BidMajor;
    }

    public sealed class ParsedPriceHistorySummary
    {
        public string GoodLabel;
        /// <summary>The good's code and the venue; null without a series.</summary>
        public string GoodId;
        public string VenueId;
        public readonly List<ParsedPriceHistoryRow> RowsNewestFirst = new List<ParsedPriceHistoryRow>();
        public string AskSparkline = "—";
        public string BidSparkline = "—";
        public string LatestAsk = "—";
        public string LatestBid = "—";
        public string AskRange = "—";
        public string BidRange = "—";
        public double? AskAverageMajor;
        public double? BidAverageMajor;
        public double? AskVsAveragePct;
        public double? BidVsAveragePct;
        public string SignalKind = "none";
        public string SignalLabel = string.Empty;

        /// <summary>Works out the bands, the averages and the signal from the weeks and from the prices on the board now.</summary>
        internal void Reckon(double? askNow, double? bidNow)
        {
            if (RowsNewestFirst.Count == 0) return;
            var asksOldest = new List<double?>(RowsNewestFirst.Count);
            var bidsOldest = new List<double?>(RowsNewestFirst.Count);
            double askMin = double.MaxValue, askMax = double.MinValue;
            double bidMin = double.MaxValue, bidMax = double.MinValue;
            double askSum = 0.0, bidSum = 0.0;
            int askValid = 0, bidValid = 0;

            for (int i = RowsNewestFirst.Count - 1; i >= 0; i--)
            {
                var r = RowsNewestFirst[i];
                asksOldest.Add(r.AskMajor);
                bidsOldest.Add(r.BidMajor);
                if (r.AskMajor.HasValue)
                {
                    askMin = Math.Min(askMin, r.AskMajor.Value);
                    askMax = Math.Max(askMax, r.AskMajor.Value);
                    askSum += r.AskMajor.Value;
                    askValid++;
                }
                if (r.BidMajor.HasValue)
                {
                    bidMin = Math.Min(bidMin, r.BidMajor.Value);
                    bidMax = Math.Max(bidMax, r.BidMajor.Value);
                    bidSum += r.BidMajor.Value;
                    bidValid++;
                }
            }

            AskSparkline = TacSimEconomyPanels.BuildSparkline(asksOldest);
            BidSparkline = TacSimEconomyPanels.BuildSparkline(bidsOldest);
            AskRange = askValid > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.00} - {1:0.00}", askMin, askMax)
                : "—";
            BidRange = bidValid > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.00} - {1:0.00}", bidMin, bidMax)
                : "—";
            if (askValid > 0)
            {
                double askAvg = askSum / askValid;
                AskAverageMajor = askAvg;
                if (askNow.HasValue && askAvg > 0.0001)
                    AskVsAveragePct = ((askNow.Value - askAvg) / askAvg) * 100.0;
            }
            if (bidValid > 0)
            {
                double bidAvg = bidSum / bidValid;
                BidAverageMajor = bidAvg;
                if (bidNow.HasValue && bidAvg > 0.0001)
                    BidVsAveragePct = ((bidNow.Value - bidAvg) / bidAvg) * 100.0;
            }

            bool buyTrigger = askValid >= 2 && AskVsAveragePct.HasValue && AskVsAveragePct.Value <= -5.0;
            bool sellTrigger = bidValid >= 2 && BidVsAveragePct.HasValue && BidVsAveragePct.Value >= 5.0;
            // Review B-139: Use actual sample window week count rather than hardcoded "24w avg".
            int anySpanW = Math.Max(askValid, bidValid);
            if (buyTrigger && (!sellTrigger || Math.Abs(AskVsAveragePct.Value) >= Math.Abs(BidVsAveragePct.Value)))
            {
                SignalKind = "buy";
                SignalLabel = string.Format(CultureInfo.InvariantCulture, "BUY SIGNAL ({0:0}% vs {1}w avg)", AskVsAveragePct.Value, askValid);
            }
            else if (sellTrigger)
            {
                SignalKind = "sell";
                SignalLabel = string.Format(CultureInfo.InvariantCulture, "SELL SIGNAL (+{0:0}% vs {1}w avg)", BidVsAveragePct.Value, bidValid);
            }
            else if (askValid >= 2 || bidValid >= 2)
            {
                SignalKind = "fair";
                SignalLabel = $"NEAR {anySpanW}W AVG";
            }
        }
    }

    /// <summary>
    /// Doc 48 (`EX.1`–`EX.8`, `PL.1`–`PL.9`) diegetic uGUI sub-panels inside the Port Terminal:
    /// 1. 24-Week Price History Sparklines, Public Depth, Debts, Listings &amp; Orders (`port.finance`)
    /// 2. Open Jobs, Haulage, Escort, Survey, Retrieval &amp; Crew Terms (`port.jobs`, `port.fleet`, `port.operations`)
    /// 3. Port Works, Shipyard Commissioning, Bay Rearm/Repair &amp; Core Shop (`+works`, `+yard`, `+bay`, `+core`)
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private static readonly string[] SparkBlocks = { "▁", "▂", "▃", "▄", "▅", "▆", "▇", "█" };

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

        public GameObject HistoryTabBody { get; private set; }
        public GameObject JobsTabBody { get; private set; }
        public GameObject IndustryTabBody { get; private set; }

        public string SelectedHistoryGood { get; private set; } = "volatiles";
        public string SelectedHaulGood { get; private set; } = "volatiles";
        public ParsedPriceHistorySummary LatestHistory { get; private set; } = new ParsedPriceHistorySummary();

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

        private int _selectedDepthVenueIndex;
        private int _selectedJobsVenueIndex;
        private string _selectedJobsFilterKind = string.Empty;
        private Button _jobsVenueBtn;
        private Text _jobsVenueBtnLbl;
        private Button _jobsCrewFilterBtn;
        private InputField _remoteQuoteListingInput;
        private InputField _remoteQuoteQtyInput;
        private Button _remoteQuoteBtn;
        public string SelectedDepthVenue => DepthVenues[_selectedDepthVenueIndex].code;
        public string SelectedJobsVenue => DepthVenues[_selectedJobsVenueIndex].code;
        public int HistoryGoodsCountForTests => HistoryAndHaulGoods.Length;
        public ParsedMarketDepthBook LatestMarketDepth { get; private set; } = new ParsedMarketDepthBook();

        private Text _historySparkText;
        private Transform _historyChartBarsRoot;
        private GameObject _historyLiveStrip;
        private Text _historyLiveLabel;
        private Button _historyBuyJumpBtn;
        private Text _historyBuyJumpBtnLbl;
        private Button _historySellJumpBtn;
        private Text _historySellJumpBtnLbl;
        private string _historyLiveGoodSlug = string.Empty;
        private GameObject _historyDepthCard;
        private Text _historyDepthText;
        private Text _depthVenueBtnLbl;
        private GameObject _postAskPanel;
        private InputField _postPriceInput;
        private InputField _postDaysInput;
        private InputField _postPrivateToInput;
        private InputField _postMarketVenueInput;
        private Text _postPricingHintText;
        private Button _postUndercutBtn;
        private Text _postUndercutBtnLbl;
        private Button _postMatchAskBtn;
        private Text _postMatchAskBtnLbl;
        private Button _postMatchBidBtn;
        private Text _postMatchBidBtnLbl;
        // Wave NX: Player Buy Bid (`+market/bid`), Vault Lot Inspector (`@inv/*`), and a listing's detail (`+market/show`)
        private static readonly (string code, string label)[] BidCommodityGoods =
        {
            ("metals", "Refined Metals"),
            ("volatiles", "Volatiles & Ice"),
            ("structural_alloys", "Structural Alloys"),
            ("industrial_parts", "Industrial Parts"),
            ("carbon_feedstock", "Carbon Feedstock"),
            ("instrument_boards", "Instrument Boards"),
            ("metal_ore", "Metal Ore"),
            ("ice_ore", "Ice Ore"),
            ("carbon_ore", "Carbon Ore"),
            ("strategic_ore", "Strategic Ore"),
            ("propellant", "Reaction Mass"),
            ("provisions", "Crew Provisions"),
        };
        private GameObject _postBidPanel;
        private int _selectedBidGoodIndex;
        private Button _bidGoodBtn;
        private Text _bidGoodBtnLbl;
        private InputField _bidQtyInput;
        private InputField _bidPriceInput;
        private InputField _bidDaysInput;
        private InputField _bidPrivateToInput;
        private InputField _bidVenueInput;
        private Text _bidVaultLbl;
        private Text _bidEscrowHintText;
        private Button _bidSubmitBtn;
        private Button _postSubmitBtn;
        private GameObject _lotInspectorPanel;
        private InputField _crystallizeGoodInput;
        private InputField _crystallizeQtyInput;
        private InputField _crystallizeGradeInput;
        private bool _crystallizeUseLockerVault;
        private Button _crystallizeVaultBtn;
        private Text _crystallizeVaultBtnLbl;
        private Button _crystallizeSubmitBtn;
        private readonly Dictionary<string, Button> _listingShowButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public bool IsPersonalBidOpen => _postBidPanel != null && _postBidPanel.activeSelf;
        public bool IsLotInspectorOpen => _lotInspectorPanel != null && _lotInspectorPanel.activeSelf;
        public string BidEscrowHintSnapshot => _bidEscrowHintText != null ? _bidEscrowHintText.text : string.Empty;

        // Wave OE: Org Treasury, Escrow Holds, Recurring Obligations & Bilateral Contracts Governance
        private GameObject _historySparkCard;
        private GameObject _treasuryDeskPanel;
        private InputField _treasuryFromInput;
        private InputField _treasuryToInput;
        private InputField _treasuryAmountInput;
        private InputField _treasuryAssetOrForInput;
        private InputField _treasuryReasonInput;
        public bool IsTreasuryDeskOpen => _treasuryDeskPanel != null && _treasuryDeskPanel.activeSelf;
        public bool IsMindAboardOpen { get; private set; }
        /// <summary>Launches a rig with a mind. The posture and the captives stand on the cards below.</summary>
        private GameObject _posturePanel;
        private int _autonomyRigSlot = 1;
        private Text _autonomyRigSlotBtnLbl;
        private InputField _autonomyLaunchMindInput;
        private InputField _autonomyLaunchOrgInput;
        private Button _autonomyLaunchMindBtn;
        // Wave OK: The corridor atlas, the world clock and the rules packs
        private GameObject _corridorAtlasPanel;
        private int _corridorPresetIndex;
        private InputField _corridorRouteInput;
        private InputField _rulesPackRefInput;
        private Button _corridorShowBtn;
        private Button _corridorRulesBtn;
        private Button _corridorDomainBtn;
        private Button _worldTimeBtn;
        private Button _rulesPackListBtn;
        private Button _rulesPackShowBtn;
        public bool IsCorridorAtlasOpen => _corridorAtlasPanel != null && _corridorAtlasPanel.activeSelf;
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
        private ParsedPersonalMarketDesk _lastPersonalMarketDesk;
        private int _cachedPostUndercutCr;
        private int _cachedPostMatchAskCr;
        private int _cachedPostMatchBidCr;
        private Text _historyOutputText;
        private RectTransform _historyViewportRect;
        private GameObject _historyQuestBanner;
        private Text _historyQuestLabel;
        private string _questHistorySlug = string.Empty;
        private string _questHistoryTitle = string.Empty;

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
        private Transform _industryOrderCardsRoot;
        private GameObject _industryOrderCardsPanel;
        private Text _industryOutputText;
        private GameObject _industryCatalogPanel;
        private Transform _industryCatalogRoot;
        private InputField _industryBatchQtyInput;
        private InputField _industryOrgInput;
        private TacSimEconomyParsers.IndustryCatalogCategory _selectedIndustryCategory =
            TacSimEconomyParsers.IndustryCatalogCategory.Refining;
        private readonly Dictionary<TacSimEconomyParsers.IndustryCatalogCategory, Button> _industryCatButtons =
            new Dictionary<TacSimEconomyParsers.IndustryCatalogCategory, Button>();
        private readonly Dictionary<TacSimEconomyParsers.IndustryCatalogCategory, Image> _industryCatButtonImgs =
            new Dictionary<TacSimEconomyParsers.IndustryCatalogCategory, Image>();
        private Button _firstCatalogQuoteBtn;
        private int _firstRepriceSuggestedCr;
        private readonly List<string> _staleListingWithdrawCmds = new List<string>();
        private readonly List<string> _openQuoteAcceptCmds = new List<string>();
        private bool _openQuotesBatchAffordable = true;
        private Button _acceptAllQuotesBtn;
        private Text _acceptAllQuotesBtnLbl;
        private long _openQuotesTotalMinor;

        public int ParsedDebtCount { get; private set; }
        public int ParsedPersonalListingCount { get; private set; }
        public int ParsedOpenQuoteCount { get; private set; }
        private string _salvageContestGround = "recovery";
        private InputField _salvageTargetInput;
        private InputField _salvageWhoOrPortInput;
        private InputField _salvageFeeInput;
        public int RenderedChartBarCount { get; private set; }
        private RectTransform _industryViewportRect;
        private GameObject _industryQuestBanner;
        private Image _industryQuestBannerBg;
        private Text _industryQuestLabel;
        private Text _industryQuestBtnLabel;
        private string _industryQuestCommand = string.Empty;
        private bool _industryQuestIsWayfinder;
        private bool _industryQuestIsClearHold;
        /// <summary>The button shows what the Co-op's yard would do with her.</summary>
        private bool _industryQuestIsYard;
        private bool _industryQuestClosesTradeModal;

        public event Action OnIndustryQuestWayfinderRequested;
        public event Action OnIndustryQuestTurnInDispatched;
        public event Action OnIndustryQuestClearHoldRequested;
        public event Action<string, bool> OnJumpToExchangeRequested;
        /// <summary>A button of the works opens a tab of the World window.</summary>
        public event Action<SceneIntelTab> OnWorldTabRequested;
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
        private InputField _bayHullInput;
        private readonly List<Image> _goodBtnImages = new List<Image>();

        public string QuestHistoryCommodityForTests => _questHistorySlug;
        public string HistorySparkSummarySnapshot => _historySparkText != null ? _historySparkText.text : string.Empty;
        public bool IsHistoryLiveStripVisible => _historyLiveStrip != null && _historyLiveStrip.activeSelf;
        public string HistoryLiveSummarySnapshot => _historyLiveLabel != null ? _historyLiveLabel.text : string.Empty;
        public bool IsHistoryDepthCardVisible => _historyDepthCard != null && _historyDepthCard.activeSelf;
        public string HistoryDepthSummarySnapshot => _historyDepthText != null ? _historyDepthText.text : string.Empty;
        public string CycleDepthVenue()
        {
            _selectedDepthVenueIndex = (_selectedDepthVenueIndex + 1) % DepthVenues.Length;
            if (_depthVenueBtnLbl != null)
                _depthVenueBtnLbl.text = $"Depth: {DepthVenues[_selectedDepthVenueIndex].label}";
            DrawDepth();
            return SelectedDepthVenue;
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
        public bool TriggerRemoteQuoteForTests(ulong listingId, int quantity = 1)
        {
            if (_remoteQuoteListingInput != null)
                _remoteQuoteListingInput.text = listingId.ToString(CultureInfo.InvariantCulture);
            if (_remoteQuoteQtyInput != null)
                _remoteQuoteQtyInput.text = quantity > 0 ? quantity.ToString(CultureInfo.InvariantCulture) : string.Empty;
            if (_remoteQuoteBtn == null) return false;
            _remoteQuoteBtn.onClick.Invoke();
            return true;
        }
        public bool IsHistoryBuyJumpVisible => _historyBuyJumpBtn != null && _historyBuyJumpBtn.gameObject.activeSelf;
        public bool IsHistorySellJumpVisible => _historySellJumpBtn != null && _historySellJumpBtn.gameObject.activeSelf;
        public string HistoryBuyJumpLabelSnapshot => _historyBuyJumpBtnLbl != null ? _historyBuyJumpBtnLbl.text : string.Empty;
        public string HistorySellJumpLabelSnapshot => _historySellJumpBtnLbl != null ? _historySellJumpBtnLbl.text : string.Empty;
        public bool TriggerHistoryJumpToExchangeForTests(bool preferSellBids = false)
        {
            string good = !string.IsNullOrEmpty(_historyLiveGoodSlug) ? _historyLiveGoodSlug : SelectedHistoryGood;
            if (string.IsNullOrWhiteSpace(good)) return false;
            OnJumpToExchangeRequested?.Invoke(good, preferSellBids);
            return true;
        }
        public void SelectHistoryGoodForTests(string code)
        {
            if (string.IsNullOrWhiteSpace(code)) return;
            ShowGood(code.Trim().ToLowerInvariant());
        }
        public string PersonalListingAuditSummarySnapshot { get; private set; } = string.Empty;
        public string OpenQuotesAuditSummarySnapshot { get; private set; } = string.Empty;
        public int OpenQuotesBatchCountSnapshot => _openQuoteAcceptCmds.Count;
        public long OpenQuotesTotalMinorSnapshot => _openQuotesTotalMinor;
        public bool IsAcceptAllQuotesInteractable => _acceptAllQuotesBtn != null && _acceptAllQuotesBtn.interactable;
        public bool IsAcceptAllQuotesArmed => _twice.IsArmed(OneBatch(_openQuoteAcceptCmds), OpenQuotesAuditSummarySnapshot);
        public string AcceptAllQuotesLabelSnapshot => _acceptAllQuotesBtnLbl != null ? _acceptAllQuotesBtnLbl.text : string.Empty;
        public bool TriggerAcceptAllOpenQuotesForTests()
        {
            if (_openQuoteAcceptCmds.Count < 2 || !_openQuotesBatchAffordable) return false;
            string batch = OneBatch(_openQuoteAcceptCmds);
            if (IsBookActOut(batch) || WaitsForRun() || !_twice.Press(batch, OpenQuotesAuditSummarySnapshot, ShowAcceptAllQuotes)) return false;
            SendInTurn(batch);
            NoteBookActSent("my_orders", batch);
            return true;
        }

        private void ShowAcceptAllQuotes(bool armed)
        {
            if (_acceptAllQuotesBtnLbl != null)
                _acceptAllQuotesBtnLbl.text = $"{(armed ? "CONFIRM ACCEPT" : "ACCEPT ALL")} ({_openQuoteAcceptCmds.Count})";
            TacSimKitLook.Dress(_acceptAllQuotesBtn, armed, false, () => _twice.TimeLeft);
        }

        private static string OneBatch(List<string> commands) => string.Join("\n", commands);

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
            Text output = IsShown(HistoryTabBody) ? _historyOutputText
                : IsShown(JobsTabBody) ? _jobsOutputText
                : _industryOutputText;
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
        public int StalePersonalListingCountSnapshot => _staleListingWithdrawCmds.Count;
        public int FirstRepriceSuggestedCrSnapshot => _firstRepriceSuggestedCr;
        public bool IsWithdrawAllStaleArmedSnapshot => _twice.IsArmed(OneBatch(_staleListingWithdrawCmds), WithdrawAllStaleLabel);
        private string WithdrawAllStaleLabel => $"WITHDRAW ALL STALE ({_staleListingWithdrawCmds.Count})";
        private Button _withdrawAllStaleBtn;
        public bool TriggerWithdrawAllStaleListingsForTests()
        {
            if (_staleListingWithdrawCmds.Count < 2 || _withdrawAllStaleBtn == null) return false;
            _withdrawAllStaleBtn.onClick.Invoke();
            return true;
        }
        public TacSimEconomyParsers.IndustryCatalogCategory SelectedIndustryCategory => _selectedIndustryCategory;
        public int VisibleIndustryCatalogCountSnapshot { get; private set; }
        public string IndustryCatalogSummarySnapshot { get; private set; } = string.Empty;
        public void SelectIndustryCatalogCategoryForTests(TacSimEconomyParsers.IndustryCatalogCategory category)
        {
            if (_industryCatButtons.TryGetValue(category, out var btn) && btn != null)
            {
                btn.onClick.Invoke();
                return;
            }
            _selectedIndustryCategory = category;
            RebuildIndustryCatalogCards();
        }

        public void SetIndustryBatchQtyForTests(int qty)
        {
            if (_industryBatchQtyInput != null)
                _industryBatchQtyInput.text = Math.Max(1, Math.Min(99, qty)).ToString(CultureInfo.InvariantCulture);
            RebuildIndustryCatalogCards();
        }

        public void SetIndustryOrgForTests(string orgName)
        {
            if (_industryOrgInput != null)
                _industryOrgInput.text = orgName ?? string.Empty;
            RebuildIndustryCatalogCards();
        }

        public bool TriggerFirstCatalogQuoteForTests()
        {
            if (_firstCatalogQuoteBtn == null || !_firstCatalogQuoteBtn.interactable) return false;
            _firstCatalogQuoteBtn.onClick.Invoke();
            return true;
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
        public bool IsPersonalPostOpen => _postAskPanel != null && _postAskPanel.activeSelf;
        public string PersonalPostPricingHintSnapshot => _postPricingHintText != null ? _postPricingHintText.text : string.Empty;
        public string PersonalPostPriceTextForTests => _postPriceInput != null ? _postPriceInput.text : string.Empty;
        public bool IsHistoryQuestBannerVisible => _historyQuestBanner != null && _historyQuestBanner.activeSelf;

        public void SetPersonalPostOpen(bool open)
        {
            if (_postAskPanel == null) return;
            _postAskPanel.SetActive(open);
            if (open) RefreshPersonalPostPricingAssistant();
            UpdateHistoryVerticalLayout();
        }

        public void SetPersonalPostTargetAndPriceForTests(
            string target,
            decimal priceCr,
            int days = 7,
            string privateTo = null,
            string marketVenue = null)
        {
            _postTarget?.Choose(target);
            if (_postPriceInput != null) _postPriceInput.text = priceCr.ToString("0", CultureInfo.InvariantCulture);
            if (_postDaysInput != null) _postDaysInput.text = days.ToString(CultureInfo.InvariantCulture);
            if (_postPrivateToInput != null) _postPrivateToInput.text = privateTo ?? string.Empty;
            if (_postMarketVenueInput != null) _postMarketVenueInput.text = marketVenue ?? string.Empty;
            RefreshPersonalPostPricingAssistant();
        }

        public bool ApplyPersonalPostPresetForTests(string preset)
        {
            int chosen = preset == "undercut" ? _cachedPostUndercutCr
                : preset == "match_ask" ? _cachedPostMatchAskCr
                : preset == "match_bid" ? _cachedPostMatchBidCr
                : 0;
            if (chosen <= 0 || _postPriceInput == null) return false;
            _postPriceInput.text = chosen.ToString(CultureInfo.InvariantCulture);
            RefreshPersonalPostPricingAssistant();
            return true;
        }

        public bool TriggerPersonalPostSubmitForTests() => Emit(PersonalPostCommand());

        /// <summary>The credits that the player typed. Zero when the box holds no number.</summary>
        private static decimal CreditsIn(InputField box) =>
            box != null && decimal.TryParse(box.text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal credits) ? credits : 0m;

        /// <summary>
        /// What the drafted ask pays to be listed. A ship or a facility is one piece. The size of a lot is what the feed says.
        /// </summary>
        private string PostFeeText()
        {
            string target = _postTarget.Value;
            var size = LotRow(target)?["quantity"];
            long? pieces = target.StartsWith("#", StringComparison.Ordinal) ? 1L : size?.IsNumber == true ? size.AsLong() : (long?)null;
            return pieces.HasValue
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.00}cr",
                    TacSimTradeAndShipState.PersonalListingFeeMinor(TacSimEconomyParsers.TotalMinor(pieces.Value, CreditsIn(_postPriceInput))) / 100m)
                : string.Format(CultureInfo.InvariantCulture, "{0:0.#}%, at least {1:0.00}cr",
                    TacSimTradeAndShipState.PersonalListingFeePermille / 10m, TacSimTradeAndShipState.PersonalListingFeeFloorMinor / 100m);
        }

        /// <summary>What the first press names and the second one confirms, in the words of the web.</summary>
        private string PostNames() => $"sells {_postTarget.Chosen.Label}, and pays a listing fee of {PostFeeText()}";

        private string PersonalPostCommand()
        {
            if (_postTarget == null || _postPriceInput == null) return string.Empty;
            int days = _postDaysInput != null && int.TryParse(_postDaysInput.text.Trim(), out int d) && d > 0 ? d : 7;
            string to = _postPrivateToInput != null ? _postPrivateToInput.text : string.Empty;
            string venue = _postMarketVenueInput != null ? _postMarketVenueInput.text : string.Empty;
            return TacSimEconomyParsers.FormatPersonalPostCommand(_postTarget.Value, CreditsIn(_postPriceInput), days, to, _postTarget.Chosen.Seller, venue);
        }

        public void SetPersonalBidOpen(bool open)
        {
            if (_postBidPanel == null) return;
            _postBidPanel.SetActive(open);
            if (open) RefreshPersonalBidEscrowPreview();
            UpdateHistoryVerticalLayout();
        }

        public void SetLotInspectorOpen(bool open)
        {
            if (_lotInspectorPanel == null) return;
            OpenDesk(_lotInspectorPanel, open);
        }

        public void SetTreasuryDeskOpen(bool open)
        {
            if (_treasuryDeskPanel == null) return;
            OpenDesk(_treasuryDeskPanel, open);
        }

        private GameObject _frontDesk;

        /// <summary>The desk that shows. The others that are open wait behind it, and their buttons bring them back to the front.</summary>
        private GameObject FrontDesk =>
            _frontDesk != null && _frontDesk.activeSelf ? _frontDesk
            : new[] { _lotInspectorPanel, _treasuryDeskPanel, _assetsPanel, _vaultsPanel }.LastOrDefault(desk => desk != null && desk.activeSelf);

        private bool IsInFront(GameObject desk) => desk.activeSelf && FrontDesk == desk;

        private void OpenDesk(GameObject desk, bool open)
        {
            desk.SetActive(open);
            if (open) _frontDesk = desk;
            UpdateHistoryVerticalLayout();
        }

        public void SetMindAboardOpen(bool open)
        {
            IsMindAboardOpen = open;
            BringUp(IndustryDesk.Mind, open);
            FollowMind(_bayFeed.IsShown, _feedsHere);
            RefreshIndustryCards();
        }

        public void SetCorridorAtlasOpen(bool open)
        {
            if (_corridorAtlasPanel == null) return;
            _corridorAtlasPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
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

        public void SetCorridorAtlasInputsForTests(
            string routeId = "ceres_stickney",
            string packRef = "")
        {
            if (_corridorRouteInput != null) _corridorRouteInput.text = routeId ?? string.Empty;
            if (_rulesPackRefInput != null) _rulesPackRefInput.text = packRef ?? string.Empty;
        }

        public bool TriggerCorridorAtlasActionForTests(string action)
        {
            Button btn = (action ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "show" => _corridorShowBtn,
                "rules" => _corridorRulesBtn,
                "domain" => _corridorDomainBtn,
                "time" => _worldTimeBtn,
                "pack_list" => _rulesPackListBtn,
                "pack_show" => _rulesPackShowBtn,
                _ => null
            };
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public void SetAutonomyInputsForTests(int rigSlot = 1, string launchMind = "", string launchOrg = "")
        {
            _autonomyRigSlot = Mathf.Clamp(rigSlot, 1, 4);
            if (_autonomyRigSlotBtnLbl != null) _autonomyRigSlotBtnLbl.text = $"Rig {_autonomyRigSlot}";
            if (_autonomyLaunchMindInput != null) _autonomyLaunchMindInput.text = launchMind ?? string.Empty;
            if (_autonomyLaunchOrgInput != null) _autonomyLaunchOrgInput.text = launchOrg ?? string.Empty;
        }

        public bool TriggerMindLaunchForTests()
        {
            if (_autonomyLaunchMindBtn == null || !_autonomyLaunchMindBtn.interactable) return false;
            _autonomyLaunchMindBtn.onClick.Invoke();
            return true;
        }

        public void SetTreasuryComposerInputsForTests(
            string fromAccount,
            string toAccount,
            string creditsText,
            string assetOrFor = "",
            string reason = "")
        {
            if (_treasuryFromInput != null) _treasuryFromInput.text = fromAccount ?? string.Empty;
            if (_treasuryToInput != null) _treasuryToInput.text = toAccount ?? string.Empty;
            if (_treasuryAmountInput != null) _treasuryAmountInput.text = creditsText ?? string.Empty;
            if (_treasuryAssetOrForInput != null) _treasuryAssetOrForInput.text = assetOrFor ?? string.Empty;
            if (_treasuryReasonInput != null) _treasuryReasonInput.text = reason ?? string.Empty;
        }

        private decimal ResolveTreasuryAmountCredits()
        {
            string raw = _treasuryAmountInput != null ? (_treasuryAmountInput.text ?? string.Empty).Trim() : string.Empty;
            return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal val) && val > 0m
                ? val
                : 0m;
        }

        /// <summary>
        /// Where a bid's goods go: the open locker. A bid for bulk goods never receives into a hold, and
        /// every good in the list is bulk.
        /// </summary>
        private ulong ResolveBidLockerVaultId()
        {
            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            return trade != null && trade.PortLockerOpen ? trade.PortLockerVaultId : 0UL;
        }

        private ulong ResolveActiveCrystallizeVaultId()
        {
            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            if (trade == null) return 0UL;
            ulong lk = trade.PortLockerOpen ? trade.PortLockerVaultId : 0UL;
            ulong hold = trade.ShipHoldVaultId;
            return _crystallizeUseLockerVault ? (lk > 0UL ? lk : hold) : (hold > 0UL ? hold : lk);
        }

        /// <summary>What the drafted bid holds until it is filled or withdrawn. Zero without a quantity and a price.</summary>
        private long BidEscrowMinor()
        {
            int qty = _bidQtyInput != null && int.TryParse(_bidQtyInput.text.Trim(), out int q) ? Math.Max(0, q) : 0;
            return TacSimEconomyParsers.TotalMinor(qty, CreditsIn(_bidPriceInput));
        }

        public void RefreshPersonalBidEscrowPreview()
        {
            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            ulong vaultId = ResolveBidLockerVaultId();
            bool lockerUnread = trade != null && trade.PortLockerUnread;
            if (_bidGoodBtnLbl != null)
                _bidGoodBtnLbl.text = $"Good: {BidCommodityGoods[_selectedBidGoodIndex].label}";
            if (_bidVaultLbl != null)
                _bidVaultLbl.text = vaultId > 0UL ? $"Into: Locker #{vaultId}" : lockerUnread ? "Into: Not Known" : "Into: No Locker";
            string wordProblem = BidWordProblem();
            long escrowMinor = BidEscrowMinor();
            // The server takes the listing fee in the same post as the escrow (`post_bid` in `seller.rs`).
            long feeMinor = TacSimTradeAndShipState.PersonalListingFeeMinor(escrowMinor);
            bool affordable = escrowMinor <= 0L || trade == null || !trade.HasCreditBalance || escrowMinor + feeMinor <= trade.CreditsMinor;
            if (_bidEscrowHintText != null)
            {
                if (vaultId == 0UL)
                    _bidEscrowHintText.text = lockerUnread
                        ? TacSimTradeAndShipState.LockerUnreadText
                        : "Open a Port Locker here first (+locker/open): a hold cannot receive a bid's goods.";
                else if (wordProblem.Length > 0)
                    _bidEscrowHintText.text = wordProblem;
                else if (escrowMinor > 0L)
                {
                    string status = affordable ? "AFFORDABLE" : "INSUFFICIENT CREDITS";
                    _bidEscrowHintText.text = string.Format(
                        CultureInfo.InvariantCulture,
                        "ESCROW: {0:0.00}cr into vault#{1} · LISTING FEE: {2:0.00}cr · [{3}]",
                        escrowMinor / 100m,
                        vaultId,
                        feeMinor / 100m,
                        status);
                }
                else
                {
                    _bidEscrowHintText.text = $"Enter qty and unit price (cr) to post a standing buy bid into vault#{vaultId}.";
                }
            }
            if (_bidSubmitBtn != null)
                _bidSubmitBtn.interactable = vaultId > 0UL && escrowMinor > 0L && affordable && wordProblem.Length == 0;
        }

        private static string WordProblem(InputField box, string label, string whatToType) =>
            box == null ? string.Empty : TacSimEconomyParsers.OptionWordProblem(label, box.text, whatToType);

        private static string FirstProblem(params string[] problems) =>
            Array.Find(problems, p => !string.IsNullOrEmpty(p)) ?? string.Empty;

        private string BidWordProblem() => FirstProblem(
            WordProblem(_bidPrivateToInput, "Private to", TacSimEconomyParsers.PlayerWordHint),
            WordProblem(_bidVenueInput, "Venue", TacSimEconomyParsers.VenueWordHint));

        private string PostWordProblem() => FirstProblem(
            WordProblem(_postPrivateToInput, "Private to", TacSimEconomyParsers.PlayerWordHint),
            WordProblem(_postMarketVenueInput, "Venue", TacSimEconomyParsers.VenueWordHint));

        private string HaulWordProblem() => FirstProblem(
            WordProblem(_haulAsOrgInput, "As org", TacSimEconomyParsers.OrgWordHint),
            WordProblem(_haulIntoOrgInput, "Into org", TacSimEconomyParsers.OrgWordHint),
            string.IsNullOrWhiteSpace(_haulIntoOrgInput?.text) || !string.IsNullOrWhiteSpace(_haulAsOrgInput?.text)
                ? string.Empty
                : "Into org needs As org: only an organization's haul goes to an organization.",
            string.IsNullOrEmpty(_resolveSelectedPort?.Invoke()) ? "Pick the port where it goes under Sailing plan." : string.Empty);

        public void SetPersonalBidDraftForTests(
            string goodSlug,
            int qty,
            decimal priceCr,
            int days = 7,
            string privateTo = null,
            string marketVenue = null)
        {
            for (int i = 0; i < BidCommodityGoods.Length; i++)
            {
                if (string.Equals(BidCommodityGoods[i].code, (goodSlug ?? string.Empty).Trim(), StringComparison.OrdinalIgnoreCase))
                {
                    _selectedBidGoodIndex = i;
                    break;
                }
            }
            if (_bidQtyInput != null) _bidQtyInput.text = qty.ToString(CultureInfo.InvariantCulture);
            if (_bidPriceInput != null) _bidPriceInput.text = priceCr.ToString("0", CultureInfo.InvariantCulture);
            if (_bidDaysInput != null) _bidDaysInput.text = days.ToString(CultureInfo.InvariantCulture);
            if (_bidPrivateToInput != null) _bidPrivateToInput.text = privateTo ?? string.Empty;
            if (_bidVenueInput != null) _bidVenueInput.text = marketVenue ?? string.Empty;
            SetPersonalBidOpen(true);
        }

        public bool TriggerPersonalBidSubmitForTests()
        {
            if (_bidSubmitBtn == null || !_bidSubmitBtn.interactable) return false;
            _bidSubmitBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerCrystallizeForTests(string goodSlug, int qty, int grade = 0, bool useLockerVault = false)
        {
            _crystallizeUseLockerVault = useLockerVault;
            if (_crystallizeGoodInput != null) _crystallizeGoodInput.text = goodSlug ?? "metals";
            if (_crystallizeQtyInput != null) _crystallizeQtyInput.text = qty.ToString(CultureInfo.InvariantCulture);
            if (_crystallizeGradeInput != null) _crystallizeGradeInput.text = grade.ToString(CultureInfo.InvariantCulture);
            if (_crystallizeSubmitBtn == null) return false;
            _crystallizeSubmitBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerListingShowForTests(string listingId)
        {
            if (string.IsNullOrWhiteSpace(listingId) || !_listingShowButtons.TryGetValue(listingId.Trim(), out var btn) || btn == null)
                return false;
            btn.onClick.Invoke();
            return true;
        }
        public string HistoryQuestBannerTextForTests => _historyQuestLabel != null ? _historyQuestLabel.text : string.Empty;
        public bool IsIndustryQuestBannerVisible => _industryQuestBanner != null && _industryQuestBanner.activeSelf;
        public string IndustryQuestBannerTextForTests => _industryQuestLabel != null ? _industryQuestLabel.text : string.Empty;
        public string IndustryQuestButtonLabelForTests => _industryQuestBtnLabel != null ? _industryQuestBtnLabel.text : string.Empty;
        public Color IndustryQuestBannerColorSnapshot => _industryQuestBannerBg != null ? _industryQuestBannerBg.color : Color.clear;
        public bool IsJobsQuestBannerVisible => _jobsQuestBanner != null && _jobsQuestBanner.activeSelf;
        public string JobsQuestBannerTextForTests => _jobsQuestLabel != null ? _jobsQuestLabel.text : string.Empty;
        public string JobsQuestButtonLabelForTests => _jobsQuestBtnLabel != null ? _jobsQuestBtnLabel.text : string.Empty;
        public Color JobsQuestBannerColorSnapshot => _jobsQuestBannerBg != null ? _jobsQuestBannerBg.color : Color.clear;

        public bool TriggerJobsQuestFilterForTests()
        {
            if (!IsJobsQuestBannerVisible) return false;
            if (_jobsQuestIsWayfinder)
            {
                OnIndustryQuestWayfinderRequested?.Invoke();
                return true;
            }
            if (!string.IsNullOrEmpty(_jobsQuestReadyCommand))
            {
                _emitCommand?.Invoke(_jobsQuestReadyCommand);
                if (_jobsQuestClosesTradeModal)
                    OnIndustryQuestTurnInDispatched?.Invoke();
                return true;
            }
            if (string.IsNullOrEmpty(_jobsQuestFilterKind)) return false;
            ShowJobsOf(_jobsQuestFilterKind);
            return true;
        }

        public bool TriggerQuestHistoryTrendForTests()
        {
            if (string.IsNullOrEmpty(_questHistorySlug)) return false;
            SelectQuestHistoryCommodityIfAvailable();
            return true;
        }

        public bool TriggerIndustryQuestActionForTests()
        {
            if (!IsIndustryQuestBannerVisible) return false;
            if (_industryQuestIsClearHold)
            {
                OnIndustryQuestClearHoldRequested?.Invoke();
                return true;
            }
            if (_industryQuestIsYard)
            {
                ShowYard();
                return true;
            }
            if (_industryQuestIsWayfinder)
            {
                OnIndustryQuestWayfinderRequested?.Invoke();
                return true;
            }
            if (string.IsNullOrEmpty(_industryQuestCommand)) return false;
            _emitCommand?.Invoke(_industryQuestCommand);
            if (_industryQuestClosesTradeModal)
                OnIndustryQuestTurnInDispatched?.Invoke();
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

        public bool SelectQuestHistoryCommodityIfAvailable()
        {
            if (string.IsNullOrEmpty(_questHistorySlug)) return false;
            ShowGood(_questHistorySlug);
            return true;
        }

        private static int FindHistoryGoodIndex(string slug)
        {
            if (string.IsNullOrWhiteSpace(slug)) return -1;
            string s = slug.Trim();
            for (int i = 0; i < HistoryAndHaulGoods.Length; i++)
            {
                if (string.Equals(HistoryAndHaulGoods[i].code, s, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        public void ApplyQuestGuidance(
            string tradeCommoditySlug,
            string tradeQuestTitle,
            string coopActionLabel,
            string coopActionCommand,
            string refitReadinessSummary,
            bool refitReady,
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
            _questHistorySlug = (tradeCommoditySlug ?? string.Empty).Trim().ToLowerInvariant();
            _questHistoryTitle = (tradeQuestTitle ?? string.Empty).Trim();
            string stepSuffix = string.IsNullOrWhiteSpace(questStepTag) ? string.Empty : $" {questStepTag.Trim()}";
            string readyStepSuffix = readyTurnInStepTag != null
                ? (string.IsNullOrWhiteSpace(readyTurnInStepTag) ? string.Empty : $" {readyTurnInStepTag.Trim()}")
                : stepSuffix;

            bool showHist = !string.IsNullOrEmpty(_questHistorySlug);
            if (_historyQuestBanner != null)
            {
                _historyQuestBanner.SetActive(showHist);
                if (showHist && _historyQuestLabel != null)
                {
                    string lbl = _questHistorySlug.Replace('_', ' ').ToUpperInvariant();
                    string titleSuffix = string.IsNullOrEmpty(_questHistoryTitle) ? string.Empty : $" — {_questHistoryTitle}";
                    _historyQuestLabel.text = $"[QUEST] 24-WEEK TREND: {lbl}{titleSuffix}{stepSuffix}";
                }
            }
            UpdateHistoryVerticalLayout();
            HighlightGoodButtons(FindHistoryGoodIndex(SelectedHistoryGood));

            bool showRefit = !string.IsNullOrEmpty(coopActionCommand) &&
                             coopActionCommand.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase);
            bool showRecoverRig = !showRefit && !string.IsNullOrWhiteSpace(recoverRigSummary);
            bool showReadyTurnIn = !showRefit && !showRecoverRig && !string.IsNullOrWhiteSpace(readyTurnInSummary);
            bool showInd = showRefit || showRecoverRig || showReadyTurnIn;
            _industryQuestCommand = string.Empty;
            _industryQuestIsWayfinder = false;
            _industryQuestIsClearHold = false;
            _industryQuestIsYard = false;
            _industryQuestClosesTradeModal = false;
            if (_industryQuestBanner != null)
            {
                _industryQuestBanner.SetActive(showInd);
                if (showRefit)
                {
                    bool hasStowageSummary = !string.IsNullOrEmpty(refitReadinessSummary);
                    bool refitBlocked = hasStowageSummary && !refitReady;
                    _industryQuestIsClearHold = refitBlocked;
                    _industryQuestIsYard = !refitBlocked;
                    if (_industryQuestLabel != null)
                    {
                        string hdr = string.IsNullOrEmpty(coopActionLabel) ? "REFIT DRAY-P" : coopActionLabel.ToUpperInvariant();
                        string detail = hasStowageSummary ? refitReadinessSummary : coopActionCommand.Trim();
                        string prefix = refitBlocked
                            ? "[CLEAR HOLD FIRST]"
                            : (hasStowageSummary ? "[HOLD CLEAR]" : "[QUEST]");
                        _industryQuestLabel.text = $"{prefix} {hdr} — {detail}{stepSuffix}";
                    }
                    if (_industryQuestBtnLabel != null)
                        _industryQuestBtnLabel.text = refitBlocked ? "CLEAR HOLD AT EXCHANGE" : "SHOW THE CO-OP YARD";
                    if (_industryQuestBannerBg != null)
                        _industryQuestBannerBg.color = refitReady
                            ? new Color(0.08f, 0.34f, 0.22f, 0.94f)
                            : new Color(0.32f, 0.24f, 0.08f, 0.94f);
                }
                else if (showRecoverRig)
                {
                    _industryQuestCommand = TacSimRecoverRig.Command;
                    _industryQuestClosesTradeModal = true;
                    if (_industryQuestLabel != null)
                        _industryQuestLabel.text = $"{recoverRigSummary.Trim()}{stepSuffix}";
                    if (_industryQuestBtnLabel != null)
                        _industryQuestBtnLabel.text = "RECOVER RIG";
                    if (_industryQuestBannerBg != null)
                        _industryQuestBannerBg.color = new Color(0.34f, 0.10f, 0.10f, 0.96f);
                }
                else if (showReadyTurnIn)
                {
                    bool canFinishHere = !string.IsNullOrWhiteSpace(readyTurnInCommand);
                    _industryQuestCommand = canFinishHere ? readyTurnInCommand.Trim() : string.Empty;
                    _industryQuestIsWayfinder = !canFinishHere && readyTurnInWayfinder;
                    _industryQuestClosesTradeModal = true;
                    if (_industryQuestLabel != null)
                        _industryQuestLabel.text = $"{readyTurnInSummary.Trim()}{readyStepSuffix}";
                    if (_industryQuestBtnLabel != null)
                        _industryQuestBtnLabel.text = canFinishHere ? "TURN IN (?)" : "WAYFINDER";
                    if (_industryQuestBannerBg != null)
                        _industryQuestBannerBg.color = canFinishHere
                            ? new Color(0.08f, 0.34f, 0.22f, 0.94f)
                            : new Color(0.32f, 0.24f, 0.08f, 0.94f);
                }
            }
            UpdateIndustryVerticalLayout();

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
            _crystallizeUseLockerVault = false;
            if (_crystallizeVaultBtnLbl != null) _crystallizeVaultBtnLbl.text = "Cryst: Hold";
            _escortModeIndex = 0;
            _escortFieldSiteIndex = 0;
            RefreshEscortModeLabels();
            _selectedJobsFilterKind = string.Empty;
            _selectedJobsVenueIndex = 0;
            if (_jobsVenueBtnLbl != null) _jobsVenueBtnLbl.text = "Board: Here";
            _selectedBidGoodIndex = 0;
            if (_bidGoodBtnLbl != null) _bidGoodBtnLbl.text = $"Good: {BidCommodityGoods[0].label}";
            SelectedHistoryGood = "volatiles";
            SetSelectedHaulGood("volatiles");
            ApplyQuestGuidance(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, false);
            LatestHistory = new ParsedPriceHistorySummary();
            if (_historySparkText != null) _historySparkText.text = "Select a commodity above to view 24 IC-week house ask & bid price trends.";
            RebuildHistoryChartBars(null);
            _debts = new List<ParsedDebtCard>();
            _drawnViews.Clear();
            _reportOf = null;
            _sentBook.Forget();
            ForgetBay();
            ForgetWorks();
            ForgetMind();
            _sentRefit.Forget();
            ForgetJobs();
            ClearCardsContainer(_bookCardsRoot, _bookCardsPanel);
            ForgetTreasury();
            ForgetVaults();
            ForgetAssets();
            if (_postBidPanel != null) _postBidPanel.SetActive(false);
            if (_lotInspectorPanel != null) _lotInspectorPanel.SetActive(false);
            if (_treasuryDeskPanel != null) _treasuryDeskPanel.SetActive(false);
            if (_posturePanel != null) _posturePanel.SetActive(false);
            ForgetField();
            if (_corridorAtlasPanel != null) _corridorAtlasPanel.SetActive(false);
            if (_benchPanel != null) _benchPanel.SetActive(false);
            ForgetOperations();
            _lastPersonalMarketDesk = null;
            _mindProveScenarioIndex = 1;
            _mindProveGames = 30;
            _mindProveTeamSize = 1;
            _mindDoctrineIndex = 0;
            if (_mindProveScenarioBtnLbl != null) _mindProveScenarioBtnLbl.text = "MUSTER 1v1";
            if (_mindDoctrineBtnLbl != null) _mindDoctrineBtnLbl.text = "Doc: Line";
            if (_mindDraftInput != null) _mindDraftInput.text = string.Empty;
            if (_mindOpponentInput != null) _mindOpponentInput.text = "Standard/Line";
            _mindProvingReportNextBtn = null;
            _mindProvingCancelBtns.Clear();
            _mindProvingForgetBtns.Clear();
            _corridorPresetIndex = 0;
            if (_corridorRouteInput != null) _corridorRouteInput.text = "ceres_stickney";
            if (_rulesPackRefInput != null) _rulesPackRefInput.text = string.Empty;
            _autonomyRigSlot = 1;
            if (_autonomyRigSlotBtnLbl != null) _autonomyRigSlotBtnLbl.text = "Rig 1";
            if (_autonomyLaunchMindInput != null) _autonomyLaunchMindInput.text = string.Empty;
            if (_autonomyLaunchOrgInput != null) _autonomyLaunchOrgInput.text = string.Empty;
            if (_treasuryFromInput != null) _treasuryFromInput.text = string.Empty;
            if (_treasuryToInput != null) _treasuryToInput.text = string.Empty;
            if (_treasuryAmountInput != null) _treasuryAmountInput.text = "100";
            if (_treasuryAssetOrForInput != null) _treasuryAssetOrForInput.text = string.Empty;
            if (_treasuryReasonInput != null) _treasuryReasonInput.text = string.Empty;
            ClearCardsContainer(_jobCardsRoot, _jobCardsPanel);
            ClearCardsContainer(_industryOrderCardsRoot, _industryOrderCardsPanel);
            _drawnIndustryData = null;
            ParsedDebtCount = 0;
            ParsedPersonalListingCount = 0;
            ParsedOpenQuoteCount = 0;
            PersonalListingAuditSummarySnapshot = string.Empty;
            _firstRepriceSuggestedCr = 0;
            _staleListingWithdrawCmds.Clear();
            _listingShowButtons.Clear();
            _openQuoteAcceptCmds.Clear();
            OpenQuotesAuditSummarySnapshot = string.Empty;
            _openQuotesBatchAffordable = true;
            _acceptAllQuotesBtn = null;
            _acceptAllQuotesBtnLbl = null;
            _openQuotesTotalMinor = 0L;
            _jobsTakeableOnly = false;
            RefreshJobsTakeableFilterVisuals();
            UpdateIndustryVerticalLayout();
            if (_historyOutputText != null) _historyOutputText.text = "Ready.";
            if (_jobsOutputText != null) _jobsOutputText.text = "Ready.";
            if (_industryOutputText != null) _industryOutputText.text = "Ready.";
            if (_jobIdInput != null) _jobIdInput.text = string.Empty;
            if (_haulQtyInput != null) _haulQtyInput.text = "10";
            if (_haulFeeInput != null) _haulFeeInput.text = "250";
            if (_bayHullInput != null) _bayHullInput.text = string.Empty;
            if (_postAskPanel != null) _postAskPanel.SetActive(false);
            if (_postPriceInput != null) _postPriceInput.text = "250";
            if (_postDaysInput != null) _postDaysInput.text = "7";
            if (_postPricingHintText != null) _postPricingHintText.text = string.Empty;
            _historyLiveGoodSlug = string.Empty;
            _selectedDepthVenueIndex = 0;
            LatestMarketDepth = new ParsedMarketDepthBook();
            if (_depthVenueBtnLbl != null) _depthVenueBtnLbl.text = "Depth: Here";
            if (_historyDepthCard != null) _historyDepthCard.SetActive(false);
            if (_historyDepthText != null) _historyDepthText.text = string.Empty;
            if (_historyLiveStrip != null) _historyLiveStrip.SetActive(false);
            if (_historyLiveLabel != null) _historyLiveLabel.text = string.Empty;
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
            HighlightGoodButtons(0);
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
            _twice = new TacSimSecondPress(() => IsShown(HistoryTabBody) || IsShown(JobsTabBody) || IsShown(IndustryTabBody));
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
            UpdateIndustryVerticalLayout();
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

        private void UpdateHistoryVerticalLayout()
        {
            var front = FrontDesk;
            bool writes = _postAskPanel != null && _postAskPanel.activeSelf || _postBidPanel != null && _postBidPanel.activeSelf;
            // A form needs the prices of now, but not the series or the quest. A desk needs neither, and has the height between the buttons and the server's words.
            foreach (var prices in new[] { _historyLiveStrip, _historyDepthCard, _bookCardsPanel })
                if (prices != null) TacSimWindowRoom.StepBack(prices, front != null);
            foreach (var card in new[] { _historySparkCard, _historyQuestBanner })
                if (card != null) TacSimWindowRoom.StepBack(card, front != null || writes);
            float y = front != null || writes ? -88f : -162f;
            if (front == null && _historyLiveStrip != null && _historyLiveStrip.activeSelf)
            {
                var rt = _historyLiveStrip.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 36f), new Vector2(0f, y));
                y -= 40f;
            }
            if (front == null && _historyDepthCard != null && _historyDepthCard.activeSelf)
            {
                var rt = _historyDepthCard.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 76f), new Vector2(0f, y));
                y -= 80f;
            }
            if (_postAskPanel != null && _postAskPanel.activeSelf)
            {
                var rt = _postAskPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 128f), new Vector2(0f, y));
                y -= 132f;
            }
            if (_postBidPanel != null && _postBidPanel.activeSelf)
            {
                var rt = _postBidPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 96f), new Vector2(0f, y));
                y -= 100f;
            }
            foreach (var desk in new[] { _lotInspectorPanel, _treasuryDeskPanel, _assetsPanel, _vaultsPanel })
                if (desk != null) TacSimWindowRoom.StepBack(desk, desk != front);
            bool books = front == null && _bookCardsPanel != null && _bookCardsPanel.activeSelf;
            float reply = ReplyHeight(_historyOutputText, LeastReply, front != null ? front : books ? _bookCardsPanel : null);
            if (front != null) Stretch(front, y, reply);
            if (front == null && !writes && _historyQuestBanner != null && _historyQuestBanner.activeSelf)
            {
                var rt = _historyQuestBanner.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 38f), new Vector2(0f, y));
                y -= 42f;
            }
            if (books) Stretch(_bookCardsPanel, y, reply);
            PlaceReply(_historyViewportRect, front != null || books, reply, y);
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

        public void RefreshHistoryLiveStrip(TacSimTradeAndShipState tradeState = null)
        {
            var trade = tradeState ?? (_resolveTradeState != null ? _resolveTradeState() : null);
            if (_historyLiveStrip == null || _historyLiveLabel == null) return;
            if (trade == null)
            {
                _historyLiveGoodSlug = string.Empty;
                _historyLiveStrip.SetActive(false);
                _historyLiveLabel.text = string.Empty;
                UpdateHistoryVerticalLayout();
                return;
            }

            string good = !string.IsNullOrWhiteSpace(SelectedHistoryGood) ? SelectedHistoryGood : "volatiles";
            // An average is weighed against the prices here only when it is of this good and this port (53a B-097).
            bool historyMatches = LatestHistory.RowsNewestFirst.Count > 0 &&
                string.Equals(LatestHistory.GoodId, good, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(LatestHistory.VenueId, trade.ActiveVenue.Trim(), StringComparison.OrdinalIgnoreCase);
            double? askAvg = historyMatches ? LatestHistory.AskAverageMajor : null;
            double? bidAvg = historyMatches ? LatestHistory.BidAverageMajor : null;

            if (!trade.TryEvaluateHistoryLiveBookContext(good, askAvg, bidAvg, out var ctx))
            {
                _historyLiveGoodSlug = string.Empty;
                _historyLiveStrip.SetActive(false);
                _historyLiveLabel.text = string.Empty;
                UpdateHistoryVerticalLayout();
                return;
            }

            _historyLiveGoodSlug = ctx.GoodSlug;
            var sb = new StringBuilder(180);
            sb.Append("<color=#66DDFF><b>[LIVE BOOK]</b></color> ");
            bool hasSegment = false;
            if (ctx.LiveAskMinor > 0L)
            {
                sb.Append($"Ask <b>{ctx.LiveAskMinor / 100m:0.00}cr</b>");
                if (ctx.LiveAskVsAvgPct.HasValue)
                {
                    int pct = TacSimTradeAndShipState.RoundHalfUpInt(ctx.LiveAskVsAvgPct.Value);
                    string col = pct <= -5 ? "#55EEAA" : (pct >= 5 ? "#FF9977" : "#AADDFF");
                    string sign = pct > 0 ? "+" : string.Empty;
                    sb.Append($" <color={col}>({sign}{pct}% vs 24w)</color>");
                }
                if (ctx.AffordableBuyUnits > 0)
                    sb.Append($" <color=#88CCEE>(afford {ctx.AffordableBuyUnits})</color>");
                hasSegment = true;
            }
            if (ctx.LiveBidMinor > 0L)
            {
                if (hasSegment) sb.Append("  ·  ");
                sb.Append($"Bid <b>{ctx.LiveBidMinor / 100m:0.00}cr</b>");
                if (ctx.LiveBidVsAvgPct.HasValue)
                {
                    int pct = TacSimTradeAndShipState.RoundHalfUpInt(ctx.LiveBidVsAvgPct.Value);
                    string col = pct >= 5 ? "#55EEAA" : (pct <= -5 ? "#FF9977" : "#AADDFF");
                    string sign = pct > 0 ? "+" : string.Empty;
                    sb.Append($" <color={col}>({sign}{pct}% vs 24w)</color>");
                }
                hasSegment = true;
            }
            if (ctx.HoldQty > 0)
            {
                if (hasSegment) sb.Append("  ·  ");
                string held = ctx.GoodSlug == "provisions" ? $"{ctx.HoldQty}d" : TacSimFeedWords.GoodAmount(ctx.GoodSlug, ctx.HoldQty);
                sb.Append($"<color=#FFDD88><b>Hold: {held}</b></color>");
                if (ctx.EstHoldLocalProceedsMinor > 0L)
                    sb.Append($" (~{Math.Round(ctx.EstHoldLocalProceedsMinor / 100.0):0}cr here)");
                hasSegment = true;
            }
            if (ctx.BestRemoteBidMinor > 0L && !string.IsNullOrEmpty(ctx.BestRemoteBidPortName))
            {
                if (hasSegment) sb.Append("  ·  ");
                sb.Append($"Best Remote: <b>{ctx.BestRemoteBidMinor / 100m:0.00}cr</b> @ {MushProtocol.EscapeUnityRichText(ctx.BestRemoteBidPortName)}");
                if (ctx.RemoteSpreadVsAskMinor > 0L)
                    sb.Append($" <color=#55EEAA><b>(+{Math.Round(ctx.RemoteSpreadVsAskMinor / 100.0):0}cr/t)</b></color>");
            }

            _historyLiveLabel.text = sb.ToString();

            bool showSell = ctx.CanSellHeld && ctx.LiveBidMinor > 0L;
            bool showBuy = ctx.CanBuyHere || !showSell;
            if (_historySellJumpBtn != null)
            {
                _historySellJumpBtn.gameObject.SetActive(showSell);
                if (showSell && _historySellJumpBtnLbl != null)
                    _historySellJumpBtnLbl.text = $"SELL HELD ({TacSimFeedWords.GoodAmount(ctx.GoodSlug, ctx.HoldQty)})";
            }
            if (_historyBuyJumpBtn != null)
            {
                _historyBuyJumpBtn.gameObject.SetActive(showBuy);
                if (_historyBuyJumpBtnLbl != null)
                    _historyBuyJumpBtnLbl.text = ctx.CanBuyHere ? "BUY ON EXCHANGE" : "VIEW EXCHANGE";
                var buyRt = _historyBuyJumpBtn.GetComponent<RectTransform>();
                if (buyRt != null)
                {
                    SetRect(
                        buyRt,
                        new Vector2(1f, 0f),
                        new Vector2(1f, 1f),
                        showSell ? new Vector2(-286f, 4f) : new Vector2(-144f, 4f),
                        showSell ? new Vector2(-148f, -4f) : new Vector2(-8f, -4f));
                }
            }
            SetRect(_historyLiveLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(showSell ? -292f : -150f, -2f));
            _historyLiveStrip.SetActive(true);
            UpdateHistoryVerticalLayout();
        }

        public void RefreshPersonalPostPricingAssistant()
        {
            _cachedPostUndercutCr = 0;
            _cachedPostMatchAskCr = 0;
            _cachedPostMatchBidCr = 0;
            if (_postPricingHintText == null) return;

            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            string target = _postTarget?.Value ?? string.Empty;
            string pricingRef = target.Length > 0 ? LotRow(target)?.Str("good") ?? target : SelectedHistoryGood;
            decimal draftCr = CreditsIn(_postPriceInput);
            bool hasPrice = TacSimEconomyParsers.UnitPriceMinor(draftCr) > 0L;
            bool hasTarget = target.Length > 0;
            if (_postSubmitBtn != null) _postSubmitBtn.interactable = hasTarget && hasPrice;

            if (trade != null && trade.TryEvaluatePersonalPostPricing(pricingRef, draftCr, out var hint))
            {
                _cachedPostUndercutCr = hint.UndercutAskCr;
                _cachedPostMatchAskCr = hint.MatchAskCr;
                _cachedPostMatchBidCr = hint.MatchBidCr;

                var sb = new StringBuilder(128);
                sb.Append("BOOK:");
                if (hint.BestAskMinor > 0) sb.Append($" Best Ask {hint.BestAskMinor / 100m:0.00}cr");
                if (hint.BestBidMinor > 0) sb.Append($" · Best Bid {hint.BestBidMinor / 100m:0.00}cr");
                if (!string.IsNullOrEmpty(hint.CompetitivenessText)) sb.Append($" · [{hint.CompetitivenessText}]");
                if (hint.HoldQty > 0 && hint.EstHoldProceedsMinor > 0)
                    sb.Append($" · Hold {TacSimFeedWords.GoodAmount(hint.GoodSlug, hint.HoldQty)} ~{TacSimTradeAndShipState.RoundHalfUp(hint.EstHoldProceedsMinor / 100.0):0}cr");
                _postPricingHintText.text = sb.ToString();
            }
            else
            {
                _postPricingHintText.text = hasTarget ? string.Empty : "Choose what to sell, and give a price (+market/post).";
            }
            if (hasTarget)
            {
                string fee = hasPrice ? $"LISTING FEE: {PostFeeText()}" : "Enter a price of 0.01cr or more.";
                string book = _postPricingHintText.text;
                _postPricingHintText.text = book.Length > 0 ? $"{fee} · {book}" : fee;
            }

            if (_postUndercutBtn != null) _postUndercutBtn.interactable = _cachedPostUndercutCr > 0;
            if (_postUndercutBtnLbl != null)
                _postUndercutBtnLbl.text = _cachedPostUndercutCr > 0 ? $"UNDERCUT ({_cachedPostUndercutCr}cr)" : "UNDERCUT ASK";
            if (_postMatchAskBtn != null) _postMatchAskBtn.interactable = _cachedPostMatchAskCr > 0;
            if (_postMatchAskBtnLbl != null)
                _postMatchAskBtnLbl.text = _cachedPostMatchAskCr > 0 ? $"MATCH ASK ({_cachedPostMatchAskCr}cr)" : "MATCH ASK";
            if (_postMatchBidBtn != null) _postMatchBidBtn.interactable = _cachedPostMatchBidCr > 0;
            if (_postMatchBidBtnLbl != null)
                _postMatchBidBtnLbl.text = _cachedPostMatchBidCr > 0 ? $"MATCH BID ({_cachedPostMatchBidCr}cr)" : "MATCH BID";
        }

        private void UpdateIndustryVerticalLayout()
        {
            float y = -132f;
            if (_industryQuestBanner != null && _industryQuestBanner.activeSelf)
            {
                var rt = _industryQuestBanner.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 38f), new Vector2(0f, y));
                y -= 42f;
            }
            if (IsPostureOpen)
            {
                var rt = _posturePanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 38f), new Vector2(0f, y));
                y -= 42f;
            }
            if (_corridorAtlasPanel != null && _corridorAtlasPanel.activeSelf)
            {
                var rt = _corridorAtlasPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 72f), new Vector2(0f, y));
                y -= 76f;
            }
            if (_benchPanel != null && _benchPanel.activeSelf)
            {
                var rt = _benchPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 38f), new Vector2(0f, y));
                y -= 42f;
            }
            // The operations take the height down to the server's words, and the lists of the works wait behind them.
            foreach (var list in new[] { _industryOrderCardsPanel, _industryCatalogPanel })
                if (list != null) TacSimWindowRoom.StepBack(list, IsOperationsOpen);
            bool orders = !IsOperationsOpen && _industryOrderCardsPanel != null && _industryOrderCardsPanel.activeSelf;
            bool catalog = !IsOperationsOpen && _industryCatalogPanel != null && _industryCatalogPanel.activeSelf;
            var last = IsOperationsOpen ? _operationsPanel : catalog ? _industryCatalogPanel : orders ? _industryOrderCardsPanel : null;
            float reply = ReplyHeight(_industryOutputText, LeastReply, last);
            // Where the lower one begins does not go by the words, or its rows would move with each answer.
            if (orders && catalog)
            {
                float high = Mathf.Floor((BodyHeight + y - LeastReply - OverReply) * 0.5f);
                SetRect(_industryOrderCardsPanel.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - high + 4f), new Vector2(0f, y - 2f));
                y -= high;
            }
            if (last != null) Stretch(last, IsOperationsOpen ? y : y - 2f, reply);
            PlaceReply(_industryViewportRect, last != null, reply, y);
        }

        public void BuildSubPanels(Transform tradePanelTransform)
        {
            BuildHistoryTab(tradePanelTransform);
            BuildJobsTab(tradePanelTransform);
            BuildIndustryTab(tradePanelTransform);
        }

        /// <summary>
        /// The page in `docs/help` that holds the rules of a trade tab. Rules text is written once, there
        /// (Q-53-3). The web's twin is `tradeHelp.ts`.
        /// </summary>
        public static string HelpPageFor(TradeTerminalTab tab) => tab switch
        {
            TradeTerminalTab.History => "exchange",
            TradeTerminalTab.Jobs => "exchange",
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

        public static string BuildSparkline(IReadOnlyList<double?> valuesOldestFirst)
        {
            if (valuesOldestFirst == null || valuesOldestFirst.Count == 0)
                return "—";

            double min = double.MaxValue;
            double max = double.MinValue;
            int validCount = 0;
            for (int i = 0; i < valuesOldestFirst.Count; i++)
            {
                if (valuesOldestFirst[i].HasValue)
                {
                    double v = valuesOldestFirst[i].Value;
                    if (v < min) min = v;
                    if (v > max) max = v;
                    validCount++;
                }
            }
            if (validCount == 0) return "—";

            double span = max - min;
            var sb = new StringBuilder(valuesOldestFirst.Count);
            for (int i = 0; i < valuesOldestFirst.Count; i++)
            {
                if (!valuesOldestFirst[i].HasValue)
                {
                    sb.Append('·');
                    continue;
                }
                if (span <= 0.0001)
                {
                    sb.Append(SparkBlocks[4]);
                    continue;
                }
                int idx = Mathf.Clamp(Mathf.RoundToInt((float)((valuesOldestFirst[i].Value - min) / span * 7.0)), 0, 7);
                sb.Append(SparkBlocks[idx]);
            }
            return sb.ToString();
        }

        /// <summary>Shows the lines of the tab's log at the foot of the tab. Nothing is read from them.</summary>
        /// <param name="opens">The player has just opened the tab: nothing of it was on the screen, so the box for the words can take any height.</param>
        public void ShowTabLog(TradeTerminalTab tab, IReadOnlyList<string> log, bool opens = false)
        {
            if (opens) _replyHeights.Clear();
            string joined = log.Count > 0 ? string.Join("\n", log) : "Ready.";

            if (tab == TradeTerminalTab.History)
            {
                if (_historyOutputText != null) _historyOutputText.text = joined;
                UpdateHistoryVerticalLayout();
            }
            else if (tab == TradeTerminalTab.Jobs)
            {
                if (_jobsOutputText != null) _jobsOutputText.text = joined;
                UpdateJobsVerticalLayout();
                ShowPreviewOfCard(_jobsOutputText, _jobsViewportRect);
            }
            else if (tab == TradeTerminalTab.Industry)
            {
                RebuildIndustryOrderCards(onlyIfChanged: true);
                if (_industryOutputText != null) _industryOutputText.text = joined;
                UpdateIndustryVerticalLayout();
                ShowPreviewOfCard(_industryOutputText, _industryViewportRect);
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

        private string ResolveBayTarget()
        {
            if (_bayHullInput != null && !string.IsNullOrWhiteSpace(_bayHullInput.text))
                return _bayHullInput.text.Trim();
            string active = ResolveEscortHullDbref();
            return !string.IsNullOrEmpty(active) ? active : "ship";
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
            bool onCard = (_jobCardsRoot != null && parent.IsChildOf(_jobCardsRoot)) ||
                          (_industryOrderCardsRoot != null && parent.IsChildOf(_industryOrderCardsRoot));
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

        private void BuildHistoryTab(Transform parent)
        {
            HistoryTabBody = CreatePanel(parent, "HistoryTabBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -154f), Color.clear);

            // On one row the buttons are narrower than the names of the goods.
            var goodRows = new[] { CreateRow(HistoryTabBody.transform, "HistoryGoodsRow", -19f, 0f), CreateRow(HistoryTabBody.transform, "HistoryGoodsRow2", -40f, -21f) };
            _goodBtnImages.Clear();
            for (int i = 0; i < HistoryAndHaulGoods.Length; i++)
            {
                string code = HistoryAndHaulGoods[i].code;
                var b = CreateButton(goodRows[i * 2 / HistoryAndHaulGoods.Length], HistoryAndHaulGoods[i].label, new Color(0.14f, 0.28f, 0.40f), () =>
                {
                    DisarmConfirm();
                    ShowGood(code);
                });
                _goodBtnImages.Add(b.GetComponent<Image>());
            }
            HighlightGoodButtons(0);

            var actRow = CreateRow(HistoryTabBody.transform, "HistoryActionsRow", -82f, -44f);
            CreateButton(actRow, "REFRESH", new Color(0.16f, 0.46f, 0.56f), () =>
            {
                _pricesFeed.Refresh();
                _booksFeed.Refresh();
            });
            var depthVenBtn = CreateButton(actRow, "Depth: Here", new Color(0.14f, 0.28f, 0.40f), () => CycleDepthVenue());
            _depthVenueBtnLbl = depthVenBtn.GetComponentInChildren<Text>();
            _remoteQuoteListingInput = CreateMiniInput(actRow, "List #", string.Empty);
            _remoteQuoteQtyInput = CreateMiniInput(actRow, "Qty", "1");
            _remoteQuoteBtn = CreateButton(actRow, "Remote Quote", new Color(0.20f, 0.38f, 0.52f), () =>
            {
                if (_remoteQuoteListingInput == null || !ulong.TryParse(_remoteQuoteListingInput.text.Trim(), out ulong lid) || lid == 0UL)
                    return;
                int qty = _remoteQuoteQtyInput != null && int.TryParse(_remoteQuoteQtyInput.text.Trim(), out int q) && q > 0 ? q : 0;
                string cmd = TacSimEconomyParsers.FormatMarketQuoteCommand(lid, qty, remote: true);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            CreateButton(actRow, "Post Ask", new Color(0.16f, 0.48f, 0.44f), () => SetPersonalPostOpen(!IsPersonalPostOpen));
            CreateButton(actRow, "Post Bid", new Color(0.16f, 0.42f, 0.56f), () => SetPersonalBidOpen(!IsPersonalBidOpen));
            CreateButton(actRow, "Lots", new Color(0.24f, 0.40f, 0.48f), () =>
                SetLotInspectorOpen(!IsInFront(_lotInspectorPanel)));
            CreateButton(actRow, "Open Locker", new Color(0.16f, 0.50f, 0.38f), () => _emitCommand?.Invoke("+locker/open"));
            CreateButton(actRow, "Treasury", new Color(0.24f, 0.34f, 0.56f), () =>
                SetTreasuryDeskOpen(!IsInFront(_treasuryDeskPanel)));
            CreateButton(actRow, "Assets", new Color(0.20f, 0.38f, 0.48f), () => SetAssetsOpen(!IsInFront(_assetsPanel)));

            var sparkCard = _historySparkCard = CreatePanel(HistoryTabBody.transform, "SparklineSummaryCard", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -156f), new Vector2(0f, -88f), new Color(0.04f, 0.10f, 0.16f, 0.94f));
            _historySparkText = CreateText(sparkCard.transform, "Select a commodity above to view 24 IC-week house ask & bid price trends.", 13, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            _historySparkText.supportRichText = true;
            SetRect(_historySparkText.rectTransform, new Vector2(0f, 0f), new Vector2(0.62f, 1f), new Vector2(12f, 4f), new Vector2(-8f, -4f));

            var chartBox = CreatePanel(sparkCard.transform, "HistoryChartBars", new Vector2(0.63f, 0f), new Vector2(1f, 1f), new Vector2(4f, 6f), new Vector2(-10f, -6f), new Color(0.02f, 0.06f, 0.11f, 0.94f));
            var chartHlg = chartBox.AddComponent<HorizontalLayoutGroup>();
            chartHlg.spacing = 2f;
            chartHlg.padding = new RectOffset(4, 4, 4, 4);
            chartHlg.childAlignment = TextAnchor.LowerLeft;
            chartHlg.childControlWidth = true;
            chartHlg.childControlHeight = false;
            chartHlg.childForceExpandWidth = true;
            chartHlg.childForceExpandHeight = false;
            _historyChartBarsRoot = chartBox.transform;

            _historyLiveStrip = CreatePanel(HistoryTabBody.transform, "HistoryLiveBookStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -198f), new Vector2(0f, -162f), new Color(0.05f, 0.14f, 0.22f, 0.96f));
            CreatePanel(_historyLiveStrip.transform, "HistoryLiveAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.32f, 0.88f, 0.98f, 1f));
            _historyLiveLabel = CreateText(_historyLiveStrip.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            _historyLiveLabel.supportRichText = true;
            _historyLiveLabel.resizeTextForBestFit = true;
            _historyLiveLabel.resizeTextMinSize = 9;
            _historyLiveLabel.resizeTextMaxSize = 12;
            SetRect(_historyLiveLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-292f, -2f));
            _historyBuyJumpBtn = CreateButton(_historyLiveStrip.transform, "BUY ON EXCHANGE", new Color(0.14f, 0.46f, 0.60f), () => TriggerHistoryJumpToExchangeForTests(preferSellBids: false));
            _historyBuyJumpBtnLbl = _historyBuyJumpBtn.GetComponentInChildren<Text>();
            SetRect(_historyBuyJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-286f, 4f), new Vector2(-148f, -4f));
            _historySellJumpBtn = CreateButton(_historyLiveStrip.transform, "SELL HELD", new Color(0.16f, 0.52f, 0.36f), () => TriggerHistoryJumpToExchangeForTests(preferSellBids: true));
            _historySellJumpBtnLbl = _historySellJumpBtn.GetComponentInChildren<Text>();
            SetRect(_historySellJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-142f, 4f), new Vector2(-8f, -4f));
            _historySellJumpBtn.gameObject.SetActive(false);
            _historyLiveStrip.SetActive(false);

            _historyDepthCard = CreatePanel(HistoryTabBody.transform, "HistoryMarketDepthCard", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -264f), new Vector2(0f, -202f), new Color(0.04f, 0.11f, 0.19f, 0.96f));
            CreatePanel(_historyDepthCard.transform, "HistoryDepthAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.36f, 0.92f, 0.72f, 1f));
            _historyDepthText = CreateText(_historyDepthCard.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            _historyDepthText.supportRichText = true;
            _historyDepthText.resizeTextForBestFit = true;
            _historyDepthText.resizeTextMinSize = 9;
            _historyDepthText.resizeTextMaxSize = 11;
            SetRect(_historyDepthText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 3f), new Vector2(-10f, -3f));
            _historyDepthCard.SetActive(false);

            _postAskPanel = CreatePanel(HistoryTabBody.transform, "PersonalPostAskPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -290f), new Vector2(0f, -162f), new Color(0.05f, 0.12f, 0.20f, 0.96f));
            // The words of a lot are long, and the end of them tells two lots apart, so the button has the row for itself.
            _postTarget = NewChoiceList(CreateRow(_postAskPanel.transform, "PostAskTargetRow", -32f, -4f), "PostTargetChoices", RefreshPersonalPostPricingAssistant);
            var postInputsRow = CreateRow(_postAskPanel.transform, "PostAskInputsRow", -64f, -36f);
            _postPriceInput = CreateMiniInput(postInputsRow, "Price cr", "250");
            _postPriceInput.onValueChanged.AddListener(_ => RefreshPersonalPostPricingAssistant());
            _postDaysInput = CreateMiniInput(postInputsRow, "Days", "7");
            _postUndercutBtn = CreateButton(postInputsRow, "UNDERCUT ASK", new Color(0.14f, 0.50f, 0.36f), () => ApplyPersonalPostPresetForTests("undercut"));
            _postUndercutBtnLbl = _postUndercutBtn.GetComponentInChildren<Text>();
            _postMatchAskBtn = CreateButton(postInputsRow, "MATCH ASK", new Color(0.16f, 0.38f, 0.52f), () => ApplyPersonalPostPresetForTests("match_ask"));
            _postMatchAskBtnLbl = _postMatchAskBtn.GetComponentInChildren<Text>();
            _postMatchBidBtn = CreateButton(postInputsRow, "MATCH BID", new Color(0.46f, 0.34f, 0.14f), () => ApplyPersonalPostPresetForTests("match_bid"));
            _postMatchBidBtnLbl = _postMatchBidBtn.GetComponentInChildren<Text>();
            _postSubmitBtn = CreateConfirmButton(
                postInputsRow,
                "Post Ask",
                "CONFIRM POST",
                new Color(0.16f, 0.54f, 0.42f),
                onFirstClickPreview: () =>
                {
                    string problem = PostWordProblem();
                    if (_historyOutputText != null)
                        _historyOutputText.text = problem.Length > 0
                            ? $"<color=#FFAA55>Cannot post: {problem}</color>"
                            : $"<color=#FFCC66>Click CONFIRM POST to submit your personal listing (+market/post): it {MushProtocol.EscapeUnityRichText(PostNames())}.</color>";
                },
                sends: PersonalPostCommand,
                onSent: () => OnBoardRefreshRequested?.Invoke(),
                names: PostNames);
            var postOtcRow = CreateRow(_postAskPanel.transform, "PostAskOtcRow", -96f, -68f);
            _postPrivateToInput = CreateMiniInput(postOtcRow, "Private to=", string.Empty);
            _postMarketVenueInput = CreateMiniInput(postOtcRow, "Venue market=", string.Empty);
            _postPricingHintText = CreateText(_postAskPanel.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.72f, 0.94f, 0.98f));
            FitWords(_postPricingHintText);
            SetRect(_postPricingHintText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 4f), new Vector2(-10f, 28f));
            _postAskPanel.SetActive(false);

            // Wave NX: Player Buy Bid (`+market/bid`) composer
            _postBidPanel = CreatePanel(HistoryTabBody.transform, "PersonalPostBidPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -258f), new Vector2(0f, -162f), new Color(0.05f, 0.13f, 0.22f, 0.96f));
            var bidInputsRow = CreateRow(_postBidPanel.transform, "PostBidInputsRow", -32f, -4f);
            _bidGoodBtn = CreateButton(bidInputsRow, $"Good: {BidCommodityGoods[0].label}", new Color(0.16f, 0.36f, 0.48f), () =>
            {
                _selectedBidGoodIndex = (_selectedBidGoodIndex + 1) % BidCommodityGoods.Length;
                RefreshPersonalBidEscrowPreview();
            });
            _bidGoodBtnLbl = _bidGoodBtn.GetComponentInChildren<Text>();
            _bidQtyInput = CreateMiniInput(bidInputsRow, "Qty", "10");
            _bidQtyInput.onValueChanged.AddListener(_ => RefreshPersonalBidEscrowPreview());
            _bidPriceInput = CreateMiniInput(bidInputsRow, "Price cr", "200");
            _bidPriceInput.onValueChanged.AddListener(_ => RefreshPersonalBidEscrowPreview());
            _bidDaysInput = CreateMiniInput(bidInputsRow, "Days", "7");
            _bidVaultLbl = CreateText(bidInputsRow, "Into: Locker", 11, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            _bidSubmitBtn = CreateConfirmButton(
                bidInputsRow,
                "Post Bid",
                "CONFIRM BID",
                new Color(0.16f, 0.50f, 0.58f),
                onFirstClickPreview: () =>
                {
                    long escrowMinor = BidEscrowMinor();
                    if (_historyOutputText != null)
                        _historyOutputText.text = string.Format(
                            CultureInfo.InvariantCulture,
                            "<color=#FFCC66>Click CONFIRM BID to post your buy bid (+market/bid): it holds {0:0.00}cr for the bid, and pays a listing fee of {1:0.00}cr.</color>",
                            escrowMinor / 100m,
                            TacSimTradeAndShipState.PersonalListingFeeMinor(escrowMinor) / 100m);
                },
                sends: () =>
                {
                    ulong vid = ResolveBidLockerVaultId();
                    if (vid == 0UL) return null;
                    if (_bidQtyInput == null || !int.TryParse(_bidQtyInput.text.Trim(), out int q) || q < 1) return null;
                    int d = _bidDaysInput != null && int.TryParse(_bidDaysInput.text.Trim(), out int pd) && pd > 0 ? pd : 7;
                    string to = _bidPrivateToInput != null ? _bidPrivateToInput.text : string.Empty;
                    string venue = _bidVenueInput != null ? _bidVenueInput.text : string.Empty;
                    string cmd = TacSimEconomyParsers.FormatPersonalBidCommand(BidCommodityGoods[_selectedBidGoodIndex].code, q, CreditsIn(_bidPriceInput), vid, d, to, venue);
                    return cmd;
                },
                onSent: () => OnBoardRefreshRequested?.Invoke());
            var bidOtcRow = CreateRow(_postBidPanel.transform, "PostBidOtcRow", -64f, -36f);
            _bidPrivateToInput = CreateMiniInput(bidOtcRow, "Private to=", string.Empty);
            _bidPrivateToInput.onValueChanged.AddListener(_ => RefreshPersonalBidEscrowPreview());
            _bidVenueInput = CreateMiniInput(bidOtcRow, "Venue market=", string.Empty);
            _bidVenueInput.onValueChanged.AddListener(_ => RefreshPersonalBidEscrowPreview());
            _bidEscrowHintText = CreateText(_postBidPanel.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.72f, 0.94f, 0.98f));
            SetRect(_bidEscrowHintText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 4f), new Vector2(-10f, 28f));
            _postBidPanel.SetActive(false);

            // The lots of every vault (CL.39), and the form that makes one (`@inv/crystallize`).
            _lotInspectorPanel = CreatePanel(HistoryTabBody.transform, "VaultLotInspectorPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -296f), new Vector2(0f, -162f), new Color(0.04f, 0.11f, 0.18f, 0.96f));
            var lotBarRow = CreateRow(_lotInspectorPanel.transform, "LotInspectorBarRow", -30f, -2f);
            CreateButton(lotBarRow, "Refresh", new Color(0.16f, 0.42f, 0.54f), () => _lotsFeed.Refresh());
            _crystallizeVaultBtn = CreateButton(lotBarRow, "Cryst: Hold", new Color(0.20f, 0.34f, 0.44f), () =>
            {
                _crystallizeUseLockerVault = !_crystallizeUseLockerVault;
                if (_crystallizeVaultBtnLbl != null)
                    _crystallizeVaultBtnLbl.text = _crystallizeUseLockerVault ? "Cryst: Locker" : "Cryst: Hold";
            });
            _crystallizeVaultBtnLbl = _crystallizeVaultBtn.GetComponentInChildren<Text>();
            _crystallizeGoodInput = CreateMiniInput(lotBarRow, "Good", "metals");
            _crystallizeQtyInput = CreateMiniInput(lotBarRow, "Qty", "5");
            _crystallizeGradeInput = CreateMiniInput(lotBarRow, "Grade", "0");
            _crystallizeSubmitBtn = CreateButton(lotBarRow, "Crystallize", new Color(0.18f, 0.52f, 0.42f), () =>
            {
                ulong vid = ResolveActiveCrystallizeVaultId();
                if (vid == 0UL) return;
                string gSlug = _crystallizeGoodInput != null ? _crystallizeGoodInput.text : "metals";
                int qty = _crystallizeQtyInput != null && int.TryParse(_crystallizeQtyInput.text.Trim(), out int cq) ? cq : 0;
                int grade = _crystallizeGradeInput != null && int.TryParse(_crystallizeGradeInput.text.Trim(), out int cg) ? cg : 0;
                string cmd = TacSimEconomyParsers.FormatInvCrystallizeCommand(vid, gSlug, qty, grade);
                // One press is one lot: the next waits until the list has been read again.
                if (!string.IsNullOrEmpty(cmd) && !_lotsFeed.Awaits("lots")) SendLotAct(cmd);
            });
            _lotInspectorPanel.SetActive(false);

            // The treasury (CL.39): what to pay, and the rows of `port.finance` below it.
            _treasuryDeskPanel = CreatePanel(HistoryTabBody.transform, "TreasuryGovernancePanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -234f), new Vector2(0f, -162f), new Color(0.05f, 0.11f, 0.20f, 0.96f));
            var treasActionRow = CreateRow(_treasuryDeskPanel.transform, "TreasuryComposerRow", -32f, -4f);
            _treasuryFromInput = CreateMiniInput(treasActionRow, "From #", string.Empty);
            _treasuryToInput = CreateMiniInput(treasActionRow, "To #", string.Empty);
            _treasuryAmountInput = CreateMiniInput(treasActionRow, "Credits", "100");
            _treasuryAssetOrForInput = CreateMiniInput(treasActionRow, "Asset/For", string.Empty);
            _treasuryReasonInput = CreateMiniInput(treasActionRow, "Reason", string.Empty);
            CreateButton(treasActionRow, "Refresh", new Color(0.18f, 0.38f, 0.54f), () => _treasuryFeed.Refresh());
            BuildLotsAndTreasury();
            _treasuryDeskPanel.SetActive(false);

            BuildVaults();
            BuildAssets();

            _bookCardsPanel = BuildCardSection(HistoryTabBody.transform, "BookCardsPanel", -294f, -162f, out _bookCardsRoot);
            _bookCardsPanel.SetActive(false);

            _historyQuestBanner = CreatePanel(HistoryTabBody.transform, "HistoryQuestBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -200f), new Vector2(0f, -162f), new Color(0.32f, 0.24f, 0.08f, 0.94f));
            _historyQuestLabel = CreateText(_historyQuestBanner.transform, "[QUEST] 24-WEEK TREND", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.93f, 0.68f));
            SetRect(_historyQuestLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-180f, -2f));
            var hqBtn = CreateButton(_historyQuestBanner.transform, "Load Quest Trend", new Color(0.56f, 0.39f, 0.10f), () => TriggerQuestHistoryTrendForTests());
            SetRect(hqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-172f, 4f), new Vector2(-8f, -4f));
            _historyQuestBanner.SetActive(false);

            _historyOutputText = BuildScrollOutput(HistoryTabBody.transform, "HistoryViewport", -164f, out _historyViewportRect);
            HistoryTabBody.SetActive(false);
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

        private void BuildIndustryTab(Transform parent)
        {
            IndustryTabBody = CreatePanel(parent, "IndustryTabBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -154f), Color.clear);

            var topRow = CreateRow(IndustryTabBody.transform, "WorksStatusRow", -38f, 0f);
            _bayHullInput = CreateMiniInput(topRow, "Ship", string.Empty);
            CreateButton(topRow, "Ship Bay", new Color(0.18f, 0.42f, 0.36f), () => ShowBay(_bayHullInput != null ? _bayHullInput.text : string.Empty));
            CreateButton(topRow, "Core Shop", new Color(0.32f, 0.26f, 0.48f), () => SetCoreShopOpen(!_coreShopOpen));
            CreateButton(topRow, "Ship Mind", new Color(0.28f, 0.30f, 0.50f), () => SetMindAboardOpen(!IsMindAboardOpen));
            CreateButton(topRow, "Posture", new Color(0.20f, 0.38f, 0.50f), () => SetPostureOpen(!IsPostureOpen));
            CreateButton(topRow, "Atlas/Clock", new Color(0.26f, 0.34f, 0.52f), () => SetCorridorAtlasOpen(!IsCorridorAtlasOpen));
            CreateButton(topRow, "Mind Market", new Color(0.32f, 0.24f, 0.50f), () => OpenMindTerminal(MindTerminalTab.Market));
            CreateButton(topRow, "Mind Workshop", new Color(0.26f, 0.26f, 0.50f), () => OpenMindTerminal(MindTerminalTab.Workshop));
            CreateButton(topRow, "Mind Bench", new Color(0.24f, 0.32f, 0.52f), () => SetBenchOpen(!IsBenchOpen));
            CreateButton(topRow, "Operations", new Color(0.26f, 0.30f, 0.48f), () => SetOperationsOpen(!IsOperationsOpen));

            var recipeRow = CreateRow(IndustryTabBody.transform, "WorksRecipesRow", -82f, -44f);
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Refining, "Refining");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Munitions, "Munitions");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Parts, "Parts");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Modules, "Modules");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.LightYard, "Light Yard");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.HeavyYard, "Heavy Yard");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Drydock, "Co-op Yard");

            var orderRow = CreateRow(IndustryTabBody.transform, "OrderEscrowRow", -126f, -88f);
            _industryBatchQtyInput = CreateMiniInput(orderRow, "Qty", "1");
            _industryBatchQtyInput.onValueChanged.AddListener(_ => RebuildIndustryCatalogCards());
            _industryOrgInput = CreateMiniInput(orderRow, "Org (opt)", string.Empty);
            _industryOrgInput.onEndEdit.AddListener(_ => RefreshIndustryCards());
            CreateButton(orderRow, "Refresh Works", new Color(0.16f, 0.36f, 0.48f), RefreshWorks);

            _industryQuestBanner = CreatePanel(IndustryTabBody.transform, "IndustryQuestBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -170f), new Vector2(0f, -132f), new Color(0.32f, 0.24f, 0.08f, 0.94f));
            _industryQuestBannerBg = _industryQuestBanner.GetComponent<Image>();
            _industryQuestLabel = CreateText(_industryQuestBanner.transform, "[QUEST] REFIT DRAY-P", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.94f, 0.72f));
            SetRect(_industryQuestLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-216f, -2f));
            var iqBtn = CreateButton(_industryQuestBanner.transform, "Refit to Prospector", new Color(0.56f, 0.39f, 0.10f), () => TriggerIndustryQuestActionForTests());
            SetRect(iqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-8f, -4f));
            _industryQuestBtnLabel = iqBtn.GetComponentInChildren<Text>();
            _industryQuestBanner.SetActive(false);

            _posturePanel = CreatePanel(IndustryTabBody.transform, "PostureAndRigLaunchPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -170f), new Vector2(0f, -132f), new Color(0.05f, 0.13f, 0.22f, 0.96f));
            var cabRow = CreateRow(_posturePanel.transform, "RigLaunchRow", -32f, -4f);
            CreateButton(cabRow, "Rigs & Cabs", new Color(0.16f, 0.44f, 0.40f), () => OnWorldTabRequested?.Invoke(SceneIntelTab.FieldRigs));
            var slotCycleBtn = CreateButton(cabRow, "Rig 1", new Color(0.26f, 0.30f, 0.44f), () =>
            {
                _autonomyRigSlot = (_autonomyRigSlot % 4) + 1;
                if (_autonomyRigSlotBtnLbl != null) _autonomyRigSlotBtnLbl.text = $"Rig {_autonomyRigSlot}";
            });
            _autonomyRigSlotBtnLbl = slotCycleBtn.GetComponentInChildren<Text>();
            _autonomyLaunchMindInput = CreateMiniInput(cabRow, "Mind", string.Empty);
            _autonomyLaunchOrgInput = CreateMiniInput(cabRow, "Org", string.Empty);
            _autonomyLaunchMindBtn = CreateConfirmButton(
                cabRow,
                "Launch Mind",
                "CONFIRM GO",
                new Color(0.14f, 0.48f, 0.36f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatTvLaunchMindCommand(
                        _autonomyRigSlot,
                        _autonomyLaunchMindInput != null ? _autonomyLaunchMindInput.text : string.Empty,
                        _autonomyLaunchOrgInput != null ? _autonomyLaunchOrgInput.text : string.Empty,
                        commit: false);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter filed:<lic> or draft:<name>" : cmd);
                },
                sends: () => TacSimEconomyParsers.FormatTvLaunchMindCommand(
                        _autonomyRigSlot,
                        _autonomyLaunchMindInput != null ? _autonomyLaunchMindInput.text : string.Empty,
                        _autonomyLaunchOrgInput != null ? _autonomyLaunchOrgInput.text : string.Empty,
                        commit: true));
            _posturePanel.SetActive(false);

            // Wave OK: The atlas, the world clock and the rules packs are read, and the tab shows the server's words.
            _corridorAtlasPanel = CreatePanel(IndustryTabBody.transform, "CorridorAtlasAndClockPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -204f), new Vector2(0f, -132f), new Color(0.06f, 0.12f, 0.23f, 0.96f));
            var corRow = CreateRow(_corridorAtlasPanel.transform, "CorridorAtlasRow", -32f, -4f);
            CreateButton(corRow, "Cycle Route", new Color(0.24f, 0.30f, 0.46f), () =>
            {
                _corridorPresetIndex = (_corridorPresetIndex + 1) % TacSimEconomyParsers.ShippedCorridorPresetIds.Length;
                if (_corridorRouteInput != null)
                    _corridorRouteInput.text = TacSimEconomyParsers.ShippedCorridorPresetIds[_corridorPresetIndex];
            });
            _corridorRouteInput = CreateMiniInput(corRow, "Route", "ceres_stickney");
            _corridorShowBtn = CreateButton(corRow, "Show", new Color(0.18f, 0.36f, 0.50f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatCorridorShowCommand(_corridorRouteInput != null ? _corridorRouteInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _corridorRulesBtn = CreateButton(corRow, "Hazard", new Color(0.46f, 0.28f, 0.16f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatCorridorRulesCommand(_corridorRouteInput != null ? _corridorRouteInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _corridorDomainBtn = CreateButton(corRow, "Domains", new Color(0.28f, 0.26f, 0.48f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatCorridorDomainCommand(_corridorRouteInput != null ? _corridorRouteInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _worldTimeBtn = CreateButton(corRow, "Clock", new Color(0.16f, 0.42f, 0.40f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatWorldTimeShowCommand()));
            _rulesPackListBtn = CreateButton(corRow, "Packs", new Color(0.20f, 0.36f, 0.46f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatRulesPackListCommand()));

            var packRow = CreateRow(_corridorAtlasPanel.transform, "RulesPackRow", -66f, -36f);
            _rulesPackRefInput = CreateMiniInput(packRow, "Pack@v [from]", string.Empty);
            _rulesPackShowBtn = CreateButton(packRow, "Show Pack", new Color(0.22f, 0.38f, 0.48f), () =>
            {
                // The pack, and after it the entry to go on from, as the server's own words name them.
                string[] typed = (_rulesPackRefInput != null ? _rulesPackRefInput.text : string.Empty).Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
                string cmd = TacSimEconomyParsers.FormatRulesPackShowCommand(typed.Length > 0 ? typed[0] : string.Empty, typed.Length > 1 ? typed[1] : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _corridorAtlasPanel.SetActive(false);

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

            BuildOperations();

            _industryOrderCardsPanel = BuildCardSection(IndustryTabBody.transform, "IndustryOrderCardsPanel", -286f, -134f, out _industryOrderCardsRoot);
            _industryOrderCardsPanel.SetActive(false);

            _industryCatalogPanel = BuildCardSection(IndustryTabBody.transform, "IndustryCatalogPanel", -432f, -286f, out _industryCatalogRoot);
            _industryCatalogPanel.SetActive(true);

            _industryOutputText = BuildScrollOutput(IndustryTabBody.transform, "IndustryViewport", -286f, out _industryViewportRect);
            RebuildIndustryCatalogCards();
            UpdateIndustryVerticalLayout();
            IndustryTabBody.SetActive(false);
        }

        private void AddIndustryCategoryButton(Transform parent, TacSimEconomyParsers.IndustryCatalogCategory cat, string label)
        {
            int count = TacSimEconomyParsers.GetIndustryCatalogEntries(cat).Count;
            if (count > 0) label = $"{label} ({count})";
            var btn = CreateButton(parent, label, new Color(0.14f, 0.28f, 0.40f), () =>
            {
                _selectedIndustryCategory = cat;
                RebuildIndustryCatalogCards();
            });
            _industryCatButtons[cat] = btn;
            _industryCatButtonImgs[cat] = btn.GetComponent<Image>();
        }

        private int ResolveIndustryBatchQty()
        {
            if (_industryBatchQtyInput != null &&
                int.TryParse(_industryBatchQtyInput.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int q))
            {
                return Math.Max(1, Math.Min(MostRuns, q));
            }
            return 1;
        }

        private string ResolveIndustryOrg()
        {
            return _industryOrgInput != null ? (_industryOrgInput.text ?? string.Empty).Trim() : string.Empty;
        }

        public void RebuildIndustryCatalogCards()
        {
            if (_industryCatalogRoot == null || _industryCatalogPanel == null) return;
            ClearCardsContainer(_industryCatalogRoot, _industryCatalogPanel);
            _firstCatalogQuoteBtn = null;
            VisibleIndustryCatalogCountSnapshot = 0;
            IndustryCatalogSummarySnapshot = string.Empty;

            foreach (var kv in _industryCatButtonImgs)
            {
                if (kv.Value != null)
                {
                    kv.Value.color = kv.Key == _selectedIndustryCategory
                        ? new Color(0.14f, 0.50f, 0.66f)
                        : new Color(0.14f, 0.28f, 0.40f);
                }
            }

            int batchQty = ResolveIndustryBatchQty();
            var summaryLines = new List<string>();

            _industryCatalogPanel.SetActive(true);
            if (_selectedIndustryCategory == TacSimEconomyParsers.IndustryCatalogCategory.Drydock)
            {
                DrawYard();
            }
            else
            {
                var entries = TacSimEconomyParsers.GetIndustryCatalogEntries(_selectedIndustryCategory);
                VisibleIndustryCatalogCountSnapshot = entries.Count;
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    var row = CreateCardRow(_industryCatalogRoot, $"IndCat_{e.Id}",
                        IsAsked(e.Id) ? AskedRow : e.HeavyYardOnly ? new Color(0.18f, 0.14f, 0.24f, 0.94f) : new Color(0.08f, 0.16f, 0.24f, 0.94f), 44f);
                    string heavyTag = e.HeavyYardOnly ? " [HEAVY]" : string.Empty;
                    string txt = $"{e.Label}{heavyTag} ({WorkWords(e.WorkUnits)})\n{e.InputsSummary} -> {e.OutputSummary}";
                    summaryLines.Add(txt);

                    var lbl = CreateText(row.transform, GoodsByName(txt), 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-100f, -2f));

                    int runs = e.IsYard ? 1 : RunsOf(e.Id, batchQty);
                    var qBtn = CreateButton(row.transform, IsAsked(e.Id) ? "SHOWN" : runs > 1 ? $"QUOTE {runs}x" : "QUOTE", new Color(0.18f, 0.34f, 0.48f), () => AskQuote(e.Id, runs));
                    SetRect(qBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-92f, 5f), new Vector2(-8f, -5f));
                    if (_firstCatalogQuoteBtn == null) _firstCatalogQuoteBtn = qBtn;
                }
            }

            IndustryCatalogSummarySnapshot = string.Join(" | ", summaryLines);
            UpdateIndustryVerticalLayout();
        }

        private static readonly Regex GoodId = new Regex("[a-z][a-z0-9_]+", RegexOptions.Compiled);

        /// <summary>The same words with the catalog's name of a good where they have its id.</summary>
        internal static string GoodsByName(string words) =>
            GoodId.Replace(words, id => TacSimReference.HasGood(id.Value) ? TacSimReference.Text("goods", id.Value, "label") : id.Value);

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

        private void RebuildHistoryChartBars(ParsedPriceHistorySummary summary)
        {
            RenderedChartBarCount = 0;
            if (_historyChartBarsRoot == null) return;
            for (int i = _historyChartBarsRoot.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(_historyChartBarsRoot.GetChild(i).gameObject);
            if (summary == null || summary.RowsNewestFirst.Count == 0) return;

            double min = double.MaxValue, max = double.MinValue;
            int count = Math.Min(24, summary.RowsNewestFirst.Count);
            for (int i = 0; i < count; i++)
            {
                var r = summary.RowsNewestFirst[i];
                if (r.AskMajor.HasValue) { min = Math.Min(min, r.AskMajor.Value); max = Math.Max(max, r.AskMajor.Value); }
                if (r.BidMajor.HasValue) { min = Math.Min(min, r.BidMajor.Value); max = Math.Max(max, r.BidMajor.Value); }
            }
            if (min > max) return;
            double span = Math.Max(0.01, max - min);

            // Oldest -> newest left to right
            for (int i = count - 1; i >= 0; i--)
            {
                var r = summary.RowsNewestFirst[i];
                var col = new GameObject($"WeekCol_{i}", typeof(RectTransform));
                col.transform.SetParent(_historyChartBarsRoot, false);
                var colRt = col.GetComponent<RectTransform>();
                colRt.sizeDelta = new Vector2(10f, 48f);
                var colHlg = col.AddComponent<HorizontalLayoutGroup>();
                colHlg.spacing = 1f;
                colHlg.childAlignment = TextAnchor.LowerCenter;
                colHlg.childControlWidth = true;
                colHlg.childControlHeight = false;
                colHlg.childForceExpandWidth = true;
                colHlg.childForceExpandHeight = false;

                if (r.AskMajor.HasValue)
                {
                    float frac = (float)((r.AskMajor.Value - min) / span);
                    CreateChartBar(col.transform, "AskBar", Mathf.Lerp(8f, 46f, frac), new Color(0.32f, 0.84f, 1f, 0.92f));
                    RenderedChartBarCount++;
                }
                if (r.BidMajor.HasValue)
                {
                    float frac = (float)((r.BidMajor.Value - min) / span);
                    CreateChartBar(col.transform, "BidBar", Mathf.Lerp(8f, 46f, frac), new Color(1f, 0.78f, 0.34f, 0.92f));
                    RenderedChartBarCount++;
                }
            }
        }

        private static void CreateChartBar(Transform parent, string name, float heightPx, Color col)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            var rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(4f, heightPx);
            var img = go.GetComponent<Image>();
            img.color = col;
            img.raycastTarget = false;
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

        // ---- The books: what the feeds brought for the History tab

        private readonly PortFeedPane _booksFeed = new PortFeedPane(TacSimMarketBooks.Feed, BookSections);
        private static readonly string[] BookSections = { "obligations", "my_listings", "my_orders", "my_sales" };
        private readonly PortFeedPane _pricesFeed = new PortFeedPane(TacSimMarketBooks.Feed, "market_history", "order_depth");
        private readonly PortFeedPane _provingFeed = new PortFeedPane("mind.bulk", PortFeedStore.WholeFrame);
        private readonly PortFeedPane _reportFeed = new PortFeedPane("mind.bulk", PortFeedStore.WholeFrame);
        /// <summary>When a time in each list has passed, and the frame that it was reckoned from.</summary>
        private readonly Dictionary<string, (JsonNode Frame, float At)> _askBooksAt = new Dictionary<string, (JsonNode Frame, float At)>(StringComparer.Ordinal);
        private JsonNode _pricesOf;
        private JsonNode _reportOf;
        private GameObject _bookCardsPanel;
        private Transform _bookCardsRoot;
        /// <summary>The views that the tab was last drawn from.</summary>
        private readonly Dictionary<string, PortSectionView> _drawnViews = new Dictionary<string, PortSectionView>(StringComparer.Ordinal);

        /// <summary>Asks for the sections that the open tab shows. It may run in every frame.</summary>
        public void FollowFeeds(PortFeedStore feeds, TradeTerminalTab? tab)
        {
            _feedsHere = feeds;
            bool books = tab == TradeTerminalTab.History;
            _booksFeed.Follow(books, feeds);
            FollowTreasury(feeds, tab == TradeTerminalTab.History);
            FollowVaults(feeds, tab == TradeTerminalTab.History);
            FollowAssets(feeds, tab == TradeTerminalTab.History);
            FollowOperations(feeds, tab == TradeTerminalTab.Industry);
            foreach (string section in BookSections)
            {
                if (!books || !_askBooksAt.TryGetValue(section, out var next) || Time.unscaledTime < next.At) continue;
                _askBooksAt[section] = (next.Frame, float.MaxValue);
                feeds?.Refresh(TacSimMarketBooks.Feed, section);
            }
            if (_pricesOf == null || _pricesOf.Str("good") != SelectedHistoryGood)
            {
                _pricesOf = JsonNode.NewObject();
                _pricesOf["good"] = JsonNode.FromString(SelectedHistoryGood);
            }
            _pricesFeed.Follow(books, feeds, _pricesOf);
            bool bench = tab == TradeTerminalTab.Industry && IsBenchOpen;
            _provingFeed.Follow(bench, feeds);
            _reportFeed.Follow(bench && _reportOf != null, feeds, _reportOf);
            FollowBay(tab == TradeTerminalTab.Industry, feeds);
            FollowWorks(tab == TradeTerminalTab.Industry, feeds);
            FollowMind(tab == TradeTerminalTab.Industry, feeds);
            FollowYard(tab == TradeTerminalTab.Industry, feeds);
            FollowField(tab == TradeTerminalTab.Industry, feeds);
            FollowJobs(tab == TradeTerminalTab.Jobs, feeds);
        }

        /// <summary>Takes in what the feeds have brought, and draws the open tab again when something in it is new.</summary>
        /// <param name="trade">Whether there is something new of `port.trade` too.</param>
        public void ReadFeeds(bool trade = false)
        {
            bool Fresh(PortFeedPane feed, string section, string key) => FreshView(feed.View(section), key);
            bool FreshView(PortSectionView view, string key)
            {
                if (_drawnViews.TryGetValue(key, out var drawn) && ReferenceEquals(drawn, view)) return false;
                _drawnViews[key] = view;
                return true;
            }
            bool prices = Fresh(_pricesFeed, "market_history", "market_history") | Fresh(_pricesFeed, "order_depth", "order_depth");
            bool books = Fresh(_booksFeed, "obligations", "obligations") | Fresh(_booksFeed, "my_listings", "my_listings") | Fresh(_booksFeed, "my_orders", "my_orders") | Fresh(_booksFeed, "my_sales", "my_sales");
            bool treasury = false;
            foreach (string list in TacSimTreasury.Lists) treasury |= Fresh(_treasuryFeed, list, "treasury/" + list);
            if (treasury) DrawTreasury();
            bool lots = Fresh(_lotsFeed, "lots", "lots");
            if (lots) DrawLots();
            bool titles = Fresh(_titlesFeed, "assets", "assets");
            if (lots | Fresh(_vaultsFeed, "vaults", "vaults") | titles) DrawVaults();
            if (titles) DrawAssets();
            if (Fresh(_grantsFeed, "unit_grants", "unit_grants") | Fresh(_hullsFeed, "hulls", "hulls")) DrawGrants();
            if (Fresh(_operationsFeed, "operations", "operations") | Fresh(_operationHullsFeed, "hulls", "operations/hulls")) DrawOperations();
            bool bench = Fresh(_provingFeed, PortFeedStore.WholeFrame, "proving") | Fresh(_reportFeed, PortFeedStore.WholeFrame, "report");
            if (prices)
            {
                var history = _pricesFeed.View("market_history");
                LatestHistory = history.Data != null ? TacSimMarketBooks.HistoryOf(history.Data, history.Frame, SelectedHistoryGood) : new ParsedPriceHistorySummary();
                var depth = _pricesFeed.View("order_depth");
                LatestMarketDepth = depth.Data != null
                    ? TacSimMarketBooks.DepthOf(depth.Data, SelectedHistoryGood, depth.Frame.Str("venue"))
                    : new ParsedMarketDepthBook();
                DrawHistory();
                DrawDepth();
            }
            if (books)
            {
                foreach (string section in BookSections)
                {
                    if (_sentBookSection == section) _sentBook.Settle(_booksFeed.View(section));
                }
                var debts = _booksFeed.View("obligations").Data;
                _debts = debts != null ? TacSimMarketBooks.DebtsOf(debts) : new List<ParsedDebtCard>();
                var listingsView = _booksFeed.View("my_listings");
                var listings = listingsView.Data;
                var orders = _booksFeed.View("my_orders");
                _lastPersonalMarketDesk = new ParsedPersonalMarketDesk
                {
                    Listings = TacSimMarketBooks.ListingsOf(listings, listingsView.Frame),
                    Quotes = TacSimMarketBooks.OrdersOf(orders.Data),
                    Sales = TacSimMarketBooks.SalesOf(_booksFeed.View("my_sales").Data)
                };
                // A frame tells the time at which it was made, so its times are reckoned once, when it comes. A hint can bring
                // one of the lists alone.
                foreach (string section in BookSections)
                {
                    var view = _booksFeed.View(section);
                    if (view.Frame == null || (_askBooksAt.TryGetValue(section, out var held) && ReferenceEquals(held.Frame, view.Frame))) continue;
                    double? next = TacSimMarketBooks.NextTimeIn(view.Data, view.Frame);
                    _askBooksAt[section] = (view.Frame, next.HasValue ? Time.unscaledTime + (float)next.Value : float.MaxValue);
                }
            }
            // The cards weigh the player's money and the board, which `port.trade` brings.
            if (books || trade) RebuildBookCards();
            if (trade && !prices) DrawDepth();
            // An answer to the list can name the hull that the desk is on, and so the row that it asks for.
            bool bay = Fresh(_bayFeed, TacSimBayDesk.Section, "bay") | Fresh(_bayHullFeed, TacSimBayDesk.Section, "bay of a hull");
            if (bay) _sentBay.Settle(BayView);
            bool mind = Fresh(_mindHullsFeed, TacSimMindBerth.Section, "mind hulls");
            if (mind) _sentMind.Settle(_mindHullsFeed.View(TacSimMindBerth.Section));
            bool works = Fresh(_frontsFeed, "facilities", "facilities") | Fresh(_ordersFeed, "orders", "orders") | Fresh(_recipeFeed, "recipes", "recipes");
            bool shop = Fresh(_coreFeed, "core_shop", "core_shop") | Fresh(_registerFeed, "end_user", "end_user");
            if (works && !IsCollecting) _sentOrder.Settle(_ordersFeed.View("orders"));
            if (shop) _sentCore.Settle(_coreFeed.View("core_shop"));
            if (shop) _sentRegister.Settle(_registerFeed.View("end_user"));
            bool yard = Fresh(_yardFeed, TacSimMindBerth.Section, "yard");
            if (yard) _sentRefit.Settle(_yardFeed.View(TacSimMindBerth.Section));
            bool field = Fresh(_postureFeed, TacSimMindBerth.Section, "posture") | Fresh(_postureFeed, "captives", "captives");
            if (field)
            {
                _sentPosture.Settle(PostureView);
                _sentCaptive.Settle(CaptivesView);
            }
            if (bench || bay || mind || works || shop || yard || field) RefreshIndustryCards();
            bool jobs = false;
            foreach (var (feed, section, sent) in JobSections)
            {
                if (!Fresh(feed, section, "jobs " + section)) continue;
                sent.Settle(feed.View(section));
                jobs = true;
            }
            if (jobs) DrawJobs();
        }

        /// <summary>Turns the tab to this good, and asks for its past prices and its order book.</summary>
        public void ShowGood(string code)
        {
            SelectedHistoryGood = code;
            HighlightGoodButtons(FindHistoryGoodIndex(code));
            if (_booksFeed.IsShown) FollowFeeds(_feedsHere, TradeTerminalTab.History);
            _drawnViews.Remove("market_history");
            ReadFeeds();
            RefreshHistoryLiveStrip();
        }

        private PortFeedStore _feedsHere;

        private void DrawHistory()
        {
            var view = _pricesFeed.View("market_history");
            string good = MushProtocol.EscapeUnityRichText(SelectedHistoryGood);
            if (LatestHistory.RowsNewestFirst.Count == 0)
            {
                bool away = view.Frame != null && view.Frame["port"].IsNull;
                if (_historySparkText != null)
                    _historySparkText.text = view.Notice != null ? MushProtocol.EscapeUnityRichText(view.Notice)
                        : away ? "Past prices are kept at a port. You stand at none."
                        : $"No price history is kept here for <b>{good}</b>.";
                RebuildHistoryChartBars(null);
                RefreshHistoryLiveStrip();
                return;
            }
            if (_historySparkText != null)
            {
                string Average(double? major) => major.HasValue ? string.Format(CultureInfo.InvariantCulture, "  Avg {0:0.00}", major.Value) : string.Empty;
                string port = view.Frame.Str("port_name");
                string signal = string.Empty;
                if (!string.IsNullOrEmpty(LatestHistory.SignalLabel))
                {
                    string color = LatestHistory.SignalKind == "buy" ? "#55EEAA" : LatestHistory.SignalKind == "sell" ? "#FFCC66" : "#88CCEE";
                    signal = $"  ·  <color={color}><b>[{MushProtocol.EscapeUnityRichText(LatestHistory.SignalLabel)}]</b></color>";
                }
                string stale = view.Notice != null ? $"  <color=#FFCC66>{MushProtocol.EscapeUnityRichText(view.Notice)}</color>" : string.Empty;
                _historySparkText.text =
                    $"<color=#66DDFF><b>{MushProtocol.EscapeUnityRichText(LatestHistory.GoodLabel)}{(string.IsNullOrEmpty(port) ? string.Empty : " at " + MushProtocol.EscapeUnityRichText(port))} — 24-WEEK HOUSE SERIES</b></color>{signal}{stale}\n" +
                    $"ASK TREND: <color=#66EEFF><b>{LatestHistory.AskSparkline}</b></color>   Latest: <b>{LatestHistory.LatestAsk}</b>  (Band {LatestHistory.AskRange}{Average(LatestHistory.AskAverageMajor)})\n" +
                    $"BID TREND: <color=#FFCC66><b>{LatestHistory.BidSparkline}</b></color>   Latest: <b>{LatestHistory.LatestBid}</b>  (Band {LatestHistory.BidRange}{Average(LatestHistory.BidAverageMajor)})";
            }
            RebuildHistoryChartBars(LatestHistory);
            RefreshHistoryLiveStrip();
        }

        /// <summary>
        /// The order book of the port here. Of another port nobody knows more than its daily bulletin (Q-53-10), so the card
        /// shows that.
        /// </summary>
        private void DrawDepth()
        {
            if (_historyDepthCard == null || _historyDepthText == null) return;
            var view = _pricesFeed.View("order_depth");
            var trade = _resolveTradeState?.Invoke();
            bool elsewhere = SelectedDepthVenue.Length > 0 && SelectedDepthVenue != (trade?.ActiveVenue ?? string.Empty);
            string good = MushProtocol.EscapeUnityRichText(SelectedHistoryGood.ToUpperInvariant());
            string Head(string venue) =>
                $"<color=#66EECC><b>[PUBLIC DEPTH — {good}{(string.IsNullOrEmpty(venue) ? string.Empty : " @ " + MushProtocol.EscapeUnityRichText(venue.ToUpperInvariant()))}]</b></color> ";
            string Side(string price, int quantity) => string.IsNullOrEmpty(price) ? "none" : $"<b>{MushProtocol.EscapeUnityRichText(price)}</b> ×{quantity}";
            var sb = new StringBuilder(256);
            if (elsewhere)
            {
                var quote = trade?.GetBulletinQuotesForGood(SelectedHistoryGood)?.Find(row => row.Venue == SelectedDepthVenue);
                sb.Append(Head(SelectedDepthVenue));
                sb.Append(quote == null
                    ? "The daily bulletin has nothing on it."
                    : $"From the daily bulletin, {trade.BulletinAgeIcHours} IC hours old.\nAsk {Side(quote.BestAskText, quote.AskQuantity)}  |  Bid {Side(quote.BestBidText, quote.BidQuantity)}");
            }
            else if (!LatestMarketDepth.HasData)
            {
                sb.Append(Head(null)).Append(MushProtocol.EscapeUnityRichText(view.Notice ?? TacSimFeedWords.Unknown));
            }
            else
            {
                var depth = LatestMarketDepth;
                string vwap = depth.TotalDepthQty > 0 && depth.WeightedAvgMinor > 0L
                    ? string.Format(CultureInfo.InvariantCulture, " · Depth: {0} units (VWAP {1:0.00}cr)", depth.TotalDepthQty, depth.WeightedAvgMinor / 100m)
                    : depth.Levels.Exists(level => level.Quantity == null) ? $" · Depth: {TacSimFeedWords.Unknown}" : " · No public depth";
                sb.Append(Head(depth.Venue));
                sb.AppendLine($"Last: <b>{depth.LastTradeText}</b> · Band: {depth.BandLoText}..{depth.BandHiText} · {depth.WindowDays}d Vol: <b>{depth.VolumeText}</b>{vwap}{(view.Notice != null ? " · " + MushProtocol.EscapeUnityRichText(view.Notice) : string.Empty)}");
                string Levels(List<ParsedMarketDepthLevel> levels, bool bars)
                {
                    var shown = new List<string>();
                    foreach (var level in levels)
                    {
                        if (shown.Count == 5) break;
                        string bar = bars ? $" <color=#55EEAA>{new string('█', Math.Min(6, Math.Max(1, (int)Math.Round(level.SharePct / 16.0))))}</color>" : string.Empty;
                        shown.Add($"<color=#77DDFF><b>{MushProtocol.EscapeUnityRichText(level.PriceText)}</b></color> ×{level.Quantity?.ToString(CultureInfo.InvariantCulture) ?? TacSimFeedWords.Unknown}{bar} (cum {level.CumulativeQty})");
                    }
                    return string.Join("  |  ", shown);
                }
                string whole = depth.WholeLots > 0 ? $"  |  {depth.WholeLots} sold only whole" : string.Empty;
                sb.Append(depth.Levels.Count > 0 ? $"BOOK: {Levels(depth.Levels, true)}{whole}" : $"<color=#99B8CC>No open public asks on this venue book.</color>{whole}");
                sb.Append(depth.Bids.Count > 0 ? $"\nBIDS: {Levels(depth.Bids, false)}" : "\nBIDS: none");
            }
            _historyDepthText.text = sb.ToString();
            _historyDepthCard.SetActive(true);
            UpdateHistoryVerticalLayout();
        }

        /// <summary>A command from one of the cards, until its section has been read again. Its button says so meanwhile.</summary>
        private readonly TacSimSentWords _sentBook = new TacSimSentWords((_, _) => new List<string>());
        private string _sentBookSends = string.Empty;
        private string _sentBookSection = string.Empty;

        private bool IsBookActOut(string sends) => sends == _sentBookSends && _sentBook.IsOut(_booksFeed.View(_sentBookSection));

        /// <summary>Call it after the command.</summary>
        private void NoteBookActSent(string section, string sends)
        {
            _booksFeed.Refresh();
            if (section != "obligations") OnBoardRefreshRequested?.Invoke();
            var view = _booksFeed.View(section);
            if (view.State != PortSectionState.Data) return;
            _sentBookSection = section;
            _sentBookSends = sends;
            _sentBook.Send(sends, view, () => { });
            RebuildBookCards();
        }

        /// <summary>A button of the books: it asks twice, goes out once, and says so while the answer is on its way.</summary>
        private Button CreateBookButton(Transform card, string section, string label, string confirmLabel, Color bg, string says, string sends)
        {
            bool isOut = IsBookActOut(sends);
            var btn = CreateConfirmButton(card, isOut ? "SENT" : label, confirmLabel, bg,
                says == null ? (Action)null : () => ShowConfirmText(says),
                () => sends,
                () => NoteBookActSent(section, sends));
            btn.interactable = !isOut;
            return btn;
        }

        /// <summary>A reason of the server can be long, so the words get smaller before they are cut.</summary>
        private static void FitWords(Text label)
        {
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 8;
            label.resizeTextMaxSize = label.fontSize;
        }

        /// <summary>The server's reason why a button is off.</summary>
        private static string Because(PortGateButton gate) => string.IsNullOrEmpty(gate.Reason) ? string.Empty : $" — {gate.Reason}";

        /// <summary>What the player owes themselves, the charges that the server takes by itself too.</summary>
        private List<ParsedDebtCard> _debts = new List<ParsedDebtCard>();

        private void RebuildBookCards()
        {
            ClearCardsContainer(_bookCardsRoot, _bookCardsPanel);
            var personalDesk = _lastPersonalMarketDesk ?? new ParsedPersonalMarketDesk();
            ParsedDebtCount = _debts.Count;
            ParsedPersonalListingCount = personalDesk.Listings.Count;
            ParsedOpenQuoteCount = personalDesk.Quotes.Count;
            if (_bookCardsRoot == null || _bookCardsPanel == null) return;
            _bookCardsPanel.SetActive(true);
            UpdateHistoryVerticalLayout();

            void Line(string name, string section, string empty)
            {
                string line = TacSimFeedWords.ListLine(_booksFeed.View(section), empty);
                if (line == null) return;
                var row = CreateCardRow(_bookCardsRoot, name, new Color(0.08f, 0.20f, 0.24f, 0.92f), 26f);
                var text = CreateText(row.transform, line, 11, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.76f, 0.94f, 1f));
                SetRect(text.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
            }

            foreach (var d in _debts)
            {
                var card = CreateCardRow(_bookCardsRoot, $"DebtCard_{d.Id}", d.IsDelinquent ? new Color(0.32f, 0.10f, 0.12f, 0.94f) : new Color(0.10f, 0.18f, 0.28f, 0.94f), 40f);
                var lbl = CreateText(card.transform,
                    $"[{(d.IsDelinquent ? "DELINQUENT" : "DUE")}] Debt #{d.Id} · {d.AmountText} to {d.Creditor}{Because(d.Pay)}",
                    12, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                FitWords(lbl);
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(d.Pay.Offered ? -128f : -10f, -2f));
                if (!d.Pay.Offered) continue;
                var btn = CreateBookButton(card.transform, "obligations", "PAY NOW", "CONFIRM PAY", new Color(0.56f, 0.26f, 0.16f),
                    $"Press again to pay {d.AmountText} for debt #{d.Id}.", d.PayCommand);
                if (!d.Pay.Interactable) btn.interactable = false;
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-120f, 4f), new Vector2(-8f, -4f));
            }
            Line("DebtLine", "obligations", "All clear — no open debts or arrears.");

            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            PersonalListingAuditSummarySnapshot = string.Empty;
            _firstRepriceSuggestedCr = 0;
            _staleListingWithdrawCmds.Clear();
            _listingShowButtons.Clear();
            _openQuoteAcceptCmds.Clear();
            OpenQuotesAuditSummarySnapshot = string.Empty;
            _openQuotesBatchAffordable = true;
            _acceptAllQuotesBtn = null;
            _acceptAllQuotesBtnLbl = null;
            _openQuotesTotalMinor = 0L;
            var auditSummaries = new List<string>(personalDesk.Listings.Count);
            var staleWithdrawBatch = new List<string>(personalDesk.Listings.Count);
            var auditsByListing = new List<(bool hasAudit, TacSimTradeAndShipState.PersonalListingBookAudit audit)>(personalDesk.Listings.Count);
            for (int i = 0; i < personalDesk.Listings.Count; i++)
            {
                var l = personalDesk.Listings[i];
                TacSimTradeAndShipState.PersonalListingBookAudit audit = default;
                bool hasAudit = l.IsOpen && trade != null && trade.TryEvaluatePersonalListingAudit(
                    l.ListingId,
                    l.IsBid,
                    l.GoodCode,
                    l.UnitPriceMinor ?? 0L,
                    l.Venue,
                    out audit);
                auditsByListing.Add((hasAudit, audit));
                if (hasAudit)
                {
                    auditSummaries.Add($"#{l.ListingId}: {audit.BadgeText}");
                    if (audit.IsStale && l.Withdraw.Interactable)
                    {
                        staleWithdrawBatch.Add(l.WithdrawCommand);
                        if (!l.IsBid && audit.SuggestedRepriceCr > 0 && _firstRepriceSuggestedCr == 0)
                        {
                            _firstRepriceSuggestedCr = audit.SuggestedRepriceCr;
                        }
                    }
                }
            }
            for (int s = 0; s < staleWithdrawBatch.Count; s++)
                _staleListingWithdrawCmds.Add(staleWithdrawBatch[s]);
            if (auditSummaries.Count > 0)
                PersonalListingAuditSummarySnapshot = string.Join(" | ", auditSummaries);

            if (staleWithdrawBatch.Count >= 2)
            {
                var batchCard = CreateCardRow(_bookCardsRoot, "StaleListingsBatchCard", new Color(0.32f, 0.16f, 0.10f, 0.96f), 36f);
                var bLbl = CreateText(
                    batchCard.transform,
                    $"[MARKET AUDIT] {staleWithdrawBatch.Count} listings undercut/outbid — withdrawing forfeits listing fees.",
                    11,
                    FontStyle.Bold,
                    TextAnchor.MiddleLeft,
                    new Color(1f, 0.88f, 0.62f));
                SetRect(bLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-196f, -2f));
                string withdrawAll = OneBatch(staleWithdrawBatch);
                _withdrawAllStaleBtn = CreateBookButton(batchCard.transform, "my_listings", WithdrawAllStaleLabel, $"CONFIRM WITHDRAW ({staleWithdrawBatch.Count})", new Color(0.62f, 0.24f, 0.16f), null,
                    withdrawAll);
                SetRect(_withdrawAllStaleBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 4f), new Vector2(-8f, -4f));
            }

            for (int i = 0; i < personalDesk.Listings.Count; i++)
            {
                var l = personalDesk.Listings[i];
                string capListingId = l.ListingId;
                string wCmd = l.WithdrawCommand;
                bool hasAudit = auditsByListing[i].hasAudit;
                var audit = auditsByListing[i].audit;
                Color bgCol = hasAudit
                    ? (audit.IsStale
                        ? new Color(0.30f, 0.16f, 0.10f, 0.95f)
                        : (audit.StatusKind == "top" ? new Color(0.08f, 0.24f, 0.20f, 0.95f) : new Color(0.09f, 0.19f, 0.30f, 0.95f)))
                    : new Color(0.09f, 0.19f, 0.30f, 0.95f);
                var card = CreateCardRow(_bookCardsRoot, $"MyListingCard_{l.ListingId}", bgCol, 40f);
                string tag = l.IsBid ? "MY BID" : "MY ASK";
                string privTag = l.IsPrivate ? " [PRIVATE]" : string.Empty;
                string orgTag = !string.IsNullOrEmpty(l.OrgLabel) ? $" [ORG: {l.OrgLabel}]" : string.Empty;
                string targetHint = hasAudit && audit.IsStale && !l.IsBid && audit.SuggestedRepriceCr > 0
                    ? $" · Target ~{audit.SuggestedRepriceCr}cr"
                    : string.Empty;
                string auditSuffix = hasAudit ? $" · [{audit.BadgeText}]{targetHint}" : string.Empty;
                var lbl = CreateText(card.transform,
                    $"[{tag} #{l.ListingId}]{privTag}{orgTag} {l.ItemName} · {(l.Quantity.HasValue ? l.Quantity.Value.ToString(CultureInfo.InvariantCulture) : TacSimFeedWords.Unknown)} x {l.UnitPriceText} [{l.PortName}] · {l.Standing}{auditSuffix}{Because(l.Withdraw)}",
                    11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
                FitWords(lbl);
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-206f, -2f));
                string showCmd = l.InspectCommand;
                var showBtn = CreateButton(card.transform, "INFO", new Color(0.18f, 0.36f, 0.48f), () => _emitCommand?.Invoke(showCmd));
                SetRect(showBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-200f, 4f), new Vector2(-144f, -4f));
                _listingShowButtons[capListingId] = showBtn;
                if (!l.Withdraw.Offered) continue;
                var btn = CreateBookButton(card.transform, "my_listings", "WITHDRAW", "CONFIRM WITHDRAW", new Color(0.46f, 0.20f, 0.22f),
                    $"Click CONFIRM WITHDRAW to send {wCmd}: it ends the listing and forfeits its fee.", wCmd);
                if (!l.Withdraw.Interactable) btn.interactable = false;
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-140f, 4f), new Vector2(-8f, -4f));
            }

            Line("ListingsLine", "my_listings", "You have nothing listed.");

            long availCreditsMinor = trade != null ? trade.CreditsMinor : 0L;
            // Review B-140: 0 credits is broke (not unknown) once balance telemetry is present.
            bool hasKnownCredits = trade != null && trade.HasCreditBalance;
            long openQuotesTotal = 0L;
            int openQuotesCount = 0;
            for (int i = 0; i < personalDesk.Quotes.Count; i++)
            {
                var q = personalDesk.Quotes[i];
                if (!q.IsOpen) continue;
                openQuotesCount++;
                openQuotesTotal += q.TotalMinor ?? 0L;
                // Nobody pays what they were not told (Q-53-7).
                if (q.TotalMinor.HasValue) _openQuoteAcceptCmds.Add(q.AcceptCommand);
            }
            _openQuotesTotalMinor = openQuotesTotal;
            _openQuotesBatchAffordable = !hasKnownCredits || openQuotesTotal <= availCreditsMinor;

            if (openQuotesCount > 0)
            {
                if (hasKnownCredits && openQuotesTotal > availCreditsMinor)
                {
                    OpenQuotesAuditSummarySnapshot = string.Format(
                        CultureInfo.InvariantCulture,
                        "Open Quotes ({0}): Total {1:0.00}cr · Short {2:0.00}cr ({3:0.00}cr avail)",
                        openQuotesCount,
                        openQuotesTotal / 100m,
                        (openQuotesTotal - availCreditsMinor) / 100m,
                        availCreditsMinor / 100m);
                }
                else
                {
                    string availNote = hasKnownCredits
                        ? string.Format(CultureInfo.InvariantCulture, " · All Affordable ({0:0.00}cr avail)", availCreditsMinor / 100m)
                        : string.Empty;
                    OpenQuotesAuditSummarySnapshot = string.Format(
                        CultureInfo.InvariantCulture,
                        "Open Quotes ({0}): Total {1:0.00}cr{2}",
                        openQuotesCount,
                        openQuotesTotal / 100m,
                        availNote);
                }
            }

            if (openQuotesCount >= 2)
            {
                Color batchCol = _openQuotesBatchAffordable
                    ? new Color(0.08f, 0.28f, 0.24f, 0.96f)
                    : new Color(0.32f, 0.16f, 0.10f, 0.96f);
                var qBatchCard = CreateCardRow(_bookCardsRoot, "OpenQuotesBatchCard", batchCol, 36f);
                var qbLbl = CreateText(
                    qBatchCard.transform,
                    $"[QUOTES AUDIT] {OpenQuotesAuditSummarySnapshot}",
                    11,
                    FontStyle.Bold,
                    TextAnchor.MiddleLeft,
                    _openQuotesBatchAffordable ? new Color(0.72f, 0.98f, 0.86f) : new Color(1f, 0.86f, 0.62f));
                SetRect(qbLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-196f, -2f));
                string initLbl = _openQuotesBatchAffordable
                    ? $"ACCEPT ALL ({openQuotesCount})"
                    : "SHORT CREDITS";
                _acceptAllQuotesBtn = CreateButton(
                    qBatchCard.transform,
                    initLbl,
                    _openQuotesBatchAffordable ? new Color(0.14f, 0.54f, 0.36f) : new Color(0.42f, 0.22f, 0.18f),
                    () => TriggerAcceptAllOpenQuotesForTests());
                _acceptAllQuotesBtnLbl = _acceptAllQuotesBtn.GetComponentInChildren<Text>();
                _acceptAllQuotesBtn.interactable = _openQuotesBatchAffordable && _openQuoteAcceptCmds.Count == openQuotesCount && !IsBookActOut(OneBatch(_openQuoteAcceptCmds));
                if (IsBookActOut(OneBatch(_openQuoteAcceptCmds))) _acceptAllQuotesBtnLbl.text = "SENT";
                _twice.Redrawn(OneBatch(_openQuoteAcceptCmds), OpenQuotesAuditSummarySnapshot, ShowAcceptAllQuotes);
                SetRect(_acceptAllQuotesBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 4f), new Vector2(-8f, -4f));
            }

            foreach (var q in personalDesk.Quotes)
            {
                bool quoteShort = q.IsOpen && hasKnownCredits && q.TotalMinor > availCreditsMinor;
                string affordSuffix = !q.IsOpen || !hasKnownCredits || !q.TotalMinor.HasValue ? string.Empty
                    : quoteShort ? string.Format(CultureInfo.InvariantCulture, " · [SHORT {0:0.00}cr]", (q.TotalMinor.Value - availCreditsMinor) / 100m)
                    : " · [AFFORDABLE]";
                var card = CreateCardRow(_bookCardsRoot, $"OpenQuoteCard_{q.QuoteId}",
                    quoteShort ? new Color(0.30f, 0.16f, 0.10f, 0.95f) : new Color(0.08f, 0.24f, 0.24f, 0.95f), 40f);
                var lbl = CreateText(card.transform,
                    $"[QUOTE #{q.QuoteId}] {q.Summary} · {q.StateText}{affordSuffix}",
                    11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.88f, 0.98f, 0.95f));
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(q.IsOpen ? -136f : -10f, -2f));
                // Nobody pays what they were not told (Q-53-7).
                if (!q.IsOpen || !q.TotalMinor.HasValue) continue;
                var btn = CreateBookButton(card.transform, "my_orders", quoteShort ? "SHORT CREDITS" : "ACCEPT QUOTE", "CONFIRM ACCEPT",
                    quoteShort ? new Color(0.42f, 0.22f, 0.18f) : new Color(0.14f, 0.52f, 0.36f),
                    $"Press again to pay {TacSimMarketBooks.Money(q.TotalMinor.Value)} for quote #{q.QuoteId}.", q.AcceptCommand);
                if (quoteShort) btn.interactable = false;
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-128f, 4f), new Vector2(-8f, -4f));
            }
            Line("OrdersLine", "my_orders", "You have no orders.");

            foreach (var sale in personalDesk.Sales)
            {
                var card = CreateCardRow(_bookCardsRoot, $"SaleCard_{sale.SaleId}", new Color(0.09f, 0.19f, 0.30f, 0.95f), 40f);
                var lbl = CreateText(card.transform, $"[SALE #{sale.SaleId}] {sale.Summary} · waits for its goods{Because(sale.AskAgain)}",
                    11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
                FitWords(lbl);
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(sale.AskAgain.Offered ? -136f : -10f, -2f));
                if (!sale.AskAgain.Offered) continue;
                var btn = CreateBookButton(card.transform, "my_sales", "ASK AGAIN", "CONFIRM ASK", new Color(0.18f, 0.36f, 0.48f),
                    $"Press again to ask again for the hand-over of sale #{sale.SaleId}. It pays nothing.", sale.AskAgainCommand);
                if (!sale.AskAgain.Interactable) btn.interactable = false;
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-128f, 4f), new Vector2(-8f, -4f));
            }
            Line("SalesLine", "my_sales", "No sale of yours waits for its goods.");
        }

        /// <summary>The digest of what the cards of the Industry tab show now. Null when they show nothing.</summary>
        private ulong? _drawnIndustryData;
        /// <summary>How often the Industry tab has drawn its cards.</summary>
        public int IndustryDrawCount { get; private set; }

        /// <summary>Draws the cards of the Industry tab, and leaves them alone when nothing that they draw has changed: a pose in the room is a line too.</summary>
        public void RefreshIndustryCards()
        {
            if (IsShown(IndustryTabBody)) RebuildIndustryOrderCards(onlyIfChanged: true);
        }

        /// <summary>What the bench shows of a feed: the line in its place, and what is in it.</summary>
        private static string DrawnFrom(PortFeedPane feed)
        {
            var view = feed.View(PortFeedStore.WholeFrame);
            return $"{view.Notice}\n{view.Data?.ToJson()}";
        }

        private void RebuildIndustryOrderCards(bool onlyIfChanged = false)
        {
            SettleBooking();
            ulong data = TacSimDrawnData.Digest(
                BayDrawnFrom(), WorksDrawnFrom(), MindDrawnFrom(), YardDrawnFrom(), FieldDrawnFrom(),
                IsBenchOpen ? DrawnFrom(_provingFeed) : null, IsBenchOpen && _reportOf != null ? DrawnFrom(_reportFeed) : null,
                _selectedIndustryCategory, ResolveIndustryOrg(), ResolveIndustryBatchQty(), ResolveBayTarget());
            if (onlyIfChanged && data == _drawnIndustryData) return;
            _drawnIndustryData = data;
            IndustryDrawCount++;
            ClearCardsContainer(_industryOrderCardsRoot, _industryOrderCardsPanel);
            _mindProvingReportNextBtn = null;
            _mindProvingCancelBtns.Clear();
            _mindProvingForgetBtns.Clear();

            if (_industryOrderCardsRoot == null || _industryOrderCardsPanel == null) return;
            if (!_bayFeed.IsShown && !IsPostureOpen && !IsBenchOpen)
            {
                UpdateIndustryVerticalLayout();
                return;
            }

            _industryOrderCardsPanel.SetActive(true);
            UpdateIndustryVerticalLayout();

            _bayActBtns.Clear();
            _bayPickBtns.Clear();
            _bayTexts.Clear();
            if (_selectedIndustryCategory == TacSimEconomyParsers.IndustryCatalogCategory.Drydock)
                RebuildIndustryCatalogCards();
            DrawIndustryDesks();
        }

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

        private void NotifyIndustryConfirm(string command)
        {
            if (_industryOutputText != null)
                _industryOutputText.text = $"<color=#FFCC66>Click again to confirm order: <b>{MushProtocol.EscapeUnityRichText(command)}</b></color>";
        }

        private void HighlightGoodButtons(int selectedIdx)
        {
            int questIdx = FindHistoryGoodIndex(_questHistorySlug);
            for (int i = 0; i < _goodBtnImages.Count; i++)
            {
                if (_goodBtnImages[i] == null) continue;
                if (i == selectedIdx && i == questIdx)
                    _goodBtnImages[i].color = new Color(0.74f, 0.54f, 0.12f, 1f);
                else if (i == selectedIdx)
                    _goodBtnImages[i].color = new Color(0.22f, 0.66f, 0.88f, 1f);
                else if (i == questIdx)
                    _goodBtnImages[i].color = new Color(0.46f, 0.34f, 0.10f, 0.96f);
                else
                    _goodBtnImages[i].color = new Color(0.14f, 0.26f, 0.38f, 0.92f);
            }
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
