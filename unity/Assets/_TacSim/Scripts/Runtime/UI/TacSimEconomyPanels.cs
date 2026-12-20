using System;
using System.Collections.Generic;
using System.Globalization;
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

    /// <summary>
    /// One `+market/history` reply, kept apart from the shared 24-line echo log: a heading plus up to
    /// 24 week rows is 25 lines, so the shared log drops the heading. A heading starts (and resets) the
    /// capture, the week rows after it are appended, and any other line ends it.
    /// </summary>
    public sealed class MarketHistoryReply
    {
        /// <summary>A guard far above the server's 24-week window.</summary>
        public const int MaxLines = 64;

        private readonly List<string> _lines = new List<string>();
        private bool _capturing;

        /// <summary>The last reply: its heading, then its rows, newest first; empty before any reply.</summary>
        public IReadOnlyList<string> Lines => _lines;

        public bool IsCapturing => _capturing;

        /// <summary>Feeds one server line; true when the line belongs to a history reply.</summary>
        public bool Ingest(string rawLine)
        {
            if (string.IsNullOrWhiteSpace(rawLine)) return false;
            string plain = TacSimEconomyPanels.StripRichTags(rawLine);
            if (TacSimEconomyPanels.RxHistoryHeader.IsMatch(plain))
            {
                _lines.Clear();
                _lines.Add(rawLine);
                _capturing = true;
                return true;
            }
            if (!_capturing) return false;
            if (TacSimEconomyPanels.RxHistoryRow.IsMatch(plain))
            {
                if (_lines.Count < MaxLines)
                    _lines.Add(rawLine);
                return true;
            }
            _capturing = false;
            return false;
        }

        public void Clear()
        {
            _lines.Clear();
            _capturing = false;
        }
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
    }

    /// <summary>
    /// Doc 48 (`EX.1`–`EX.8`, `PL.1`–`PL.9`) diegetic uGUI sub-panels inside the Port Terminal:
    /// 1. 24-Week Price History Sparklines, Public Depth, Lockers &amp; Debts (`+market/history`, `+locker`, `+debts`)
    /// 2. Open Jobs, Haulage, Escort, Survey, Retrieval &amp; Crew Terms (`+market/jobs`, `+haul`, `+escort`, `+sortie/crew`)
    /// 3. Port Works, Shipyard Commissioning, Bay Rearm/Repair &amp; Core Shop (`+works`, `+yard`, `+bay`, `+core`, `@facility/list`)
    /// </summary>
    public sealed class TacSimEconomyPanels
    {
        private static readonly string[] SparkBlocks = { "▁", "▂", "▃", "▄", "▅", "▆", "▇", "█" };

        private static readonly string[] CanonicalSurveyIds =
        {
            "ahuna-a",
            "kerwan-f",
            "juling-k",
            "occator-p"
        };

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
            ("torpedo", "Torpedo")
        };

        internal static readonly Regex RxHistoryHeader = new Regex(
            @"House prices of (.+?) here, by IC week, newest first \(\d+\):",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal static readonly Regex RxHistoryRow = new Regex(
            @"^\s*(this IC week|last IC week|\d+\s+IC weeks ago):\s*ask\s+([^,]+),\s*bid\s+(.+)$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        // Review B-158 / B-175: Only strip actual Unity rich-text tags — never delete server command placeholders like `<hull>` or `<qty>`.
        private static readonly Regex RxTagStrip = new Regex(@"</?(?:color(?:=[^>]*)?|b|i|size(?:=[^>]*)?|material(?:=[^>]*)?|quad(?:\s+[^>]*)?)>", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex RxDecimal = new Regex(@"(-?\d+(?:\.\d+)?)", RegexOptions.Compiled);
        private static readonly Regex RxHullDbref = new Regex(@"^#[1-9]\d*$", RegexOptions.Compiled);

        private readonly Font _font;
        private readonly Action<string> _emitCommand;
        private readonly Func<string> _resolveSelectedPort;
        private readonly Func<string> _resolveActiveHullRef;
        private readonly Func<string> _resolveEscortHullRef;
        private readonly Func<TacSimTradeAndShipState> _resolveTradeState;

        public GameObject HistoryTabBody { get; private set; }
        public GameObject JobsTabBody { get; private set; }
        public GameObject IndustryTabBody { get; private set; }

        public string SelectedHistoryGood { get; private set; } = "volatiles";
        public string SelectedHaulGood { get; private set; } = "volatiles";
        public string SelectedSurveyId { get; private set; } = "ahuna-a";
        public ParsedPriceHistorySummary LatestHistory { get; private set; } = new ParsedPriceHistorySummary();

        private int _selectedHaulGoodIndex;
        private int _selectedSurveyIndex;

        /// <summary>The last `+market/history` reply; the HUD feeds it every server line.</summary>
        public MarketHistoryReply HistoryReply { get; } = new MarketHistoryReply();

        // Review B-86: Receipt-paced sequential batch queue so multi-command buttons never
        // collide with the server's 1-pending-authoritative-action-per-actor limit.
        public TacSimBatchCommandQueue BatchQueue { get; } = new TacSimBatchCommandQueue();
        public bool NotifyBatchReceiptForTests() => BatchQueue.NotifyReceipt();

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
        private Button _historyTrendBtn;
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
        private InputField _postTargetInput;
        private InputField _postPriceInput;
        private InputField _postDaysInput;
        private InputField _postPrivateToInput;
        private InputField _postAsOrgInput;
        private InputField _postMarketVenueInput;
        private Text _postPricingHintText;
        private Button _postUndercutBtn;
        private Text _postUndercutBtnLbl;
        private Button _postMatchAskBtn;
        private Text _postMatchAskBtnLbl;
        private Button _postMatchBidBtn;
        private Text _postMatchBidBtnLbl;
        // Wave NX: Player Buy Bid (`+market/bid`), Vault Lot Inspector (`@inv/*`), and Market Directory (`+market/show`, `+market/vendors`)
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
        private bool _bidUseLockerVault = true;
        private Button _bidVaultBtn;
        private Text _bidVaultBtnLbl;
        private Text _bidEscrowHintText;
        private Button _bidSubmitBtn;
        private GameObject _lotInspectorPanel;
        private Transform _lotCardsRoot;
        private Text _lotInspectorHeaderText;
        private InputField _crystallizeGoodInput;
        private InputField _crystallizeQtyInput;
        private InputField _crystallizeGradeInput;
        private bool _crystallizeUseLockerVault;
        private Button _crystallizeVaultBtn;
        private Text _crystallizeVaultBtnLbl;
        private Button _crystallizeSubmitBtn;
        private Button _lotMergeSelectedBtn;
        private Text _lotMergeSelectedBtnLbl;
        private Button _lotHoldQueryBtn;
        private Button _lotLockerQueryBtn;
        private readonly HashSet<string> _selectedMergeLots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _lotUseAskButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _lotInspectButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _lotSplitButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _lotMergeToggleButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _lotDissolveButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private string _armedDissolveLotId = string.Empty;
        private GameObject _marketDirectoryCard;
        private Text _marketDirectoryText;
        private Button _marketVendorsBtn;
        private readonly Dictionary<string, Button> _listingShowButtons = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public ParsedInventoryLotsView LatestInventoryLots { get; private set; } = new ParsedInventoryLotsView();
        public ParsedMarketDirectoryView LatestMarketDirectory { get; private set; } = new ParsedMarketDirectoryView();
        public bool IsPersonalBidOpen => _postBidPanel != null && _postBidPanel.activeSelf;
        public bool IsLotInspectorOpen => _lotInspectorPanel != null && _lotInspectorPanel.activeSelf;
        public string BidEscrowHintSnapshot => _bidEscrowHintText != null ? _bidEscrowHintText.text : string.Empty;
        public string MarketDirectorySnapshot => _marketDirectoryText != null ? _marketDirectoryText.text : string.Empty;
        public int ParsedInventoryLotCount => LatestInventoryLots != null ? LatestInventoryLots.Lots.Count : 0;
        public int ParsedMarketVendorCount => LatestMarketDirectory != null ? LatestMarketDirectory.Vendors.Count : 0;
        // Wave OE: Org Treasury, Escrow Holds, Recurring Obligations & Bilateral Contracts Governance
        private GameObject _treasuryDeskPanel;
        private InputField _treasuryFromInput;
        private InputField _treasuryToInput;
        private InputField _treasuryAmountInput;
        private InputField _treasuryAssetOrForInput;
        private InputField _treasuryReasonInput;
        private Button _treasuryPayBtn;
        private Button _treasuryHoldBtn;
        private readonly Dictionary<string, Button> _treasuryApprovalApproveBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _treasuryApprovalDenyBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _treasuryHoldReleaseBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _treasuryHoldCaptureBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _treasuryObligationReinstateBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _treasuryObligationAdvanceBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _treasuryObligationCancelBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _treasuryContractAcceptBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _treasuryContractAttestBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _treasuryContractSettleBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _treasuryContractCancelBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        public ParsedTreasuryGovernanceDesk LatestTreasuryDesk { get; private set; } = new ParsedTreasuryGovernanceDesk();
        public string TreasuryDeskSummarySnapshot { get; private set; } = string.Empty;
        public bool IsTreasuryDeskOpen => _treasuryDeskPanel != null && _treasuryDeskPanel.activeSelf;
        public int ParsedTreasuryAccountCount => LatestTreasuryDesk != null ? LatestTreasuryDesk.Accounts.Count : 0;
        public int ParsedTreasuryApprovalCount => LatestTreasuryDesk != null ? LatestTreasuryDesk.Approvals.Count : 0;
        public int ParsedTreasuryHoldCount => LatestTreasuryDesk != null ? LatestTreasuryDesk.Holds.Count : 0;
        public int ParsedTreasuryObligationCount => LatestTreasuryDesk != null ? LatestTreasuryDesk.Obligations.Count : 0;
        public int ParsedTreasuryContractCount => LatestTreasuryDesk != null ? LatestTreasuryDesk.Contracts.Count : 0;
        // Wave OF: Fleet Asset Custody, Title Transfer, Upkeep Payer, Vaults & Hull Unit-Grants
        private static readonly string[] StolenVisModes = { "public", "restricted", "covert" };
        private GameObject _fleetCustodyPanel;
        private InputField _custodyObjInput;
        private InputField _custodyPrincipalInput;
        private InputField _custodyDetailInput;
        private InputField _custodyUpkeepInput;
        private InputField _custodyVaultInput;
        private InputField _grantUnitInput;
        private InputField _grantCharInput;
        private int _selectedStolenVisIndex;
        private int _selectedGrantCapIndex;
        private bool _grantDelegableFlag;
        private bool _grantReturnOnlyFlag;
        private Button _custodyStolenVisBtn;
        private Text _custodyStolenVisBtnLbl;
        private Button _custodyTransferBtn;
        private Button _custodyAssignBtn;
        private Button _custodyUpkeepBtn;
        private Button _custodyStolenBtn;
        private Button _custodyWriteoffBtn;
        private Button _custodyDepositBtn;
        private Button _grantCapBtn;
        private Text _grantCapBtnLbl;
        private Button _grantDelegableBtn;
        private Text _grantDelegableBtnLbl;
        private Button _grantReturnOnlyBtn;
        private Text _grantReturnOnlyBtnLbl;
        private Button _grantCheckBtn;
        private Button _grantIssueBtn;
        private readonly Dictionary<string, Button> _custodyVaultCloseBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _custodyVaultWithdrawBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _custodyGrantRevokeBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        public ParsedFleetCustodyDesk LatestFleetCustody { get; private set; } = new ParsedFleetCustodyDesk();
        public string FleetCustodySummarySnapshot { get; private set; } = string.Empty;
        public bool IsFleetCustodyOpen => _fleetCustodyPanel != null && _fleetCustodyPanel.activeSelf;
        public int ParsedFleetAssetCount => LatestFleetCustody != null ? LatestFleetCustody.Assets.Count : 0;
        public int ParsedFleetVaultCount => LatestFleetCustody != null ? LatestFleetCustody.Vaults.Count : 0;
        public int ParsedUnitGrantCount => LatestFleetCustody != null ? LatestFleetCustody.UnitGrants.Count : 0;
        // Wave OG: Industrial Facility Management & Custom Work-Order Workbench (`@facility/*`, `@wo/*`)
        private GameObject _facilityWoPanel;
        private InputField _facTermsIdInput;
        private InputField _facTermsMarginInput;
        private bool _facTermsOwnerOnly;
        private Button _facTermsCustBtn;
        private Text _facTermsCustBtnLbl;
        private Button _facTermsSubmitBtn;
        private InputField _woPackInput;
        private InputField _woRecipeInput;
        private InputField _woFacilityInput;
        private InputField _woQtyInput;
        private InputField _woAccountInput;
        private InputField _woSourceVaultInput;
        private InputField _woDestVaultInput;
        private InputField _woBeneficiaryInput;
        private InputField _woRestampPolicyInput;
        private Button _woDraftSubmitBtn;
        private readonly Dictionary<string, Button> _facReclaimBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _woSubmitBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _woDeliverBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _woRestampBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _woCancelBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        public ParsedFacilityWorkOrderDesk LatestFacilityWorkOrders { get; private set; } = new ParsedFacilityWorkOrderDesk();
        public string FacilityWorkOrderSummarySnapshot { get; private set; } = string.Empty;
        public bool IsFacilityWorkOrderOpen => _facilityWoPanel != null && _facilityWoPanel.activeSelf;
        public int ParsedFacilityCount => LatestFacilityWorkOrders != null ? LatestFacilityWorkOrders.Facilities.Count : 0;
        public int ParsedWorkOrderCount => LatestFacilityWorkOrders != null ? LatestFacilityWorkOrders.WorkOrders.Count : 0;
        // Wave OH: Ore Deposits, Surveys, Claim Trading & Collateral Pledging, Extraction & License Desk
        private static readonly string[] ClaimEnforceActions = { "contest", "release", "suspend", "seize" };
        private GameObject _extractionDeskPanel;
        private InputField _extPlaceInput;
        private InputField _extDepositInput;
        private InputField _extEndpointInput;
        private InputField _extClaimIdInput;
        private InputField _extIssuerInput;
        private InputField _extPrincipalInput;
        private InputField _extContractInput;
        private int _selectedClaimEnforceIndex;
        private Button _extEnforceModeBtn;
        private Text _extEnforceModeBtnLbl;
        private Button _extStartBtn;
        private Button _extCycleBtn;
        private Button _extStopBtn;
        private Button _extSurveyBtn;
        private Button _extClaimTransferBtn;
        private Button _extClaimPledgeBtn;
        private Button _extClaimEnforceBtn;
        public ParsedExtractionDesk LatestExtractionDesk { get; private set; } = new ParsedExtractionDesk();
        public string ExtractionDeskSummarySnapshot { get; private set; } = string.Empty;
        public bool IsExtractionDeskOpen => _extractionDeskPanel != null && _extractionDeskPanel.activeSelf;
        public int ParsedOreDepositCount => LatestExtractionDesk != null ? LatestExtractionDesk.Deposits.Count : 0;
        public int ParsedIndustryClaimCount => LatestExtractionDesk != null ? LatestExtractionDesk.Claims.Count : 0;
        // Wave OI: Wreck Stranded-Lot Salvage, Endpoint Pool/Reservations & Ship-Mind Berth Sealing
        private GameObject _wreckLedgerPanel;
        private InputField _wreckIdInput;
        private InputField _wreckFromEpInput;
        private InputField _wreckLotIdInput;
        private InputField _wreckToEpInput;
        private InputField _invLedgerEpInput;
        private InputField _shipMindLicInput;
        private InputField _shipMindOrgInput;
        private Button _shipMindSealBtn;
        private Button _shipMindUnsealBtn;
        private Button _wreckRecoverBtn;
        private Button _invShowBtn;
        private Button _invResBtn;
        public ParsedWreckAndLedgerDesk LatestWreckAndLedger { get; private set; } = new ParsedWreckAndLedgerDesk();
        public string WreckAndLedgerSummarySnapshot { get; private set; } = string.Empty;
        public bool IsWreckAndLedgerOpen => _wreckLedgerPanel != null && _wreckLedgerPanel.activeSelf;
        public int ParsedWreckSiteCount => LatestWreckAndLedger != null ? LatestWreckAndLedger.WreckSites.Count : 0;
        public int ParsedInvReservationCount => LatestWreckAndLedger != null ? LatestWreckAndLedger.Reservations.Count : 0;
        public bool IsShipMindRefitBlocked => LatestWreckAndLedger != null && LatestWreckAndLedger.ShipMind != null && LatestWreckAndLedger.ShipMind.RefitBlocked;
        // Wave OJ: Ship & Rig Autonomy Posture, Mind-Guided Launch, Rig Cab Boarding, Permissions & Captives
        private GameObject _autonomyCaptivesPanel;
        private int _autonomyRigSlot = 1;
        private Text _autonomyRigSlotBtnLbl;
        private InputField _autonomyLaunchMindInput;
        private InputField _autonomyLaunchOrgInput;
        private Button _autonomyShipReturnBtn;
        private Button _autonomyShipGuardBtn;
        private Button _autonomyShipHoldBtn;
        private Button _autonomyRigGuardBtn;
        private Button _autonomyLaunchMindBtn;
        private Button _autonomyPermsReadBtn;
        private Button _autonomyBayInBtn;
        private Button _autonomyBoardRigBtn;
        private Button _autonomyLeaveRigBtn;
        private Button _autonomyCaptivesBtn;
        private readonly Dictionary<string, Button> _captiveReleaseBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private Button _cabFocusBtn;
        private Button _cabHandoffBtn;
        private Button _acceptRigLoansBtn;
        public ParsedAutonomyAndCaptivesDesk LatestAutonomyDesk { get; private set; } = new ParsedAutonomyAndCaptivesDesk();
        public string AutonomySummarySnapshot { get; private set; } = string.Empty;
        public bool IsAutonomyAndCaptivesOpen => _autonomyCaptivesPanel != null && _autonomyCaptivesPanel.activeSelf;
        public int ParsedRigLoanCount => LatestAutonomyDesk != null ? LatestAutonomyDesk.RigLoans.Count : 0;
        public int ParsedCaptiveCount => LatestAutonomyDesk != null ? LatestAutonomyDesk.Captives.Count : 0;
        public bool HasActiveCabConsole => LatestAutonomyDesk != null && LatestAutonomyDesk.ActiveCabConsole != null;
        // Wave OK: Corridor Hazard Atlas, Direct Physical Asset Vendor Custody Sale & World Clock / Pack Inspector
        private GameObject _corridorAtlasPanel;
        private int _corridorPresetIndex;
        private InputField _corridorRouteInput;
        private InputField _custodySellObjInput;
        private InputField _custodySellVendorInput;
        private InputField _rulesPackRefInput;
        private Button _corridorShowBtn;
        private Button _corridorRulesBtn;
        private Button _corridorDomainBtn;
        private Button _worldTimeBtn;
        private Button _rulesPackListBtn;
        private Button _rulesPackShowBtn;
        private Button _vendorCustodySellBtn;
        private Button _acceptVendorCustodyBtn;
        private Button _inspectVendorCustodyBtn;
        private Button _rulesPackNextPageBtn;
        public ParsedCorridorAtlasAndClockDesk LatestCorridorAtlas { get; private set; } = new ParsedCorridorAtlasAndClockDesk();
        public string CorridorAtlasSummarySnapshot { get; private set; } = string.Empty;
        public bool IsCorridorAtlasOpen => _corridorAtlasPanel != null && _corridorAtlasPanel.activeSelf;
        public bool IsInspectedCorridorInterdicted => LatestCorridorAtlas != null && LatestCorridorAtlas.InterdictedVerdict == "interdicted";
        public bool HasPendingVendorCustodyOffer => LatestCorridorAtlas != null && LatestCorridorAtlas.VendorCustodyOffer != null;
        public int ParsedRulesPackCount => LatestCorridorAtlas != null ? LatestCorridorAtlas.Packs.Count : 0;
        // Wave OL: Mind License Marketplace, Renewals, Peer Resale, Charter Trading & Counter Publishing
        private GameObject _mindMarketPanel;
        private InputField _mindMarketOrgInput;
        private InputField _mindTradeSubjectInput;
        private InputField _mindTradePlayerInput;
        private InputField _mindTradePriceInput;
        private int _mindTradeKindIndex; // 0 = resale, 1 = charter
        private Text _mindTradeKindBtnLbl;
        private InputField _mindPubFiledInput;
        private int _mindPubFormIndex; // 0 = sealed, 1 = open, 2 = open-resale
        private static readonly string[] MindPublishForms = new[] { "sealed", "open", "open-resale" };
        private Text _mindPubFormBtnLbl;
        private InputField _mindPubRoyaltyInput;
        private InputField _mindForkDraftInput;
        private Button _mindListBtn;
        private Button _mindHoldingsBtn;
        private Button _mindTradeOfferBtn;
        private Button _mindTradeCheckBtn;
        private Button _mindPublishBtn;
        private Button _mindForkBtn;
        private Button _mindDetailPayBtn;
        private Button _mindDetailCompleteBtn;
        private Button _mindDetailRefundBtn;
        private Button _mindRenewPayBtn;
        private Button _mindRenewDeclineBtn;
        private readonly Dictionary<string, Button> _mindPrivateAcceptBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        public ParsedMindMarketDesk LatestMindMarket { get; private set; } = new ParsedMindMarketDesk();
        public string MindMarketSummarySnapshot { get; private set; } = string.Empty;
        public bool IsMindMarketOpen => _mindMarketPanel != null && _mindMarketPanel.activeSelf;
        public int ParsedMindListingCount => LatestMindMarket != null ? LatestMindMarket.Listings.Count : 0;
        public int ParsedMindHoldingCount => LatestMindMarket != null ? LatestMindMarket.Holdings.Count : 0;
        public bool HasPendingMindRenewalOffer => LatestMindMarket != null && LatestMindMarket.RenewalOffer != null;
        // Wave OM: Sortie Planning, Presets, Consent Fences, Workpoints, Operations & Station Control
        private GameObject _sortiePlanningPanel;
        private InputField _sortieDraftRevInput;
        private InputField _sortieWpXInput;
        private InputField _sortieWpYInput;
        private InputField _sortiePresetNameInput;
        private int _sortieDutyIndex;
        private static readonly string[] SortieDuties = new[] { "mining", "combat", "recovery" };
        private Text _sortieDutyBtnLbl;
        private InputField _sortieOpRefInput;
        private int _sortieOpSlot = 1;
        private Text _sortieOpSlotBtnLbl;
        private Button _sortiePlansBtn;
        private Button _sortieInvitesBtn;
        private Button _sortieWorkpointBtn;
        private Button _sortieActivateBtn;
        private Button _sortieOpLaunchAllBtn;
        private Button _sortieOpRecoverBtn;
        private Button _sortieOpEndBtn;
        private Button _sortieConsentAcceptBtn;
        private Button _sortieConsentReadyBtn;
        private Button _sortieConsentDeclineBtn;
        private Button _sortieRosterDeactivateBtn;
        private Button _stationDrivingReleaseBtn;
        private Button _stationDrivingCancelBtn;
        public ParsedSortiePlanningAndStationDesk LatestSortiePlanning { get; private set; } = new ParsedSortiePlanningAndStationDesk();
        public string SortiePlanningSummarySnapshot { get; private set; } = string.Empty;
        public bool IsSortiePlanningOpen => _sortiePlanningPanel != null && _sortiePlanningPanel.activeSelf;
        public bool HasSortieConsentFences => LatestSortiePlanning != null && !string.IsNullOrEmpty(LatestSortiePlanning.AcceptFenceCommand);
        public int ParsedSortieDraftCount => LatestSortiePlanning != null ? LatestSortiePlanning.Drafts.Count : 0;
        public int ParsedStationBilletCount => LatestSortiePlanning != null ? LatestSortiePlanning.Billets.Count : 0;
        // Wave ON: Carrier Journeys & Mind Workshop / Registry Filing / Proving / Doctrine Desk
        private GameObject _journeyMindPanel;
        private InputField _journeyCarrierInput;
        private InputField _journeyRouteInput;
        private InputField _journeyLegsInput;
        private InputField _mindDraftInput;
        private InputField _mindSourceInput;
        private InputField _mindRevInput;
        private InputField _mindCharterInput;
        private InputField _mindFiledInput;
        private InputField _mindOpponentInput;
        private InputField _mindClaimHullsInput;
        private InputField _mindClaimTextInput;
        private int _mindProveScenarioIndex = 1; // MUSTER
        private int _mindProveGames = 30;
        private int _mindProveTeamSize = 1;
        private int _mindDoctrineIndex;
        private Text _mindProveScenarioBtnLbl;
        private Text _mindDoctrineBtnLbl;
        private Button _journeyListBtn;
        private Button _journeyPlanBtn;
        private Button _journeyDepartBtn;
        private Button _journeyCommitPlannedBtn;
        private Button _mindWorkshopListBtn;
        private Button _mindNewBtn;
        private Button _mindCheckBtn;
        private Button _mindSaveBtn;
        private Button _mindRateBtn;
        private Button _mindFileBtn;
        private Button _mindCompleteReserveFileBtn;
        private Button _mindUpdateBtn;
        private Button _mindWithdrawBtn;
        private Button _mindClaimBtn;
        private Button _mindProveBtn;
        private Button _mindDoctrineReadBtn;
        private Button _mindProvingReportNextBtn;
        private readonly Dictionary<string, Button> _mindProvingCancelBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        private readonly Dictionary<string, Button> _mindProvingForgetBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        public ParsedJourneyAndMindWorkshopDesk LatestJourneyWorkshop { get; private set; } = new ParsedJourneyAndMindWorkshopDesk();
        public string JourneyWorkshopSummarySnapshot { get; private set; } = string.Empty;
        public bool IsJourneyWorkshopOpen => _journeyMindPanel != null && _journeyMindPanel.activeSelf;
        public int ParsedJourneyCount => LatestJourneyWorkshop != null ? LatestJourneyWorkshop.Journeys.Count : 0;
        public int ParsedMindDraftCount => LatestJourneyWorkshop != null ? LatestJourneyWorkshop.DraftNames.Count : 0;
        public int ParsedMindProvingRunCount => LatestJourneyWorkshop != null ? LatestJourneyWorkshop.ProvingRuns.Count : 0;
        public bool HasPendingReserveFile => LatestJourneyWorkshop != null && !string.IsNullOrEmpty(LatestJourneyWorkshop.PendingReserveFileCommand);
        public bool HasPlannedJourneyCommit => LatestJourneyWorkshop?.JourneyDetail != null && !string.IsNullOrEmpty(LatestJourneyWorkshop.JourneyDetail.CommitDepartCommand);
        // Wave OO: Loss Recovery Loaners (@recovery/*) & Sensor Contacts / Traffic (+contacts, +order/report, @prop/envelopes)
        private GameObject _recoveryContactsPanel;
        private InputField _recoveryTierInput;
        private InputField _contactIdInput;
        private InputField _contactReportRecipientInput;
        private InputField _propEnvelopeSubjectInput;
        private Button _recoveryStatusBtn;
        private Button _recoveryApplyBtn;
        private Button _recoveryReturnBtn;
        private Button _recoveryLoanerLeaseBtn;
        private Button _recoveryLoanerReturnBtn;
        private Button _contactsScanBtn;
        private Button _contactInspectBtn;
        private Button _contactReportBtn;
        private Button _propEnvelopesBtn;
        private readonly Dictionary<string, Button> _envelopeAckBtns = new Dictionary<string, Button>(StringComparer.Ordinal);
        public ParsedRecoveryAndContactsDesk LatestRecoveryAndContacts { get; private set; } = new ParsedRecoveryAndContactsDesk();
        public string RecoveryAndContactsSummarySnapshot { get; private set; } = string.Empty;
        public bool IsRecoveryContactsOpen => _recoveryContactsPanel != null && _recoveryContactsPanel.activeSelf;
        public bool HasActiveRecoveryLoaner => LatestRecoveryAndContacts?.ActiveLoaner != null;
        public int ParsedSensorContactCount => LatestRecoveryAndContacts != null ? LatestRecoveryAndContacts.Contacts.Count : 0;
        public int ParsedPropEnvelopeCount => LatestRecoveryAndContacts != null ? LatestRecoveryAndContacts.Envelopes.Count : 0;
        // Wave OP: Fleet Order of Battle (@formation/*, @force/*) & Declared Operations (@op/*)
        private GameObject _campaignForcesOpsPanel;
        private InputField _forceKindInput;
        private InputField _forceScopeInput;
        private InputField _forceIdInput;
        private InputField _forceParentInput;
        private InputField _forceUnitInput;
        private InputField _opObjectiveInput;
        private InputField _opIdInput;
        private InputField _opTermValueInput;
        private InputField _opJoinTargetInput;
        private InputField _opWithdrawUnitInput;
        private int _opTermFieldIndex = 13; // visibility
        private Text _opTermFieldBtnLbl;
        private Button _formationListBtn;
        private Button _forceCreateBtn;
        private Button _forceAttachBtn;
        private Button _forceDetachBtn;
        private Button _forceAssignBtn;
        private Button _forceReleaseBtn;
        private Button _opListBtn;
        private Button _opDeclareBtn;
        private Button _opSetTermBtn;
        private Button _opActivateBtn;
        private Button _opJoinBtn;
        private Button _opWithdrawBtn;
        private Button _opConcedeBtn;
        private readonly Dictionary<string, Button> _opCardActivateBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _opCardConcedeBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _formationCardDetachBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public ParsedCampaignForcesAndOpsDesk LatestCampaignForcesOps { get; private set; } = new ParsedCampaignForcesAndOpsDesk();
        public string CampaignForcesOpsSummarySnapshot { get; private set; } = string.Empty;
        public bool IsCampaignForcesOpsOpen => _campaignForcesOpsPanel != null && _campaignForcesOpsPanel.activeSelf;
        public int ParsedFormationCount => LatestCampaignForcesOps != null ? LatestCampaignForcesOps.Formations.Count : 0;
        public int ParsedCampaignOperationCount => LatestCampaignForcesOps != null ? LatestCampaignForcesOps.Operations.Count : 0;
        // Wave OQ: Live Refining Profit Analyzer, Corridor Hazard Trade Advisor & Bay Triage Presets
        private bool _profitAdvisorOpen;
        private Button _bayTriageFlightBtn;
        private Button _bayTriageCombatBtn;
        private Button _bayTriageAllBtn;
        private Button _bayTriageClearBtn;
        private Text _bayTriageBudgetLbl;
        private readonly Dictionary<string, Button> _refiningQuoteBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _refiningOrderBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _corridorOppRulesBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _corridorOppPlotBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public List<RefiningMarginRow> LatestRefiningMargins { get; private set; } = new List<RefiningMarginRow>();
        public List<CorridorTradeOpportunity> LatestCorridorTradeOpps { get; private set; } = new List<CorridorTradeOpportunity>();
        public BayTriagePlan LatestBayTriagePlan { get; private set; }
        public string BayTriageBudgetSnapshot { get; private set; } = string.Empty;
        public bool IsProfitAdvisorOpen => _profitAdvisorOpen;
        // Wave OR: Multi-Stage Ore Haul Pipeline & Shipyard/Refit BOM Procurement Calculator
        private string _bomRecipeId = "tv_prospector";
        private int _bomBatches = 1;
        private readonly Dictionary<string, Button> _orePipelineStage1QuoteBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _orePipelineStage1OrderBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _orePipelineStage2QuoteBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _bomShortfallQuoteBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private Button _bomQuoteRecipeBtn;
        private Button _bomOrderRecipeBtn;
        public List<OreHaulPipelineRow> LatestOreHaulPipelines { get; private set; } = new List<OreHaulPipelineRow>();
        public RecipeProcurementPlan LatestBomProcurementPlan { get; private set; }
        public List<RecipeProcurementPlan> LatestTopProcurementPlans { get; private set; } = new List<RecipeProcurementPlan>();
        // Wave OS: Volume-Aware Round-Trip Net Profit Circuits & Co-op Charter Buyout Forecaster
        private int _circuitCrewCount = 1;
        private readonly Dictionary<string, Button> _circuitQuoteOutBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _circuitRulesBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _circuitPlotBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private Button _buyoutRefreshBtn;
        private Button _buyoutSignBtn;
        public List<RoundTripCircuitRow> LatestRoundTripCircuits { get; private set; } = new List<RoundTripCircuitRow>();
        public CoopBuyoutForecast LatestCoopBuyoutForecast { get; private set; }
        // Wave OT: Bay Refit Parts Sourcing Matrix & Strip-vs-Repair Advisor
        private readonly Dictionary<string, Button> _bayStripAdvisorBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _refitPartFitBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _refitPartBuyBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _refitPartCraftBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public BayStripVsRepairPlan LatestBayStripVsRepairPlan { get; private set; }
        public List<BayRefitPartRow> LatestBayRefitParts { get; private set; } = new List<BayRefitPartRow>();
        // Wave OU: Mining Haul & Deposit Yield Advisor + Bay Ordnance & Munitions Restock Planner
        private Button _miningClaimsRefreshBtn;
        private Button _miningClaimPlotBtn;
        private Button _miningClaimRenewBtn;
        private readonly Dictionary<string, Button> _miningOreSurveyBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _miningOreCycleBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _miningOreSmeltBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private Button _munitionsBayRearmBtn;
        private readonly Dictionary<string, Button> _munitionsBuyBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _munitionsCraftBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public MiningYieldAdvisorPlan LatestMiningYieldAdvisor { get; private set; }
        public MunitionsRestockPlan LatestMunitionsRestock { get; private set; }
        // Wave OV: Cargo Portfolio Liquidation & Cross-Port Arbitrage + Port Locker Rent Advisor
        private readonly Dictionary<string, Button> _cargoSellLocalBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _cargoRefineBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _cargoPlotHaulBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private Button _lockerCheckBtn;
        private Button _lockerOpenBtn;
        private Button _lockerDebtsBtn;
        public CargoLiquidationPlan LatestCargoLiquidation { get; private set; }
        public LockerEconomicsAdvisor LatestLockerEconomics { get; private set; }
        // Wave OW: Active Industry Order Queue Aggregator & Local Market-Making Spread Advisor
        private Button _queueRefreshWorksBtn;
        private Button _queueRefreshYardBtn;
        private Button _queuePriorityActionBtn;
        private readonly Dictionary<string, Button> _queueShortfallQuoteBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _mmSpreadDepthBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _mmSpreadHistoryBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public IndustryQueueTrackerPlan LatestIndustryQueueTracker { get; private set; }
        public List<MarketMakerSpreadRow> LatestMarketMakerSpreads { get; private set; } = new List<MarketMakerSpreadRow>();
        // Wave OX: Voyage Pre-Flight Supply Readiness Checklist & Debt Solvency Paydown Planner
        private string _preflightDestPortId = "stickney";
        private bool _preflightRoundTripReserve = true;
        private Button _preflightQuoteFuelBtn;
        private Button _preflightQuoteStoresBtn;
        private Button _preflightInspectBayBtn;
        private Button _preflightRearmBtn;
        private Button _preflightPlotBtn;
        private Button _solvencyRefreshDebtsBtn;
        private Button _solvencyPayPriorityBtn;
        private readonly List<ParsedDebtCard> _lastParsedDebts = new List<ParsedDebtCard>();
        public VoyagePreflightChecklist LatestVoyagePreflight { get; private set; }
        public DebtSolvencyPlan LatestDebtSolvency { get; private set; }
        // Wave OY: Optimal Dense/Bulky Cargo Mix Solver & Haulage Contract Stacking Planner
        private Button _cargoMixPlotBtn;
        private Button _cargoMixRefreshJobsBtn;
        private readonly Dictionary<string, Button> _cargoMixQuoteBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _stackedJobActionBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public OptimalCargoMixPlan LatestOptimalCargoMix { get; private set; }
        public JobAndTradeStackPlan LatestJobAndTradeStack { get; private set; }
        // Wave OZ: Facility Capacity & Work-Order Margin Router + Salvage & Restored Hull Deal Advisor
        private Button _facRouterRefreshFacBtn;
        private Button _facRouterRefreshWoBtn;
        private Button _facRouterPriorityBtn;
        private readonly Dictionary<string, Button> _facRouterShowBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private Button _salvageRefreshClaimsBtn;
        private Button _salvageRefreshForSaleBtn;
        private readonly Dictionary<string, Button> _salvageClaimFileBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _salvageClaimBoxBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _salvageHullPreviewBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _salvageHullBuyBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public FacilityWorkOrderRouterPlan LatestFacilityWorkOrderRouter { get; private set; }
        public SalvagePortfolioAdvisorPlan LatestSalvagePortfolioAdvisor { get; private set; }
        // Wave PA: 3-Port Triangle Trade Loop Finder & 24-Week Price History Mean-Reversion Signal
        private readonly Dictionary<string, Button> _triLoopQuoteBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _triLoopPlotBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _triLoopRulesBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _histScanBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private Button _histSignalRefreshBtn;
        private Button _histSignalDepthBtn;
        private Button _histSignalBuyDipBtn;
        private Button _histSignalSellPeakBtn;
        public List<TriangleTradeLoopRow> LatestTriangleTradeLoops { get; private set; } = new List<TriangleTradeLoopRow>();
        public HistoryPriceSignalPlan LatestHistoryPriceSignal { get; private set; }
        // Wave PB: Crew Payroll & Passage Burn Economics + Governed Core Shop Upgrade & End-User Planner
        private Button _payrollRefreshCrewBtn;
        private Button _payrollRefreshPassagesBtn;
        private Button _payrollBoardPaxBtn;
        private Button _payrollTopUpStoresBtn;
        private Button _coreUpgradeRefreshShopBtn;
        private Button _coreUpgradeRefreshOffersBtn;
        private Button _coreUpgradeCheckEndUserBtn;
        private Button _coreUpgradeApplyEndUserBtn;
        private Button _coreUpgradeQuoteTradeInBtn;
        private Button _coreUpgradeConfirmTradeInBtn;
        private Button _coreUpgradePreviewFitBtn;
        private readonly Dictionary<string, Button> _coreUpgradeTierQuoteBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _coreUpgradeTierOrderBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public CrewPayrollBurnPlan LatestCrewPayrollBurn { get; private set; }
        public CoreUpgradePlannerPlan LatestCoreUpgradePlanner { get; private set; }
        // Wave PC: Ground Mining Prospector Hopper Cycle Planner & Fleet Custody / Bay Readiness Advisor
        private Button _rigCycleDepositsBtn;
        private Button _rigCycleClaimsBtn;
        private Button _rigCycleBayOutBtn;
        private Button _rigCycleAcceptLoanBtn;
        private readonly Dictionary<string, Button> _rigCycleSurveyBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _rigCycleRunBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private Button _fleetReadinessAssetsBtn;
        private Button _fleetReadinessBayBtn;
        private Button _fleetReadinessMindBtn;
        private Button _fleetReadinessRearmBtn;
        private Button _fleetReadinessUnsealPreviewBtn;
        private Button _fleetReadinessUnsealConfirmBtn;
        private Button _fleetReadinessReturnLoanerBtn;
        public MiningRigCyclePlannerPlan LatestMiningRigCyclePlanner { get; private set; }
        public FleetBayReadinessPlan LatestFleetBayReadiness { get; private set; }
        // Wave PD: Personal Order Book Competitiveness Auditor & Field Repair Bale Logistics Planner
        private ParsedPersonalMarketDesk _lastPersonalMarketDesk;
        private Button _personalBookMineBtn;
        private Button _personalBookOrdersBtn;
        private readonly Dictionary<string, Button> _personalBookDepthBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _personalBookWithdrawBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private Button _baleInspectBayBtn;
        private Button _baleTakeBerthBtn;
        private Button _baleReturnBtn;
        private Button _baleQuoteAlloysBtn;
        private Button _baleQuotePartsBtn;
        private Button _baleCraftAlloysBtn;
        private Button _baleCraftPartsBtn;
        public PersonalOrderBookAdvisorPlan LatestPersonalOrderBook { get; private set; }
        public FieldRepairBalePlan LatestFieldRepairBale { get; private set; }
        // Wave PE: Mind License Economics & Active Contract / Escort Risk Advisor
        private Button _mindEconHoldingsBtn;
        private Button _mindEconBrowseBtn;
        private Button _mindEconPriorityBtn;
        private Button _contractPortHaulsBtn;
        private Button _contractPortEscortsBtn;
        private Button _contractPortFindEscortBtn;
        private Button _contractPortPriorityBtn;
        private Button _contractPortCorridorRulesBtn;
        public MindLicenseEconomicsPlan LatestMindLicenseEconomics { get; private set; }
        public ActiveContractPortfolioPlan LatestActiveContractPortfolio { get; private set; }
        // Wave PF: Treasury Liquidity & Governance Action Advisor + Wreck Salvage Recovery Logistics Planner
        private Button _treasuryLiqAccountsBtn;
        private Button _treasuryLiqApprovalsBtn;
        private Button _treasuryLiqObligationsBtn;
        private Button _treasuryLiqPriorityBtn;
        private Button _wreckLogScanBtn;
        private Button _wreckLogVaultsBtn;
        private Button _wreckLogInspectDestBtn;
        private readonly Dictionary<string, Button> _wreckLogListLotsBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public TreasuryLiquidityAdvisorPlan LatestTreasuryLiquidity { get; private set; }
        public WreckRecoveryLogisticsPlan LatestWreckRecoveryLogistics { get; private set; }
        // Wave PG: Dray <-> Prospector Variant Refit Economics & Carrier Journey Departure Readiness Advisor
        private Button _variantRefitBayBtn;
        private Button _variantRefitProspectorBtn;
        private Button _variantRefitStandardBtn;
        private Button _journeyAdvRefreshBtn;
        private Button _journeyAdvShowBtn;
        private Button _journeyAdvCommitBtn;
        public HullVariantRefitAdvisorPlan LatestHullVariantRefit { get; private set; }
        public CarrierJourneyAdvisorPlan LatestCarrierJourneyAdvisor { get; private set; }
        // Wave PH: System-Wide Commodity Spread Matrix & Industrial Supply-Chain Bottleneck Analyzer
        private Button _spreadMatrixRefreshBtn;
        private readonly Dictionary<string, Button> _spreadMatrixDepthBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _spreadMatrixSourceBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private Button _supplyChainTopActionBtn;
        private readonly Dictionary<string, Button> _supplyChainMaterialBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        public CommoditySpreadMatrixPlan LatestCommoditySpreadMatrix { get; private set; }
        public SupplyChainBottleneckPlan LatestSupplyChainBottleneck { get; private set; }
        // Wave PI: Mining Claim Work-Floor & Renewal Cash-Reserve Planner + Multi-Leg Loop Autopilot Sequencer
        private Button _claimReserveRefreshBtn;
        private Button _claimReserveTopActionBtn;
        private Button _claimReserveRenewCommitBtn;
        private Button _loopAutopilotOrdersBtn;
        private Button _loopAutopilotResumeBtn;
        private Button _loopAutopilotQueueAllBtn;
        public ClaimWorkFloorReservePlan LatestClaimWorkFloorReserve { get; private set; }
        public LoopAutopilotSequencePlan LatestLoopAutopilotSequence { get; private set; }
        // Wave PJ: Portfolio Net Worth & Working Capital Ledger + Bay Repair & Refit Cashflow Sequencer
        private Button _netWorthDebtsBtn;
        private Button _netWorthLockerBtn;
        private Button _netWorthMineBtn;
        private Button _netWorthAccountsBtn;
        private Button _refitCashflowBayBtn;
        private Button _refitCashflowOrderBatchBtn;
        public NetWorthAllocationPlan LatestNetWorthAllocation { get; private set; }
        public RefitCashflowSequencePlan LatestRefitCashflowSequence { get; private set; }
        // Wave PK: Bay Workshop Tariff Multiplier Auditor & Order-Book Depth VWAP Slippage Calculator
        private Button _tariffAuditBayBtn;
        private Button _tariffAuditAltBtn;
        private Button _depthSlipRefreshBtn;
        private Button _depthSlipSafeBuyBtn;
        public WorkshopTariffAuditPlan LatestWorkshopTariffAudit { get; private set; }
        public MarketDepthSlippagePlan LatestMarketDepthSlippage { get; private set; }
        // Wave PL: Shipyard Hull Self-Smelt BOM Advisor & Workshop Recipe Throughput (cr/WU) Optimizer
        private Button _hullSmeltQuoteYardBtn;
        private Button _hullSmeltMetalsBtn;
        private Button _worksThroughputQuoteBtn;
        public HullSelfSmeltPlan LatestHullSelfSmelt { get; private set; }
        public WorkshopThroughputPlan LatestWorkshopThroughput { get; private set; }
        // Wave PM: 16-Part Refit Module Craft-vs-Buy Advisor & Multi-Port Fuel Bunkering Economics
        private Button _modCraftQuoteBtn;
        private Button _fuelBunkerBuyFuelBtn;
        private Button _fuelBunkerBuyStoresBtn;
        private Button _fuelBunkerPlanCheapBtn;
        public ModuleCraftVsBuyPlan LatestModuleCraftVsBuy { get; private set; }
        public FuelBunkeringPlan LatestFuelBunkering { get; private set; }
        // Wave PN: Prospector Battery Endurance & Pocket Richness ROI Planner + Relay Entanglement Manufacturing Advisor
        private Button _rigEnduranceSoundBtn;
        private Button _rigEnduranceMineBtn;
        private Button _relayMfgFacilitiesBtn;
        private Button _relayMfgWorkOrdersBtn;
        private Button _relayMfgDepthBtn;
        public RigBatteryEndurancePlan LatestRigBatteryEndurance { get; private set; }
        public RelayManufacturingPlan LatestRelayManufacturing { get; private set; }
        // Wave PO: Rig Lease vs Shipyard Build Break-Even Advisor & Instant Bid vs Personal Ask Net Proceeds Calculator
        private Button _rigLeasePreviewBtn;
        private Button _rigBuildQuoteBtn;
        private Button _bidVsAskMineBtn;
        private Button _bidVsAskDepthBtn;
        public RigLeaseVsBuildPlan LatestRigLeaseVsBuild { get; private set; }
        public BidVsAskNetProceedsPlan LatestBidVsAskProceeds { get; private set; }
        // Wave PP: Polity Customs & Duty Exposure Auditor + Emergency Stockout & Orbital Reach Premium Scanner
        private Button _customsTerritoryBtn;
        private Button _customsLawBtn;
        private Button _customsLicenseBtn;
        private Button _customsClaimsBtn;
        private Button _reachSpikeChartBtn;
        private Button _reachSpikeBulletinBtn;
        private Button _reachSpikePlanBtn;
        public PolityCustomsDutyPlan LatestPolityCustomsDuty { get; private set; }
        public EmergencyReachPremiumPlan LatestEmergencyReachPremium { get; private set; }
        // Wave PQ: Vendor Mill Ore Intake Saturation Tracker + Space Hull Ordnance & Defensive Screen Readiness Planner
        private Button _oreIntakeVendorsBtn;
        private Button _oreIntakeDepthBtn;
        private Button _oreIntakeRefineBtn;
        private Button _spaceOrdBayBtn;
        private Button _spaceOrdBuyBtn;
        private Button _spaceOrdCraftBtn;
        public VendorOreIntakeSaturationPlan LatestVendorOreIntake { get; private set; }
        public SpaceOrdnanceReadinessPlan LatestSpaceOrdnanceReadiness { get; private set; }
        // Wave PR: Orbital Asteroid Cluster Mining & Bloom-Heat Yield Planner + Refit Power-Plant & Mind Core Budget Matrix
        private Button _orbitalMineStatusBtn;
        private Button _orbitalMinePingBtn;
        private Button _orbitalMineAutopilotBtn;
        private Button _plantCoreShopBtn;
        private Button _plantCoreBayBtn;
        private Button _plantCoreQuoteBtn;
        public OrbitalClusterMiningPlan LatestOrbitalClusterMining { get; private set; }
        public RefitPlantAndCoreBudgetPlan LatestRefitPlantAndCore { get; private set; }
        // Wave PS: NPC Hauler Competition Radar + Facility Ownership Upkeep & Mothball Reserve Calculator
        private Button _haulerRadarMarketBtn;
        private Button _haulerRadarChartBtn;
        private Button _haulerRadarPlanBtn;
        private Button _facUpkeepListBtn;
        private Button _facUpkeepOrdersBtn;
        private Button _facUpkeepAccountsBtn;
        public NpcHaulerCompetitionPlan LatestNpcHaulerCompetition { get; private set; }
        public FacilityUpkeepOwnershipPlan LatestFacilityUpkeepOwnership { get; private set; }
        // Wave PT: Surface Mining Site Directory & Bonded Paper Planner + Hull Resale Admission Checklist
        private Button _surfSitesClaimsBtn;
        private Button _surfSitesLicenseBtn;
        private Button _surfSitesPlanBtn;
        private Button _hullResaleAssetsBtn;
        private Button _hullResaleBayBtn;
        private Button _hullResaleCoreBtn;
        public SurfaceMiningSiteDirectoryPlan LatestSurfaceMiningSites { get; private set; }
        public HullResaleReadinessPlan LatestHullResaleReadiness { get; private set; }
        // Wave PU: System Export Faucet Demand Sinks + Surface Landing TWR & Brachistochrone Throttle Optimizer
        private Button _faucetSinkMarketBtn;
        private Button _faucetSinkChartBtn;
        private Button _faucetSinkPlanBtn;
        private Button _landingTwrChartBtn;
        private Button _landingTwrCeresBtn;
        private Button _landingTwrEcoBtn;
        public ExportFaucetDemandSinkPlan LatestExportFaucetSinks { get; private set; }
        public LandingTwrAndThrottlePlan LatestLandingTwrThrottle { get; private set; }
        // Wave PV: Entanglement Relay Service Tariff Economics + Passenger Cabin Berth & Provisions Margin Advisor
        private Button _relayTariffPairBtn;
        private Button _relayTariffStockBtn;
        private Button _relayTariffFleetBtn;
        private Button _paxBerthPassageBtn;
        private Button _paxBerthShipBtn;
        private Button _paxBerthStoresBtn;
        public RelayServiceTariffPlan LatestRelayServiceTariff { get; private set; }
        public PassengerBerthEconomicsPlan LatestPassengerBerthEconomics { get; private set; }
        // Wave PW: Surface Sortie Crew & Tender Support Roster + Port Release Fee, Locker Arrears & Workshop Tariff Advisor
        private Button _sortieCrewTermsBtn;
        private Button _sortieCrewPlansBtn;
        private Button _sortieCrewTvBtn;
        private Button _portSvcBayBtn;
        private Button _portSvcLockerBtn;
        private Button _portSvcPlanBtn;
        public SortieCrewAndSupportPlan LatestSortieCrewSupport { get; private set; }
        public PortServicesAndReleaseFeePlan LatestPortServicesRelease { get; private set; }
        // Wave PX: Ground Combat Munitions Refit Cost Estimator + Co-op Charter Dormancy & Release Forfeit Guard
        private Button _groundMunitionsQuoteBtn;
        private Button _groundMunitionsMarketBtn;
        private Button _groundMunitionsBayBtn;
        private Button _coopDormancyDeskBtn;
        private Button _coopDormancyOrdersBtn;
        private Button _coopDormancyPlanCeresBtn;
        public GroundMunitionsRefitPlan LatestGroundMunitionsRefit { get; private set; }
        public CoopDormancyAndReleaseGuardPlan LatestCoopDormancyGuard { get; private set; }
        // Wave PY: Multi-Port Process Mill Feedstock Arbitrage + Sensor & EW Refit Pod Comparison Advisor
        private Button _millFeedPlanBtn;
        private Button _millFeedDepthBtn;
        private Button _millFeedMarketBtn;
        private Button _sensorEwQuoteBtn;
        private Button _sensorEwBayBtn;
        private Button _sensorEwVendorsBtn;
        public ProcessMillFeedstockPlan LatestProcessMillFeedstock { get; private set; }
        public SensorEwRefitPlan LatestSensorEwRefit { get; private set; }
        // Wave PZ: Bulk Cargo Density Cube-Out vs Weigh-Out Optimizer + Heavy Recovery & Salvage Fleet Comparison Advisor
        private Button _cargoDensShipBtn;
        private Button _cargoDensMarketBtn;
        private Button _cargoDensChartBtn;
        private Button _heavyRecSalvageBtn;
        private Button _heavyRecCrawlerBtn;
        private Button _heavyRecTvBtn;
        public CargoDensityCubeOutPlan LatestCargoDensityCubeOut { get; private set; }
        public HeavyRecoveryFleetPlan LatestHeavyRecoveryFleet { get; private set; }
        // Wave QA: Workshop Labor Tariff Schedule Estimator + Governed Hardware Core Integration & Monthly Die Quota Advisor
        private Button _laborSchedBayBtn;
        private Button _laborSchedQuoteBtn;
        private Button _laborSchedPlanBtn;
        private Button _govCoreShopBtn;
        private Button _govCoreModuleBtn;
        private Button _govCoreMindsBtn;
        public WorkshopLaborSchedulePlan LatestWorkshopLaborSchedule { get; private set; }
        public GovernedCoreDieChainPlan LatestGovernedCoreDieChain { get; private set; }
        // Wave QB: Surface Raider Threat & Raid Director Advisor + Core Drill Richness & Survey Mast Energy Planner
        private Button _raiderThreatChartBtn;
        private Button _raiderThreatTvBtn;
        private Button _raiderThreatSafeBtn;
        private Button _drillEnergyTvBtn;
        private Button _drillEnergySurveyBtn;
        private Button _drillEnergyChartBtn;
        public SurfaceRaiderThreatPlan LatestSurfaceRaiderThreat { get; private set; }
        public CoreDrillAndMastEnergyPlan LatestCoreDrillMastEnergy { get; private set; }
        // Wave QC: Space Interdiction Encounter & Kirkwood Route Threat Advisor + Shipyard Light vs Heavy Hull Commission Scheduler
        private Button _spaceThreatChartBtn;
        private Button _spaceThreatShipBtn;
        private Button _spaceThreatPlanBtn;
        private Button _yardSchedQuoteBtn;
        private Button _yardSchedAlloysBtn;
        private Button _yardSchedPlanBtn;
        public SpaceInterdictionThreatPlan LatestSpaceInterdictionThreat { get; private set; }
        public ShipyardHullCommissionPlan LatestShipyardHullCommission { get; private set; }
        // Wave QD: Ground Weapon Mount Craft-vs-Buyback & Beam Refit Advisor + House Mind & Proving Ground Certification Planner
        private Button _weaponMountTopBtn;
        private Button _weaponMountLaserBtn;
        private Button _weaponMountBayBtn;
        private Button _mindProvingCatalogBtn;
        private Button _mindProvingCoreBtn;
        private Button _mindProvingShipBtn;
        public GroundWeaponMountCraftPlan LatestGroundWeaponMountCraft { get; private set; }
        public ProvingGroundCertificationPlan LatestHouseMindProving { get; private set; }
        // Wave QE: Interplanetary Corridor Matrix & Provisions Endurance Planner + Two-Stage Entanglement Relay Chain & Coverage Planner
        private Button _corridorMatrixChartBtn;
        private Button _corridorMatrixPlanBtn;
        private Button _corridorMatrixShipBtn;
        private Button _relayChainPairBtn;
        private Button _relayChainStockBtn;
        private Button _relayChainFleetBtn;
        public InterplanetaryCorridorMatrixPlan LatestInterplanetaryCorridors { get; private set; }
        public TwoStageRelayChainPlan LatestTwoStageRelayChain { get; private set; }
        // Wave QF: Power Plant Works Production & Refit Economics Advisor + Armor/Walker Cab Endurance & Compute Core Spec Matrix
        private Button _powerPlantTopBtn;
        private Button _powerPlantVehicleBtn;
        private Button _powerPlantBayBtn;
        private Button _cabCoreShopBtn;
        private Button _cabCoreMindsBtn;
        private Button _cabCoreBayBtn;
        public PowerPlantWorksEconomicsPlan LatestPowerPlantWorks { get; private set; }
        public CabAndCoreSpecMatrixPlan LatestCabAndCoreMatrix { get; private set; }
        // Wave QG: Space Ordnance Works Production & Reload Estimator + Corridor Passenger Fare Negotiation & Follow-Up Directory
        private Button _spaceOrdWorksPdBtn;
        private Button _spaceOrdWorksTorpBtn;
        private Button _spaceOrdWorksBayBtn;
        private Button _passengerDirDeskBtn;
        private Button _passengerDirQuestBtn;
        private Button _passengerDirPlanBtn;
        public SpaceOrdnanceWorksPlan LatestSpaceOrdnanceWorks { get; private set; }
        public CorridorPassengerDirectoryPlan LatestCorridorPassengers { get; private set; }
        // Wave QH: Dray-P Vehicle Bay Fit & Surface Sortie Pairing Planner + Combat Hull Armor & Section Consequence Triage
        private Button _bayPairTvBtn;
        private Button _bayPairShipBtn;
        private Button _bayPairCoopBtn;
        private Button _armorMatrixBayBtn;
        private Button _armorMatrixQuoteBtn;
        private Button _armorMatrixCoreBtn;
        public DrayPBayPairingPlan LatestDrayPBayPairings { get; private set; }
        public HullArmorConsequencePlan LatestHullArmorConsequence { get; private set; }
        // Wave QI: Sensor Concealment & ECM/ECCM Detection Range Calculator + Direct-Fire Ballistics Hit-Probability Calculator
        private Button _sensorEcmThermalBtn;
        private Button _sensorEcmFilterBtn;
        private Button _sensorEcmBayBtn;
        private Button _ballisticsBayBtn;
        private Button _ballisticsCannonBtn;
        private Button _ballisticsMissileBtn;
        public SensorEcmConcealmentPlan LatestSensorEcmConcealment { get; private set; }
        public DirectFireBallisticsPlan LatestDirectFireBallistics { get; private set; }
        // Wave QJ: Outer-System Grand Arbitrage & Concord Relief Planner + Five-Port Bunkering, Provisions & Emergency Scarcity Atlas
        private Button _outerArbMarketBtn;
        private Button _outerArbPlanBtn;
        private Button _outerArbBoardsBtn;
        private Button _portAtlasVendorsBtn;
        private Button _portAtlasFuelBtn;
        private Button _portAtlasStoresBtn;
        public OuterSystemArbitragePlan LatestOuterSystemArbitrage { get; private set; }
        public FivePortPriceAtlasPlan LatestFivePortPriceAtlas { get; private set; }
        // Wave QK: Works Refining & Ground Munitions Batch Economics + Co-op First Captain Roster & Vesta Carriers Competition Advisor
        private Button _worksRefiningMetalsBtn;
        private Button _worksRefiningAlloysBtn;
        private Button _worksRefiningHe105Btn;
        private Button _vestaCoopDeskBtn;
        private Button _vestaCoopMarketBtn;
        private Button _vestaCoopChartBtn;
        public WorksRefiningAndAmmoPlan LatestWorksRefiningAndAmmo { get; private set; }
        public CoopFleetAndVestaCompetitionPlan LatestCoopFleetAndVesta { get; private set; }
        // Wave QL: Surface Mining Site Tenure, Block Prospectivity & Customs Duty Atlas + Slack Line Persistent Crew Directory
        private Button _siteTenureChartBtn;
        private Button _siteTenureCommonsBtn;
        private Button _siteTenureOccatorBtn;
        private Button _slackCrewOffersBtn;
        private Button _slackCrewPlansBtn;
        private Button _slackCrewTvBtn;
        public MiningSiteTenureAtlasPlan LatestMiningSiteTenure { get; private set; }
        public SlackLineCrewDirectoryPlan LatestSlackLineCrew { get; private set; }
        // Wave QM: Spacecraft Hull & Landing-Gravity Capability Matrix + Ground Ammunition Damage & Shots-to-Kill Matrix
        private Button _spaceHullShipBtn;
        private Button _spaceHullYardBtn;
        private Button _spaceHullChartBtn;
        private Button _ammoKillBayBtn;
        private Button _ammoKill105Btn;
        private Button _ammoKillMissileBtn;
        public SpacecraftHullComparisonPlan LatestSpacecraftHullComparison { get; private set; }
        public GroundAmmoKillMatrixPlan LatestGroundAmmoKill { get; private set; }
        // Wave QN: Line Tank Refit Variant Blueprint Advisor + Corridor Quest & Progression Roadmap Advisor
        private Button _tankRefitBayBtn;
        private Button _tankRefitEcmBtn;
        private Button _tankRefitLaserBtn;
        private Button _questRoadListBtn;
        private Button _questRoadCoopBtn;
        private Button _questRoadPassageBtn;
        public LineTankVariantRefitPlan LatestLineTankVariantRefit { get; private set; }
        public CorridorQuestRoadmapPlan LatestCorridorQuestRoadmap { get; private set; }
        // Wave QO: Space Combat Mount & Point-Defense Screen Planner + Rig Battery, Core Drill & Survey Mast Sortie Budget
        private Button _spaceScreenShipBtn;
        private Button _spaceScreenPdBtn;
        private Button _spaceScreenTorpBtn;
        private Button _rigEnergyTvBtn;
        private Button _rigEnergyChartBtn;
        private Button _rigEnergySurveyBtn;
        public SpaceCombatMountAndScreenPlan LatestSpaceCombatScreen { get; private set; }
        public RigBatteryAndMastBudgetPlan LatestRigBatteryBudget { get; private set; }
        // Wave QP: Tycho Heavy Recovery & Relay Destruction Risk Advisor + Ground Arena Mobility & Objective Tactical Atlas
        private Button _tychoSpecSalvageBtn;
        private Button _tychoSpecLifterBtn;
        private Button _tychoSpecCrawlerBtn;
        private Button _arenaAtlasBayBtn;
        private Button _arenaAtlasMindsBtn;
        private Button _arenaAtlasCoreBtn;
        public TychoRecoveryAndRelayRiskPlan LatestTychoRecoveryRisk { get; private set; }
        public ArenaMobilityAndObjectivePlan LatestArenaMobilityAtlas { get; private set; }
        // Wave QQ: Malapert Exchange Relay Service Tariff & SLA Analyzer + Occator Rig Lease Pool & Port Facility Capex Atlas
        private Button _relaySlaPairBtn;
        private Button _relaySlaFleetBtn;
        private Button _relaySlaChartBtn;
        private Button _rigLeaseCapexTvBtn;
        private Button _rigLeaseCapexBayBtn;
        private Button _rigLeaseCapexCoopBtn;
        public RelayServiceTariffAndSlaPlan LatestRelayServiceSla { get; private set; }
        public RigLeasePoolAndFacilityCapexPlan LatestRigLeaseCapex { get; private set; }
        // Wave QR: System-Wide Daily Export Demand Sinks Atlas + NPC Port Mill Throughput & Restock Floor Atlas
        private Button _exportSinkMarketBtn;
        private Button _exportSinkBoardsBtn;
        private Button _exportSinkAlloysBtn;
        private Button _portMillVendorsBtn;
        private Button _portMillMetalsBtn;
        private Button _portMillAlloysBtn;
        public SystemExportSinksPlan LatestSystemExportSinks { get; private set; }
        public PortMillThroughputPlan LatestPortMillThroughput { get; private set; }
        // Wave QS: Six-Port Institutional Liquidity & Buyer Solvency Atlas + Six-Port Signatory & Desk NPC Directory
        private Button _orgCapMarketBtn;
        private Button _orgCapVendorsBtn;
        private Button _orgCapChartBtn;
        private Button _portCastVendorsBtn;
        private Button _portCastQuestBtn;
        private Button _portCastPassageBtn;
        public PortOrgLiquidityPlan LatestPortOrgLiquidity { get; private set; }
        public SixPortCastDirectoryPlan LatestSixPortCast { get; private set; }
        // Wave QT: Stock AI Doctrine & Field Pilot Mind Spec Matrix + Space Picket Cast & Proving Safe-Conduct Advisor
        private Button _aiDoctrineMindsBtn;
        private Button _aiDoctrineCoreBtn;
        private Button _aiDoctrineBayBtn;
        private Button _picketCastChartBtn;
        private Button _picketCastShipBtn;
        private Button _picketCastMindsBtn;
        public StockAiDoctrineMatrixPlan LatestStockAiDoctrines { get; private set; }
        public PicketAndProvingScenariosPlan LatestPicketAndProvingScenarios { get; private set; }
        // Wave QU: Outer Solar System Bodies & Frontier Belt Gravity Atlas + Ground Fleet Mobility & Stowage Matrix
        private Button _outerBodiesChartBtn;
        private Button _outerBodiesShipBtn;
        private Button _outerBodiesSurveyBtn;
        private Button _groundMobTvBtn;
        private Button _groundMobChartBtn;
        private Button _groundMobBayBtn;
        public OuterSystemBodiesAtlasPlan LatestOuterSystemBodies { get; private set; }
        public GroundFleetMobilityMatrixPlan LatestGroundFleetMobility { get; private set; }
        // Wave QV: Ship Interior Compartments & Stowage Layout Atlas + Master Goods Density & Cube-Out Reference Table
        private Button _shipInteriorShipBtn;
        private Button _shipInteriorBayBtn;
        private Button _shipInteriorPassageBtn;
        private Button _goodsDensityMarketBtn;
        private Button _goodsDensityBoardsBtn;
        private Button _goodsDensityAlloysBtn;
        public ShipInteriorAndStowagePlan LatestShipInteriorAndStowage { get; private set; }
        public MasterGoodsDensityTablePlan LatestMasterGoodsDensity { get; private set; }
        // Wave QW: Bay Workshop Labor Tariff Schedule + House Mind Envelopes & Commercial Doctrine Profiles Catalog
        private Button _laborTariffBayBtn;
        private Button _laborTariffQuoteBtn;
        private Button _laborTariffMarketBtn;
        private Button _houseMindMindsBtn;
        private Button _houseMindCoreBtn;
        private Button _houseMindBayBtn;
        public WorkshopLaborTariffPlan LatestWorkshopLaborTariff { get; private set; }
        public HouseMindEnvelopesPlan LatestHouseMindEnvelopes { get; private set; }
        // Wave QX: Ground Weapons Cycle-Floor & Heat Lockout Matrix + Malapert Relay Trunk Network Coverage Atlas
        private Button _groundWeaponBayBtn;
        private Button _groundWeaponMarketBtn;
        private Button _groundWeaponHe105Btn;
        private Button _relayTrunkPairBtn;
        private Button _relayTrunkFleetBtn;
        private Button _relayTrunkChartBtn;
        public GroundWeaponCycleMatrixPlan LatestGroundWeaponCycle { get; private set; }
        public RelayTrunkCoveragePlan LatestRelayTrunkCoverage { get; private set; }
        // Wave QY: Surface Extraction Field Terrain & Raid Director Atlas + Governed Core Tiers & Heavy Slipway Gate Atlas
        private Button _fieldTerrainChartBtn;
        private Button _fieldTerrainTvBtn;
        private Button _fieldTerrainCrewBtn;
        private Button _coreGovCoreBtn;
        private Button _coreGovTankBtn;
        private Button _coreGovDrayBtn;
        public SurfaceFieldTerrainPlan LatestSurfaceFieldTerrain { get; private set; }
        public GovernedCoresAndSlipwayPlan LatestGovernedCoresAndSlipway { get; private set; }
        // Wave QZ: 6-DOF Space RCS & Ordnance Magazine Budget Atlas + Works 28-Recipe Complete Manufacturing Catalog
        private Button _spaceRcsShipBtn;
        private Button _spaceRcsBayBtn;
        private Button _spaceRcsMarketBtn;
        private Button _worksCatalogAlloysBtn;
        private Button _worksCatalogTorpedoBtn;
        private Button _worksCatalogPlantBtn;
        public SpaceRcsAndMagazinePlan LatestSpaceRcsAndMagazines { get; private set; }
        public Works28RecipeCatalogPlan LatestWorks28Recipes { get; private set; }
        // Wave RA: Hull Scrap & Part Strip Recovery Calculator + Orbital Cluster Velocity-Match & Claim-Jump Envelope
        private Button _scrapYieldBayBtn;
        private Button _scrapYieldQuoteBtn;
        private Button _scrapYieldSalvageBtn;
        private Button _clusterMatchChartBtn;
        private Button _clusterMatchShipBtn;
        private Button _clusterMatchSurveyBtn;
        public HullScrapAndStripPlan LatestHullScrapAndStrip { get; private set; }
        public OrbitalClusterEnvelopePlan LatestOrbitalClusterMatch { get; private set; }
        private readonly List<string> _lastIndustryEchoLines = new List<string>();
        private int _cachedPostUndercutCr;
        private int _cachedPostMatchAskCr;
        private int _cachedPostMatchBidCr;
        private Transform _debtCardsRoot;
        private GameObject _debtCardsPanel;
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
        private readonly List<string> _lastJobsEchoLines = new List<string>();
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
        private Text _industrySlotsLabel;
        private Text _industryOutputText;
        private GameObject _industryMarginStrip;
        private Text _industryMarginLabel;
        private Button _industryQuoteMaxBtn;
        private Text _industryQuoteMaxBtnLabel;
        private Button _industryOrderMaxBtn;
        private Image _industryOrderMaxBtnImg;
        private Text _industryOrderMaxBtnLabel;
        private string _bestBatchRecipeId = string.Empty;
        private string _bestBatchLabel = string.Empty;
        private int _bestBatchMaxCount;
        private bool _orderMaxArmed;
        private string _firstOrderDeliverCmd = string.Empty;
        private string _firstOrderDeliverLabel = string.Empty;
        private readonly List<string> _firstOrderDeliverAllCmds = new List<string>();
        private readonly List<string> _readyOrderCollectCmds = new List<string>();
        private readonly Dictionary<string, string> _orderCancelCmdByKey = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Button> _orderCancelBtnByKey = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Text> _orderCancelLblByKey = new Dictionary<string, Text>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _orderCancelPastHalfByKey = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private string _armedIndustryCancelKey = string.Empty;
        // Wave NV: Unified 28-Recipe Works & 17-Hull Shipyard Catalog Workbench + Chains + BoM Quote + Commission Stow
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
        private Button _firstCatalogOrderBtn;
        private Button _firstCatalogFundOrgBtn;
        private Button _bomBookQuotedBtn;
        private Button _stowCommissionedBtn;
        private Button _takePrivateAskBtn;
        private readonly List<Button> _firstOrderShortfallBuyBtns = new List<Button>();
        private string _armedCatalogFundId = string.Empty;
        // Wave NW: Bay Workbench selective jobs, drydock/fit/strip/scrap/return & permanent Co-op Drydock
        private readonly List<string> _selectedBayWorkTokens = new List<string>();
        private readonly List<Button> _bayJobToggleBtns = new List<Button>();
        private readonly List<Button> _bayStripCompBtns = new List<Button>();
        private Button _bayOrderSelectedBtn;
        private Button _bayBerthBtn;
        private Button _bayStowBtn;
        private Button _bayReturnBaleBtn;
        private Button _bayScrapBtn;
        private Button _bayFitPartBtn;
        private InputField _bayFitSlotInput;
        private InputField _bayFitPartInput;
        private string _armedBayStripComp = string.Empty;
        private string _armedBayScrapHull = string.Empty;
        private Button _coopDrydockProspectorBtn;
        private Button _coopDrydockStandardBtn;
        private string _armedCoopDrydockVariant = string.Empty;
        private int _firstRepriceSuggestedCr;
        private string _postPricingGoodRef = string.Empty;
        private string _armedWithdrawListingId = string.Empty;
        private bool _armedWithdrawAllStale;
        private readonly List<string> _staleListingWithdrawCmds = new List<string>();
        private readonly List<string> _openQuoteAcceptCmds = new List<string>();
        private bool _openQuotesBatchAffordable = true;
        private bool _acceptAllQuotesArmed;
        private Button _acceptAllQuotesBtn;
        private Text _acceptAllQuotesBtnLbl;
        private long _openQuotesTotalMinor;

        public string PersonalMarketNoticeSnapshot { get; private set; } = string.Empty;

        public int ParsedDebtCount { get; private set; }
        public int ParsedPersonalListingCount { get; private set; }
        public int ParsedOpenQuoteCount { get; private set; }
        public int ParsedJobCardCount { get; private set; }
        public int ParsedActiveCrewCount { get; private set; }
        public int ParsedPassengerCount { get; private set; }
        public int ParsedActiveContractCount { get; private set; }
        public int ParsedIndustryOrderCount { get; private set; }
        public ParsedBayReport LatestBayReport { get; private set; } = new ParsedBayReport();
        public ParsedCoreDesk LatestCoreDesk { get; private set; } = new ParsedCoreDesk();
        public ParsedSalvageDesk LatestSalvageDesk { get; private set; } = new ParsedSalvageDesk();
        public string SalvageDeskSummarySnapshot { get; private set; } = string.Empty;
        private string _salvageContestGround = string.Empty;
        private InputField _salvageTargetInput;
        private InputField _salvageWhoOrPortInput;
        private InputField _salvageFeeInput;
        public string CoreDeskSummarySnapshot { get; private set; } = string.Empty;
        private InputField _coreOfferTargetInput;
        private InputField _coreOfferBuyerInput;
        private InputField _coreOfferPriceInput;
        public ParsedSortieBoard LatestSortieBoard { get; private set; } = new ParsedSortieBoard();
        public int RenderedChartBarCount { get; private set; }
        private RectTransform _industryViewportRect;
        private GameObject _industryQuestBanner;
        private Image _industryQuestBannerBg;
        private Text _industryQuestLabel;
        private Text _industryQuestBtnLabel;
        private string _industryQuestCommand = string.Empty;
        private bool _industryQuestIsWayfinder;
        private bool _industryQuestIsClearHold;
        private bool _industryQuestClosesTradeModal;

        public event Action OnIndustryQuestWayfinderRequested;
        public event Action OnIndustryQuestTurnInDispatched;
        public event Action OnIndustryQuestClearHoldRequested;
        public event Action<string, bool> OnJumpToExchangeRequested;

        private Text _haulGoodBtnLabel;
        private InputField _jobIdInput;
        private InputField _surveyIdInput;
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
        public bool TriggerPostHaulWaveODForTests(bool commit)
        {
            string asOrg = _haulAsOrgInput != null ? _haulAsOrgInput.text.Trim() : string.Empty;
            if (string.IsNullOrEmpty(asOrg) && _hasLatestHaulReadiness && !_latestHaulReadiness.IsReady)
                return false;
            string dest = _resolveSelectedPort != null ? _resolveSelectedPort() : "stickney";
            int qty = ResolveHaulQuantity();
            int fee = ResolveHaulOrEscortFee(250);
            int declared = ResolveHaulDeclaredValueCredits();
            string intoOrg = _haulIntoOrgInput != null ? _haulIntoOrgInput.text.Trim() : string.Empty;
            string cmd = TacSimEconomyParsers.FormatHaulPostCommand(qty, SelectedHaulGood, dest, fee, commit, declared, asOrg, intoOrg);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }
        public bool TriggerPostEscortWaveODForTests(bool commit)
        {
            string mode = SelectedEscortMode;
            string hull = ResolveEscortHullDbref();
            string dest = _resolveSelectedPort != null ? _resolveSelectedPort() : "stickney";
            int fee = ResolveHaulOrEscortFee(300);
            string haulJob = _jobIdInput != null ? _jobIdInput.text.Trim() : string.Empty;
            string asOrg = _haulAsOrgInput != null ? _haulAsOrgInput.text.Trim() : string.Empty;
            string cmd = TacSimEconomyParsers.FormatEscortPostByModeCommand(mode, hull, dest, SelectedEscortFieldSite, haulJob, fee, commit, asOrg);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }
        private InputField _workOrderIdInput;
        private InputField _bayHullInput;
        private InputField _debtIdInput;
        private readonly List<Image> _goodBtnImages = new List<Image>();

        public string QuestHistoryCommodityForTests => _questHistorySlug;
        public string HistorySparkSummarySnapshot => _historySparkText != null ? _historySparkText.text : string.Empty;
        public bool IsHistoryLiveStripVisible => _historyLiveStrip != null && _historyLiveStrip.activeSelf;
        public string HistoryLiveSummarySnapshot => _historyLiveLabel != null ? _historyLiveLabel.text : string.Empty;
        public bool IsHistoryDepthCardVisible => _historyDepthCard != null && _historyDepthCard.activeSelf;
        public string HistoryDepthSummarySnapshot => _historyDepthText != null ? _historyDepthText.text : string.Empty;
        public string CycleDepthVenueForTests()
        {
            _selectedDepthVenueIndex = (_selectedDepthVenueIndex + 1) % DepthVenues.Length;
            if (_depthVenueBtnLbl != null)
                _depthVenueBtnLbl.text = $"Venue: {DepthVenues[_selectedDepthVenueIndex].label}";
            return SelectedDepthVenue;
        }
        public void SetDepthVenueForTests(string venueCode)
        {
            string want = (venueCode ?? string.Empty).Trim().ToLowerInvariant();
            for (int i = 0; i < DepthVenues.Length; i++)
            {
                if (string.Equals(DepthVenues[i].code, want, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedDepthVenueIndex = i;
                    if (_depthVenueBtnLbl != null)
                        _depthVenueBtnLbl.text = $"Venue: {DepthVenues[i].label}";
                    return;
                }
            }
        }
        public bool TriggerHistoryTrendQueryForTests(string goodCode = null)
        {
            if (!string.IsNullOrWhiteSpace(goodCode))
                SelectedHistoryGood = goodCode.Trim().ToLowerInvariant();
            if (_historyTrendBtn == null) return false;
            _historyTrendBtn.onClick.Invoke();
            return true;
        }
        public string CycleJobsVenueForTests()
        {
            _selectedJobsVenueIndex = (_selectedJobsVenueIndex + 1) % DepthVenues.Length;
            if (_jobsVenueBtnLbl != null)
                _jobsVenueBtnLbl.text = $"Board: {DepthVenues[_selectedJobsVenueIndex].label}";
            _emitCommand?.Invoke(TacSimEconomyParsers.FormatMarketJobsCommand(_selectedJobsFilterKind, SelectedJobsVenue));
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
                    _emitCommand?.Invoke(TacSimEconomyParsers.FormatMarketJobsCommand(_selectedJobsFilterKind, SelectedJobsVenue));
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
        public void TriggerPublicDepthQueryForTests()
        {
            string cmd = string.IsNullOrEmpty(SelectedDepthVenue)
                ? $"+market/depth tacsim:{SelectedHistoryGood}"
                : $"+market/depth tacsim:{SelectedHistoryGood} market={SelectedDepthVenue}";
            _emitCommand?.Invoke(cmd);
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
            SelectedHistoryGood = code.Trim().ToLowerInvariant();
            HighlightGoodButtons(FindHistoryGoodIndex(SelectedHistoryGood));
            RefreshHistoryLiveStrip();
        }
        public bool IsIndustryMarginStripVisible => _industryMarginStrip != null && _industryMarginStrip.activeSelf;
        public string IndustryRefiningMarginSnapshot => _industryMarginLabel != null ? _industryMarginLabel.text : string.Empty;
        public string BestBatchRecipeIdSnapshot => _bestBatchRecipeId;
        public int BestBatchMaxCountSnapshot => _bestBatchMaxCount;
        public bool IsOrderMaxBatchVisible => _industryOrderMaxBtn != null && _industryOrderMaxBtn.gameObject.activeSelf;
        public bool IsOrderMaxBatchArmed => _orderMaxArmed;
        public string OrderMaxBatchLabelSnapshot => _industryOrderMaxBtnLabel != null ? _industryOrderMaxBtnLabel.text : string.Empty;
        public string FirstOrderDeliverCommandSnapshot => _firstOrderDeliverCmd;
        public string FirstOrderDeliverLabelSnapshot => _firstOrderDeliverLabel;
        public int ReadyOrderCollectAllCountSnapshot => _readyOrderCollectCmds.Count;
        public string PersonalListingAuditSummarySnapshot { get; private set; } = string.Empty;
        public string OpenQuotesAuditSummarySnapshot { get; private set; } = string.Empty;
        public int OpenQuotesBatchCountSnapshot => _openQuoteAcceptCmds.Count;
        public long OpenQuotesTotalMinorSnapshot => _openQuotesTotalMinor;
        public bool IsAcceptAllQuotesInteractable => _acceptAllQuotesBtn != null && _acceptAllQuotesBtn.interactable;
        public bool IsAcceptAllQuotesArmed => _acceptAllQuotesArmed;
        public string AcceptAllQuotesLabelSnapshot => _acceptAllQuotesBtnLbl != null ? _acceptAllQuotesBtnLbl.text : string.Empty;
        public bool TriggerAcceptAllOpenQuotesForTests()
        {
            if (_openQuoteAcceptCmds.Count < 2 || !_openQuotesBatchAffordable) return false;
            if (!_acceptAllQuotesArmed)
            {
                _acceptAllQuotesArmed = true;
                if (_acceptAllQuotesBtnLbl != null)
                    _acceptAllQuotesBtnLbl.text = $"CONFIRM ACCEPT ({_openQuoteAcceptCmds.Count})";
                return false;
            }
            _acceptAllQuotesArmed = false;
            // Review B-86: Pace batch commands sequentially on server receipts.
            BatchQueue.Enqueue(_openQuoteAcceptCmds, cmd => _emitCommand?.Invoke(cmd));
            if (_acceptAllQuotesBtnLbl != null)
                _acceptAllQuotesBtnLbl.text = $"ACCEPT ALL ({_openQuoteAcceptCmds.Count})";
            return true;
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
        public bool IsWithdrawAllStaleArmedSnapshot => _armedWithdrawAllStale;
        public bool TriggerWithdrawAllStaleListingsForTests()
        {
            if (_staleListingWithdrawCmds.Count < 2) return false;
            if (!_armedWithdrawAllStale)
            {
                _armedWithdrawAllStale = true;
                return true;
            }
            _armedWithdrawAllStale = false;
            // Review B-86: Pace batch withdrawals sequentially on server receipts.
            BatchQueue.Enqueue(_staleListingWithdrawCmds, cmd => _emitCommand?.Invoke(cmd));
            return true;
        }
        public int FirstOrderDeliverAllCountSnapshot => _firstOrderDeliverAllCmds.Count;
        public string IndustryOrdersSummarySnapshot { get; private set; } = string.Empty;
        public bool FirstOrderPayBillInteractableSnapshot { get; private set; } = true;
        public string FirstOrderPayBillLabelSnapshot { get; private set; } = string.Empty;
        public string ArmedIndustryCancelKeySnapshot => _armedIndustryCancelKey;
        public bool TriggerFirstOrderDeliverForTests()
        {
            if (string.IsNullOrEmpty(_firstOrderDeliverCmd)) return false;
            _emitCommand?.Invoke(_firstOrderDeliverCmd);
            return true;
        }
        public bool TriggerFirstOrderDeliverAllForTests()
        {
            if (_firstOrderDeliverAllCmds.Count == 0) return false;
            // Review B-86: Pace multi-input deliveries sequentially on server receipts.
            BatchQueue.Enqueue(_firstOrderDeliverAllCmds, cmd => _emitCommand?.Invoke(cmd));
            return true;
        }
        public bool IsIndustryOrderCancelPastHalfForTests(string orderId, bool isYard = false)
        {
            string key = $"{(isYard ? "yard" : "works")}:{orderId}";
            return _orderCancelPastHalfByKey.TryGetValue(key, out bool pastHalf) && pastHalf;
        }
        public string GetIndustryOrderCancelLabelForTests(string orderId, bool isYard = false)
        {
            string key = $"{(isYard ? "yard" : "works")}:{orderId}";
            return _orderCancelLblByKey.TryGetValue(key, out var lbl) && lbl != null ? lbl.text : string.Empty;
        }
        public bool TriggerIndustryOrderCancelForTests(string orderId, bool isYard = false)
        {
            string key = $"{(isYard ? "yard" : "works")}:{orderId}";
            if (_orderCancelPastHalfByKey.TryGetValue(key, out bool pastHalf) && pastHalf)
                return false;
            if (!_orderCancelCmdByKey.TryGetValue(key, out string cmd) || string.IsNullOrEmpty(cmd))
                return false;
            _orderCancelBtnByKey.TryGetValue(key, out var btn);
            _orderCancelLblByKey.TryGetValue(key, out var lbl);
            return HandleIndustryOrderCancelClick(key, cmd, btn, lbl);
        }
        public bool TriggerCollectAllReadyOrdersForTests()
        {
            if (_readyOrderCollectCmds.Count < 2) return false;
            // Review B-86: Pace batch collections sequentially on server receipts.
            BatchQueue.Enqueue(_readyOrderCollectCmds, cmd => _emitCommand?.Invoke(cmd));
            return true;
        }
        public bool TriggerQuoteMaxBatchForTests()
        {
            if (string.IsNullOrEmpty(_bestBatchRecipeId) || _bestBatchMaxCount < 2) return false;
            _emitCommand?.Invoke($"+works/quote {_bestBatchRecipeId} {_bestBatchMaxCount}");
            return true;
        }
        public bool TriggerOrderMaxBatchForTests()
        {
            if (string.IsNullOrEmpty(_bestBatchRecipeId) || _bestBatchMaxCount < 2) return false;
            if (!_orderMaxArmed)
            {
                _orderMaxArmed = true;
                UpdateOrderMaxButtonVisual();
                NotifyIndustryConfirm($"{_bestBatchLabel} {_bestBatchMaxCount}x batch order");
                return true;
            }
            _orderMaxArmed = false;
            UpdateOrderMaxButtonVisual();
            _emitCommand?.Invoke($"+works/order {_bestBatchRecipeId} {_bestBatchMaxCount}");
            return true;
        }
        public TacSimEconomyParsers.ParsedIndustryQuote LatestIndustryQuote { get; private set; }
        public TacSimEconomyParsers.ParsedCommissionedHull LatestCommissionedHull { get; private set; }
        public TacSimEconomyParsers.ParsedPrivateAskNotice LatestPrivateAskNotice { get; private set; }
        public TacSimEconomyParsers.IndustryCatalogCategory SelectedIndustryCategory => _selectedIndustryCategory;
        public int VisibleIndustryCatalogCountSnapshot { get; private set; }
        public string IndustryCatalogSummarySnapshot { get; private set; } = string.Empty;
        public bool IsFirstCatalogFundOrgInteractable => _firstCatalogFundOrgBtn != null && _firstCatalogFundOrgBtn.interactable;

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
            _armedCatalogFundId = string.Empty;
            RebuildIndustryCatalogCards();
        }

        public bool TriggerFirstCatalogQuoteForTests()
        {
            if (_firstCatalogQuoteBtn == null || !_firstCatalogQuoteBtn.interactable) return false;
            _firstCatalogQuoteBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerFirstCatalogOrderForTests()
        {
            if (_firstCatalogOrderBtn == null || !_firstCatalogOrderBtn.interactable) return false;
            _firstCatalogOrderBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerFirstCatalogFundOrgForTests()
        {
            if (_firstCatalogFundOrgBtn == null || !_firstCatalogFundOrgBtn.interactable) return false;
            _firstCatalogFundOrgBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerBookQuotedForTests()
        {
            if (_bomBookQuotedBtn == null || !_bomBookQuotedBtn.interactable) return false;
            _bomBookQuotedBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerStowCommissionedHullForTests()
        {
            if (_stowCommissionedBtn == null || !_stowCommissionedBtn.interactable) return false;
            _stowCommissionedBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerTakePrivateAskForTests()
        {
            if (_takePrivateAskBtn == null || !_takePrivateAskBtn.interactable) return false;
            _takePrivateAskBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerFirstOrderShortfallBuyForTests(int index = 0)
        {
            if (index < 0 || index >= _firstOrderShortfallBuyBtns.Count) return false;
            var btn = _firstOrderShortfallBuyBtns[index];
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        // Wave NW live button test hooks
        public int BayQuotedJobCountSnapshot => _bayJobToggleBtns.Count;
        public string BayWorkbenchSummarySnapshot { get; private set; } = string.Empty;
        public string CoopDrydockSummarySnapshot { get; private set; } = string.Empty;

        public bool ToggleBayQuotedJobForTests(int index)
        {
            if (index < 0 || index >= _bayJobToggleBtns.Count) return false;
            var btn = _bayJobToggleBtns[index];
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public bool TriggerBayOrderSelectedForTests()
        {
            if (_bayOrderSelectedBtn == null || !_bayOrderSelectedBtn.interactable) return false;
            _bayOrderSelectedBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerBayBerthForTests()
        {
            if (_bayBerthBtn == null || !_bayBerthBtn.interactable) return false;
            _bayBerthBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerBayStowForTests()
        {
            if (_bayStowBtn == null || !_bayStowBtn.interactable) return false;
            _bayStowBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerBayReturnBaleForTests()
        {
            if (_bayReturnBaleBtn == null || !_bayReturnBaleBtn.interactable) return false;
            _bayReturnBaleBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerBayScrapForTests()
        {
            if (_bayScrapBtn == null || !_bayScrapBtn.interactable) return false;
            _bayScrapBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerBayStripComponentForTests(int index = 0)
        {
            if (index < 0 || index >= _bayStripCompBtns.Count) return false;
            var btn = _bayStripCompBtns[index];
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public void SetBayFitInputsForTests(string slot, string partOrLot)
        {
            if (_bayFitSlotInput != null) _bayFitSlotInput.text = slot ?? string.Empty;
            if (_bayFitPartInput != null) _bayFitPartInput.text = partOrLot ?? string.Empty;
        }

        public bool TriggerBayFitPartForTests()
        {
            if (_bayFitPartBtn == null || !_bayFitPartBtn.interactable) return false;
            _bayFitPartBtn.onClick.Invoke();
            return true;
        }

        public bool IsCoopDrydockRefitInteractable(bool toProspector)
        {
            var btn = toProspector ? _coopDrydockProspectorBtn : _coopDrydockStandardBtn;
            return btn != null && btn.interactable;
        }

        public bool TriggerCoopDrydockRefitForTests(bool toProspector)
        {
            var btn = toProspector ? _coopDrydockProspectorBtn : _coopDrydockStandardBtn;
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public string JobsSynergySummarySnapshot { get; private set; } = string.Empty;
        public string FirstJobCardTextSnapshot { get; private set; } = string.Empty;
        public string JobsCardsSummarySnapshot { get; private set; } = string.Empty;
        public bool IsJobsTakeableOnly => _jobsTakeableOnly;
        public int TakeableJobCountSnapshot { get; private set; }
        public int VisibleJobCardCountSnapshot { get; private set; }
        public bool FirstJobPrimaryInteractableSnapshot { get; private set; } = true;
        public string FirstJobPrimaryLabelSnapshot { get; private set; } = string.Empty;
        public void SetJobsTakeableOnlyForTests(bool takeableOnly)
        {
            _jobsTakeableOnly = takeableOnly;
            RefreshJobsTakeableFilterVisuals();
            RebuildJobCards(_lastJobsEchoLines);
        }
        private void RefreshJobsTakeableFilterVisuals()
        {
            if (_jobsTakeableFilterBtnImg != null)
            {
                _jobsTakeableFilterBtnImg.color = _jobsTakeableOnly
                    ? new Color(0.14f, 0.56f, 0.40f)
                    : new Color(0.18f, 0.30f, 0.40f);
            }
            if (_jobsTakeableFilterBtnLbl != null)
            {
                _jobsTakeableFilterBtnLbl.text = _jobsTakeableOnly
                    ? $"Takeable: ON ({TakeableJobCountSnapshot}/{ParsedJobCardCount})"
                    : (ParsedJobCardCount > 0 ? $"Takeable ({TakeableJobCountSnapshot}/{ParsedJobCardCount})" : "Takeable Only");
            }
        }
        public bool IsPersonalPostOpen => _postAskPanel != null && _postAskPanel.activeSelf;
        public string PersonalPostPricingHintSnapshot => _postPricingHintText != null ? _postPricingHintText.text : string.Empty;
        public string PersonalPostPriceTextForTests => _postPriceInput != null ? _postPriceInput.text : string.Empty;
        public bool IsHistoryQuestBannerVisible => _historyQuestBanner != null && _historyQuestBanner.activeSelf;

        public void SetPersonalPostOpen(bool open)
        {
            if (_postAskPanel == null) return;
            _postAskPanel.SetActive(open);
            if (open)
            {
                // Review B-58: Never prefill bare goods slugs into `_postTargetInput` — server requires 16-hex lot ID or #hull.
                _postPricingGoodRef = !string.IsNullOrEmpty(SelectedHistoryGood) ? SelectedHistoryGood : "metals";
                RefreshPersonalPostPricingAssistant();
            }
            UpdateHistoryVerticalLayout();
        }

        public void SetPersonalPostPricingGoodRefForTests(string goodSlug)
        {
            _postPricingGoodRef = goodSlug ?? string.Empty;
            RefreshPersonalPostPricingAssistant();
        }

        public void SetPersonalPostTargetAndPriceForTests(
            string target,
            decimal priceCr,
            int days = 7,
            string privateTo = null,
            string asOrg = null,
            string marketVenue = null)
        {
            if (_postTargetInput != null) _postTargetInput.text = target ?? string.Empty;
            if (_postPriceInput != null) _postPriceInput.text = priceCr.ToString("0", CultureInfo.InvariantCulture);
            if (_postDaysInput != null) _postDaysInput.text = days.ToString(CultureInfo.InvariantCulture);
            if (_postPrivateToInput != null) _postPrivateToInput.text = privateTo ?? string.Empty;
            if (_postAsOrgInput != null) _postAsOrgInput.text = asOrg ?? string.Empty;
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

        public bool TriggerPersonalPostSubmitForTests()
        {
            if (_postTargetInput == null || _postPriceInput == null) return false;
            if (!decimal.TryParse(_postPriceInput.text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal priceCr) || priceCr <= 0m)
                return false;
            int days = _postDaysInput != null && int.TryParse(_postDaysInput.text.Trim(), out int d) && d > 0 ? d : 7;
            string to = _postPrivateToInput != null ? _postPrivateToInput.text : string.Empty;
            string org = _postAsOrgInput != null ? _postAsOrgInput.text : string.Empty;
            string venue = _postMarketVenueInput != null ? _postMarketVenueInput.text : string.Empty;
            string cmd = TacSimEconomyParsers.FormatPersonalPostCommand(_postTargetInput.text, priceCr, days, to, org, venue);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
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
            _lotInspectorPanel.SetActive(open);
            UpdateHistoryVerticalLayout();
        }

        public void SetTreasuryDeskOpen(bool open)
        {
            if (_treasuryDeskPanel == null) return;
            _treasuryDeskPanel.SetActive(open);
            UpdateHistoryVerticalLayout();
        }

        public void SetFleetCustodyOpen(bool open)
        {
            if (_fleetCustodyPanel == null) return;
            _fleetCustodyPanel.SetActive(open);
            UpdateHistoryVerticalLayout();
        }

        public void SetFacilityWorkOrderOpen(bool open)
        {
            if (_facilityWoPanel == null) return;
            _facilityWoPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        public void SetExtractionDeskOpen(bool open)
        {
            if (_extractionDeskPanel == null) return;
            _extractionDeskPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        public void SetWreckAndLedgerOpen(bool open)
        {
            if (_wreckLedgerPanel == null) return;
            _wreckLedgerPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        public void SetAutonomyAndCaptivesOpen(bool open)
        {
            if (_autonomyCaptivesPanel == null) return;
            _autonomyCaptivesPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        public void SetCorridorAtlasOpen(bool open)
        {
            if (_corridorAtlasPanel == null) return;
            _corridorAtlasPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        public void SetMindMarketOpen(bool open)
        {
            if (_mindMarketPanel == null) return;
            _mindMarketPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        public void SetSortiePlanningOpen(bool open)
        {
            if (_sortiePlanningPanel == null) return;
            _sortiePlanningPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        public void SetSortiePlanningInputsForTests(
            string draftRev = "",
            string wpX = "",
            string wpY = "",
            string presetName = "",
            int dutyIndex = 0,
            string opRef = "",
            int opSlot = 1)
        {
            if (_sortieDraftRevInput != null) _sortieDraftRevInput.text = draftRev ?? string.Empty;
            if (_sortieWpXInput != null) _sortieWpXInput.text = wpX ?? string.Empty;
            if (_sortieWpYInput != null) _sortieWpYInput.text = wpY ?? string.Empty;
            if (_sortiePresetNameInput != null) _sortiePresetNameInput.text = presetName ?? string.Empty;
            _sortieDutyIndex = Mathf.Clamp(dutyIndex, 0, SortieDuties.Length - 1);
            if (_sortieDutyBtnLbl != null) _sortieDutyBtnLbl.text = SortieDuties[_sortieDutyIndex];
            if (_sortieOpRefInput != null) _sortieOpRefInput.text = opRef ?? string.Empty;
            _sortieOpSlot = Mathf.Clamp(opSlot, 1, 6);
            if (_sortieOpSlotBtnLbl != null) _sortieOpSlotBtnLbl.text = $"S{_sortieOpSlot}";
        }

        public bool TriggerSortiePlanningActionForTests(string action)
        {
            Button btn = (action ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "plans" => _sortiePlansBtn,
                "invitations" => _sortieInvitesBtn,
                "workpoint" => _sortieWorkpointBtn,
                "activate" => _sortieActivateBtn,
                "launch_all" => _sortieOpLaunchAllBtn,
                "recover_slot" => _sortieOpRecoverBtn,
                "end_op" => _sortieOpEndBtn,
                "consent_accept" => _sortieConsentAcceptBtn,
                "consent_ready" => _sortieConsentReadyBtn,
                "consent_decline" => _sortieConsentDeclineBtn,
                "deactivate_roster" => _sortieRosterDeactivateBtn,
                "release_driving" => _stationDrivingReleaseBtn,
                "cancel_driving" => _stationDrivingCancelBtn,
                _ => null
            };
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        private string ResolveEffectiveSortieDraftRev()
        {
            if (_sortieDraftRevInput != null && !string.IsNullOrWhiteSpace(_sortieDraftRevInput.text))
                return _sortieDraftRevInput.text.Trim();
            return LatestSortiePlanning != null ? (LatestSortiePlanning.EditableDraftRev ?? string.Empty) : string.Empty;
        }

        private string ResolveEffectiveSortieOpRef()
        {
            if (_sortieOpRefInput != null && !string.IsNullOrWhiteSpace(_sortieOpRefInput.text))
                return _sortieOpRefInput.text.Trim();
            if (LatestSortiePlanning?.ActiveRoster != null)
                return $"{LatestSortiePlanning.ActiveRoster.DraftId}:{LatestSortiePlanning.ActiveRoster.ActivationRev}";
            return string.Empty;
        }

        public void SetJourneyWorkshopOpen(bool open)
        {
            if (_journeyMindPanel == null) return;
            _journeyMindPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        public void SetJourneyWorkshopInputsForTests(
            string carrier = "",
            string routeId = "ceres_stickney",
            string legsSpec = "",
            string draftName = "",
            string sourceRef = "Standard",
            string rev = "1",
            string charterName = "",
            string filedId = "",
            string opponent = "Standard/Line",
            int proveGames = 30,
            int proveScenarioIndex = 1,
            int proveTeamSize = 1,
            int doctrineIndex = 0,
            string claimHulls = "",
            string claimText = "")
        {
            if (_journeyCarrierInput != null) _journeyCarrierInput.text = carrier ?? string.Empty;
            if (_journeyRouteInput != null) _journeyRouteInput.text = routeId ?? string.Empty;
            if (_journeyLegsInput != null) _journeyLegsInput.text = legsSpec ?? string.Empty;
            if (_mindDraftInput != null) _mindDraftInput.text = draftName ?? string.Empty;
            if (_mindSourceInput != null) _mindSourceInput.text = sourceRef ?? string.Empty;
            if (_mindRevInput != null) _mindRevInput.text = rev ?? string.Empty;
            if (_mindCharterInput != null) _mindCharterInput.text = charterName ?? string.Empty;
            if (_mindFiledInput != null) _mindFiledInput.text = filedId ?? string.Empty;
            if (_mindOpponentInput != null) _mindOpponentInput.text = opponent ?? string.Empty;
            if (_mindClaimHullsInput != null) _mindClaimHullsInput.text = claimHulls ?? string.Empty;
            if (_mindClaimTextInput != null) _mindClaimTextInput.text = claimText ?? string.Empty;
            _mindProveGames = Mathf.Clamp(proveGames, 10, 100);
            _mindProveScenarioIndex = Mathf.Clamp(proveScenarioIndex, 0, TacSimEconomyParsers.MindProvingScenarios.Length - 1);
            _mindProveTeamSize = Mathf.Clamp(proveTeamSize, 1, 6);
            if (_mindProveScenarioBtnLbl != null)
                _mindProveScenarioBtnLbl.text = $"{TacSimEconomyParsers.MindProvingScenarios[_mindProveScenarioIndex]} {_mindProveTeamSize}v{_mindProveTeamSize}";
            _mindDoctrineIndex = Mathf.Clamp(doctrineIndex, 0, TacSimEconomyParsers.MindDoctrinePresets.Length - 1);
            if (_mindDoctrineBtnLbl != null)
                _mindDoctrineBtnLbl.text = $"Doc: {TacSimEconomyParsers.MindDoctrinePresets[_mindDoctrineIndex]}";
        }

        public bool TriggerJourneyWorkshopActionForTests(string action, string runId = "")
        {
            string key = (action ?? string.Empty).Trim().ToLowerInvariant();
            Button btn = key switch
            {
                "journey_list" => _journeyListBtn,
                "journey_plan" => _journeyPlanBtn,
                "journey_depart" => _journeyDepartBtn,
                "journey_commit_planned" => _journeyCommitPlannedBtn,
                "mind_list" => _mindWorkshopListBtn,
                "mind_new" => _mindNewBtn,
                "mind_check" => _mindCheckBtn,
                "mind_save" => _mindSaveBtn,
                "mind_rate" => _mindRateBtn,
                "mind_file" => _mindFileBtn,
                "mind_complete_reserve_file" => _mindCompleteReserveFileBtn,
                "mind_update" => _mindUpdateBtn,
                "mind_withdraw" => _mindWithdrawBtn,
                "mind_claim" => _mindClaimBtn,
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

        private string ResolveEffectiveJourneyCarrier()
        {
            if (_journeyCarrierInput != null && !string.IsNullOrWhiteSpace(_journeyCarrierInput.text))
                return _journeyCarrierInput.text.Trim();
            if (LatestJourneyWorkshop?.JourneyDetail != null && !string.IsNullOrEmpty(LatestJourneyWorkshop.JourneyDetail.Carrier))
                return LatestJourneyWorkshop.JourneyDetail.Carrier;
            if (LatestJourneyWorkshop != null && LatestJourneyWorkshop.Journeys.Count > 0)
                return LatestJourneyWorkshop.Journeys[0].Carrier;
            return string.Empty;
        }

        private string ResolveEffectiveMindDraft()
        {
            if (_mindDraftInput != null && !string.IsNullOrWhiteSpace(_mindDraftInput.text))
                return _mindDraftInput.text.Trim();
            if (LatestJourneyWorkshop?.DraftInfo != null && !string.IsNullOrEmpty(LatestJourneyWorkshop.DraftInfo.Name))
                return LatestJourneyWorkshop.DraftInfo.Name;
            if (LatestJourneyWorkshop != null && LatestJourneyWorkshop.DraftNames.Count > 0)
                return LatestJourneyWorkshop.DraftNames[0];
            return string.Empty;
        }

        private string ResolveEffectiveMindRev()
        {
            if (_mindRevInput != null && !string.IsNullOrWhiteSpace(_mindRevInput.text))
                return _mindRevInput.text.Trim();
            if (LatestJourneyWorkshop?.DraftInfo != null &&
                !string.IsNullOrEmpty(LatestJourneyWorkshop.DraftInfo.Revision) &&
                !string.Equals(LatestJourneyWorkshop.DraftInfo.Revision, "unsaved", StringComparison.OrdinalIgnoreCase))
                return LatestJourneyWorkshop.DraftInfo.Revision;
            return "1";
        }

        public void SetRecoveryContactsOpen(bool open)
        {
            if (_recoveryContactsPanel == null) return;
            _recoveryContactsPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        public void SetRecoveryContactsInputsForTests(
            string tier = "",
            string contactId = "",
            string recipient = "",
            string envSubject = "me")
        {
            if (_recoveryTierInput != null) _recoveryTierInput.text = tier ?? string.Empty;
            if (_contactIdInput != null) _contactIdInput.text = contactId ?? string.Empty;
            if (_contactReportRecipientInput != null) _contactReportRecipientInput.text = recipient ?? string.Empty;
            if (_propEnvelopeSubjectInput != null) _propEnvelopeSubjectInput.text = envSubject ?? "me";
        }

        public bool TriggerRecoveryContactsActionForTests(string action, string envelopeId = "")
        {
            string key = (action ?? string.Empty).Trim().ToLowerInvariant();
            Button btn = key switch
            {
                "recovery_status" => _recoveryStatusBtn,
                "recovery_apply" => _recoveryApplyBtn,
                "recovery_return" => _recoveryReturnBtn,
                "loaner_lease" => _recoveryLoanerLeaseBtn,
                "loaner_return" => _recoveryLoanerReturnBtn,
                "contacts_scan" => _contactsScanBtn,
                "contact_inspect" => _contactInspectBtn,
                "contact_report" => _contactReportBtn,
                "prop_envelopes" => _propEnvelopesBtn,
                "envelope_ack" => _envelopeAckBtns.TryGetValue(envelopeId ?? string.Empty, out var ab) ? ab : null,
                _ => null
            };
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        private string ResolveEffectiveRecoveryTier()
        {
            if (_recoveryTierInput != null && !string.IsNullOrWhiteSpace(_recoveryTierInput.text))
                return _recoveryTierInput.text.Trim();
            if (LatestRecoveryAndContacts != null && LatestRecoveryAndContacts.Tiers.Count > 0)
                return LatestRecoveryAndContacts.Tiers[0];
            return string.Empty;
        }

        private string ResolveEffectiveSensorContactId()
        {
            if (_contactIdInput != null && !string.IsNullOrWhiteSpace(_contactIdInput.text))
                return _contactIdInput.text.Trim();
            if (LatestRecoveryAndContacts != null && LatestRecoveryAndContacts.Contacts.Count > 0)
                return LatestRecoveryAndContacts.Contacts[0].Id;
            return string.Empty;
        }

        public void SetCampaignForcesOpsOpen(bool open)
        {
            if (_campaignForcesOpsPanel == null) return;
            _campaignForcesOpsPanel.SetActive(open);
            UpdateIndustryVerticalLayout();
        }

        public void SetCampaignForcesOpsInputsForTests(
            string forceKind = "lance",
            string forceScope = "1",
            string forceId = "",
            string forceParent = "",
            string forceUnit = "",
            string opObjective = "",
            string opId = "",
            int opTermFieldIndex = 13,
            string opTermValue = "public",
            string opJoinTarget = "",
            string opWithdrawUnit = "")
        {
            if (_forceKindInput != null) _forceKindInput.text = forceKind ?? string.Empty;
            if (_forceScopeInput != null) _forceScopeInput.text = forceScope ?? string.Empty;
            if (_forceIdInput != null) _forceIdInput.text = forceId ?? string.Empty;
            if (_forceParentInput != null) _forceParentInput.text = forceParent ?? string.Empty;
            if (_forceUnitInput != null) _forceUnitInput.text = forceUnit ?? string.Empty;
            if (_opObjectiveInput != null) _opObjectiveInput.text = opObjective ?? string.Empty;
            if (_opIdInput != null) _opIdInput.text = opId ?? string.Empty;
            _opTermFieldIndex = Mathf.Clamp(opTermFieldIndex, 0, TacSimEconomyParsers.OperationTermFields.Length - 1);
            if (_opTermFieldBtnLbl != null) _opTermFieldBtnLbl.text = TacSimEconomyParsers.OperationTermFields[_opTermFieldIndex];
            if (_opTermValueInput != null) _opTermValueInput.text = opTermValue ?? string.Empty;
            if (_opJoinTargetInput != null) _opJoinTargetInput.text = opJoinTarget ?? string.Empty;
            if (_opWithdrawUnitInput != null) _opWithdrawUnitInput.text = opWithdrawUnit ?? string.Empty;
        }

        public bool TriggerCampaignForcesOpsActionForTests(string action, string subjectId = "")
        {
            string key = (action ?? string.Empty).Trim().ToLowerInvariant();
            Button btn = key switch
            {
                "formation_list" => _formationListBtn,
                "force_create" => _forceCreateBtn,
                "force_attach" => _forceAttachBtn,
                "force_detach" => _forceDetachBtn,
                "force_assign" => _forceAssignBtn,
                "force_release" => _forceReleaseBtn,
                "op_list" => _opListBtn,
                "op_declare" => _opDeclareBtn,
                "op_set_term" => _opSetTermBtn,
                "op_activate" => _opActivateBtn,
                "op_join" => _opJoinBtn,
                "op_withdraw" => _opWithdrawBtn,
                "op_concede" => _opConcedeBtn,
                "op_card_activate" => _opCardActivateBtns.TryGetValue(subjectId ?? string.Empty, out var ab) ? ab : null,
                "op_card_concede" => _opCardConcedeBtns.TryGetValue(subjectId ?? string.Empty, out var cb) ? cb : null,
                "formation_card_detach" => _formationCardDetachBtns.TryGetValue(subjectId ?? string.Empty, out var db) ? db : null,
                _ => null
            };
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        private string ResolveEffectiveFormationId()
        {
            if (_forceIdInput != null && !string.IsNullOrWhiteSpace(_forceIdInput.text))
                return _forceIdInput.text.Trim();
            if (LatestCampaignForcesOps != null && !string.IsNullOrEmpty(LatestCampaignForcesOps.LatestCreatedFormationId))
                return LatestCampaignForcesOps.LatestCreatedFormationId;
            if (LatestCampaignForcesOps != null && LatestCampaignForcesOps.Formations.Count > 0)
                return LatestCampaignForcesOps.Formations[0].Id;
            return string.Empty;
        }

        private string ResolveEffectiveOpId()
        {
            if (_opIdInput != null && !string.IsNullOrWhiteSpace(_opIdInput.text))
                return _opIdInput.text.Trim();
            if (LatestCampaignForcesOps != null && !string.IsNullOrEmpty(LatestCampaignForcesOps.LatestDeclaredOpId))
                return LatestCampaignForcesOps.LatestDeclaredOpId;
            if (LatestCampaignForcesOps != null && LatestCampaignForcesOps.Operations.Count > 0)
                return LatestCampaignForcesOps.Operations[0].Id;
            return string.Empty;
        }

        public void SetProfitAdvisorOpen(bool open)
        {
            _profitAdvisorOpen = open;
            RebuildIndustryOrderCards(_lastIndustryEchoLines);
        }

        public bool TriggerBayTriagePresetForTests(string preset)
        {
            Button btn = (preset ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "flight_ready" => _bayTriageFlightBtn,
                "combat_ready" => _bayTriageCombatBtn,
                "all" => _bayTriageAllBtn,
                "clear" => _bayTriageClearBtn,
                "order_selected" => _bayOrderSelectedBtn,
                _ => null
            };
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public void SetBomProcurementSelectionForTests(string recipeId, int batches = 1)
        {
            if (!string.IsNullOrWhiteSpace(recipeId)) _bomRecipeId = recipeId.Trim();
            _bomBatches = Math.Max(1, Math.Min(99, batches));
            RebuildIndustryOrderCards(_lastIndustryEchoLines);
        }

        public void SetCircuitCrewCountForTests(int crewCount)
        {
            _circuitCrewCount = Math.Max(1, Math.Min(16, crewCount));
            RebuildIndustryOrderCards(_lastIndustryEchoLines);
        }

        public void SetPreflightTargetForTests(string destPortId, bool roundTripReserve = true)
        {
            if (!string.IsNullOrWhiteSpace(destPortId)) _preflightDestPortId = destPortId.Trim();
            _preflightRoundTripReserve = roundTripReserve;
            RebuildIndustryOrderCards(_lastIndustryEchoLines);
        }

        public bool TriggerProfitAdvisorActionForTests(string action, string key)
        {
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            string k = key ?? string.Empty;
            Button btn = act switch
            {
                "refine_quote" => _refiningQuoteBtns.TryGetValue(k, out var qb) ? qb : null,
                "refine_order" => _refiningOrderBtns.TryGetValue(k, out var ob) ? ob : null,
                "corridor_rules" => _corridorOppRulesBtns.TryGetValue(k, out var rb) ? rb : null,
                "corridor_plot" => _corridorOppPlotBtns.TryGetValue(k, out var pb) ? pb : null,
                "pipe_s1_quote" => _orePipelineStage1QuoteBtns.TryGetValue(k, out var pq1) ? pq1 : null,
                "pipe_s1_order" => _orePipelineStage1OrderBtns.TryGetValue(k, out var po1) ? po1 : null,
                "pipe_s2_quote" => _orePipelineStage2QuoteBtns.TryGetValue(k, out var pq2) ? pq2 : null,
                "bom_shortfall_quote" => _bomShortfallQuoteBtns.TryGetValue(k, out var bsq) ? bsq : null,
                "bom_quote_recipe" => _bomQuoteRecipeBtn,
                "bom_order_recipe" => _bomOrderRecipeBtn,
                "circuit_quote_out" => _circuitQuoteOutBtns.TryGetValue(k, out var cqo) ? cqo : null,
                "circuit_rules" => _circuitRulesBtns.TryGetValue(k, out var crb) ? crb : null,
                "circuit_plot" => _circuitPlotBtns.TryGetValue(k, out var cpb) ? cpb : null,
                "buyout_refresh" => _buyoutRefreshBtn,
                "buyout_sign" => _buyoutSignBtn,
                "bay_strip_part" => _bayStripAdvisorBtns.TryGetValue(k, out var bsp) ? bsp : null,
                "refit_fit" => _refitPartFitBtns.TryGetValue(k, out var rff) ? rff : null,
                "refit_buy" => _refitPartBuyBtns.TryGetValue(k, out var rfb) ? rfb : null,
                "refit_craft" => _refitPartCraftBtns.TryGetValue(k, out var rfc) ? rfc : null,
                "mining_claims_refresh" => _miningClaimsRefreshBtn,
                "mining_claim_plot" => _miningClaimPlotBtn,
                "mining_claim_renew" => _miningClaimRenewBtn,
                "mining_ore_survey" => _miningOreSurveyBtns.TryGetValue(k, out var mos) ? mos : null,
                "mining_ore_cycle" => _miningOreCycleBtns.TryGetValue(k, out var moc) ? moc : null,
                "mining_ore_smelt" => _miningOreSmeltBtns.TryGetValue(k, out var mom) ? mom : null,
                "munitions_rearm" => _munitionsBayRearmBtn,
                "munitions_buy" => _munitionsBuyBtns.TryGetValue(k, out var mub) ? mub : null,
                "munitions_craft" => _munitionsCraftBtns.TryGetValue(k, out var muc) ? muc : null,
                "cargo_sell_local" => _cargoSellLocalBtns.TryGetValue(k, out var csl) ? csl : null,
                "cargo_refine" => _cargoRefineBtns.TryGetValue(k, out var crf) ? crf : null,
                "cargo_plot_haul" => _cargoPlotHaulBtns.TryGetValue(k, out var cph) ? cph : null,
                "locker_check" => _lockerCheckBtn,
                "locker_open" => _lockerOpenBtn,
                "locker_debts" => _lockerDebtsBtn,
                "queue_refresh_works" => _queueRefreshWorksBtn,
                "queue_refresh_yard" => _queueRefreshYardBtn,
                "queue_priority_action" => _queuePriorityActionBtn,
                "queue_shortfall_quote" => _queueShortfallQuoteBtns.TryGetValue(k, out var qsq) ? qsq : null,
                "mm_depth" => _mmSpreadDepthBtns.TryGetValue(k, out var mmd) ? mmd : null,
                "mm_history" => _mmSpreadHistoryBtns.TryGetValue(k, out var mmh) ? mmh : null,
                "preflight_fuel" => _preflightQuoteFuelBtn,
                "preflight_stores" => _preflightQuoteStoresBtn,
                "preflight_bay" => _preflightInspectBayBtn,
                "preflight_rearm" => _preflightRearmBtn,
                "preflight_plot" => _preflightPlotBtn,
                "solvency_refresh" => _solvencyRefreshDebtsBtn,
                "solvency_pay_priority" => _solvencyPayPriorityBtn,
                "cargo_mix_plot" => _cargoMixPlotBtn,
                "cargo_mix_refresh_jobs" => _cargoMixRefreshJobsBtn,
                "cargo_mix_quote" => _cargoMixQuoteBtns.TryGetValue(k, out var cmq) ? cmq : null,
                "stacked_job_take" => _stackedJobActionBtns.TryGetValue(k, out var sjt) ? sjt : null,
                "fac_list" => _facRouterRefreshFacBtn,
                "wo_list" => _facRouterRefreshWoBtn,
                "fac_priority" => _facRouterPriorityBtn,
                "fac_show" => _facRouterShowBtns.TryGetValue(k, out var fsh) ? fsh : null,
                "salvage_claims_refresh" => _salvageRefreshClaimsBtn,
                "salvage_forsale_refresh" => _salvageRefreshForSaleBtn,
                "salvage_claim_file" => _salvageClaimFileBtns.TryGetValue(k, out var scf) ? scf : null,
                "salvage_claim_box" => _salvageClaimBoxBtns.TryGetValue(k, out var scb) ? scb : null,
                "salvage_hull_preview" => _salvageHullPreviewBtns.TryGetValue(k, out var shp) ? shp : null,
                "salvage_hull_buy" => _salvageHullBuyBtns.TryGetValue(k, out var shb) ? shb : null,
                "tri_quote" => _triLoopQuoteBtns.TryGetValue(k, out var tlq) ? tlq : null,
                "tri_plot" => _triLoopPlotBtns.TryGetValue(k, out var tlp) ? tlp : null,
                "tri_rules" => _triLoopRulesBtns.TryGetValue(k, out var tlr) ? tlr : null,
                "hist_scan" => _histScanBtns.TryGetValue(k, out var hsc) ? hsc : null,
                "hist_refresh" => _histSignalRefreshBtn,
                "hist_depth" => _histSignalDepthBtn,
                "hist_buy_dip" => _histSignalBuyDipBtn,
                "hist_sell_peak" => _histSignalSellPeakBtn,
                "payroll_refresh_crew" => _payrollRefreshCrewBtn,
                "payroll_refresh_passages" => _payrollRefreshPassagesBtn,
                "payroll_board_pax" => _payrollBoardPaxBtn,
                "payroll_topup_stores" => _payrollTopUpStoresBtn,
                "core_refresh_shop" => _coreUpgradeRefreshShopBtn,
                "core_refresh_offers" => _coreUpgradeRefreshOffersBtn,
                "core_check_enduser" => _coreUpgradeCheckEndUserBtn,
                "core_apply_enduser" => _coreUpgradeApplyEndUserBtn,
                "core_quote_tradein" => _coreUpgradeQuoteTradeInBtn,
                "core_confirm_tradein" => _coreUpgradeConfirmTradeInBtn,
                "core_preview_fit" => _coreUpgradePreviewFitBtn,
                "core_tier_quote" => _coreUpgradeTierQuoteBtns.TryGetValue(k, out var ctq) ? ctq : null,
                "core_tier_order" => _coreUpgradeTierOrderBtns.TryGetValue(k, out var cto) ? cto : null,
                "rig_cycle_deposits" => _rigCycleDepositsBtn,
                "rig_cycle_claims" => _rigCycleClaimsBtn,
                "rig_cycle_bay_out" => _rigCycleBayOutBtn,
                "rig_cycle_accept_loan" => _rigCycleAcceptLoanBtn,
                "rig_cycle_survey" => _rigCycleSurveyBtns.TryGetValue(k, out var rcs) ? rcs : null,
                "rig_cycle_run" => _rigCycleRunBtns.TryGetValue(k, out var rcr) ? rcr : null,
                "fleet_assets" => _fleetReadinessAssetsBtn,
                "fleet_bay" => _fleetReadinessBayBtn,
                "fleet_mind" => _fleetReadinessMindBtn,
                "fleet_rearm" => _fleetReadinessRearmBtn,
                "fleet_unseal_preview" => _fleetReadinessUnsealPreviewBtn,
                "fleet_unseal_confirm" => _fleetReadinessUnsealConfirmBtn,
                "fleet_return_loaner" => _fleetReadinessReturnLoanerBtn,
                "pbook_mine" => _personalBookMineBtn,
                "pbook_orders" => _personalBookOrdersBtn,
                "pbook_depth" => _personalBookDepthBtns.TryGetValue(k, out var pbd) ? pbd : null,
                "pbook_withdraw" => _personalBookWithdrawBtns.TryGetValue(k, out var pbw) ? pbw : null,
                "bale_inspect" => _baleInspectBayBtn,
                "bale_berth" => _baleTakeBerthBtn,
                "bale_return" => _baleReturnBtn,
                "bale_quote_alloys" => _baleQuoteAlloysBtn,
                "bale_quote_parts" => _baleQuotePartsBtn,
                "bale_craft_alloys" => _baleCraftAlloysBtn,
                "bale_craft_parts" => _baleCraftPartsBtn,
                "mind_econ_holdings" => _mindEconHoldingsBtn,
                "mind_econ_browse" => _mindEconBrowseBtn,
                "mind_econ_priority" => _mindEconPriorityBtn,
                "contract_port_hauls" => _contractPortHaulsBtn,
                "contract_port_escorts" => _contractPortEscortsBtn,
                "contract_port_find_escort" => _contractPortFindEscortBtn,
                "contract_port_priority" => _contractPortPriorityBtn,
                "contract_port_rules" => _contractPortCorridorRulesBtn,
                "treasury_liq_accounts" => _treasuryLiqAccountsBtn,
                "treasury_liq_approvals" => _treasuryLiqApprovalsBtn,
                "treasury_liq_obligations" => _treasuryLiqObligationsBtn,
                "treasury_liq_priority" => _treasuryLiqPriorityBtn,
                "wreck_log_scan" => _wreckLogScanBtn,
                "wreck_log_vaults" => _wreckLogVaultsBtn,
                "wreck_log_dest" => _wreckLogInspectDestBtn,
                "wreck_log_lots" => _wreckLogListLotsBtns.TryGetValue(k, out var wll) ? wll : null,
                "variant_refit_bay" => _variantRefitBayBtn,
                "variant_refit_prospector" => _variantRefitProspectorBtn,
                "variant_refit_standard" => _variantRefitStandardBtn,
                "journey_adv_refresh" => _journeyAdvRefreshBtn,
                "journey_adv_show" => _journeyAdvShowBtn,
                "journey_adv_commit" => _journeyAdvCommitBtn,
                "spread_matrix_refresh" => _spreadMatrixRefreshBtn,
                "spread_matrix_depth" => _spreadMatrixDepthBtns.TryGetValue(k, out var smd) ? smd : null,
                "spread_matrix_source" => _spreadMatrixSourceBtns.TryGetValue(k, out var sms) ? sms : null,
                "supply_chain_top" => _supplyChainTopActionBtn,
                "supply_chain_material" => _supplyChainMaterialBtns.TryGetValue(k, out var scm) ? scm : null,
                "claim_reserve_refresh" => _claimReserveRefreshBtn,
                "claim_reserve_top" => _claimReserveTopActionBtn,
                "claim_reserve_renew" => _claimReserveRenewCommitBtn,
                "loop_autopilot_orders" => _loopAutopilotOrdersBtn,
                "loop_autopilot_resume" => _loopAutopilotResumeBtn,
                "loop_autopilot_queue" => _loopAutopilotQueueAllBtn,
                "net_worth_debts" => _netWorthDebtsBtn,
                "net_worth_locker" => _netWorthLockerBtn,
                "net_worth_mine" => _netWorthMineBtn,
                "net_worth_accounts" => _netWorthAccountsBtn,
                "refit_cashflow_bay" => _refitCashflowBayBtn,
                "refit_cashflow_order" => _refitCashflowOrderBatchBtn,
                "tariff_audit_bay" => _tariffAuditBayBtn,
                "tariff_audit_alt" => _tariffAuditAltBtn,
                "depth_slip_refresh" => _depthSlipRefreshBtn,
                "depth_slip_buy" => _depthSlipSafeBuyBtn,
                "hull_smelt_yard" => _hullSmeltQuoteYardBtn,
                "hull_smelt_metals" => _hullSmeltMetalsBtn,
                "works_throughput_quote" => _worksThroughputQuoteBtn,
                "mod_craft_quote" => _modCraftQuoteBtn,
                "fuel_bunker_fuel" => _fuelBunkerBuyFuelBtn,
                "fuel_bunker_stores" => _fuelBunkerBuyStoresBtn,
                "fuel_bunker_plan" => _fuelBunkerPlanCheapBtn,
                "rig_endurance_sound" => _rigEnduranceSoundBtn,
                "rig_endurance_mine" => _rigEnduranceMineBtn,
                "relay_mfg_facilities" => _relayMfgFacilitiesBtn,
                "relay_mfg_workorders" => _relayMfgWorkOrdersBtn,
                "relay_mfg_depth" => _relayMfgDepthBtn,
                "rig_lease_preview" => _rigLeasePreviewBtn,
                "rig_build_quote" => _rigBuildQuoteBtn,
                "bid_vs_ask_mine" => _bidVsAskMineBtn,
                "bid_vs_ask_depth" => _bidVsAskDepthBtn,
                "customs_territory" => _customsTerritoryBtn,
                "customs_law" => _customsLawBtn,
                "customs_license" => _customsLicenseBtn,
                "customs_claims" => _customsClaimsBtn,
                "reach_spike_chart" => _reachSpikeChartBtn,
                "reach_spike_bulletin" => _reachSpikeBulletinBtn,
                "reach_spike_plan" => _reachSpikePlanBtn,
                "ore_intake_vendors" => _oreIntakeVendorsBtn,
                "ore_intake_depth" => _oreIntakeDepthBtn,
                "ore_intake_refine" => _oreIntakeRefineBtn,
                "space_ord_bay" => _spaceOrdBayBtn,
                "space_ord_buy" => _spaceOrdBuyBtn,
                "space_ord_craft" => _spaceOrdCraftBtn,
                "orbital_mine_status" => _orbitalMineStatusBtn,
                "orbital_mine_ping" => _orbitalMinePingBtn,
                "orbital_mine_autopilot" => _orbitalMineAutopilotBtn,
                "plant_core_shop" => _plantCoreShopBtn,
                "plant_core_bay" => _plantCoreBayBtn,
                "plant_core_quote" => _plantCoreQuoteBtn,
                "hauler_radar_market" => _haulerRadarMarketBtn,
                "hauler_radar_chart" => _haulerRadarChartBtn,
                "hauler_radar_plan" => _haulerRadarPlanBtn,
                "fac_upkeep_list" => _facUpkeepListBtn,
                "fac_upkeep_orders" => _facUpkeepOrdersBtn,
                "fac_upkeep_accounts" => _facUpkeepAccountsBtn,
                "surf_sites_claims" => _surfSitesClaimsBtn,
                "surf_sites_license" => _surfSitesLicenseBtn,
                "surf_sites_plan" => _surfSitesPlanBtn,
                "hull_resale_assets" => _hullResaleAssetsBtn,
                "hull_resale_bay" => _hullResaleBayBtn,
                "hull_resale_core" => _hullResaleCoreBtn,
                "faucet_sink_market" => _faucetSinkMarketBtn,
                "faucet_sink_chart" => _faucetSinkChartBtn,
                "faucet_sink_plan" => _faucetSinkPlanBtn,
                "landing_twr_chart" => _landingTwrChartBtn,
                "landing_twr_ceres" => _landingTwrCeresBtn,
                "landing_twr_eco" => _landingTwrEcoBtn,
                "relay_tariff_pair" => _relayTariffPairBtn,
                "relay_tariff_stock" => _relayTariffStockBtn,
                "relay_tariff_fleet" => _relayTariffFleetBtn,
                "pax_berth_passage" => _paxBerthPassageBtn,
                "pax_berth_ship" => _paxBerthShipBtn,
                "pax_berth_stores" => _paxBerthStoresBtn,
                "sortie_crew_terms" => _sortieCrewTermsBtn,
                "sortie_crew_plans" => _sortieCrewPlansBtn,
                "sortie_crew_tv" => _sortieCrewTvBtn,
                "port_svc_bay" => _portSvcBayBtn,
                "port_svc_locker" => _portSvcLockerBtn,
                "port_svc_plan" => _portSvcPlanBtn,
                "ground_ammo_quote" => _groundMunitionsQuoteBtn,
                "ground_ammo_market" => _groundMunitionsMarketBtn,
                "ground_ammo_bay" => _groundMunitionsBayBtn,
                "coop_dorm_desk" => _coopDormancyDeskBtn,
                "coop_dorm_orders" => _coopDormancyOrdersBtn,
                "coop_dorm_plan" => _coopDormancyPlanCeresBtn,
                "mill_feed_plan" => _millFeedPlanBtn,
                "mill_feed_depth" => _millFeedDepthBtn,
                "mill_feed_market" => _millFeedMarketBtn,
                "sensor_ew_quote" => _sensorEwQuoteBtn,
                "sensor_ew_bay" => _sensorEwBayBtn,
                "sensor_ew_vendors" => _sensorEwVendorsBtn,
                "cargo_dens_ship" => _cargoDensShipBtn,
                "cargo_dens_market" => _cargoDensMarketBtn,
                "cargo_dens_chart" => _cargoDensChartBtn,
                "heavy_rec_salvage" => _heavyRecSalvageBtn,
                "heavy_rec_crawler" => _heavyRecCrawlerBtn,
                "heavy_rec_tv" => _heavyRecTvBtn,
                "labor_sched_bay" => _laborSchedBayBtn,
                "labor_sched_quote" => _laborSchedQuoteBtn,
                "labor_sched_plan" => _laborSchedPlanBtn,
                "gov_core_shop" => _govCoreShopBtn,
                "gov_core_module" => _govCoreModuleBtn,
                "gov_core_minds" => _govCoreMindsBtn,
                "raider_threat_chart" => _raiderThreatChartBtn,
                "raider_threat_tv" => _raiderThreatTvBtn,
                "raider_threat_safe" => _raiderThreatSafeBtn,
                "drill_energy_tv" => _drillEnergyTvBtn,
                "drill_energy_survey" => _drillEnergySurveyBtn,
                "drill_energy_chart" => _drillEnergyChartBtn,
                "space_threat_chart" => _spaceThreatChartBtn,
                "space_threat_ship" => _spaceThreatShipBtn,
                "space_threat_plan" => _spaceThreatPlanBtn,
                "yard_sched_quote" => _yardSchedQuoteBtn,
                "yard_sched_alloys" => _yardSchedAlloysBtn,
                "yard_sched_plan" => _yardSchedPlanBtn,
                "weapon_mount_top" => _weaponMountTopBtn,
                "weapon_mount_laser" => _weaponMountLaserBtn,
                "weapon_mount_bay" => _weaponMountBayBtn,
                "mind_proving_catalog" => _mindProvingCatalogBtn,
                "mind_proving_core" => _mindProvingCoreBtn,
                "mind_proving_ship" => _mindProvingShipBtn,
                "corridor_matrix_chart" => _corridorMatrixChartBtn,
                "corridor_matrix_plan" => _corridorMatrixPlanBtn,
                "corridor_matrix_ship" => _corridorMatrixShipBtn,
                "relay_chain_pair" => _relayChainPairBtn,
                "relay_chain_stock" => _relayChainStockBtn,
                "relay_chain_fleet" => _relayChainFleetBtn,
                "power_plant_top" => _powerPlantTopBtn,
                "power_plant_vehicle" => _powerPlantVehicleBtn,
                "power_plant_bay" => _powerPlantBayBtn,
                "cab_core_shop" => _cabCoreShopBtn,
                "cab_core_minds" => _cabCoreMindsBtn,
                "cab_core_bay" => _cabCoreBayBtn,
                "space_ord_works_pd" => _spaceOrdWorksPdBtn,
                "space_ord_works_torp" => _spaceOrdWorksTorpBtn,
                "space_ord_works_bay" => _spaceOrdWorksBayBtn,
                "passenger_dir_desk" => _passengerDirDeskBtn,
                "passenger_dir_quest" => _passengerDirQuestBtn,
                "passenger_dir_plan" => _passengerDirPlanBtn,
                "bay_pair_tv" => _bayPairTvBtn,
                "bay_pair_ship" => _bayPairShipBtn,
                "bay_pair_coop" => _bayPairCoopBtn,
                "armor_matrix_bay" => _armorMatrixBayBtn,
                "armor_matrix_quote" => _armorMatrixQuoteBtn,
                "armor_matrix_core" => _armorMatrixCoreBtn,
                "sensor_ecm_thermal" => _sensorEcmThermalBtn,
                "sensor_ecm_filter" => _sensorEcmFilterBtn,
                "sensor_ecm_bay" => _sensorEcmBayBtn,
                "ballistics_bay" => _ballisticsBayBtn,
                "ballistics_cannon" => _ballisticsCannonBtn,
                "ballistics_missile" => _ballisticsMissileBtn,
                "outer_arb_market" => _outerArbMarketBtn,
                "outer_arb_plan" => _outerArbPlanBtn,
                "outer_arb_boards" => _outerArbBoardsBtn,
                "port_atlas_vendors" => _portAtlasVendorsBtn,
                "port_atlas_fuel" => _portAtlasFuelBtn,
                "port_atlas_stores" => _portAtlasStoresBtn,
                "works_refining_metals" => _worksRefiningMetalsBtn,
                "works_refining_alloys" => _worksRefiningAlloysBtn,
                "works_refining_he105" => _worksRefiningHe105Btn,
                "vesta_coop_desk" => _vestaCoopDeskBtn,
                "vesta_coop_market" => _vestaCoopMarketBtn,
                "vesta_coop_chart" => _vestaCoopChartBtn,
                "site_tenure_chart" => _siteTenureChartBtn,
                "site_tenure_commons" => _siteTenureCommonsBtn,
                "site_tenure_occator" => _siteTenureOccatorBtn,
                "slack_crew_offers" => _slackCrewOffersBtn,
                "slack_crew_plans" => _slackCrewPlansBtn,
                "slack_crew_tv" => _slackCrewTvBtn,
                "space_hull_ship" => _spaceHullShipBtn,
                "space_hull_yard" => _spaceHullYardBtn,
                "space_hull_chart" => _spaceHullChartBtn,
                "ammo_kill_bay" => _ammoKillBayBtn,
                "ammo_kill_105" => _ammoKill105Btn,
                "ammo_kill_missile" => _ammoKillMissileBtn,
                "tank_refit_bay" => _tankRefitBayBtn,
                "tank_refit_ecm" => _tankRefitEcmBtn,
                "tank_refit_laser" => _tankRefitLaserBtn,
                "quest_road_list" => _questRoadListBtn,
                "quest_road_coop" => _questRoadCoopBtn,
                "quest_road_passage" => _questRoadPassageBtn,
                "space_screen_ship" => _spaceScreenShipBtn,
                "space_screen_pd" => _spaceScreenPdBtn,
                "space_screen_torp" => _spaceScreenTorpBtn,
                "rig_energy_tv" => _rigEnergyTvBtn,
                "rig_energy_chart" => _rigEnergyChartBtn,
                "rig_energy_survey" => _rigEnergySurveyBtn,
                "tycho_spec_salvage" => _tychoSpecSalvageBtn,
                "tycho_spec_lifter" => _tychoSpecLifterBtn,
                "tycho_spec_crawler" => _tychoSpecCrawlerBtn,
                "arena_atlas_bay" => _arenaAtlasBayBtn,
                "arena_atlas_minds" => _arenaAtlasMindsBtn,
                "arena_atlas_core" => _arenaAtlasCoreBtn,
                "relay_sla_pair" => _relaySlaPairBtn,
                "relay_sla_fleet" => _relaySlaFleetBtn,
                "relay_sla_chart" => _relaySlaChartBtn,
                "rig_lease_capex_tv" => _rigLeaseCapexTvBtn,
                "rig_lease_capex_bay" => _rigLeaseCapexBayBtn,
                "rig_lease_capex_coop" => _rigLeaseCapexCoopBtn,
                "export_sink_market" => _exportSinkMarketBtn,
                "export_sink_boards" => _exportSinkBoardsBtn,
                "export_sink_alloys" => _exportSinkAlloysBtn,
                "port_mill_vendors" => _portMillVendorsBtn,
                "port_mill_metals" => _portMillMetalsBtn,
                "port_mill_alloys" => _portMillAlloysBtn,
                "org_cap_market" => _orgCapMarketBtn,
                "org_cap_vendors" => _orgCapVendorsBtn,
                "org_cap_chart" => _orgCapChartBtn,
                "port_cast_vendors" => _portCastVendorsBtn,
                "port_cast_quest" => _portCastQuestBtn,
                "port_cast_passage" => _portCastPassageBtn,
                "ai_doctrine_minds" => _aiDoctrineMindsBtn,
                "ai_doctrine_core" => _aiDoctrineCoreBtn,
                "ai_doctrine_bay" => _aiDoctrineBayBtn,
                "picket_cast_chart" => _picketCastChartBtn,
                "picket_cast_ship" => _picketCastShipBtn,
                "picket_cast_minds" => _picketCastMindsBtn,
                "outer_bodies_chart" => _outerBodiesChartBtn,
                "outer_bodies_ship" => _outerBodiesShipBtn,
                "outer_bodies_survey" => _outerBodiesSurveyBtn,
                "ground_mob_tv" => _groundMobTvBtn,
                "ground_mob_chart" => _groundMobChartBtn,
                "ground_mob_bay" => _groundMobBayBtn,
                "ship_interior_ship" => _shipInteriorShipBtn,
                "ship_interior_bay" => _shipInteriorBayBtn,
                "ship_interior_passage" => _shipInteriorPassageBtn,
                "goods_density_market" => _goodsDensityMarketBtn,
                "goods_density_boards" => _goodsDensityBoardsBtn,
                "goods_density_alloys" => _goodsDensityAlloysBtn,
                "labor_tariff_bay" => _laborTariffBayBtn,
                "labor_tariff_quote" => _laborTariffQuoteBtn,
                "labor_tariff_market" => _laborTariffMarketBtn,
                "house_mind_minds" => _houseMindMindsBtn,
                "house_mind_core" => _houseMindCoreBtn,
                "house_mind_bay" => _houseMindBayBtn,
                "ground_weapon_bay" => _groundWeaponBayBtn,
                "ground_weapon_market" => _groundWeaponMarketBtn,
                "ground_weapon_he105" => _groundWeaponHe105Btn,
                "relay_trunk_pair" => _relayTrunkPairBtn,
                "relay_trunk_fleet" => _relayTrunkFleetBtn,
                "relay_trunk_chart" => _relayTrunkChartBtn,
                "field_terrain_chart" => _fieldTerrainChartBtn,
                "field_terrain_tv" => _fieldTerrainTvBtn,
                "field_terrain_crew" => _fieldTerrainCrewBtn,
                "core_gov_core" => _coreGovCoreBtn,
                "core_gov_tank" => _coreGovTankBtn,
                "core_gov_dray" => _coreGovDrayBtn,
                "space_rcs_ship" => _spaceRcsShipBtn,
                "space_rcs_bay" => _spaceRcsBayBtn,
                "space_rcs_market" => _spaceRcsMarketBtn,
                "works_cat_alloys" => _worksCatalogAlloysBtn,
                "works_cat_torpedo" => _worksCatalogTorpedoBtn,
                "works_cat_plant" => _worksCatalogPlantBtn,
                "scrap_yield_bay" => _scrapYieldBayBtn,
                "scrap_yield_quote" => _scrapYieldQuoteBtn,
                "scrap_yield_salvage" => _scrapYieldSalvageBtn,
                "cluster_match_chart" => _clusterMatchChartBtn,
                "cluster_match_ship" => _clusterMatchShipBtn,
                "cluster_match_survey" => _clusterMatchSurveyBtn,
                _ => null
            };
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public void SetMindMarketInputsForTests(
            string orgName = "",
            bool charterMode = false,
            string tradeSubject = "",
            string tradePlayer = "",
            string tradePrice = "",
            string pubFiled = "",
            int pubFormIndex = 0,
            string pubRoyalty = "0",
            string forkDraft = "")
        {
            if (_mindMarketOrgInput != null) _mindMarketOrgInput.text = orgName ?? string.Empty;
            _mindTradeKindIndex = charterMode ? 1 : 0;
            if (_mindTradeKindBtnLbl != null) _mindTradeKindBtnLbl.text = charterMode ? "Charter" : "Resale";
            if (_mindTradeSubjectInput != null) _mindTradeSubjectInput.text = tradeSubject ?? string.Empty;
            if (_mindTradePlayerInput != null) _mindTradePlayerInput.text = tradePlayer ?? string.Empty;
            if (_mindTradePriceInput != null) _mindTradePriceInput.text = tradePrice ?? string.Empty;
            if (_mindPubFiledInput != null) _mindPubFiledInput.text = pubFiled ?? string.Empty;
            _mindPubFormIndex = Mathf.Clamp(pubFormIndex, 0, MindPublishForms.Length - 1);
            if (_mindPubFormBtnLbl != null) _mindPubFormBtnLbl.text = MindPublishForms[_mindPubFormIndex];
            if (_mindPubRoyaltyInput != null) _mindPubRoyaltyInput.text = pubRoyalty ?? "0";
            if (_mindForkDraftInput != null) _mindForkDraftInput.text = forkDraft ?? string.Empty;
        }

        public bool TriggerMindMarketActionForTests(string action, string key = "")
        {
            Button btn = null;
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (act == "accept_trade" && !string.IsNullOrEmpty(key))
                _mindPrivateAcceptBtns.TryGetValue(key.Trim().ToLowerInvariant(), out btn);
            else
            {
                btn = act switch
                {
                    "list" => _mindListBtn,
                    "holdings" => _mindHoldingsBtn,
                    "trade_offer" => _mindTradeOfferBtn,
                    "trade_check" => _mindTradeCheckBtn,
                    "publish" => _mindPublishBtn,
                    "fork" => _mindForkBtn,
                    "detail_pay" => _mindDetailPayBtn,
                    "detail_complete" => _mindDetailCompleteBtn,
                    "detail_refund" => _mindDetailRefundBtn,
                    "renew_pay" => _mindRenewPayBtn,
                    "renew_decline" => _mindRenewDeclineBtn,
                    _ => null
                };
            }
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public void SetCorridorAtlasInputsForTests(
            string routeId = "ceres_stickney",
            string custodyObj = "",
            string custodyVendor = "",
            string packRef = "")
        {
            if (_corridorRouteInput != null) _corridorRouteInput.text = routeId ?? string.Empty;
            if (_custodySellObjInput != null) _custodySellObjInput.text = custodyObj ?? string.Empty;
            if (_custodySellVendorInput != null) _custodySellVendorInput.text = custodyVendor ?? string.Empty;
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
                "pack_next" => _rulesPackNextPageBtn,
                "custody_sell" => _vendorCustodySellBtn,
                "accept_custody" => _acceptVendorCustodyBtn,
                "inspect_custody" => _inspectVendorCustodyBtn,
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

        public bool TriggerAutonomyActionForTests(string action, string key = "")
        {
            Button btn = null;
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (act == "release_captive" && !string.IsNullOrEmpty(key))
                _captiveReleaseBtns.TryGetValue(key.Trim().TrimStart('#'), out btn);
            else
            {
                btn = act switch
                {
                    "ship_return" => _autonomyShipReturnBtn,
                    "ship_guard" => _autonomyShipGuardBtn,
                    "ship_hold" => _autonomyShipHoldBtn,
                    "rig_guard" => _autonomyRigGuardBtn,
                    "launch_mind" => _autonomyLaunchMindBtn,
                    "perms_read" => _autonomyPermsReadBtn,
                    "accept_loans" => _acceptRigLoansBtn,
                    "bay_in" => _autonomyBayInBtn,
                    "board_rig" => _autonomyBoardRigBtn,
                    "leave_rig" => _autonomyLeaveRigBtn,
                    "cab_focus" => _cabFocusBtn,
                    "cab_handoff" => _cabHandoffBtn,
                    "captives" => _autonomyCaptivesBtn,
                    _ => null
                };
            }
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public void SetWreckAndShipMindInputsForTests(
            string wreckId = "",
            string wreckFromEp = "",
            string wreckLotId = "",
            string wreckToEp = "",
            string ledgerEp = "",
            string shipMindLic = "",
            string shipMindOrg = "")
        {
            if (_wreckIdInput != null) _wreckIdInput.text = wreckId ?? string.Empty;
            if (_wreckFromEpInput != null) _wreckFromEpInput.text = wreckFromEp ?? string.Empty;
            if (_wreckLotIdInput != null) _wreckLotIdInput.text = wreckLotId ?? string.Empty;
            if (_wreckToEpInput != null) _wreckToEpInput.text = wreckToEp ?? string.Empty;
            if (_invLedgerEpInput != null) _invLedgerEpInput.text = ledgerEp ?? string.Empty;
            if (_shipMindLicInput != null) _shipMindLicInput.text = shipMindLic ?? string.Empty;
            if (_shipMindOrgInput != null) _shipMindOrgInput.text = shipMindOrg ?? string.Empty;
        }

        public bool TriggerWreckAndShipMindActionForTests(string action)
        {
            Button btn = (action ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "seal_mind" => _shipMindSealBtn,
                "unseal_mind" => _shipMindUnsealBtn,
                "recover_lot" => _wreckRecoverBtn,
                "inv_show" => _invShowBtn,
                "inv_res" => _invResBtn,
                _ => null
            };
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        private string ResolveEffectiveInvLedgerEndpoint()
        {
            if (_invLedgerEpInput != null && !string.IsNullOrWhiteSpace(_invLedgerEpInput.text))
                return _invLedgerEpInput.text.Trim();
            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            if (trade != null)
            {
                if (trade.ShipHoldVaultId > 0UL) return trade.ShipHoldVaultId.ToString(CultureInfo.InvariantCulture);
                if (trade.PortLockerOpen && trade.PortLockerVaultId > 0UL) return trade.PortLockerVaultId.ToString(CultureInfo.InvariantCulture);
            }
            return string.Empty;
        }

        public void SetExtractionDeskInputsForTests(
            string depositId,
            string endpointVaultId = "",
            string claimId = "",
            string principal = "",
            string contractId = "",
            string enforceAction = "contest",
            string issuer = "",
            string placeId = "")
        {
            if (_extPlaceInput != null) _extPlaceInput.text = placeId ?? string.Empty;
            if (_extDepositInput != null) _extDepositInput.text = depositId ?? string.Empty;
            if (_extEndpointInput != null) _extEndpointInput.text = endpointVaultId ?? string.Empty;
            if (_extClaimIdInput != null) _extClaimIdInput.text = claimId ?? string.Empty;
            if (_extIssuerInput != null) _extIssuerInput.text = issuer ?? string.Empty;
            if (_extPrincipalInput != null) _extPrincipalInput.text = principal ?? string.Empty;
            if (_extContractInput != null) _extContractInput.text = contractId ?? string.Empty;
            for (int i = 0; i < ClaimEnforceActions.Length; i++)
            {
                if (string.Equals(ClaimEnforceActions[i], enforceAction, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedClaimEnforceIndex = i;
                    break;
                }
            }
            if (_extEnforceModeBtnLbl != null)
                _extEnforceModeBtnLbl.text = $"Act: {ClaimEnforceActions[_selectedClaimEnforceIndex]}";
        }

        public bool TriggerExtractionActionForTests(string action)
        {
            Button btn = (action ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "survey" => _extSurveyBtn,
                "start" => _extStartBtn,
                "cycle" => _extCycleBtn,
                "stop" => _extStopBtn,
                "claim_transfer" => _extClaimTransferBtn,
                "claim_pledge" => _extClaimPledgeBtn,
                "claim_enforce" => _extClaimEnforceBtn,
                _ => null
            };
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public void SetFacilityTermsInputsForTests(string facilityId, bool ownerOnly, string marginPermille = "")
        {
            if (_facTermsIdInput != null) _facTermsIdInput.text = facilityId ?? string.Empty;
            _facTermsOwnerOnly = ownerOnly;
            if (_facTermsCustBtnLbl != null) _facTermsCustBtnLbl.text = _facTermsOwnerOnly ? "Cust: Owner" : "Cust: Public";
            if (_facTermsMarginInput != null) _facTermsMarginInput.text = marginPermille ?? string.Empty;
        }

        public void SetWorkOrderDraftInputsForTests(
            string pack,
            string recipe,
            string facilityId,
            string qty,
            string accountId,
            string sourceVault,
            string destVault,
            string beneficiary = "",
            string restampPolicy = "")
        {
            if (_woPackInput != null) _woPackInput.text = pack ?? string.Empty;
            if (_woRecipeInput != null) _woRecipeInput.text = recipe ?? string.Empty;
            if (_woFacilityInput != null) _woFacilityInput.text = facilityId ?? string.Empty;
            if (_woQtyInput != null) _woQtyInput.text = qty ?? string.Empty;
            if (_woAccountInput != null) _woAccountInput.text = accountId ?? string.Empty;
            if (_woSourceVaultInput != null) _woSourceVaultInput.text = sourceVault ?? string.Empty;
            if (_woDestVaultInput != null) _woDestVaultInput.text = destVault ?? string.Empty;
            if (_woBeneficiaryInput != null) _woBeneficiaryInput.text = beneficiary ?? string.Empty;
            if (_woRestampPolicyInput != null) _woRestampPolicyInput.text = restampPolicy ?? string.Empty;
        }

        public bool TriggerFacilityTermsSubmitForTests()
        {
            if (_facTermsSubmitBtn == null || !_facTermsSubmitBtn.interactable) return false;
            _facTermsSubmitBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerWorkOrderDraftForTests()
        {
            if (_woDraftSubmitBtn == null || !_woDraftSubmitBtn.interactable) return false;
            _woDraftSubmitBtn.onClick.Invoke();
            return true;
        }

        public bool ClickFacilityOrWoCardButtonForTests(string kind, string id)
        {
            Dictionary<string, Button> dict = (kind ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "reclaim" => _facReclaimBtns,
                "submit" => _woSubmitBtns,
                "deliver" => _woDeliverBtns,
                "restamp" => _woRestampBtns,
                "cancel" => _woCancelBtns,
                _ => null
            };
            if (dict == null || !dict.TryGetValue(id ?? string.Empty, out var btn) || btn == null || !btn.interactable)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        public void SetFleetCustodyInputsForTests(
            string objId,
            string principal = "",
            string detail = "",
            string upkeepAccount = "",
            string vaultId = "",
            string stolenVis = "public")
        {
            if (_custodyObjInput != null) _custodyObjInput.text = objId ?? string.Empty;
            if (_custodyPrincipalInput != null) _custodyPrincipalInput.text = principal ?? string.Empty;
            if (_custodyDetailInput != null) _custodyDetailInput.text = detail ?? string.Empty;
            if (_custodyUpkeepInput != null) _custodyUpkeepInput.text = upkeepAccount ?? string.Empty;
            if (_custodyVaultInput != null) _custodyVaultInput.text = vaultId ?? string.Empty;
            for (int i = 0; i < StolenVisModes.Length; i++)
            {
                if (string.Equals(StolenVisModes[i], stolenVis, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedStolenVisIndex = i;
                    break;
                }
            }
            if (_custodyStolenVisBtnLbl != null)
                _custodyStolenVisBtnLbl.text = $"Vis: {StolenVisModes[_selectedStolenVisIndex]}";
        }

        public void SetUnitGrantInputsForTests(
            string unitId,
            string granteeCharId,
            string capability = "operate_crew",
            bool delegable = false,
            bool returnOnly = false)
        {
            if (_grantUnitInput != null) _grantUnitInput.text = unitId ?? string.Empty;
            if (_grantCharInput != null) _grantCharInput.text = granteeCharId ?? string.Empty;
            for (int i = 0; i < TacSimEconomyParsers.UnitGrantCapabilities.Length; i++)
            {
                if (string.Equals(TacSimEconomyParsers.UnitGrantCapabilities[i].id, capability, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedGrantCapIndex = i;
                    break;
                }
            }
            _grantDelegableFlag = delegable;
            _grantReturnOnlyFlag = returnOnly;
            RefreshUnitGrantControlLabels();
        }

        private void RefreshUnitGrantControlLabels()
        {
            if (_grantCapBtnLbl != null)
                _grantCapBtnLbl.text = $"Cap: {TacSimEconomyParsers.UnitGrantCapabilities[_selectedGrantCapIndex].label}";
            if (_grantDelegableBtnLbl != null)
                _grantDelegableBtnLbl.text = _grantDelegableFlag ? "Delegate: ON" : "Delegate: OFF";
            if (_grantReturnOnlyBtnLbl != null)
                _grantReturnOnlyBtnLbl.text = _grantReturnOnlyFlag ? "Return: ON" : "Return: OFF";
        }

        public bool TriggerFleetCustodyActionForTests(string action)
        {
            Button btn = (action ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "transfer" => _custodyTransferBtn,
                "assign" => _custodyAssignBtn,
                "upkeep" => _custodyUpkeepBtn,
                "stolen" => _custodyStolenBtn,
                "writeoff" => _custodyWriteoffBtn,
                "deposit" => _custodyDepositBtn,
                "check_grant" => _grantCheckBtn,
                "issue_grant" => _grantIssueBtn,
                _ => null
            };
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
            return true;
        }

        public bool ClickCustodyCardButtonForTests(string kind, string id)
        {
            Dictionary<string, Button> dict = (kind ?? string.Empty).Trim().ToLowerInvariant() switch
            {
                "vault_close" => _custodyVaultCloseBtns,
                "vault_withdraw" => _custodyVaultWithdrawBtns,
                "grant_revoke" => _custodyGrantRevokeBtns,
                _ => null
            };
            if (dict == null || !dict.TryGetValue(id ?? string.Empty, out var btn) || btn == null || !btn.interactable)
                return false;
            btn.onClick.Invoke();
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

        public bool TriggerTreasuryRefreshForTests(string section)
        {
            string s = (section ?? string.Empty).Trim().ToLowerInvariant();
            string cmd = s switch
            {
                "accounts" => TacSimEconomyParsers.FormatAccountListCommand(),
                "approvals" => TacSimEconomyParsers.FormatEconApprovalsCommand(),
                "holds" => TacSimEconomyParsers.FormatHoldListCommand(),
                "obligations" => TacSimEconomyParsers.FormatObligationListCommand(),
                "contracts" => TacSimEconomyParsers.FormatContractListCommand(),
                _ => string.Empty
            };
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }

        public bool TriggerTreasuryPayForTests()
        {
            if (_treasuryPayBtn == null) return false;
            _treasuryPayBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerTreasuryPlaceHoldForTests()
        {
            if (_treasuryHoldBtn == null) return false;
            _treasuryHoldBtn.onClick.Invoke();
            return true;
        }

        public bool ClickTreasuryApprovalButtonForTests(string requestId, bool approve)
        {
            var dict = approve ? _treasuryApprovalApproveBtns : _treasuryApprovalDenyBtns;
            if (!dict.TryGetValue(requestId ?? string.Empty, out var btn) || btn == null || !btn.interactable)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        public bool ClickTreasuryHoldActionForTests(string holdId, bool capture)
        {
            var dict = capture ? _treasuryHoldCaptureBtns : _treasuryHoldReleaseBtns;
            if (!dict.TryGetValue(holdId ?? string.Empty, out var btn) || btn == null || !btn.interactable)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        public bool ClickTreasuryObligationActionForTests(string obligationId, string action)
        {
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            var dict = act == "reinstate"
                ? _treasuryObligationReinstateBtns
                : (act == "advance" ? _treasuryObligationAdvanceBtns : _treasuryObligationCancelBtns);
            if (!dict.TryGetValue(obligationId ?? string.Empty, out var btn) || btn == null || !btn.interactable)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        public bool ClickTreasuryContractActionForTests(string contractId, string action)
        {
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            Dictionary<string, Button> dict = act switch
            {
                "accept" => _treasuryContractAcceptBtns,
                "attest" => _treasuryContractAttestBtns,
                "settle" => _treasuryContractSettleBtns,
                _ => _treasuryContractCancelBtns
            };
            if (!dict.TryGetValue(contractId ?? string.Empty, out var btn) || btn == null || !btn.interactable)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        private decimal ResolveTreasuryAmountCredits()
        {
            string raw = _treasuryAmountInput != null ? (_treasuryAmountInput.text ?? string.Empty).Trim() : string.Empty;
            return decimal.TryParse(raw, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal val) && val > 0m
                ? val
                : 0m;
        }

        private ulong ResolveActiveBidVaultId()
        {
            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            if (trade == null) return 0UL;
            ulong lk = trade.PortLockerOpen ? trade.PortLockerVaultId : 0UL;
            ulong hold = trade.ShipHoldVaultId;
            return _bidUseLockerVault ? (lk > 0UL ? lk : hold) : (hold > 0UL ? hold : lk);
        }

        private ulong ResolveActiveCrystallizeVaultId()
        {
            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            if (trade == null) return 0UL;
            ulong lk = trade.PortLockerOpen ? trade.PortLockerVaultId : 0UL;
            ulong hold = trade.ShipHoldVaultId;
            return _crystallizeUseLockerVault ? (lk > 0UL ? lk : hold) : (hold > 0UL ? hold : lk);
        }

        public void RefreshPersonalBidEscrowPreview()
        {
            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            ulong vaultId = ResolveActiveBidVaultId();
            if (_bidGoodBtnLbl != null)
                _bidGoodBtnLbl.text = $"Good: {BidCommodityGoods[_selectedBidGoodIndex].code}";
            if (_bidVaultBtnLbl != null)
            {
                bool isLocker = trade != null && trade.PortLockerOpen && vaultId == trade.PortLockerVaultId && vaultId > 0UL;
                _bidVaultBtnLbl.text = vaultId > 0UL
                    ? (isLocker ? $"Into: Locker #{vaultId}" : $"Into: Hold #{vaultId}")
                    : "Into: No Vault";
            }
            int qty = _bidQtyInput != null && int.TryParse(_bidQtyInput.text.Trim(), out int q) ? Math.Max(0, q) : 0;
            decimal priceCr = 0m;
            if (_bidPriceInput != null)
                decimal.TryParse(_bidPriceInput.text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out priceCr);
            long escrowMinor = (qty > 0 && priceCr > 0m) ? (long)Math.Round(qty * priceCr * 100m, MidpointRounding.AwayFromZero) : 0L;
            bool affordable = escrowMinor <= 0L || trade == null || !trade.HasCreditBalance || escrowMinor <= trade.CreditsMinor;
            if (_bidEscrowHintText != null)
            {
                if (vaultId == 0UL)
                    _bidEscrowHintText.text = "Dock a ship or open a Port Locker for a destination vault (+market/bid).";
                else if (escrowMinor > 0L)
                {
                    string status = affordable ? "AFFORDABLE" : "INSUFFICIENT CREDITS";
                    _bidEscrowHintText.text = string.Format(
                        CultureInfo.InvariantCulture,
                        "ESCROW: {0:0.00}cr into vault#{1} · [{2}]",
                        escrowMinor / 100m,
                        vaultId,
                        status);
                }
                else
                {
                    _bidEscrowHintText.text = $"Enter qty and unit price (cr) to post a standing buy bid into vault#{vaultId}.";
                }
            }
            if (_bidSubmitBtn != null) _bidSubmitBtn.interactable = vaultId > 0UL && escrowMinor > 0L && affordable;
        }

        public void SetPersonalBidDraftForTests(
            string goodSlug,
            int qty,
            decimal priceCr,
            bool useLockerVault = true,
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
            _bidUseLockerVault = useLockerVault;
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

        public bool TriggerInvLotsQueryForTests(bool lockerVault)
        {
            var btn = lockerVault ? _lotLockerQueryBtn : _lotHoldQueryBtn;
            if (btn == null || !btn.interactable) return false;
            btn.onClick.Invoke();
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

        public bool TriggerUseLotForAskForTests(string lotId)
        {
            if (string.IsNullOrWhiteSpace(lotId) || !_lotUseAskButtons.TryGetValue(lotId.Trim(), out var btn) || btn == null)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        public bool TriggerInspectLotForTests(string lotId)
        {
            if (string.IsNullOrWhiteSpace(lotId) || !_lotInspectButtons.TryGetValue(lotId.Trim(), out var btn) || btn == null)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        public bool TriggerSplitLotForTests(string lotId)
        {
            if (string.IsNullOrWhiteSpace(lotId) || !_lotSplitButtons.TryGetValue(lotId.Trim(), out var btn) || btn == null)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        public bool TriggerToggleMergeLotForTests(string lotId)
        {
            if (string.IsNullOrWhiteSpace(lotId) || !_lotMergeToggleButtons.TryGetValue(lotId.Trim(), out var btn) || btn == null)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        public bool TriggerMergeSelectedLotsForTests()
        {
            if (_lotMergeSelectedBtn == null || !_lotMergeSelectedBtn.interactable) return false;
            _lotMergeSelectedBtn.onClick.Invoke();
            return true;
        }

        public bool TriggerDissolveLotForTests(string lotId)
        {
            if (string.IsNullOrWhiteSpace(lotId) || !_lotDissolveButtons.TryGetValue(lotId.Trim(), out var btn) || btn == null)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        public bool TriggerMarketVendorsForTests()
        {
            if (_marketVendorsBtn == null) return false;
            _marketVendorsBtn.onClick.Invoke();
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
            _emitCommand?.Invoke(_jobsQuestFilterKind == "survey" ? "+market/jobs survey" : "+market/jobs haul");
            return true;
        }

        public bool TriggerQuestHistoryTrendForTests()
        {
            if (string.IsNullOrEmpty(_questHistorySlug)) return false;
            SelectQuestHistoryCommodityIfAvailable();
            ClearHistorySeries($"Fetching 24 IC-week house series for <b>{MushProtocol.EscapeUnityRichText(_questHistorySlug)}</b>...");
            _emitCommand?.Invoke($"+market/history tacsim:{_questHistorySlug}");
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

        public bool TriggerBayCancelOrderForTests()
        {
            if (LatestBayReport == null || !LatestBayReport.HasReport || LatestBayReport.ActiveOrderStatus != "open")
                return false;
            string target = !string.IsNullOrEmpty(LatestBayReport.HullRef) ? LatestBayReport.HullRef : ResolveBayTarget();
            _emitCommand?.Invoke($"+bay/cancel {target}");
            return true;
        }

        public bool TriggerCoreOrderForTests(string coreClass, bool confirm = false)
        {
            string cls = (coreClass ?? string.Empty).Trim().ToUpperInvariant();
            if (cls != "I" && cls != "II" && cls != "III") return false;
            _emitCommand?.Invoke(confirm ? $"+core/buy {cls} go" : $"+core/buy {cls}");
            return true;
        }

        public bool TriggerCoreFitForTests(string coreRef, bool confirm = true)
        {
            if (string.IsNullOrWhiteSpace(coreRef)) return false;
            string hull = ResolveBayTarget();
            _emitCommand?.Invoke(confirm ? $"+core/fit {coreRef.Trim()}={hull} go" : $"+core/fit {coreRef.Trim()}={hull}");
            return true;
        }

        public bool TriggerCoreAcceptOfferForTests(string coreId, bool confirm = true)
        {
            if (string.IsNullOrWhiteSpace(coreId)) return false;
            string id = coreId.Trim().TrimStart('#');
            _emitCommand?.Invoke(confirm ? $"+core/accept #{id}=go" : $"+core/accept #{id}");
            return true;
        }

        public bool TriggerCoreSellForTests(string coreRef, bool confirm = true)
        {
            string cmd = TacSimEconomyParsers.FormatCoreSellCommand(coreRef, confirm);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }

        public bool TriggerCoreOfferForTests(string targetRef, string buyer, decimal priceCredits)
        {
            string cmd = TacSimEconomyParsers.FormatCoreOfferCommand(targetRef, buyer, priceCredits);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }

        public bool TriggerCoreWithdrawOfferForTests(string targetRef)
        {
            string cmd = TacSimEconomyParsers.FormatCoreOfferWithdrawCommand(targetRef);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }

        public bool TriggerEndUserApplyForTests(bool confirm = false)
        {
            _emitCommand?.Invoke(confirm ? "+enduser/apply go" : "+enduser/apply");
            return true;
        }

        public bool TriggerSalvageBuyForTests(string hullRef, bool confirm = true)
        {
            string cmd = TacSimEconomyParsers.FormatSalvageBuyCommand(hullRef, confirm);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
            return true;
        }

        public bool TriggerSalvageClaimForTests(string hullRef, bool confirm = true)
        {
            string cmd = TacSimEconomyParsers.FormatSalvageClaimCommand(hullRef, confirm);
            if (string.IsNullOrEmpty(cmd)) return false;
            _emitCommand?.Invoke(cmd);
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

        public bool TriggerSortieActivateForTests(int draftId, string duty = "mining")
        {
            if (LatestSortieBoard == null) return false;
            for (int i = 0; i < LatestSortieBoard.Drafts.Count; i++)
            {
                var d = LatestSortieBoard.Drafts[i];
                if (d.DraftId == draftId)
                {
                    string cmd = duty == "combat" ? d.ActivateCombatCommand
                        : duty == "recovery" ? d.ActivateRecoveryCommand
                        : d.ActivateMiningCommand;
                    _emitCommand?.Invoke(cmd);
                    return true;
                }
            }
            return false;
        }

        public bool TriggerSortiePreflightForTests()
        {
            if (LatestSortieBoard == null || string.IsNullOrEmpty(LatestSortieBoard.PreflightCommand))
                return false;
            _emitCommand?.Invoke(LatestSortieBoard.PreflightCommand);
            return true;
        }

        public bool TriggerSortieLaunchAllForTests()
        {
            if (LatestSortieBoard == null || string.IsNullOrEmpty(LatestSortieBoard.LaunchAllCommand))
                return false;
            _emitCommand?.Invoke(LatestSortieBoard.LaunchAllCommand);
            return true;
        }

        public bool TriggerSortieSeatForTests(int slotNum)
        {
            if (LatestSortieBoard == null) return false;
            for (int i = 0; i < LatestSortieBoard.Slots.Count; i++)
            {
                var s = LatestSortieBoard.Slots[i];
                if (s.Slot == slotNum && !string.IsNullOrEmpty(s.SeatCommand))
                {
                    _emitCommand?.Invoke(s.SeatCommand);
                    return true;
                }
            }
            return false;
        }

        public bool TriggerSortieRecoverForTests(int slotNum)
        {
            if (LatestSortieBoard == null) return false;
            for (int i = 0; i < LatestSortieBoard.Slots.Count; i++)
            {
                var s = LatestSortieBoard.Slots[i];
                if (s.Slot == slotNum && !string.IsNullOrEmpty(s.RecoverCommand))
                {
                    _emitCommand?.Invoke(s.RecoverCommand);
                    return true;
                }
            }
            return false;
        }

        public bool SelectQuestHistoryCommodityIfAvailable()
        {
            if (string.IsNullOrEmpty(_questHistorySlug)) return false;
            SelectedHistoryGood = _questHistorySlug;
            int idx = FindHistoryGoodIndex(_questHistorySlug);
            HighlightGoodButtons(idx);
            RefreshHistoryLiveStrip();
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
            _industryQuestClosesTradeModal = false;
            if (_industryQuestBanner != null)
            {
                _industryQuestBanner.SetActive(showInd);
                if (showRefit)
                {
                    bool hasStowageSummary = !string.IsNullOrEmpty(refitReadinessSummary);
                    bool refitBlocked = hasStowageSummary && !refitReady;
                    _industryQuestIsClearHold = refitBlocked;
                    _industryQuestCommand = coopActionCommand.Trim();
                    if (_industryQuestLabel != null)
                    {
                        string hdr = string.IsNullOrEmpty(coopActionLabel) ? "REFIT DRAY-P" : coopActionLabel.ToUpperInvariant();
                        string detail = hasStowageSummary ? refitReadinessSummary : _industryQuestCommand;
                        string prefix = refitBlocked
                            ? "[CLEAR HOLD FIRST]"
                            : (hasStowageSummary ? "[READY TO REFIT]" : "[QUEST]");
                        _industryQuestLabel.text = $"{prefix} {hdr} — {detail}{stepSuffix}";
                    }
                    if (_industryQuestBtnLabel != null)
                        _industryQuestBtnLabel.text = refitBlocked ? "CLEAR HOLD AT EXCHANGE" : $"Run {_industryQuestCommand}";
                    if (_industryQuestBannerBg != null)
                        _industryQuestBannerBg.color = refitReady
                            ? new Color(0.08f, 0.34f, 0.22f, 0.94f)
                            : new Color(0.32f, 0.24f, 0.08f, 0.94f);
                }
                else if (showRecoverRig)
                {
                    _industryQuestCommand = "+tv/1 recover go";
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
                    _jobsQuestReadyCommand = "+tv/1 recover go";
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
                            ? $"[QUEST] Surface Survey Commissions — check open Ceres survey contracts (+market/jobs survey){stepSuffix}"
                            : $"[QUEST] Corridor Haulage -> {questDestPortLabel.Trim()} — stack bonus freight (+market/jobs haul){stepSuffix}";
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
                        _jobsQuestLabel.text = "[★ CORRIDOR CAPTAIN 7/7] Guided Tour Complete — Open corridor freight & survey contracts unlocked";
                    if (_jobsQuestBtnLabel != null)
                        _jobsQuestBtnLabel.text = "Browse Haulage";
                    if (_jobsQuestBannerBg != null)
                        _jobsQuestBannerBg.color = new Color(0.08f, 0.34f, 0.22f, 0.94f);
                }
            }
            UpdateJobsVerticalLayout();
        }

        // Two-click confirmation state for financial / contract commitments (`U-M15`)
        private string _armedConfirmKey;
        private Text _armedConfirmLabel;
        private string _armedOriginalText;
        private float _armedAtTime;
        private const float ConfirmWindowSeconds = 8f;

        public bool IsAnyInputFocused =>
            (_jobIdInput != null && _jobIdInput.isFocused) ||
            (_surveyIdInput != null && _surveyIdInput.isFocused) ||
            (_haulQtyInput != null && _haulQtyInput.isFocused) ||
            (_haulFeeInput != null && _haulFeeInput.isFocused) ||
            (_workOrderIdInput != null && _workOrderIdInput.isFocused) ||
            (_bayHullInput != null && _bayHullInput.isFocused) ||
            (_debtIdInput != null && _debtIdInput.isFocused) ||
            (_postTargetInput != null && _postTargetInput.isFocused) ||
            (_postPriceInput != null && _postPriceInput.isFocused) ||
            (_postDaysInput != null && _postDaysInput.isFocused) ||
            (_treasuryFromInput != null && _treasuryFromInput.isFocused) ||
            (_treasuryToInput != null && _treasuryToInput.isFocused) ||
            (_treasuryAmountInput != null && _treasuryAmountInput.isFocused) ||
            (_treasuryAssetOrForInput != null && _treasuryAssetOrForInput.isFocused) ||
            (_treasuryReasonInput != null && _treasuryReasonInput.isFocused) ||
            (_custodyObjInput != null && _custodyObjInput.isFocused) ||
            (_custodyPrincipalInput != null && _custodyPrincipalInput.isFocused) ||
            (_custodyDetailInput != null && _custodyDetailInput.isFocused) ||
            (_custodyUpkeepInput != null && _custodyUpkeepInput.isFocused) ||
            (_custodyVaultInput != null && _custodyVaultInput.isFocused) ||
            (_grantUnitInput != null && _grantUnitInput.isFocused) ||
            (_grantCharInput != null && _grantCharInput.isFocused) ||
            (_facTermsIdInput != null && _facTermsIdInput.isFocused) ||
            (_facTermsMarginInput != null && _facTermsMarginInput.isFocused) ||
            (_woPackInput != null && _woPackInput.isFocused) ||
            (_woRecipeInput != null && _woRecipeInput.isFocused) ||
            (_woFacilityInput != null && _woFacilityInput.isFocused) ||
            (_woQtyInput != null && _woQtyInput.isFocused) ||
            (_woAccountInput != null && _woAccountInput.isFocused) ||
            (_woSourceVaultInput != null && _woSourceVaultInput.isFocused) ||
            (_woDestVaultInput != null && _woDestVaultInput.isFocused) ||
            (_woBeneficiaryInput != null && _woBeneficiaryInput.isFocused) ||
            (_woRestampPolicyInput != null && _woRestampPolicyInput.isFocused) ||
            (_extPlaceInput != null && _extPlaceInput.isFocused) ||
            (_extDepositInput != null && _extDepositInput.isFocused) ||
            (_extEndpointInput != null && _extEndpointInput.isFocused) ||
            (_extClaimIdInput != null && _extClaimIdInput.isFocused) ||
            (_extIssuerInput != null && _extIssuerInput.isFocused) ||
            (_extPrincipalInput != null && _extPrincipalInput.isFocused) ||
            (_extContractInput != null && _extContractInput.isFocused) ||
            (_wreckIdInput != null && _wreckIdInput.isFocused) ||
            (_wreckFromEpInput != null && _wreckFromEpInput.isFocused) ||
            (_wreckLotIdInput != null && _wreckLotIdInput.isFocused) ||
            (_wreckToEpInput != null && _wreckToEpInput.isFocused) ||
            (_invLedgerEpInput != null && _invLedgerEpInput.isFocused) ||
            (_shipMindLicInput != null && _shipMindLicInput.isFocused) ||
            (_shipMindOrgInput != null && _shipMindOrgInput.isFocused);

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
                _haulGoodBtnLabel.text = $"Good: {SelectedHaulGood}";
            RefreshJobsHaulReadiness();
        }

        public void SetSelectedSurveyId(string surveyId)
        {
            if (string.IsNullOrWhiteSpace(surveyId)) return;
            string trimmed = surveyId.Trim();
            SelectedSurveyId = trimmed;
            for (int i = 0; i < CanonicalSurveyIds.Length; i++)
            {
                if (string.Equals(CanonicalSurveyIds[i], trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    _selectedSurveyIndex = i;
                    break;
                }
            }
            if (_surveyIdInput != null)
                _surveyIdInput.text = trimmed;
        }

        public void DisarmConfirm()
        {
            if (_armedConfirmLabel != null && !string.IsNullOrEmpty(_armedOriginalText))
                _armedConfirmLabel.text = _armedOriginalText;
            _armedConfirmKey = null;
            _armedConfirmLabel = null;
            _armedOriginalText = null;
            DisarmIndustryCancelConfirm();
        }

        private void DisarmIndustryCancelConfirm()
        {
            if (!string.IsNullOrEmpty(_armedIndustryCancelKey))
            {
                if (_orderCancelLblByKey.TryGetValue(_armedIndustryCancelKey, out var lbl) && lbl != null)
                    lbl.text = "CANCEL";
                if (_orderCancelBtnByKey.TryGetValue(_armedIndustryCancelKey, out var btn) && btn != null)
                {
                    var img = btn.GetComponent<Image>();
                    if (img != null) img.color = new Color(0.42f, 0.18f, 0.20f);
                }
            }
            _armedIndustryCancelKey = string.Empty;
        }

        private bool HandleIndustryOrderCancelClick(string orderKey, string cancelCmd, Button btn, Text lbl)
        {
            if (string.IsNullOrEmpty(orderKey) || string.IsNullOrEmpty(cancelCmd)) return false;
            if (!string.Equals(_armedIndustryCancelKey, orderKey, StringComparison.OrdinalIgnoreCase))
            {
                DisarmIndustryCancelConfirm();
                _armedIndustryCancelKey = orderKey;
                if (lbl != null) lbl.text = "CONFIRM CANCEL?";
                if (btn != null)
                {
                    var img = btn.GetComponent<Image>();
                    if (img != null) img.color = new Color(0.76f, 0.16f, 0.18f);
                }
                NotifyIndustryConfirm("Cancel order (forfeits booking fee & elapsed work)");
                return false;
            }
            DisarmIndustryCancelConfirm();
            _emitCommand?.Invoke(cancelCmd);
            return true;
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

        public void ClearHistorySeries(string statusPrompt = null)
        {
            HistoryReply.Clear();
            LatestHistory = new ParsedPriceHistorySummary();
            if (_historySparkText != null)
            {
                _historySparkText.text = !string.IsNullOrEmpty(statusPrompt)
                    ? statusPrompt
                    : "Select a commodity above to view 24 IC-week house ask & bid price trends.";
            }
            RebuildHistoryChartBars(null);
        }

        public void ResetSessionState()
        {
            DisarmConfirm();
            SelectedHistoryGood = "volatiles";
            SetSelectedHaulGood("volatiles");
            SetSelectedSurveyId("ahuna-a");
            ApplyQuestGuidance(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, false);
            ClearHistorySeries();
            LatestInventoryLots = new ParsedInventoryLotsView();
            LatestMarketDirectory = new ParsedMarketDirectoryView();
            _selectedMergeLots.Clear();
            _armedDissolveLotId = string.Empty;
            if (_postBidPanel != null) _postBidPanel.SetActive(false);
            if (_lotInspectorPanel != null) _lotInspectorPanel.SetActive(false);
            if (_treasuryDeskPanel != null) _treasuryDeskPanel.SetActive(false);
            if (_fleetCustodyPanel != null) _fleetCustodyPanel.SetActive(false);
            if (_facilityWoPanel != null) _facilityWoPanel.SetActive(false);
            if (_extractionDeskPanel != null) _extractionDeskPanel.SetActive(false);
            if (_wreckLedgerPanel != null) _wreckLedgerPanel.SetActive(false);
            if (_autonomyCaptivesPanel != null) _autonomyCaptivesPanel.SetActive(false);
            if (_corridorAtlasPanel != null) _corridorAtlasPanel.SetActive(false);
            if (_mindMarketPanel != null) _mindMarketPanel.SetActive(false);
            if (_sortiePlanningPanel != null) _sortiePlanningPanel.SetActive(false);
            LatestSortiePlanning = new ParsedSortiePlanningAndStationDesk();
            SortiePlanningSummarySnapshot = string.Empty;
            _sortieDutyIndex = 0;
            _sortieOpSlot = 1;
            if (_sortieDutyBtnLbl != null) _sortieDutyBtnLbl.text = "mining";
            if (_sortieOpSlotBtnLbl != null) _sortieOpSlotBtnLbl.text = "S1";
            if (_sortieDraftRevInput != null) _sortieDraftRevInput.text = string.Empty;
            if (_sortieWpXInput != null) _sortieWpXInput.text = string.Empty;
            if (_sortieWpYInput != null) _sortieWpYInput.text = string.Empty;
            if (_sortiePresetNameInput != null) _sortiePresetNameInput.text = string.Empty;
            if (_sortieOpRefInput != null) _sortieOpRefInput.text = string.Empty;
            _sortieConsentAcceptBtn = null;
            _sortieConsentReadyBtn = null;
            _sortieConsentDeclineBtn = null;
            _sortieRosterDeactivateBtn = null;
            _stationDrivingReleaseBtn = null;
            _stationDrivingCancelBtn = null;
            if (_journeyMindPanel != null) _journeyMindPanel.SetActive(false);
            LatestJourneyWorkshop = new ParsedJourneyAndMindWorkshopDesk();
            if (_recoveryContactsPanel != null) _recoveryContactsPanel.SetActive(false);
            LatestRecoveryAndContacts = new ParsedRecoveryAndContactsDesk();
            if (_campaignForcesOpsPanel != null) _campaignForcesOpsPanel.SetActive(false);
            LatestCampaignForcesOps = new ParsedCampaignForcesAndOpsDesk();
            _profitAdvisorOpen = false;
            LatestRefiningMargins.Clear();
            LatestCorridorTradeOpps.Clear();
            LatestBayTriagePlan = null;
            BayTriageBudgetSnapshot = string.Empty;
            _bayTriageFlightBtn = null;
            _bayTriageCombatBtn = null;
            _bayTriageAllBtn = null;
            _bayTriageClearBtn = null;
            _bayTriageBudgetLbl = null;
            _refiningQuoteBtns.Clear();
            _refiningOrderBtns.Clear();
            _corridorOppRulesBtns.Clear();
            _corridorOppPlotBtns.Clear();
            _bomRecipeId = "tv_prospector";
            _bomBatches = 1;
            LatestOreHaulPipelines.Clear();
            LatestBomProcurementPlan = null;
            LatestTopProcurementPlans.Clear();
            _orePipelineStage1QuoteBtns.Clear();
            _orePipelineStage1OrderBtns.Clear();
            _orePipelineStage2QuoteBtns.Clear();
            _bomShortfallQuoteBtns.Clear();
            _bomQuoteRecipeBtn = null;
            _bomOrderRecipeBtn = null;
            _circuitCrewCount = 1;
            LatestRoundTripCircuits.Clear();
            LatestCoopBuyoutForecast = null;
            _circuitQuoteOutBtns.Clear();
            _circuitRulesBtns.Clear();
            _circuitPlotBtns.Clear();
            _buyoutRefreshBtn = null;
            _buyoutSignBtn = null;
            LatestBayStripVsRepairPlan = null;
            LatestBayRefitParts.Clear();
            _bayStripAdvisorBtns.Clear();
            _refitPartFitBtns.Clear();
            _refitPartBuyBtns.Clear();
            _refitPartCraftBtns.Clear();
            LatestMiningYieldAdvisor = null;
            LatestMunitionsRestock = null;
            _miningClaimsRefreshBtn = null;
            _miningClaimPlotBtn = null;
            _miningClaimRenewBtn = null;
            _miningOreSurveyBtns.Clear();
            _miningOreCycleBtns.Clear();
            _miningOreSmeltBtns.Clear();
            _munitionsBayRearmBtn = null;
            _munitionsBuyBtns.Clear();
            _munitionsCraftBtns.Clear();
            LatestCargoLiquidation = null;
            LatestLockerEconomics = null;
            _cargoSellLocalBtns.Clear();
            _cargoRefineBtns.Clear();
            _cargoPlotHaulBtns.Clear();
            _lockerCheckBtn = null;
            _lockerOpenBtn = null;
            _lockerDebtsBtn = null;
            LatestIndustryQueueTracker = null;
            LatestMarketMakerSpreads.Clear();
            _queueRefreshWorksBtn = null;
            _queueRefreshYardBtn = null;
            _queuePriorityActionBtn = null;
            _queueShortfallQuoteBtns.Clear();
            _mmSpreadDepthBtns.Clear();
            _mmSpreadHistoryBtns.Clear();
            _preflightDestPortId = "stickney";
            _preflightRoundTripReserve = true;
            LatestVoyagePreflight = null;
            LatestDebtSolvency = null;
            _preflightQuoteFuelBtn = null;
            _preflightQuoteStoresBtn = null;
            _preflightInspectBayBtn = null;
            _preflightRearmBtn = null;
            _preflightPlotBtn = null;
            _solvencyRefreshDebtsBtn = null;
            _solvencyPayPriorityBtn = null;
            LatestOptimalCargoMix = null;
            LatestJobAndTradeStack = null;
            _cargoMixPlotBtn = null;
            _cargoMixRefreshJobsBtn = null;
            _cargoMixQuoteBtns.Clear();
            _stackedJobActionBtns.Clear();
            LatestFacilityWorkOrderRouter = null;
            LatestSalvagePortfolioAdvisor = null;
            _facRouterRefreshFacBtn = null;
            _facRouterRefreshWoBtn = null;
            _facRouterPriorityBtn = null;
            _facRouterShowBtns.Clear();
            _salvageRefreshClaimsBtn = null;
            _salvageRefreshForSaleBtn = null;
            _salvageClaimFileBtns.Clear();
            _salvageClaimBoxBtns.Clear();
            _salvageHullPreviewBtns.Clear();
            _salvageHullBuyBtns.Clear();
            LatestTriangleTradeLoops = new List<TriangleTradeLoopRow>();
            LatestHistoryPriceSignal = null;
            _triLoopQuoteBtns.Clear();
            _triLoopPlotBtns.Clear();
            _triLoopRulesBtns.Clear();
            _histScanBtns.Clear();
            _histSignalRefreshBtn = null;
            _histSignalDepthBtn = null;
            _histSignalBuyDipBtn = null;
            _histSignalSellPeakBtn = null;
            LatestCrewPayrollBurn = null;
            LatestCoreUpgradePlanner = null;
            _payrollRefreshCrewBtn = null;
            _payrollRefreshPassagesBtn = null;
            _payrollBoardPaxBtn = null;
            _payrollTopUpStoresBtn = null;
            _coreUpgradeRefreshShopBtn = null;
            _coreUpgradeRefreshOffersBtn = null;
            _coreUpgradeCheckEndUserBtn = null;
            _coreUpgradeApplyEndUserBtn = null;
            _coreUpgradeQuoteTradeInBtn = null;
            _coreUpgradeConfirmTradeInBtn = null;
            _coreUpgradePreviewFitBtn = null;
            _coreUpgradeTierQuoteBtns.Clear();
            _coreUpgradeTierOrderBtns.Clear();
            LatestMiningRigCyclePlanner = null;
            LatestFleetBayReadiness = null;
            _rigCycleDepositsBtn = null;
            _rigCycleClaimsBtn = null;
            _rigCycleBayOutBtn = null;
            _rigCycleAcceptLoanBtn = null;
            _rigCycleSurveyBtns.Clear();
            _rigCycleRunBtns.Clear();
            _fleetReadinessAssetsBtn = null;
            _fleetReadinessBayBtn = null;
            _fleetReadinessMindBtn = null;
            _fleetReadinessRearmBtn = null;
            _fleetReadinessUnsealPreviewBtn = null;
            _fleetReadinessUnsealConfirmBtn = null;
            _fleetReadinessReturnLoanerBtn = null;
            _lastPersonalMarketDesk = null;
            LatestPersonalOrderBook = null;
            LatestFieldRepairBale = null;
            _personalBookMineBtn = null;
            _personalBookOrdersBtn = null;
            _personalBookDepthBtns.Clear();
            _personalBookWithdrawBtns.Clear();
            _baleInspectBayBtn = null;
            _baleTakeBerthBtn = null;
            _baleReturnBtn = null;
            _baleQuoteAlloysBtn = null;
            _baleQuotePartsBtn = null;
            _baleCraftAlloysBtn = null;
            _baleCraftPartsBtn = null;
            LatestMindLicenseEconomics = null;
            LatestActiveContractPortfolio = null;
            _mindEconHoldingsBtn = null;
            _mindEconBrowseBtn = null;
            _mindEconPriorityBtn = null;
            _contractPortHaulsBtn = null;
            _contractPortEscortsBtn = null;
            _contractPortFindEscortBtn = null;
            _contractPortPriorityBtn = null;
            _contractPortCorridorRulesBtn = null;
            LatestTreasuryLiquidity = null;
            LatestWreckRecoveryLogistics = null;
            _treasuryLiqAccountsBtn = null;
            _treasuryLiqApprovalsBtn = null;
            _treasuryLiqObligationsBtn = null;
            _treasuryLiqPriorityBtn = null;
            _wreckLogScanBtn = null;
            _wreckLogVaultsBtn = null;
            _wreckLogInspectDestBtn = null;
            _wreckLogListLotsBtns.Clear();
            LatestHullVariantRefit = null;
            LatestCarrierJourneyAdvisor = null;
            _variantRefitBayBtn = null;
            _variantRefitProspectorBtn = null;
            _variantRefitStandardBtn = null;
            _journeyAdvRefreshBtn = null;
            _journeyAdvShowBtn = null;
            _journeyAdvCommitBtn = null;
            LatestCommoditySpreadMatrix = null;
            LatestSupplyChainBottleneck = null;
            _spreadMatrixRefreshBtn = null;
            _spreadMatrixDepthBtns.Clear();
            _spreadMatrixSourceBtns.Clear();
            _supplyChainTopActionBtn = null;
            _supplyChainMaterialBtns.Clear();
            LatestClaimWorkFloorReserve = null;
            LatestLoopAutopilotSequence = null;
            _claimReserveRefreshBtn = null;
            _claimReserveTopActionBtn = null;
            _claimReserveRenewCommitBtn = null;
            _loopAutopilotOrdersBtn = null;
            _loopAutopilotResumeBtn = null;
            _loopAutopilotQueueAllBtn = null;
            LatestNetWorthAllocation = null;
            LatestRefitCashflowSequence = null;
            _netWorthDebtsBtn = null;
            _netWorthLockerBtn = null;
            _netWorthMineBtn = null;
            _netWorthAccountsBtn = null;
            _refitCashflowBayBtn = null;
            _refitCashflowOrderBatchBtn = null;
            LatestWorkshopTariffAudit = null;
            LatestMarketDepthSlippage = null;
            _tariffAuditBayBtn = null;
            _tariffAuditAltBtn = null;
            _depthSlipRefreshBtn = null;
            _depthSlipSafeBuyBtn = null;
            LatestHullSelfSmelt = null;
            LatestWorkshopThroughput = null;
            _hullSmeltQuoteYardBtn = null;
            _hullSmeltMetalsBtn = null;
            _worksThroughputQuoteBtn = null;
            LatestModuleCraftVsBuy = null;
            LatestFuelBunkering = null;
            _modCraftQuoteBtn = null;
            _fuelBunkerBuyFuelBtn = null;
            _fuelBunkerBuyStoresBtn = null;
            _fuelBunkerPlanCheapBtn = null;
            LatestRigBatteryEndurance = null;
            LatestRelayManufacturing = null;
            _rigEnduranceSoundBtn = null;
            _rigEnduranceMineBtn = null;
            _relayMfgFacilitiesBtn = null;
            _relayMfgWorkOrdersBtn = null;
            _relayMfgDepthBtn = null;
            LatestRigLeaseVsBuild = null;
            LatestBidVsAskProceeds = null;
            _rigLeasePreviewBtn = null;
            _rigBuildQuoteBtn = null;
            _bidVsAskMineBtn = null;
            _bidVsAskDepthBtn = null;
            LatestPolityCustomsDuty = null;
            LatestEmergencyReachPremium = null;
            _customsTerritoryBtn = null;
            _customsLawBtn = null;
            _customsLicenseBtn = null;
            _customsClaimsBtn = null;
            _reachSpikeChartBtn = null;
            _reachSpikeBulletinBtn = null;
            _reachSpikePlanBtn = null;
            LatestVendorOreIntake = null;
            LatestSpaceOrdnanceReadiness = null;
            _oreIntakeVendorsBtn = null;
            _oreIntakeDepthBtn = null;
            _oreIntakeRefineBtn = null;
            _spaceOrdBayBtn = null;
            _spaceOrdBuyBtn = null;
            _spaceOrdCraftBtn = null;
            LatestOrbitalClusterMining = null;
            LatestRefitPlantAndCore = null;
            _orbitalMineStatusBtn = null;
            _orbitalMinePingBtn = null;
            _orbitalMineAutopilotBtn = null;
            _plantCoreShopBtn = null;
            _plantCoreBayBtn = null;
            _plantCoreQuoteBtn = null;
            LatestNpcHaulerCompetition = null;
            LatestFacilityUpkeepOwnership = null;
            _haulerRadarMarketBtn = null;
            _haulerRadarChartBtn = null;
            _haulerRadarPlanBtn = null;
            _facUpkeepListBtn = null;
            _facUpkeepOrdersBtn = null;
            _facUpkeepAccountsBtn = null;
            LatestSurfaceMiningSites = null;
            LatestHullResaleReadiness = null;
            _surfSitesClaimsBtn = null;
            _surfSitesLicenseBtn = null;
            _surfSitesPlanBtn = null;
            _hullResaleAssetsBtn = null;
            _hullResaleBayBtn = null;
            _hullResaleCoreBtn = null;
            LatestExportFaucetSinks = null;
            LatestLandingTwrThrottle = null;
            _faucetSinkMarketBtn = null;
            _faucetSinkChartBtn = null;
            _faucetSinkPlanBtn = null;
            _landingTwrChartBtn = null;
            _landingTwrCeresBtn = null;
            _landingTwrEcoBtn = null;
            LatestRelayServiceTariff = null;
            LatestPassengerBerthEconomics = null;
            _relayTariffPairBtn = null;
            _relayTariffStockBtn = null;
            _relayTariffFleetBtn = null;
            _paxBerthPassageBtn = null;
            _paxBerthShipBtn = null;
            _paxBerthStoresBtn = null;
            LatestSortieCrewSupport = null;
            LatestPortServicesRelease = null;
            _sortieCrewTermsBtn = null;
            _sortieCrewPlansBtn = null;
            _sortieCrewTvBtn = null;
            _portSvcBayBtn = null;
            _portSvcLockerBtn = null;
            _portSvcPlanBtn = null;
            LatestGroundMunitionsRefit = null;
            LatestCoopDormancyGuard = null;
            _groundMunitionsQuoteBtn = null;
            _groundMunitionsMarketBtn = null;
            _groundMunitionsBayBtn = null;
            _coopDormancyDeskBtn = null;
            _coopDormancyOrdersBtn = null;
            _coopDormancyPlanCeresBtn = null;
            LatestProcessMillFeedstock = null;
            LatestSensorEwRefit = null;
            _millFeedPlanBtn = null;
            _millFeedDepthBtn = null;
            _millFeedMarketBtn = null;
            _sensorEwQuoteBtn = null;
            _sensorEwBayBtn = null;
            _sensorEwVendorsBtn = null;
            LatestCargoDensityCubeOut = null;
            LatestHeavyRecoveryFleet = null;
            _cargoDensShipBtn = null;
            _cargoDensMarketBtn = null;
            _cargoDensChartBtn = null;
            _heavyRecSalvageBtn = null;
            _heavyRecCrawlerBtn = null;
            _heavyRecTvBtn = null;
            LatestWorkshopLaborSchedule = null;
            LatestGovernedCoreDieChain = null;
            _laborSchedBayBtn = null;
            _laborSchedQuoteBtn = null;
            _laborSchedPlanBtn = null;
            _govCoreShopBtn = null;
            _govCoreModuleBtn = null;
            _govCoreMindsBtn = null;
            LatestSurfaceRaiderThreat = null;
            LatestCoreDrillMastEnergy = null;
            _raiderThreatChartBtn = null;
            _raiderThreatTvBtn = null;
            _raiderThreatSafeBtn = null;
            _drillEnergyTvBtn = null;
            _drillEnergySurveyBtn = null;
            _drillEnergyChartBtn = null;
            LatestSpaceInterdictionThreat = null;
            LatestShipyardHullCommission = null;
            _spaceThreatChartBtn = null;
            _spaceThreatShipBtn = null;
            _spaceThreatPlanBtn = null;
            _yardSchedQuoteBtn = null;
            _yardSchedAlloysBtn = null;
            _yardSchedPlanBtn = null;
            LatestGroundWeaponMountCraft = null;
            LatestHouseMindProving = null;
            _weaponMountTopBtn = null;
            _weaponMountLaserBtn = null;
            _weaponMountBayBtn = null;
            _mindProvingCatalogBtn = null;
            _mindProvingCoreBtn = null;
            _mindProvingShipBtn = null;
            LatestInterplanetaryCorridors = null;
            LatestTwoStageRelayChain = null;
            _corridorMatrixChartBtn = null;
            _corridorMatrixPlanBtn = null;
            _corridorMatrixShipBtn = null;
            _relayChainPairBtn = null;
            _relayChainStockBtn = null;
            _relayChainFleetBtn = null;
            LatestPowerPlantWorks = null;
            LatestCabAndCoreMatrix = null;
            _powerPlantTopBtn = null;
            _powerPlantVehicleBtn = null;
            _powerPlantBayBtn = null;
            _cabCoreShopBtn = null;
            _cabCoreMindsBtn = null;
            _cabCoreBayBtn = null;
            LatestSpaceOrdnanceWorks = null;
            LatestCorridorPassengers = null;
            _spaceOrdWorksPdBtn = null;
            _spaceOrdWorksTorpBtn = null;
            _spaceOrdWorksBayBtn = null;
            _passengerDirDeskBtn = null;
            _passengerDirQuestBtn = null;
            _passengerDirPlanBtn = null;
            LatestDrayPBayPairings = null;
            LatestHullArmorConsequence = null;
            _bayPairTvBtn = null;
            _bayPairShipBtn = null;
            _bayPairCoopBtn = null;
            _armorMatrixBayBtn = null;
            _armorMatrixQuoteBtn = null;
            _armorMatrixCoreBtn = null;
            LatestSensorEcmConcealment = null;
            LatestDirectFireBallistics = null;
            _sensorEcmThermalBtn = null;
            _sensorEcmFilterBtn = null;
            _sensorEcmBayBtn = null;
            _ballisticsBayBtn = null;
            _ballisticsCannonBtn = null;
            _ballisticsMissileBtn = null;
            LatestOuterSystemArbitrage = null;
            LatestFivePortPriceAtlas = null;
            _outerArbMarketBtn = null;
            _outerArbPlanBtn = null;
            _outerArbBoardsBtn = null;
            _portAtlasVendorsBtn = null;
            _portAtlasFuelBtn = null;
            _portAtlasStoresBtn = null;
            LatestWorksRefiningAndAmmo = null;
            LatestCoopFleetAndVesta = null;
            _worksRefiningMetalsBtn = null;
            _worksRefiningAlloysBtn = null;
            _worksRefiningHe105Btn = null;
            _vestaCoopDeskBtn = null;
            _vestaCoopMarketBtn = null;
            _vestaCoopChartBtn = null;
            LatestMiningSiteTenure = null;
            LatestSlackLineCrew = null;
            _siteTenureChartBtn = null;
            _siteTenureCommonsBtn = null;
            _siteTenureOccatorBtn = null;
            _slackCrewOffersBtn = null;
            _slackCrewPlansBtn = null;
            _slackCrewTvBtn = null;
            LatestSpacecraftHullComparison = null;
            LatestGroundAmmoKill = null;
            _spaceHullShipBtn = null;
            _spaceHullYardBtn = null;
            _spaceHullChartBtn = null;
            _ammoKillBayBtn = null;
            _ammoKill105Btn = null;
            _ammoKillMissileBtn = null;
            LatestLineTankVariantRefit = null;
            LatestCorridorQuestRoadmap = null;
            _tankRefitBayBtn = null;
            _tankRefitEcmBtn = null;
            _tankRefitLaserBtn = null;
            _questRoadListBtn = null;
            _questRoadCoopBtn = null;
            _questRoadPassageBtn = null;
            LatestSpaceCombatScreen = null;
            LatestRigBatteryBudget = null;
            _spaceScreenShipBtn = null;
            _spaceScreenPdBtn = null;
            _spaceScreenTorpBtn = null;
            _rigEnergyTvBtn = null;
            _rigEnergyChartBtn = null;
            _rigEnergySurveyBtn = null;
            LatestTychoRecoveryRisk = null;
            LatestArenaMobilityAtlas = null;
            _tychoSpecSalvageBtn = null;
            _tychoSpecLifterBtn = null;
            _tychoSpecCrawlerBtn = null;
            _arenaAtlasBayBtn = null;
            _arenaAtlasMindsBtn = null;
            _arenaAtlasCoreBtn = null;
            LatestRelayServiceSla = null;
            LatestRigLeaseCapex = null;
            _relaySlaPairBtn = null;
            _relaySlaFleetBtn = null;
            _relaySlaChartBtn = null;
            _rigLeaseCapexTvBtn = null;
            _rigLeaseCapexBayBtn = null;
            _rigLeaseCapexCoopBtn = null;
            LatestSystemExportSinks = null;
            LatestPortMillThroughput = null;
            _exportSinkMarketBtn = null;
            _exportSinkBoardsBtn = null;
            _exportSinkAlloysBtn = null;
            _portMillVendorsBtn = null;
            _portMillMetalsBtn = null;
            _portMillAlloysBtn = null;
            LatestPortOrgLiquidity = null;
            LatestSixPortCast = null;
            _orgCapMarketBtn = null;
            _orgCapVendorsBtn = null;
            _orgCapChartBtn = null;
            _portCastVendorsBtn = null;
            _portCastQuestBtn = null;
            _portCastPassageBtn = null;
            LatestStockAiDoctrines = null;
            LatestPicketAndProvingScenarios = null;
            _aiDoctrineMindsBtn = null;
            _aiDoctrineCoreBtn = null;
            _aiDoctrineBayBtn = null;
            _picketCastChartBtn = null;
            _picketCastShipBtn = null;
            _picketCastMindsBtn = null;
            LatestOuterSystemBodies = null;
            LatestGroundFleetMobility = null;
            _outerBodiesChartBtn = null;
            _outerBodiesShipBtn = null;
            _outerBodiesSurveyBtn = null;
            _groundMobTvBtn = null;
            _groundMobChartBtn = null;
            _groundMobBayBtn = null;
            LatestShipInteriorAndStowage = null;
            LatestMasterGoodsDensity = null;
            _shipInteriorShipBtn = null;
            _shipInteriorBayBtn = null;
            _shipInteriorPassageBtn = null;
            _goodsDensityMarketBtn = null;
            _goodsDensityBoardsBtn = null;
            _goodsDensityAlloysBtn = null;
            LatestWorkshopLaborTariff = null;
            LatestHouseMindEnvelopes = null;
            _laborTariffBayBtn = null;
            _laborTariffQuoteBtn = null;
            _laborTariffMarketBtn = null;
            _houseMindMindsBtn = null;
            _houseMindCoreBtn = null;
            _houseMindBayBtn = null;
            LatestGroundWeaponCycle = null;
            LatestRelayTrunkCoverage = null;
            _groundWeaponBayBtn = null;
            _groundWeaponMarketBtn = null;
            _groundWeaponHe105Btn = null;
            _relayTrunkPairBtn = null;
            _relayTrunkFleetBtn = null;
            _relayTrunkChartBtn = null;
            LatestSurfaceFieldTerrain = null;
            LatestGovernedCoresAndSlipway = null;
            _fieldTerrainChartBtn = null;
            _fieldTerrainTvBtn = null;
            _fieldTerrainCrewBtn = null;
            _coreGovCoreBtn = null;
            _coreGovTankBtn = null;
            _coreGovDrayBtn = null;
            LatestSpaceRcsAndMagazines = null;
            LatestWorks28Recipes = null;
            _spaceRcsShipBtn = null;
            _spaceRcsBayBtn = null;
            _spaceRcsMarketBtn = null;
            _worksCatalogAlloysBtn = null;
            _worksCatalogTorpedoBtn = null;
            _worksCatalogPlantBtn = null;
            LatestHullScrapAndStrip = null;
            LatestOrbitalClusterMatch = null;
            _scrapYieldBayBtn = null;
            _scrapYieldQuoteBtn = null;
            _scrapYieldSalvageBtn = null;
            _clusterMatchChartBtn = null;
            _clusterMatchShipBtn = null;
            _clusterMatchSurveyBtn = null;
            _lastParsedDebts.Clear();
            _lastIndustryEchoLines.Clear();
            CampaignForcesOpsSummarySnapshot = string.Empty;
            _opTermFieldIndex = 13;
            if (_opTermFieldBtnLbl != null) _opTermFieldBtnLbl.text = "visibility";
            if (_forceKindInput != null) _forceKindInput.text = "lance";
            if (_forceScopeInput != null) _forceScopeInput.text = "1";
            if (_forceIdInput != null) _forceIdInput.text = string.Empty;
            if (_forceParentInput != null) _forceParentInput.text = string.Empty;
            if (_forceUnitInput != null) _forceUnitInput.text = string.Empty;
            if (_opObjectiveInput != null) _opObjectiveInput.text = string.Empty;
            if (_opIdInput != null) _opIdInput.text = string.Empty;
            if (_opTermValueInput != null) _opTermValueInput.text = "public";
            if (_opJoinTargetInput != null) _opJoinTargetInput.text = string.Empty;
            if (_opWithdrawUnitInput != null) _opWithdrawUnitInput.text = string.Empty;
            _opCardActivateBtns.Clear();
            _opCardConcedeBtns.Clear();
            _formationCardDetachBtns.Clear();
            RecoveryAndContactsSummarySnapshot = string.Empty;
            if (_recoveryTierInput != null) _recoveryTierInput.text = string.Empty;
            if (_contactIdInput != null) _contactIdInput.text = string.Empty;
            if (_contactReportRecipientInput != null) _contactReportRecipientInput.text = string.Empty;
            if (_propEnvelopeSubjectInput != null) _propEnvelopeSubjectInput.text = "me";
            _recoveryLoanerLeaseBtn = null;
            _recoveryLoanerReturnBtn = null;
            _envelopeAckBtns.Clear();
            JourneyWorkshopSummarySnapshot = string.Empty;
            _mindProveScenarioIndex = 1;
            _mindProveGames = 30;
            _mindProveTeamSize = 1;
            _mindDoctrineIndex = 0;
            if (_mindProveScenarioBtnLbl != null) _mindProveScenarioBtnLbl.text = "MUSTER 1v1";
            if (_mindDoctrineBtnLbl != null) _mindDoctrineBtnLbl.text = "Doc: Line";
            if (_journeyCarrierInput != null) _journeyCarrierInput.text = string.Empty;
            if (_journeyRouteInput != null) _journeyRouteInput.text = "ceres_stickney";
            if (_journeyLegsInput != null) _journeyLegsInput.text = string.Empty;
            if (_mindDraftInput != null) _mindDraftInput.text = string.Empty;
            if (_mindSourceInput != null) _mindSourceInput.text = "Standard";
            if (_mindRevInput != null) _mindRevInput.text = "1";
            if (_mindCharterInput != null) _mindCharterInput.text = string.Empty;
            if (_mindFiledInput != null) _mindFiledInput.text = string.Empty;
            if (_mindOpponentInput != null) _mindOpponentInput.text = "Standard/Line";
            if (_mindClaimHullsInput != null) _mindClaimHullsInput.text = string.Empty;
            if (_mindClaimTextInput != null) _mindClaimTextInput.text = string.Empty;
            _journeyCommitPlannedBtn = null;
            _mindCompleteReserveFileBtn = null;
            _mindProvingReportNextBtn = null;
            _mindProvingCancelBtns.Clear();
            _mindProvingForgetBtns.Clear();
            LatestMindMarket = new ParsedMindMarketDesk();
            MindMarketSummarySnapshot = string.Empty;
            _mindTradeKindIndex = 0;
            _mindPubFormIndex = 0;
            if (_mindTradeKindBtnLbl != null) _mindTradeKindBtnLbl.text = "Resale";
            if (_mindPubFormBtnLbl != null) _mindPubFormBtnLbl.text = "sealed";
            if (_mindMarketOrgInput != null) _mindMarketOrgInput.text = string.Empty;
            if (_mindTradeSubjectInput != null) _mindTradeSubjectInput.text = string.Empty;
            if (_mindTradePlayerInput != null) _mindTradePlayerInput.text = string.Empty;
            if (_mindTradePriceInput != null) _mindTradePriceInput.text = string.Empty;
            if (_mindPubFiledInput != null) _mindPubFiledInput.text = string.Empty;
            if (_mindPubRoyaltyInput != null) _mindPubRoyaltyInput.text = "0";
            if (_mindForkDraftInput != null) _mindForkDraftInput.text = string.Empty;
            _mindDetailPayBtn = null;
            _mindDetailCompleteBtn = null;
            _mindDetailRefundBtn = null;
            _mindRenewPayBtn = null;
            _mindRenewDeclineBtn = null;
            _mindPrivateAcceptBtns.Clear();
            LatestCorridorAtlas = new ParsedCorridorAtlasAndClockDesk();
            CorridorAtlasSummarySnapshot = string.Empty;
            _corridorPresetIndex = 0;
            if (_corridorRouteInput != null) _corridorRouteInput.text = "ceres_stickney";
            if (_custodySellObjInput != null) _custodySellObjInput.text = string.Empty;
            if (_custodySellVendorInput != null) _custodySellVendorInput.text = string.Empty;
            if (_rulesPackRefInput != null) _rulesPackRefInput.text = string.Empty;
            _acceptVendorCustodyBtn = null;
            _inspectVendorCustodyBtn = null;
            _rulesPackNextPageBtn = null;
            LatestAutonomyDesk = new ParsedAutonomyAndCaptivesDesk();
            AutonomySummarySnapshot = string.Empty;
            _autonomyRigSlot = 1;
            if (_autonomyRigSlotBtnLbl != null) _autonomyRigSlotBtnLbl.text = "Rig 1";
            if (_autonomyLaunchMindInput != null) _autonomyLaunchMindInput.text = string.Empty;
            if (_autonomyLaunchOrgInput != null) _autonomyLaunchOrgInput.text = string.Empty;
            _captiveReleaseBtns.Clear();
            _cabFocusBtn = null;
            _cabHandoffBtn = null;
            _acceptRigLoansBtn = null;
            LatestWreckAndLedger = new ParsedWreckAndLedgerDesk();
            WreckAndLedgerSummarySnapshot = string.Empty;
            if (_wreckIdInput != null) _wreckIdInput.text = string.Empty;
            if (_wreckFromEpInput != null) _wreckFromEpInput.text = string.Empty;
            if (_wreckLotIdInput != null) _wreckLotIdInput.text = string.Empty;
            if (_wreckToEpInput != null) _wreckToEpInput.text = string.Empty;
            if (_invLedgerEpInput != null) _invLedgerEpInput.text = string.Empty;
            if (_shipMindLicInput != null) _shipMindLicInput.text = string.Empty;
            if (_shipMindOrgInput != null) _shipMindOrgInput.text = string.Empty;
            LatestExtractionDesk = new ParsedExtractionDesk();
            ExtractionDeskSummarySnapshot = string.Empty;
            _selectedClaimEnforceIndex = 0;
            if (_extEnforceModeBtnLbl != null) _extEnforceModeBtnLbl.text = "Act: contest";
            if (_extPlaceInput != null) _extPlaceInput.text = string.Empty;
            if (_extDepositInput != null) _extDepositInput.text = string.Empty;
            if (_extEndpointInput != null) _extEndpointInput.text = string.Empty;
            if (_extClaimIdInput != null) _extClaimIdInput.text = string.Empty;
            if (_extIssuerInput != null) _extIssuerInput.text = string.Empty;
            if (_extPrincipalInput != null) _extPrincipalInput.text = string.Empty;
            if (_extContractInput != null) _extContractInput.text = string.Empty;
            LatestFacilityWorkOrders = new ParsedFacilityWorkOrderDesk();
            FacilityWorkOrderSummarySnapshot = string.Empty;
            _facReclaimBtns.Clear();
            _woSubmitBtns.Clear();
            _woDeliverBtns.Clear();
            _woRestampBtns.Clear();
            _woCancelBtns.Clear();
            _facTermsOwnerOnly = false;
            if (_facTermsCustBtnLbl != null) _facTermsCustBtnLbl.text = "Cust: Public";
            if (_facTermsIdInput != null) _facTermsIdInput.text = string.Empty;
            if (_facTermsMarginInput != null) _facTermsMarginInput.text = string.Empty;
            if (_woPackInput != null) _woPackInput.text = "tacsim.industry";
            if (_woRecipeInput != null) _woRecipeInput.text = "refine_metals";
            if (_woFacilityInput != null) _woFacilityInput.text = string.Empty;
            if (_woQtyInput != null) _woQtyInput.text = "1";
            if (_woAccountInput != null) _woAccountInput.text = string.Empty;
            if (_woSourceVaultInput != null) _woSourceVaultInput.text = "0";
            if (_woDestVaultInput != null) _woDestVaultInput.text = string.Empty;
            if (_woBeneficiaryInput != null) _woBeneficiaryInput.text = string.Empty;
            if (_woRestampPolicyInput != null) _woRestampPolicyInput.text = string.Empty;
            LatestFleetCustody = new ParsedFleetCustodyDesk();
            FleetCustodySummarySnapshot = string.Empty;
            _custodyVaultCloseBtns.Clear();
            _custodyVaultWithdrawBtns.Clear();
            _custodyGrantRevokeBtns.Clear();
            _selectedStolenVisIndex = 0;
            _selectedGrantCapIndex = 0;
            _grantDelegableFlag = false;
            _grantReturnOnlyFlag = false;
            if (_custodyObjInput != null) _custodyObjInput.text = string.Empty;
            if (_custodyPrincipalInput != null) _custodyPrincipalInput.text = string.Empty;
            if (_custodyDetailInput != null) _custodyDetailInput.text = string.Empty;
            if (_custodyUpkeepInput != null) _custodyUpkeepInput.text = string.Empty;
            if (_custodyVaultInput != null) _custodyVaultInput.text = string.Empty;
            if (_grantUnitInput != null) _grantUnitInput.text = string.Empty;
            if (_grantCharInput != null) _grantCharInput.text = string.Empty;
            RefreshUnitGrantControlLabels();
            LatestTreasuryDesk = new ParsedTreasuryGovernanceDesk();
            TreasuryDeskSummarySnapshot = string.Empty;
            _treasuryApprovalApproveBtns.Clear();
            _treasuryApprovalDenyBtns.Clear();
            _treasuryHoldReleaseBtns.Clear();
            _treasuryHoldCaptureBtns.Clear();
            _treasuryObligationReinstateBtns.Clear();
            _treasuryObligationAdvanceBtns.Clear();
            _treasuryObligationCancelBtns.Clear();
            _treasuryContractAcceptBtns.Clear();
            _treasuryContractAttestBtns.Clear();
            _treasuryContractSettleBtns.Clear();
            _treasuryContractCancelBtns.Clear();
            if (_treasuryFromInput != null) _treasuryFromInput.text = string.Empty;
            if (_treasuryToInput != null) _treasuryToInput.text = string.Empty;
            if (_treasuryAmountInput != null) _treasuryAmountInput.text = "100";
            if (_treasuryAssetOrForInput != null) _treasuryAssetOrForInput.text = string.Empty;
            if (_treasuryReasonInput != null) _treasuryReasonInput.text = string.Empty;
            if (_marketDirectoryCard != null) _marketDirectoryCard.SetActive(false);
            ClearCardsContainer(_debtCardsRoot, _debtCardsPanel);
            ClearCardsContainer(_jobCardsRoot, _jobCardsPanel);
            ClearCardsContainer(_industryOrderCardsRoot, _industryOrderCardsPanel);
            ParsedDebtCount = 0;
            ParsedPersonalListingCount = 0;
            ParsedOpenQuoteCount = 0;
            ParsedJobCardCount = 0;
            ParsedActiveCrewCount = 0;
            ParsedPassengerCount = 0;
            ParsedActiveContractCount = 0;
            ParsedIndustryOrderCount = 0;
            PersonalListingAuditSummarySnapshot = string.Empty;
            PersonalMarketNoticeSnapshot = string.Empty;
            _firstRepriceSuggestedCr = 0;
            _postPricingGoodRef = string.Empty;
            _armedWithdrawListingId = string.Empty;
            _armedWithdrawAllStale = false;
            _staleListingWithdrawCmds.Clear();
            _listingShowButtons.Clear();
            _openQuoteAcceptCmds.Clear();
            OpenQuotesAuditSummarySnapshot = string.Empty;
            _openQuotesBatchAffordable = true;
            _acceptAllQuotesArmed = false;
            _acceptAllQuotesBtn = null;
            _acceptAllQuotesBtnLbl = null;
            _openQuotesTotalMinor = 0L;
            JobsSynergySummarySnapshot = string.Empty;
            FirstJobCardTextSnapshot = string.Empty;
            JobsCardsSummarySnapshot = string.Empty;
            _jobsTakeableOnly = false;
            _lastJobsEchoLines.Clear();
            TakeableJobCountSnapshot = 0;
            VisibleJobCardCountSnapshot = 0;
            FirstJobPrimaryInteractableSnapshot = true;
            FirstJobPrimaryLabelSnapshot = string.Empty;
            RefreshJobsTakeableFilterVisuals();
            if (_industryMarginStrip != null) _industryMarginStrip.SetActive(false);
            if (_industryMarginLabel != null) _industryMarginLabel.text = string.Empty;
            UpdateIndustryVerticalLayout();
            if (_industrySlotsLabel != null) _industrySlotsLabel.text = string.Empty;
            if (_historyOutputText != null) _historyOutputText.text = "Ready.";
            if (_jobsOutputText != null) _jobsOutputText.text = "Ready.";
            if (_industryOutputText != null) _industryOutputText.text = "Ready.";
            if (_jobIdInput != null) _jobIdInput.text = string.Empty;
            if (_haulQtyInput != null) _haulQtyInput.text = "10";
            if (_haulFeeInput != null) _haulFeeInput.text = "250";
            if (_workOrderIdInput != null) _workOrderIdInput.text = "1";
            if (_bayHullInput != null) _bayHullInput.text = string.Empty;
            if (_debtIdInput != null) _debtIdInput.text = "1";
            if (_postAskPanel != null) _postAskPanel.SetActive(false);
            if (_postTargetInput != null) _postTargetInput.text = string.Empty;
            if (_postPriceInput != null) _postPriceInput.text = "250";
            if (_postDaysInput != null) _postDaysInput.text = "7";
            if (_postPricingHintText != null) _postPricingHintText.text = string.Empty;
            _historyLiveGoodSlug = string.Empty;
            _selectedDepthVenueIndex = 0;
            LatestMarketDepth = new ParsedMarketDepthBook();
            if (_depthVenueBtnLbl != null) _depthVenueBtnLbl.text = "Venue: Here";
            if (_historyDepthCard != null) _historyDepthCard.SetActive(false);
            if (_historyDepthText != null) _historyDepthText.text = string.Empty;
            if (_historyLiveStrip != null) _historyLiveStrip.SetActive(false);
            if (_historyLiveLabel != null) _historyLiveLabel.text = string.Empty;
            BatchQueue.Clear();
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
        }

        private void UpdateHistoryVerticalLayout()
        {
            float y = -162f;
            if (_historyLiveStrip != null && _historyLiveStrip.activeSelf)
            {
                var rt = _historyLiveStrip.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 36f), new Vector2(0f, y));
                y -= 40f;
            }
            if (_historyDepthCard != null && _historyDepthCard.activeSelf)
            {
                var rt = _historyDepthCard.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 62f), new Vector2(0f, y));
                y -= 66f;
            }
            if (_postAskPanel != null && _postAskPanel.activeSelf)
            {
                var rt = _postAskPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 96f), new Vector2(0f, y));
                y -= 100f;
            }
            if (_postBidPanel != null && _postBidPanel.activeSelf)
            {
                var rt = _postBidPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 96f), new Vector2(0f, y));
                y -= 100f;
            }
            if (_lotInspectorPanel != null && _lotInspectorPanel.activeSelf)
            {
                var rt = _lotInspectorPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 134f), new Vector2(0f, y));
                y -= 138f;
            }
            if (_treasuryDeskPanel != null && _treasuryDeskPanel.activeSelf)
            {
                var rt = _treasuryDeskPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 72f), new Vector2(0f, y));
                y -= 76f;
            }
            if (_fleetCustodyPanel != null && _fleetCustodyPanel.activeSelf)
            {
                var rt = _fleetCustodyPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 104f), new Vector2(0f, y));
                y -= 108f;
            }
            if (_marketDirectoryCard != null && _marketDirectoryCard.activeSelf)
            {
                var rt = _marketDirectoryCard.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 54f), new Vector2(0f, y));
                y -= 58f;
            }
            if (_historyQuestBanner != null && _historyQuestBanner.activeSelf)
            {
                var rt = _historyQuestBanner.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 38f), new Vector2(0f, y));
                y -= 42f;
            }
            if (_debtCardsPanel != null && _debtCardsPanel.activeSelf)
            {
                var rt = _debtCardsPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 96f), new Vector2(0f, y));
                y -= 100f;
            }
            if (_historyViewportRect != null)
                _historyViewportRect.offsetMax = new Vector2(0f, y - 2f);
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
            if (_jobCardsPanel != null && _jobCardsPanel.activeSelf)
            {
                var rt = _jobCardsPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 152f), new Vector2(0f, y));
                y -= 156f;
            }
            if (_jobsViewportRect != null)
                _jobsViewportRect.offsetMax = new Vector2(0f, y - 2f);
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

            string dest = _resolveSelectedPort != null ? _resolveSelectedPort() : "stickney";
            int qty = ResolveHaulQuantity();
            int fee = ResolveHaulOrEscortFee(250);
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
                _postHaulBtn.interactable = r.IsReady;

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
            bool historyMatches = LatestHistory != null && LatestHistory.RowsNewestFirst.Count > 0;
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
                    int pct = (int)Math.Round(ctx.LiveAskVsAvgPct.Value);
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
                    int pct = (int)Math.Round(ctx.LiveBidVsAvgPct.Value);
                    string col = pct >= 5 ? "#55EEAA" : (pct <= -5 ? "#FF9977" : "#AADDFF");
                    string sign = pct > 0 ? "+" : string.Empty;
                    sb.Append($" <color={col}>({sign}{pct}% vs 24w)</color>");
                }
                hasSegment = true;
            }
            if (ctx.HoldQty > 0)
            {
                if (hasSegment) sb.Append("  ·  ");
                string unit = ctx.GoodSlug == "provisions" ? "d" : "t";
                sb.Append($"<color=#FFDD88><b>Hold: {ctx.HoldQty}{unit}</b></color>");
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
                    _historySellJumpBtnLbl.text = $"SELL HELD ({ctx.HoldQty}t)";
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
            string target = _postTargetInput != null ? _postTargetInput.text : string.Empty;
            string pricingRef = !string.IsNullOrWhiteSpace(target) && !TacSimEconomyParsers.IsValidPersonalPostTarget(target)
                ? target
                : (!string.IsNullOrEmpty(_postPricingGoodRef) ? _postPricingGoodRef : SelectedHistoryGood);
            bool hasInvalidTarget = !string.IsNullOrWhiteSpace(target) && !TacSimEconomyParsers.IsValidPersonalPostTarget(target);
            decimal draftCr = 0m;
            if (_postPriceInput != null)
                decimal.TryParse(_postPriceInput.text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out draftCr);

            if (hasInvalidTarget)
            {
                _postPricingHintText.text = "Enter a 16-hex lot ID (lot#...) or #hull ref — goods names are refused by +market/post.";
            }
            else if (trade != null && trade.TryEvaluatePersonalPostPricing(pricingRef, draftCr, out var hint))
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
                    sb.Append($" · Hold {hint.HoldQty}t ~{TacSimTradeAndShipState.RoundHalfUp(hint.EstHoldProceedsMinor / 100.0):0}cr");
                _postPricingHintText.text = sb.ToString();
            }
            else
            {
                _postPricingHintText.text = "Enter a 16-hex lot ID or #hull ref to post (+market/post).";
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
            if (_industryMarginStrip != null && _industryMarginStrip.activeSelf)
            {
                var rt = _industryMarginStrip.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 34f), new Vector2(0f, y));
                y -= 38f;
            }
            if (_industryQuestBanner != null && _industryQuestBanner.activeSelf)
            {
                var rt = _industryQuestBanner.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 38f), new Vector2(0f, y));
                y -= 42f;
            }
            if (_facilityWoPanel != null && _facilityWoPanel.activeSelf)
            {
                var rt = _facilityWoPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 72f), new Vector2(0f, y));
                y -= 76f;
            }
            if (_extractionDeskPanel != null && _extractionDeskPanel.activeSelf)
            {
                var rt = _extractionDeskPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 72f), new Vector2(0f, y));
                y -= 76f;
            }
            if (_wreckLedgerPanel != null && _wreckLedgerPanel.activeSelf)
            {
                var rt = _wreckLedgerPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 72f), new Vector2(0f, y));
                y -= 76f;
            }
            if (_autonomyCaptivesPanel != null && _autonomyCaptivesPanel.activeSelf)
            {
                var rt = _autonomyCaptivesPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 72f), new Vector2(0f, y));
                y -= 76f;
            }
            if (_corridorAtlasPanel != null && _corridorAtlasPanel.activeSelf)
            {
                var rt = _corridorAtlasPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 72f), new Vector2(0f, y));
                y -= 76f;
            }
            if (_mindMarketPanel != null && _mindMarketPanel.activeSelf)
            {
                var rt = _mindMarketPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 72f), new Vector2(0f, y));
                y -= 76f;
            }
            if (_sortiePlanningPanel != null && _sortiePlanningPanel.activeSelf)
            {
                var rt = _sortiePlanningPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 72f), new Vector2(0f, y));
                y -= 76f;
            }
            if (_journeyMindPanel != null && _journeyMindPanel.activeSelf)
            {
                var rt = _journeyMindPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 104f), new Vector2(0f, y));
                y -= 108f;
            }
            if (_recoveryContactsPanel != null && _recoveryContactsPanel.activeSelf)
            {
                var rt = _recoveryContactsPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 72f), new Vector2(0f, y));
                y -= 76f;
            }
            if (_campaignForcesOpsPanel != null && _campaignForcesOpsPanel.activeSelf)
            {
                var rt = _campaignForcesOpsPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 104f), new Vector2(0f, y));
                y -= 108f;
            }
            if (_industryOrderCardsPanel != null && _industryOrderCardsPanel.activeSelf)
            {
                var rt = _industryOrderCardsPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 152f), new Vector2(0f, y - 2f));
                y -= 158f;
            }
            if (_industryCatalogPanel != null && _industryCatalogPanel.activeSelf)
            {
                var rt = _industryCatalogPanel.GetComponent<RectTransform>();
                if (rt != null) SetRect(rt, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, y - 146f), new Vector2(0f, y - 2f));
                y -= 152f;
            }
            if (_industryViewportRect != null)
                _industryViewportRect.offsetMax = new Vector2(0f, y - 2f);
        }

        private void UpdateOrderMaxButtonVisual()
        {
            if (_industryOrderMaxBtn == null) return;
            bool show = !string.IsNullOrEmpty(_bestBatchRecipeId) && _bestBatchMaxCount >= 2;
            _industryOrderMaxBtn.gameObject.SetActive(show);
            if (_industryQuoteMaxBtn != null)
            {
                _industryQuoteMaxBtn.gameObject.SetActive(show);
                if (show && _industryQuoteMaxBtnLabel != null)
                    _industryQuoteMaxBtnLabel.text = $"QUOTE {_bestBatchMaxCount}x";
            }
            if (show)
            {
                if (_industryOrderMaxBtnLabel != null)
                {
                    _industryOrderMaxBtnLabel.text = _orderMaxArmed
                        ? $"CONFIRM {_bestBatchMaxCount}x"
                        : $"BOOK {_bestBatchRecipeId.ToUpperInvariant()} {_bestBatchMaxCount}x";
                }
                if (_industryOrderMaxBtnImg != null)
                {
                    _industryOrderMaxBtnImg.color = _orderMaxArmed
                        ? new Color(0.68f, 0.24f, 0.14f)
                        : new Color(0.14f, 0.52f, 0.36f);
                }
            }
            if (_industryMarginLabel != null)
            {
                SetRect(_industryMarginLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(show ? -286f : -12f, -2f));
            }
        }

        public void RefreshIndustryMarginStrip(TacSimTradeAndShipState tradeState = null)
        {
            var trade = tradeState ?? (_resolveTradeState != null ? _resolveTradeState() : null);
            if (_industryMarginStrip == null || _industryMarginLabel == null) return;
            if (trade == null)
            {
                _bestBatchRecipeId = string.Empty;
                _bestBatchLabel = string.Empty;
                _bestBatchMaxCount = 0;
                _orderMaxArmed = false;
                UpdateOrderMaxButtonVisual();
                _industryMarginStrip.SetActive(false);
                _industryMarginLabel.text = string.Empty;
                UpdateIndustryVerticalLayout();
                return;
            }

            var margins = trade.GetTopWorksRefiningMargins();
            if (margins == null || margins.Count == 0)
            {
                _bestBatchRecipeId = string.Empty;
                _bestBatchLabel = string.Empty;
                _bestBatchMaxCount = 0;
                _orderMaxArmed = false;
                UpdateOrderMaxButtonVisual();
                _industryMarginStrip.SetActive(false);
                _industryMarginLabel.text = string.Empty;
                UpdateIndustryVerticalLayout();
                return;
            }

            string prevRecipe = _bestBatchRecipeId;
            int prevCount = _bestBatchMaxCount;
            _bestBatchRecipeId = string.Empty;
            _bestBatchLabel = string.Empty;
            _bestBatchMaxCount = 0;
            long bestBatchScore = long.MinValue;
            for (int i = 0; i < margins.Count; i++)
            {
                var candidate = margins[i];
                if (candidate.MaxCraftableBatches < 2) continue;
                long score = candidate.HasOutputValuation ? candidate.MaxBatchValueAddMinor : candidate.MaxBatchOutputValueMinor;
                if (string.IsNullOrEmpty(_bestBatchRecipeId) || score > bestBatchScore)
                {
                    bestBatchScore = score;
                    _bestBatchRecipeId = candidate.RecipeId;
                    _bestBatchLabel = candidate.Label;
                    _bestBatchMaxCount = candidate.MaxCraftableBatches;
                }
            }
            if (!string.Equals(prevRecipe, _bestBatchRecipeId, StringComparison.Ordinal) || prevCount != _bestBatchMaxCount)
                _orderMaxArmed = false;

            var sb = new StringBuilder();
            sb.Append("<color=#66DDFF><b>[REFINING MARGINS]</b></color> ");
            int shown = Math.Min(3, margins.Count);
            for (int i = 0; i < shown; i++)
            {
                var m = margins[i];
                if (i > 0) sb.Append("  |  ");
                long valCr = (long)Math.Round(Math.Abs(m.ValueAddMinor) / 100.0);
                string sign = m.ValueAddMinor >= 0 ? "+" : "-";
                string valColor = m.ValueAddMinor >= 0 ? "#55EEAA" : "#FF8877";
                string batchBit = string.Empty;
                if (m.MaxCraftableBatches >= 2)
                {
                    long totalCr = TacSimTradeAndShipState.RoundHalfUp(Math.Abs(m.MaxBatchValueAddMinor) / 100.0);
                    string totalPart = m.HasOutputValuation && m.MaxBatchValueAddMinor > 0 ? $" → +{totalCr:0}cr" : string.Empty;
                    batchBit = $" <color=#66EEFF><b>(Hold fits {m.MaxCraftableBatches}x{totalPart})</b></color>";
                }
                string holdClause = m.InputsReadyInHold
                    ? $" <color=#55EEAA><b>[READY IN HOLD]</b></color>{batchBit}"
                    : (!string.IsNullOrEmpty(m.HoldReadinessText)
                        ? $" <color=#FFCC66>({MushProtocol.EscapeUnityRichText(m.HoldReadinessText)})</color>"
                        : string.Empty);
                string portClause = !string.IsNullOrEmpty(m.BestSellPortName)
                    ? $" @ {MushProtocol.EscapeUnityRichText(m.BestSellPortName)}"
                    : string.Empty;
                sb.Append($"<b>{MushProtocol.EscapeUnityRichText(m.Label)}</b>: <color={valColor}><b>{sign}{valCr:0}cr</b></color>{portClause}{holdClause}");
            }

            _industryMarginLabel.text = sb.ToString();
            UpdateOrderMaxButtonVisual();
            _industryMarginStrip.SetActive(true);
            RebuildIndustryCatalogCards(trade);
            UpdateIndustryVerticalLayout();
        }

        public void BuildSubPanels(Transform tradePanelTransform)
        {
            BuildHistoryTab(tradePanelTransform);
            BuildJobsTab(tradePanelTransform);
            BuildIndustryTab(tradePanelTransform);
        }

        public static string StripRichTags(string line)
        {
            if (string.IsNullOrEmpty(line)) return string.Empty;
            string stripped = RxTagStrip.Replace(line, string.Empty);
            // Restore angle-bracket server placeholders escaped by `MushProtocol.EscapeUnityRichText` (`‹hull›` -> `<hull>`).
            if (stripped.IndexOf('‹') >= 0 || stripped.IndexOf('›') >= 0)
                stripped = stripped.Replace('‹', '<').Replace('›', '>');
            return stripped;
        }

        private static double? ParseMajorPrice(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            string trimmed = text.Trim();
            if (string.Equals(trimmed, "none", StringComparison.OrdinalIgnoreCase))
                return null;
            var m = RxDecimal.Match(trimmed.Replace(",", string.Empty));
            if (!m.Success) return null;
            if (double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                return v;
            return null;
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

        public static ParsedPriceHistorySummary ParseMarketHistoryLines(IEnumerable<string> rawLines)
        {
            var res = new ParsedPriceHistorySummary();
            if (rawLines == null) return res;

            foreach (string raw in rawLines)
            {
                string plain = StripRichTags(raw);
                var hm = RxHistoryHeader.Match(plain);
                if (hm.Success)
                {
                    res.GoodLabel = hm.Groups[1].Value.Trim();
                    res.RowsNewestFirst.Clear();
                    continue;
                }

                var rm = RxHistoryRow.Match(plain);
                if (rm.Success)
                {
                    string when = rm.Groups[1].Value.Trim();
                    string askTxt = rm.Groups[2].Value.Trim();
                    string bidTxt = rm.Groups[3].Value.Trim();
                    res.RowsNewestFirst.Add(new ParsedPriceHistoryRow
                    {
                        When = when,
                        AskText = askTxt,
                        BidText = bidTxt,
                        AskMajor = ParseMajorPrice(askTxt),
                        BidMajor = ParseMajorPrice(bidTxt),
                    });
                }
            }

            if (res.RowsNewestFirst.Count == 0)
                return res;

            var asksOldest = new List<double?>(res.RowsNewestFirst.Count);
            var bidsOldest = new List<double?>(res.RowsNewestFirst.Count);
            double askMin = double.MaxValue, askMax = double.MinValue;
            double bidMin = double.MaxValue, bidMax = double.MinValue;
            double askSum = 0.0, bidSum = 0.0;
            int askValid = 0, bidValid = 0;

            for (int i = res.RowsNewestFirst.Count - 1; i >= 0; i--)
            {
                var r = res.RowsNewestFirst[i];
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

            res.AskSparkline = BuildSparkline(asksOldest);
            res.BidSparkline = BuildSparkline(bidsOldest);
            res.LatestAsk = res.RowsNewestFirst[0].AskText;
            res.LatestBid = res.RowsNewestFirst[0].BidText;
            res.AskRange = askValid > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.00} - {1:0.00}", askMin, askMax)
                : "—";
            res.BidRange = bidValid > 0
                ? string.Format(CultureInfo.InvariantCulture, "{0:0.00} - {1:0.00}", bidMin, bidMax)
                : "—";
            if (askValid > 0)
            {
                double askAvg = askSum / askValid;
                res.AskAverageMajor = askAvg;
                if (res.RowsNewestFirst[0].AskMajor.HasValue && askAvg > 0.0001)
                    res.AskVsAveragePct = ((res.RowsNewestFirst[0].AskMajor.Value - askAvg) / askAvg) * 100.0;
            }
            if (bidValid > 0)
            {
                double bidAvg = bidSum / bidValid;
                res.BidAverageMajor = bidAvg;
                if (res.RowsNewestFirst[0].BidMajor.HasValue && bidAvg > 0.0001)
                    res.BidVsAveragePct = ((res.RowsNewestFirst[0].BidMajor.Value - bidAvg) / bidAvg) * 100.0;
            }

            bool buyTrigger = askValid >= 2 && res.AskVsAveragePct.HasValue && res.AskVsAveragePct.Value <= -5.0;
            bool sellTrigger = bidValid >= 2 && res.BidVsAveragePct.HasValue && res.BidVsAveragePct.Value >= 5.0;
            // Review B-139: Use actual sample window week count rather than hardcoded "24w avg".
            int anySpanW = Math.Max(askValid, bidValid);
            if (buyTrigger && (!sellTrigger || Math.Abs(res.AskVsAveragePct.Value) >= Math.Abs(res.BidVsAveragePct.Value)))
            {
                res.SignalKind = "buy";
                res.SignalLabel = string.Format(CultureInfo.InvariantCulture, "BUY SIGNAL ({0:0}% vs {1}w avg)", res.AskVsAveragePct.Value, askValid);
            }
            else if (sellTrigger)
            {
                res.SignalKind = "sell";
                res.SignalLabel = string.Format(CultureInfo.InvariantCulture, "SELL SIGNAL (+{0:0}% vs {1}w avg)", res.BidVsAveragePct.Value, bidValid);
            }
            else if (askValid >= 2 || bidValid >= 2)
            {
                res.SignalKind = "fair";
                res.SignalLabel = $"NEAR {anySpanW}W AVG";
            }
            return res;
        }

        public void IngestEchoLines(IReadOnlyList<string> echoLines)
        {
            IngestTabEchoLines(TradeTerminalTab.History, echoLines);
        }

        public void IngestTabEchoLines(TradeTerminalTab tab, IReadOnlyList<string> echoLines)
        {
            if (echoLines == null) return;
            // Review B-151: Do NOT advance BatchQueue here! Local `> cmd` echoes and tab-switch
            // replays pass through IngestTabEchoLines; authoritative batch pacing is driven
            // exclusively by server lines in TacSimGameCoordinator.NotifyBatchQueues().
            string joined = echoLines.Count > 0 ? string.Join("\n", echoLines) : "Ready.";

            if (tab == TradeTerminalTab.History)
            {
                bool noHistoryReported = false;
                for (int i = 0; i < echoLines.Count; i++)
                {
                    string plain = StripRichTags(echoLines[i]);
                    if (plain.IndexOf("No price history", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        noHistoryReported = true;
                        break;
                    }
                }

                if (noHistoryReported)
                {
                    ClearHistorySeries($"No price history is kept here for <b>{MushProtocol.EscapeUnityRichText(SelectedHistoryGood)}</b>.");
                }
                else
                {
                    // Prefer the dedicated HistoryReply accumulator (holds heading + all 24 weeks
                    // without eviction), falling back to echoLines for direct callers/tests.
                    IReadOnlyList<string> sourceLines = HistoryReply.Lines.Count > 0 ? HistoryReply.Lines : echoLines;
                    var parsed = ParseMarketHistoryLines(sourceLines);
                    if (parsed.RowsNewestFirst.Count > 0)
                    {
                        LatestHistory = parsed;
                        if (_historySparkText != null)
                        {
                            string lbl = string.IsNullOrEmpty(LatestHistory.GoodLabel) ? SelectedHistoryGood : LatestHistory.GoodLabel;
                            string sigSuffix = string.Empty;
                            if (!string.IsNullOrEmpty(LatestHistory.SignalLabel))
                            {
                                string sigColor = LatestHistory.SignalKind == "buy"
                                    ? "#55EEAA"
                                    : (LatestHistory.SignalKind == "sell" ? "#FFCC66" : "#88CCEE");
                                sigSuffix = $"  ·  <color={sigColor}><b>[{MushProtocol.EscapeUnityRichText(LatestHistory.SignalLabel)}]</b></color>";
                            }
                            string askAvgSuffix = LatestHistory.AskAverageMajor.HasValue
                                ? string.Format(CultureInfo.InvariantCulture, "  Avg {0:0.00}", LatestHistory.AskAverageMajor.Value)
                                : string.Empty;
                            string bidAvgSuffix = LatestHistory.BidAverageMajor.HasValue
                                ? string.Format(CultureInfo.InvariantCulture, "  Avg {0:0.00}", LatestHistory.BidAverageMajor.Value)
                                : string.Empty;
                            _historySparkText.text =
                                $"<color=#66DDFF><b>{MushProtocol.EscapeUnityRichText(lbl)} — 24-WEEK HOUSE SERIES</b></color>{sigSuffix}\n" +
                                $"ASK TREND: <color=#66EEFF><b>{LatestHistory.AskSparkline}</b></color>   Latest: <b>{MushProtocol.EscapeUnityRichText(LatestHistory.LatestAsk)}</b>  (Band {LatestHistory.AskRange}{askAvgSuffix})\n" +
                                $"BID TREND: <color=#FFCC66><b>{LatestHistory.BidSparkline}</b></color>   Latest: <b>{MushProtocol.EscapeUnityRichText(LatestHistory.LatestBid)}</b>  (Band {LatestHistory.BidRange}{bidAvgSuffix})";
                        }
                        RebuildHistoryChartBars(LatestHistory);
                    }
                }

                RefreshHistoryLiveStrip();
                RebuildHistoryDepthCard(echoLines);
                RebuildInventoryLotCards(echoLines);
                RebuildMarketDirectoryCard(echoLines);
                RebuildDebtCards(echoLines);
                if (_historyOutputText != null) _historyOutputText.text = joined;
            }
            else if (tab == TradeTerminalTab.Jobs)
            {
                // Auto-detect an open canonical survey ID surfaced by `+market/jobs survey` or `+survey`.
                for (int i = 0; i < echoLines.Count; i++)
                {
                    string plain = StripRichTags(echoLines[i]);
                    for (int s = 0; s < CanonicalSurveyIds.Length; s++)
                    {
                        if (plain.IndexOf(CanonicalSurveyIds[s], StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            SelectedSurveyId = CanonicalSurveyIds[s];
                            _selectedSurveyIndex = s;
                            if (_surveyIdInput != null && !_surveyIdInput.isFocused &&
                                (string.IsNullOrWhiteSpace(_surveyIdInput.text) || Array.IndexOf(CanonicalSurveyIds, _surveyIdInput.text.Trim()) >= 0))
                            {
                                _surveyIdInput.text = SelectedSurveyId;
                            }
                            break;
                        }
                    }
                }
                RebuildJobCards(echoLines);
                if (_jobsOutputText != null) _jobsOutputText.text = joined;
            }
            else if (tab == TradeTerminalTab.Industry)
            {
                _lastIndustryEchoLines.Clear();
                if (echoLines != null && echoLines.Count > 0)
                {
                    for (int ei = 0; ei < echoLines.Count; ei++) _lastIndustryEchoLines.Add(echoLines[ei]);
                }
                RebuildIndustryOrderCards(echoLines);
                if (_industryOutputText != null) _industryOutputText.text = joined;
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

        private string ResolveSurveyId()
        {
            if (_surveyIdInput != null && !string.IsNullOrWhiteSpace(_surveyIdInput.text))
                return _surveyIdInput.text.Trim();
            return !string.IsNullOrEmpty(SelectedSurveyId) ? SelectedSurveyId : CanonicalSurveyIds[0];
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
            string confirmKey,
            string label,
            string confirmLabel,
            Color bg,
            Action onFirstClickPreview,
            Action onConfirmed)
        {
            Text lblRef = null;
            var btn = CreateButton(parent, label, bg, () =>
            {
                if (_armedConfirmKey == confirmKey && (Time.unscaledTime - _armedAtTime) <= ConfirmWindowSeconds)
                {
                    DisarmConfirm();
                    onConfirmed?.Invoke();
                    return;
                }
                DisarmConfirm();
                _armedConfirmKey = confirmKey;
                _armedConfirmLabel = lblRef;
                _armedOriginalText = label;
                _armedAtTime = Time.unscaledTime;
                if (lblRef != null) lblRef.text = confirmLabel;
                onFirstClickPreview?.Invoke();
            });
            lblRef = btn.GetComponentInChildren<Text>();
            return btn;
        }

        private void BuildHistoryTab(Transform parent)
        {
            HistoryTabBody = CreatePanel(parent, "HistoryTabBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -154f), Color.clear);

            var goodRow = CreateRow(HistoryTabBody.transform, "HistoryGoodsRow", -38f, 0f);
            _goodBtnImages.Clear();
            for (int i = 0; i < HistoryAndHaulGoods.Length; i++)
            {
                int idx = i;
                string code = HistoryAndHaulGoods[i].code;
                var b = CreateButton(goodRow, HistoryAndHaulGoods[i].label, new Color(0.14f, 0.28f, 0.40f), () =>
                {
                    DisarmConfirm();
                    SelectedHistoryGood = code;
                    HighlightGoodButtons(idx);
                    ClearHistorySeries($"Fetching 24 IC-week house series for <b>{MushProtocol.EscapeUnityRichText(code)}</b>...");
                    RefreshHistoryLiveStrip();
                    _emitCommand?.Invoke(TacSimEconomyParsers.FormatMarketHistoryCommand(code, SelectedDepthVenue));
                });
                _goodBtnImages.Add(b.GetComponent<Image>());
            }
            HighlightGoodButtons(0);

            var actRow = CreateRow(HistoryTabBody.transform, "HistoryActionsRow", -82f, -44f);
            _historyTrendBtn = CreateButton(actRow, "24w Trend", new Color(0.16f, 0.46f, 0.56f), () =>
            {
                DisarmConfirm();
                ClearHistorySeries($"Fetching 24 IC-week house series for <b>{MushProtocol.EscapeUnityRichText(SelectedHistoryGood)}</b>...");
                _emitCommand?.Invoke(TacSimEconomyParsers.FormatMarketHistoryCommand(SelectedHistoryGood, SelectedDepthVenue));
            });
            CreateButton(actRow, "Public Depth", new Color(0.16f, 0.36f, 0.48f), TriggerPublicDepthQueryForTests);
            var depthVenBtn = CreateButton(actRow, "Venue: Here", new Color(0.14f, 0.28f, 0.40f), () => CycleDepthVenueForTests());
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
            CreateButton(actRow, "My Listings", new Color(0.20f, 0.34f, 0.44f), () => _emitCommand?.Invoke("+market/mine"));
            CreateButton(actRow, "Post Ask", new Color(0.16f, 0.48f, 0.44f), () => SetPersonalPostOpen(!IsPersonalPostOpen));
            CreateButton(actRow, "Post Bid", new Color(0.16f, 0.42f, 0.56f), () => SetPersonalBidOpen(!IsPersonalBidOpen));
            CreateButton(actRow, "Lots", new Color(0.24f, 0.40f, 0.48f), () =>
            {
                bool open = !IsLotInspectorOpen;
                SetLotInspectorOpen(open);
                if (open)
                {
                    var trade = _resolveTradeState != null ? _resolveTradeState() : null;
                    ulong vid = trade != null ? (trade.ShipHoldVaultId > 0UL ? trade.ShipHoldVaultId : (trade.PortLockerOpen ? trade.PortLockerVaultId : 0UL)) : 0UL;
                    if (vid > 0UL) _emitCommand?.Invoke(TacSimEconomyParsers.FormatInvLotsCommand(vid));
                }
            });
            _marketVendorsBtn = CreateButton(actRow, "Vendors", new Color(0.22f, 0.34f, 0.46f), () => _emitCommand?.Invoke("+market/vendors"));
            CreateButton(actRow, "Check Locker", new Color(0.18f, 0.42f, 0.36f), () => _emitCommand?.Invoke("+locker"));
            CreateButton(actRow, "Open Locker", new Color(0.16f, 0.50f, 0.38f), () => _emitCommand?.Invoke("+locker/open"));
            CreateButton(actRow, "Debts", new Color(0.46f, 0.28f, 0.16f), () => _emitCommand?.Invoke("+debts"));
            CreateButton(actRow, "Treasury", new Color(0.24f, 0.34f, 0.56f), () =>
            {
                bool open = !IsTreasuryDeskOpen;
                SetTreasuryDeskOpen(open);
                if (open) _emitCommand?.Invoke(TacSimEconomyParsers.FormatAccountListCommand());
            });
            CreateButton(actRow, "Custody", new Color(0.20f, 0.38f, 0.48f), () =>
            {
                bool open = !IsFleetCustodyOpen;
                SetFleetCustodyOpen(open);
                if (open) _emitCommand?.Invoke(TacSimEconomyParsers.FormatAssetListCommand());
            });
            _debtIdInput = CreateMiniInput(actRow, "Debt #", "1");
            CreateConfirmButton(
                actRow,
                "pay_debt",
                "Pay Debt",
                "CONFIRM PAY",
                new Color(0.52f, 0.24f, 0.18f),
                onFirstClickPreview: () =>
                {
                    string id = _debtIdInput != null && !string.IsNullOrWhiteSpace(_debtIdInput.text) ? _debtIdInput.text.Trim() : "1";
                    if (_historyOutputText != null)
                        _historyOutputText.text = $"<color=#FFCC66>Confirm payment of Debt #{MushProtocol.EscapeUnityRichText(id)}: click CONFIRM PAY to settle.</color>";
                },
                onConfirmed: () =>
                {
                    string id = _debtIdInput != null && !string.IsNullOrWhiteSpace(_debtIdInput.text) ? _debtIdInput.text.Trim() : "1";
                    _emitCommand?.Invoke($"+debts/pay {id}");
                });

            var sparkCard = CreatePanel(HistoryTabBody.transform, "SparklineSummaryCard", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -156f), new Vector2(0f, -88f), new Color(0.04f, 0.10f, 0.16f, 0.94f));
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

            _postAskPanel = CreatePanel(HistoryTabBody.transform, "PersonalPostAskPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -258f), new Vector2(0f, -162f), new Color(0.05f, 0.12f, 0.20f, 0.96f));
            var postInputsRow = CreateRow(_postAskPanel.transform, "PostAskInputsRow", -32f, -4f);
            _postTargetInput = CreateMiniInput(postInputsRow, "Lot ID/#Hull", string.Empty);
            _postTargetInput.onValueChanged.AddListener(_ => RefreshPersonalPostPricingAssistant());
            _postPriceInput = CreateMiniInput(postInputsRow, "Price cr", "250");
            _postPriceInput.onValueChanged.AddListener(_ => RefreshPersonalPostPricingAssistant());
            _postDaysInput = CreateMiniInput(postInputsRow, "Days", "7");
            _postUndercutBtn = CreateButton(postInputsRow, "UNDERCUT ASK", new Color(0.14f, 0.50f, 0.36f), () => ApplyPersonalPostPresetForTests("undercut"));
            _postUndercutBtnLbl = _postUndercutBtn.GetComponentInChildren<Text>();
            _postMatchAskBtn = CreateButton(postInputsRow, "MATCH ASK", new Color(0.16f, 0.38f, 0.52f), () => ApplyPersonalPostPresetForTests("match_ask"));
            _postMatchAskBtnLbl = _postMatchAskBtn.GetComponentInChildren<Text>();
            _postMatchBidBtn = CreateButton(postInputsRow, "MATCH BID", new Color(0.46f, 0.34f, 0.14f), () => ApplyPersonalPostPresetForTests("match_bid"));
            _postMatchBidBtnLbl = _postMatchBidBtn.GetComponentInChildren<Text>();
            CreateConfirmButton(
                postInputsRow,
                "post_personal_ask",
                "Post Ask",
                "CONFIRM POST",
                new Color(0.16f, 0.54f, 0.42f),
                onFirstClickPreview: () =>
                {
                    if (_historyOutputText != null)
                        _historyOutputText.text = "<color=#FFCC66>Click CONFIRM POST to submit your personal listing (+market/post).</color>";
                },
                onConfirmed: () => TriggerPersonalPostSubmitForTests());
            var postOtcRow = CreateRow(_postAskPanel.transform, "PostAskOtcRow", -64f, -36f);
            _postPrivateToInput = CreateMiniInput(postOtcRow, "Private to=", string.Empty);
            _postAsOrgInput = CreateMiniInput(postOtcRow, "Org as=", string.Empty);
            _postMarketVenueInput = CreateMiniInput(postOtcRow, "Venue market=", string.Empty);
            _postPricingHintText = CreateText(_postAskPanel.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.72f, 0.94f, 0.98f));
            SetRect(_postPricingHintText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 4f), new Vector2(-10f, 28f));
            _postAskPanel.SetActive(false);

            // Wave NX: Player Buy Bid (`+market/bid`) composer
            _postBidPanel = CreatePanel(HistoryTabBody.transform, "PersonalPostBidPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -258f), new Vector2(0f, -162f), new Color(0.05f, 0.13f, 0.22f, 0.96f));
            var bidInputsRow = CreateRow(_postBidPanel.transform, "PostBidInputsRow", -32f, -4f);
            _bidGoodBtn = CreateButton(bidInputsRow, $"Good: {BidCommodityGoods[0].code}", new Color(0.16f, 0.36f, 0.48f), () =>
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
            _bidVaultBtn = CreateButton(bidInputsRow, "Into: Locker", new Color(0.18f, 0.40f, 0.38f), () =>
            {
                _bidUseLockerVault = !_bidUseLockerVault;
                RefreshPersonalBidEscrowPreview();
            });
            _bidVaultBtnLbl = _bidVaultBtn.GetComponentInChildren<Text>();
            _bidSubmitBtn = CreateConfirmButton(
                bidInputsRow,
                "post_personal_bid",
                "Post Bid",
                "CONFIRM BID",
                new Color(0.16f, 0.50f, 0.58f),
                onFirstClickPreview: () =>
                {
                    if (_historyOutputText != null)
                        _historyOutputText.text = "<color=#FFCC66>Click CONFIRM BID to escrow credits and post your buy bid (+market/bid).</color>";
                },
                onConfirmed: () =>
                {
                    ulong vid = ResolveActiveBidVaultId();
                    if (vid == 0UL) return;
                    if (_bidQtyInput == null || !int.TryParse(_bidQtyInput.text.Trim(), out int q) || q < 1) return;
                    if (_bidPriceInput == null || !decimal.TryParse(_bidPriceInput.text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out decimal p) || p <= 0m) return;
                    int d = _bidDaysInput != null && int.TryParse(_bidDaysInput.text.Trim(), out int pd) && pd > 0 ? pd : 7;
                    string to = _bidPrivateToInput != null ? _bidPrivateToInput.text : string.Empty;
                    string venue = _bidVenueInput != null ? _bidVenueInput.text : string.Empty;
                    string cmd = TacSimEconomyParsers.FormatPersonalBidCommand(BidCommodityGoods[_selectedBidGoodIndex].code, q, p, vid, d, to, venue);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            var bidOtcRow = CreateRow(_postBidPanel.transform, "PostBidOtcRow", -64f, -36f);
            _bidPrivateToInput = CreateMiniInput(bidOtcRow, "Private to=", string.Empty);
            _bidVenueInput = CreateMiniInput(bidOtcRow, "Venue market=", string.Empty);
            _bidEscrowHintText = CreateText(_postBidPanel.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.72f, 0.94f, 0.98f));
            SetRect(_bidEscrowHintText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 4f), new Vector2(-10f, 28f));
            _postBidPanel.SetActive(false);

            // Wave NX: Vault Lot Inspector (`@inv/lots`, `@inv/lot`, `@inv/split`, `@inv/merge`, `@inv/dissolve`, `@inv/crystallize`)
            _lotInspectorPanel = CreatePanel(HistoryTabBody.transform, "VaultLotInspectorPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -296f), new Vector2(0f, -162f), new Color(0.04f, 0.11f, 0.18f, 0.96f));
            var lotBarRow = CreateRow(_lotInspectorPanel.transform, "LotInspectorBarRow", -30f, -2f);
            _lotHoldQueryBtn = CreateButton(lotBarRow, "Hold Lots", new Color(0.16f, 0.42f, 0.54f), () =>
            {
                var trade = _resolveTradeState != null ? _resolveTradeState() : null;
                if (trade != null && trade.ShipHoldVaultId > 0UL)
                    _emitCommand?.Invoke(TacSimEconomyParsers.FormatInvLotsCommand(trade.ShipHoldVaultId));
            });
            _lotLockerQueryBtn = CreateButton(lotBarRow, "Locker Lots", new Color(0.16f, 0.46f, 0.38f), () =>
            {
                var trade = _resolveTradeState != null ? _resolveTradeState() : null;
                if (trade != null && trade.PortLockerOpen && trade.PortLockerVaultId > 0UL)
                    _emitCommand?.Invoke(TacSimEconomyParsers.FormatInvLotsCommand(trade.PortLockerVaultId));
            });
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
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _lotMergeSelectedBtn = CreateButton(lotBarRow, "Merge (0)", new Color(0.28f, 0.42f, 0.58f), () =>
            {
                var ids = new List<string>(_selectedMergeLots);
                ids.Sort(StringComparer.Ordinal);
                string cmd = TacSimEconomyParsers.FormatInvMergeCommand(ids);
                if (!string.IsNullOrEmpty(cmd))
                {
                    _selectedMergeLots.Clear();
                    _emitCommand?.Invoke(cmd);
                }
            });
            _lotMergeSelectedBtnLbl = _lotMergeSelectedBtn.GetComponentInChildren<Text>();
            _lotMergeSelectedBtn.interactable = false;
            _lotInspectorHeaderText = CreateText(_lotInspectorPanel.transform, "Query Hold Lots or Locker Lots (@inv/lots) to inspect, split, merge, dissolve, or post exact lots.", 10, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.75f, 0.90f, 0.96f));
            SetRect(_lotInspectorHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -50f), new Vector2(-8f, -32f));
            var lotScrollPanel = BuildCardSection(_lotInspectorPanel.transform, "LotCardsScroll", -132f, -52f, out _lotCardsRoot);
            lotScrollPanel.SetActive(true);
            _lotInspectorPanel.SetActive(false);

            // Wave OE: Org Treasury, Escrow Holds, Recurring Obligations & Bilateral Contracts Governance
            _treasuryDeskPanel = CreatePanel(HistoryTabBody.transform, "TreasuryGovernancePanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -234f), new Vector2(0f, -162f), new Color(0.05f, 0.11f, 0.20f, 0.96f));
            var treasQueryRow = CreateRow(_treasuryDeskPanel.transform, "TreasuryQueryRow", -32f, -4f);
            CreateButton(treasQueryRow, "Accounts", new Color(0.18f, 0.38f, 0.54f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatAccountListCommand()));
            CreateButton(treasQueryRow, "Approvals", new Color(0.44f, 0.32f, 0.14f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatEconApprovalsCommand()));
            CreateButton(treasQueryRow, "Holds", new Color(0.20f, 0.42f, 0.44f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatHoldListCommand()));
            CreateButton(treasQueryRow, "Obligations", new Color(0.36f, 0.28f, 0.46f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatObligationListCommand()));
            CreateButton(treasQueryRow, "Contracts", new Color(0.16f, 0.44f, 0.36f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatContractListCommand()));

            var treasActionRow = CreateRow(_treasuryDeskPanel.transform, "TreasuryComposerRow", -66f, -36f);
            _treasuryFromInput = CreateMiniInput(treasActionRow, "From #", string.Empty);
            _treasuryToInput = CreateMiniInput(treasActionRow, "To #", string.Empty);
            _treasuryAmountInput = CreateMiniInput(treasActionRow, "Credits", "100");
            _treasuryAssetOrForInput = CreateMiniInput(treasActionRow, "Asset/For", string.Empty);
            _treasuryReasonInput = CreateMiniInput(treasActionRow, "Reason", string.Empty);
            _treasuryPayBtn = CreateConfirmButton(
                treasActionRow,
                "treasury_pay",
                "Pay Acct",
                "CONFIRM PAY",
                new Color(0.16f, 0.50f, 0.36f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatEconPayCommand(
                        _treasuryFromInput != null ? _treasuryFromInput.text : string.Empty,
                        _treasuryToInput != null ? _treasuryToInput.text : string.Empty,
                        ResolveTreasuryAmountCredits(),
                        _treasuryAssetOrForInput != null ? _treasuryAssetOrForInput.text : string.Empty);
                    if (_historyOutputText != null)
                    {
                        _historyOutputText.text = string.IsNullOrEmpty(cmd)
                            ? "<color=#FF9966>Enter valid From #, To #, and credit amount (> 0) to pay.</color>"
                            : $"<color=#FFCC66>Preview transfer: <b>{MushProtocol.EscapeUnityRichText(cmd)}</b> — click CONFIRM PAY.</color>";
                    }
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatEconPayCommand(
                        _treasuryFromInput != null ? _treasuryFromInput.text : string.Empty,
                        _treasuryToInput != null ? _treasuryToInput.text : string.Empty,
                        ResolveTreasuryAmountCredits(),
                        _treasuryAssetOrForInput != null ? _treasuryAssetOrForInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _treasuryHoldBtn = CreateConfirmButton(
                treasActionRow,
                "treasury_hold_place",
                "Place Hold",
                "CONFIRM HOLD",
                new Color(0.24f, 0.42f, 0.58f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatHoldPlaceCommand(
                        _treasuryFromInput != null ? _treasuryFromInput.text : string.Empty,
                        ResolveTreasuryAmountCredits(),
                        _treasuryAssetOrForInput != null ? _treasuryAssetOrForInput.text : string.Empty,
                        null,
                        _treasuryReasonInput != null ? _treasuryReasonInput.text : string.Empty);
                    if (_historyOutputText != null)
                    {
                        _historyOutputText.text = string.IsNullOrEmpty(cmd)
                            ? "<color=#FF9966>Enter valid From # and credit amount (> 0) to place a hold.</color>"
                            : $"<color=#FFCC66>Preview hold: <b>{MushProtocol.EscapeUnityRichText(cmd)}</b> — click CONFIRM HOLD.</color>";
                    }
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatHoldPlaceCommand(
                        _treasuryFromInput != null ? _treasuryFromInput.text : string.Empty,
                        ResolveTreasuryAmountCredits(),
                        _treasuryAssetOrForInput != null ? _treasuryAssetOrForInput.text : string.Empty,
                        null,
                        _treasuryReasonInput != null ? _treasuryReasonInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _treasuryDeskPanel.SetActive(false);

            // Wave OF: Fleet Asset Custody, Title Transfer, Upkeep Payer, Vaults & Hull Unit-Grants
            _fleetCustodyPanel = CreatePanel(HistoryTabBody.transform, "FleetCustodyPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -266f), new Vector2(0f, -162f), new Color(0.04f, 0.12f, 0.19f, 0.96f));
            var custQueryRow = CreateRow(_fleetCustodyPanel.transform, "CustodyQueryRow", -32f, -4f);
            CreateButton(custQueryRow, "Assets", new Color(0.18f, 0.38f, 0.54f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatAssetListCommand()));
            CreateButton(custQueryRow, "Vaults", new Color(0.18f, 0.44f, 0.42f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatVaultListCommand()));
            CreateButton(custQueryRow, "Unit Grants", new Color(0.28f, 0.34f, 0.54f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatUnitGrantListCommand()));
            _custodyStolenVisBtn = CreateButton(custQueryRow, "Vis: public", new Color(0.38f, 0.24f, 0.18f), () =>
            {
                _selectedStolenVisIndex = (_selectedStolenVisIndex + 1) % StolenVisModes.Length;
                if (_custodyStolenVisBtnLbl != null)
                    _custodyStolenVisBtnLbl.text = $"Vis: {StolenVisModes[_selectedStolenVisIndex]}";
            });
            _custodyStolenVisBtnLbl = _custodyStolenVisBtn.GetComponentInChildren<Text>();
            _custodyStolenBtn = CreateConfirmButton(
                custQueryRow,
                "custody_stolen",
                "Report Stolen",
                "CONFIRM STOLEN",
                new Color(0.54f, 0.24f, 0.16f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatAssetStolenCommand(
                        _custodyObjInput != null ? _custodyObjInput.text : string.Empty,
                        StolenVisModes[_selectedStolenVisIndex],
                        _custodyDetailInput != null ? _custodyDetailInput.text : string.Empty);
                    if (_historyOutputText != null)
                        _historyOutputText.text = string.IsNullOrEmpty(cmd)
                            ? "<color=#FF9966>Enter Obj # to file stolen report.</color>"
                            : $"<color=#FFCC66>Preview: <b>{MushProtocol.EscapeUnityRichText(cmd)}</b> — click CONFIRM STOLEN.</color>";
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatAssetStolenCommand(
                        _custodyObjInput != null ? _custodyObjInput.text : string.Empty,
                        StolenVisModes[_selectedStolenVisIndex],
                        _custodyDetailInput != null ? _custodyDetailInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _custodyWriteoffBtn = CreateConfirmButton(
                custQueryRow,
                "custody_writeoff",
                "Write Off",
                "CONFIRM W/O",
                new Color(0.56f, 0.16f, 0.18f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatAssetWriteoffCommand(
                        _custodyObjInput != null ? _custodyObjInput.text : string.Empty,
                        _custodyDetailInput != null ? _custodyDetailInput.text : string.Empty);
                    if (_historyOutputText != null)
                        _historyOutputText.text = string.IsNullOrEmpty(cmd)
                            ? "<color=#FF9966>Enter Obj # and Reason for terminal asset write-off.</color>"
                            : $"<color=#FF9966>Terminal write-off: <b>{MushProtocol.EscapeUnityRichText(cmd)}</b> — click CONFIRM W/O.</color>";
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatAssetWriteoffCommand(
                        _custodyObjInput != null ? _custodyObjInput.text : string.Empty,
                        _custodyDetailInput != null ? _custodyDetailInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });

            var custAssetRow = CreateRow(_fleetCustodyPanel.transform, "CustodyAssetRow", -66f, -36f);
            _custodyObjInput = CreateMiniInput(custAssetRow, "Obj #", string.Empty);
            _custodyPrincipalInput = CreateMiniInput(custAssetRow, "Principal", string.Empty);
            _custodyDetailInput = CreateMiniInput(custAssetRow, "Purpose/Reason", string.Empty);
            _custodyUpkeepInput = CreateMiniInput(custAssetRow, "Upkeep #", string.Empty);
            _custodyVaultInput = CreateMiniInput(custAssetRow, "Vault #", string.Empty);
            _custodyTransferBtn = CreateConfirmButton(
                custAssetRow,
                "custody_transfer",
                "Transfer",
                "CONFIRM XFER",
                new Color(0.16f, 0.50f, 0.36f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatAssetTransferCommand(
                        _custodyObjInput != null ? _custodyObjInput.text : string.Empty,
                        _custodyPrincipalInput != null ? _custodyPrincipalInput.text : string.Empty);
                    if (_historyOutputText != null)
                        _historyOutputText.text = string.IsNullOrEmpty(cmd)
                            ? "<color=#FF9966>Enter Obj # and recipient principal to transfer title.</color>"
                            : $"<color=#FFCC66>Preview: <b>{MushProtocol.EscapeUnityRichText(cmd)}</b> — click CONFIRM XFER.</color>";
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatAssetTransferCommand(
                        _custodyObjInput != null ? _custodyObjInput.text : string.Empty,
                        _custodyPrincipalInput != null ? _custodyPrincipalInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _custodyAssignBtn = CreateButton(custAssetRow, "Assign", new Color(0.20f, 0.38f, 0.50f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatAssetAssignCommand(
                    _custodyObjInput != null ? _custodyObjInput.text : string.Empty,
                    _custodyPrincipalInput != null ? _custodyPrincipalInput.text : string.Empty,
                    _custodyDetailInput != null ? _custodyDetailInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _custodyUpkeepBtn = CreateButton(custAssetRow, "Upkeep", new Color(0.22f, 0.36f, 0.46f), () =>
            {
                string rawAcct = _custodyUpkeepInput != null ? _custodyUpkeepInput.text.Trim() : string.Empty;
                string cmd = TacSimEconomyParsers.FormatAssetMaintenanceCommand(
                    _custodyObjInput != null ? _custodyObjInput.text : string.Empty,
                    string.IsNullOrEmpty(rawAcct) ? "none" : rawAcct);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _custodyDepositBtn = CreateButton(custAssetRow, "Deposit", new Color(0.16f, 0.46f, 0.42f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatVaultDepositCommand(
                    _custodyObjInput != null ? _custodyObjInput.text : string.Empty,
                    _custodyVaultInput != null ? _custodyVaultInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });

            var grantRow = CreateRow(_fleetCustodyPanel.transform, "CustodyUnitGrantRow", -100f, -70f);
            _grantUnitInput = CreateMiniInput(grantRow, "Unit #", string.Empty);
            _grantCharInput = CreateMiniInput(grantRow, "Char #", string.Empty);
            _grantCapBtn = CreateButton(grantRow, $"Cap: {TacSimEconomyParsers.UnitGrantCapabilities[0].label}", new Color(0.18f, 0.36f, 0.52f), () =>
            {
                _selectedGrantCapIndex = (_selectedGrantCapIndex + 1) % TacSimEconomyParsers.UnitGrantCapabilities.Length;
                RefreshUnitGrantControlLabels();
            });
            _grantCapBtnLbl = _grantCapBtn.GetComponentInChildren<Text>();
            _grantDelegableBtn = CreateButton(grantRow, "Delegate: OFF", new Color(0.20f, 0.32f, 0.44f), () =>
            {
                _grantDelegableFlag = !_grantDelegableFlag;
                RefreshUnitGrantControlLabels();
            });
            _grantDelegableBtnLbl = _grantDelegableBtn.GetComponentInChildren<Text>();
            _grantReturnOnlyBtn = CreateButton(grantRow, "Return: OFF", new Color(0.20f, 0.32f, 0.44f), () =>
            {
                _grantReturnOnlyFlag = !_grantReturnOnlyFlag;
                RefreshUnitGrantControlLabels();
            });
            _grantReturnOnlyBtnLbl = _grantReturnOnlyBtn.GetComponentInChildren<Text>();
            _grantCheckBtn = CreateButton(grantRow, "Check", new Color(0.22f, 0.40f, 0.50f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatUnitGrantCheckCommand(
                    _grantUnitInput != null ? _grantUnitInput.text : string.Empty,
                    TacSimEconomyParsers.UnitGrantCapabilities[_selectedGrantCapIndex].id,
                    _grantDelegableFlag);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _grantIssueBtn = CreateConfirmButton(
                grantRow,
                "custody_grant_issue",
                "Issue Grant",
                "CONFIRM GRANT",
                new Color(0.16f, 0.50f, 0.38f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatUnitGrantIssueCommand(
                        _grantUnitInput != null ? _grantUnitInput.text : string.Empty,
                        _grantCharInput != null ? _grantCharInput.text : string.Empty,
                        TacSimEconomyParsers.UnitGrantCapabilities[_selectedGrantCapIndex].id,
                        _grantDelegableFlag,
                        0L,
                        null,
                        _grantReturnOnlyFlag);
                    if (_historyOutputText != null)
                        _historyOutputText.text = string.IsNullOrEmpty(cmd)
                            ? "<color=#FF9966>Enter Unit # and Grantee Char # to issue unit grant.</color>"
                            : $"<color=#FFCC66>Preview: <b>{MushProtocol.EscapeUnityRichText(cmd)}</b> — click CONFIRM GRANT.</color>";
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatUnitGrantIssueCommand(
                        _grantUnitInput != null ? _grantUnitInput.text : string.Empty,
                        _grantCharInput != null ? _grantCharInput.text : string.Empty,
                        TacSimEconomyParsers.UnitGrantCapabilities[_selectedGrantCapIndex].id,
                        _grantDelegableFlag,
                        0L,
                        null,
                        _grantReturnOnlyFlag);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _fleetCustodyPanel.SetActive(false);

            // Wave NX: Market Listing Detail (`+market/show`) & Vendor Directory (`+market/vendors`) card
            _marketDirectoryCard = CreatePanel(HistoryTabBody.transform, "MarketDirectoryCard", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -216f), new Vector2(0f, -162f), new Color(0.05f, 0.12f, 0.21f, 0.96f));
            CreatePanel(_marketDirectoryCard.transform, "MarketDirectoryAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.46f, 0.86f, 1f, 1f));
            _marketDirectoryText = CreateText(_marketDirectoryCard.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            _marketDirectoryText.supportRichText = true;
            _marketDirectoryText.resizeTextForBestFit = true;
            _marketDirectoryText.resizeTextMinSize = 9;
            _marketDirectoryText.resizeTextMaxSize = 11;
            SetRect(_marketDirectoryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 3f), new Vector2(-10f, -3f));
            _marketDirectoryCard.SetActive(false);

            _debtCardsPanel = BuildCardSection(HistoryTabBody.transform, "DebtCardsPanel", -258f, -162f, out _debtCardsRoot);
            _debtCardsPanel.SetActive(false);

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
            CreateButton(filterRow, "All Jobs", new Color(0.16f, 0.44f, 0.56f), () =>
            {
                _selectedJobsFilterKind = string.Empty;
                _emitCommand?.Invoke(TacSimEconomyParsers.FormatMarketJobsCommand(string.Empty, SelectedJobsVenue));
            });
            CreateButton(filterRow, "Haulage", new Color(0.16f, 0.38f, 0.48f), () =>
            {
                _selectedJobsFilterKind = "haul";
                _emitCommand?.Invoke(TacSimEconomyParsers.FormatMarketJobsCommand("haul", SelectedJobsVenue));
            });
            _jobsTakeableFilterBtn = CreateButton(filterRow, "Takeable Only", new Color(0.18f, 0.30f, 0.40f), () => SetJobsTakeableOnlyForTests(!_jobsTakeableOnly));
            _jobsTakeableFilterBtnImg = _jobsTakeableFilterBtn.GetComponent<Image>();
            _jobsTakeableFilterBtnLbl = _jobsTakeableFilterBtn.GetComponentInChildren<Text>();
            CreateButton(filterRow, "Escort", new Color(0.46f, 0.26f, 0.18f), () =>
            {
                _selectedJobsFilterKind = "escort";
                _emitCommand?.Invoke(TacSimEconomyParsers.FormatMarketJobsCommand("escort", SelectedJobsVenue));
            });
            CreateButton(filterRow, "Survey", new Color(0.18f, 0.42f, 0.34f), () =>
            {
                _selectedJobsFilterKind = "survey";
                _emitCommand?.Invoke(TacSimEconomyParsers.FormatMarketJobsCommand("survey", SelectedJobsVenue));
            });
            CreateButton(filterRow, "Retrieval", new Color(0.38f, 0.32f, 0.16f), () =>
            {
                _selectedJobsFilterKind = "retrieval";
                _emitCommand?.Invoke(TacSimEconomyParsers.FormatMarketJobsCommand("retrieval", SelectedJobsVenue));
            });
            CreateButton(filterRow, "Passage", new Color(0.28f, 0.28f, 0.48f), () =>
            {
                _selectedJobsFilterKind = "passage";
                _emitCommand?.Invoke(TacSimEconomyParsers.FormatMarketJobsCommand("passage", SelectedJobsVenue));
            });
            _jobsCrewFilterBtn = CreateButton(filterRow, "Crew Jobs", new Color(0.22f, 0.42f, 0.52f), () =>
            {
                _selectedJobsFilterKind = "crew";
                _emitCommand?.Invoke(TacSimEconomyParsers.FormatMarketJobsCommand("crew", SelectedJobsVenue));
            });
            _jobsVenueBtn = CreateButton(filterRow, "Board: Here", new Color(0.14f, 0.28f, 0.40f), () => CycleJobsVenueForTests());
            _jobsVenueBtnLbl = _jobsVenueBtn.GetComponentInChildren<Text>();
            CreateButton(filterRow, "Crew Roster", new Color(0.16f, 0.48f, 0.40f), () => _emitCommand?.Invoke("+sortie/crew"));
            CreateButton(filterRow, "Sortie Plans", new Color(0.24f, 0.34f, 0.56f), () => _emitCommand?.Invoke("+sortie/plans"));
            CreateButton(filterRow, "Salvage", new Color(0.42f, 0.30f, 0.16f), () => _emitCommand?.Invoke("+salvage"));
            CreateButton(filterRow, "Used Hulls", new Color(0.20f, 0.40f, 0.36f), () => _emitCommand?.Invoke("+salvage/forsale"));
            CreateButton(filterRow, "Medical", new Color(0.36f, 0.26f, 0.42f), () => _emitCommand?.Invoke("+sortie/condition"));

            var paramsRow = CreateRow(JobsTabBody.transform, "JobsParamsRow", -82f, -44f);
            // The job box starts empty: a placeholder id such as "1" matches no real job.
            _jobIdInput = CreateMiniInput(paramsRow, "Job #", string.Empty);
            _surveyIdInput = CreateMiniInput(paramsRow, "Survey ID", CanonicalSurveyIds[0]);
            CreateButton(paramsRow, "Next Survey", new Color(0.16f, 0.34f, 0.44f), () =>
            {
                _selectedSurveyIndex = (_selectedSurveyIndex + 1) % CanonicalSurveyIds.Length;
                SetSelectedSurveyId(CanonicalSurveyIds[_selectedSurveyIndex]);
            });
            var haulGoodBtn = CreateButton(paramsRow, $"Good: {SelectedHaulGood}", new Color(0.16f, 0.34f, 0.42f), () =>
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
            _haulIntoOrgInput = CreateMiniInput(paramsRow, "Into org", string.Empty);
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
            CreateConfirmButton(
                actRow,
                "accept_haul",
                "Accept Haul",
                "CONFIRM HAUL",
                new Color(0.16f, 0.48f, 0.36f),
                onFirstClickPreview: () => EmitJobCommand("+haul/accept", go: false),
                onConfirmed: () => EmitJobCommand("+haul/accept", go: true));
            CreateConfirmButton(
                actRow,
                "deliver_haul",
                "Deliver Haul",
                "CONFIRM DELIV",
                new Color(0.48f, 0.34f, 0.14f),
                onFirstClickPreview: () => EmitJobCommand("+haul/deliver", go: false),
                onConfirmed: () => EmitJobCommand("+haul/deliver", go: true));
            CreateConfirmButton(
                actRow,
                "accept_survey",
                "Accept Survey",
                "CONFIRM SURV",
                new Color(0.18f, 0.38f, 0.50f),
                onFirstClickPreview: () => EmitSurveyAccept(confirm: false),
                onConfirmed: () => EmitSurveyAccept(confirm: true));
            _postHaulBtn = CreateConfirmButton(
                actRow,
                "post_haul",
                "Post Haul",
                "CONFIRM POST",
                new Color(0.22f, 0.42f, 0.48f),
                onFirstClickPreview: () =>
                {
                    if (!TriggerPostHaulWaveODForTests(commit: false))
                    {
                        DisarmConfirm();
                        if (_jobsOutputText != null)
                            _jobsOutputText.text = $"<color=#FFAA55>Cannot post haul: {MushProtocol.EscapeUnityRichText(_latestHaulReadiness.StatusText)}</color>";
                    }
                },
                onConfirmed: () =>
                {
                    if (!TriggerPostHaulWaveODForTests(commit: true))
                    {
                        if (_jobsOutputText != null)
                            _jobsOutputText.text = $"<color=#FFAA55>Cannot post haul: {MushProtocol.EscapeUnityRichText(_latestHaulReadiness.StatusText)}</color>";
                    }
                });
            CreateConfirmButton(
                actRow,
                "post_escort",
                "Post Escort",
                "CONFIRM ESCRT",
                new Color(0.46f, 0.26f, 0.20f),
                onFirstClickPreview: () =>
                {
                    if (!TriggerPostEscortWaveODForTests(commit: false))
                    {
                        DisarmConfirm();
                        if (_jobsOutputText != null)
                            _jobsOutputText.text = SelectedEscortMode == "haul"
                                ? "<color=#FFAA55>Cannot post haul escort: enter a valid haul Job # first.</color>"
                                : "<color=#FFAA55>Cannot post escort: no active vessel detected. Refresh vessel status while docked first.</color>";
                    }
                },
                onConfirmed: () =>
                {
                    if (!TriggerPostEscortWaveODForTests(commit: true))
                    {
                        if (_jobsOutputText != null)
                            _jobsOutputText.text = SelectedEscortMode == "haul"
                                ? "<color=#FFAA55>Cannot post haul escort: enter a valid haul Job # first.</color>"
                                : "<color=#FFAA55>Cannot post escort: no active vessel detected.</color>";
                    }
                });
            CreateButton(actRow, "My Crew", new Color(0.22f, 0.32f, 0.44f), () => _emitCommand?.Invoke("+sortie/contract"));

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
            CreateButton(topRow, "Works", new Color(0.16f, 0.44f, 0.54f), () => _emitCommand?.Invoke("+works"));
            CreateButton(topRow, "Shipyard", new Color(0.18f, 0.38f, 0.50f), () => _emitCommand?.Invoke("+yard"));
            _bayHullInput = CreateMiniInput(topRow, "Ship", string.Empty);
            CreateButton(topRow, "Bay Status", new Color(0.18f, 0.42f, 0.36f), () =>
            {
                _emitCommand?.Invoke($"+bay {ResolveBayTarget()}");
            });
            CreateConfirmButton(
                topRow,
                "bay_rearm",
                "Rearm Magazines",
                "CONFIRM REARM",
                new Color(0.50f, 0.30f, 0.14f),
                onFirstClickPreview: () =>
                {
                    if (_industryOutputText != null)
                        _industryOutputText.text = $"<color=#FFCC66>Confirm magazine rearm for {MushProtocol.EscapeUnityRichText(ResolveBayTarget())}: click CONFIRM REARM to commit.</color>";
                },
                onConfirmed: () => _emitCommand?.Invoke($"+bay/order {ResolveBayTarget()}=rearm"));
            CreateConfirmButton(
                topRow,
                "bay_repair",
                "Full Repair",
                "CONFIRM REPAIR",
                new Color(0.16f, 0.48f, 0.36f),
                onFirstClickPreview: () =>
                {
                    if (_industryOutputText != null)
                        _industryOutputText.text = $"<color=#FFCC66>Confirm full repair order for {MushProtocol.EscapeUnityRichText(ResolveBayTarget())}: click CONFIRM REPAIR to commit.</color>";
                },
                onConfirmed: () => _emitCommand?.Invoke($"+bay/order {ResolveBayTarget()}=all"));
            CreateButton(topRow, "Core Shop", new Color(0.32f, 0.26f, 0.48f), () => _emitCommand?.Invoke("+core"));
            CreateButton(topRow, "Core Offers", new Color(0.28f, 0.24f, 0.44f), () => _emitCommand?.Invoke("+core/offers"));
            CreateButton(topRow, "End-User", new Color(0.34f, 0.22f, 0.46f), () => _emitCommand?.Invoke("+enduser/show"));
            CreateButton(topRow, "Facilities", new Color(0.22f, 0.32f, 0.42f), () =>
            {
                SetFacilityWorkOrderOpen(true);
                _emitCommand?.Invoke(TacSimEconomyParsers.FormatFacilityListCommand());
            });
            CreateButton(topRow, "Work Orders", new Color(0.20f, 0.36f, 0.50f), () =>
            {
                bool open = !IsFacilityWorkOrderOpen;
                SetFacilityWorkOrderOpen(open);
                if (open) _emitCommand?.Invoke(TacSimEconomyParsers.FormatWorkOrderListCommand());
            });
            CreateButton(topRow, "Deposits", new Color(0.18f, 0.42f, 0.40f), () =>
            {
                bool open = !IsExtractionDeskOpen;
                SetExtractionDeskOpen(open);
                if (open) _emitCommand?.Invoke(TacSimEconomyParsers.FormatDepositListCommand());
            });
            CreateButton(topRow, "Mind/Wrecks", new Color(0.28f, 0.30f, 0.50f), () =>
            {
                bool open = !IsWreckAndLedgerOpen;
                SetWreckAndLedgerOpen(open);
                if (open) _emitCommand?.Invoke(TacSimEconomyParsers.FormatShipMindStatusCommand());
            });
            CreateButton(topRow, "Autonomy", new Color(0.20f, 0.38f, 0.50f), () =>
            {
                bool open = !IsAutonomyAndCaptivesOpen;
                SetAutonomyAndCaptivesOpen(open);
                if (open) _emitCommand?.Invoke(TacSimEconomyParsers.FormatShipPostureCommand());
            });
            CreateButton(topRow, "Atlas/Clock", new Color(0.26f, 0.34f, 0.52f), () =>
            {
                bool open = !IsCorridorAtlasOpen;
                SetCorridorAtlasOpen(open);
                if (open)
                {
                    string route = _corridorRouteInput != null && !string.IsNullOrWhiteSpace(_corridorRouteInput.text)
                        ? _corridorRouteInput.text.Trim()
                        : "ceres_stickney";
                    string cmd = TacSimEconomyParsers.FormatCorridorRulesCommand(route);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                }
            });
            CreateButton(topRow, "Mind Market", new Color(0.32f, 0.24f, 0.50f), () =>
            {
                bool open = !IsMindMarketOpen;
                SetMindMarketOpen(open);
                if (open) _emitCommand?.Invoke(TacSimEconomyParsers.FormatMindsListCommand());
            });
            CreateButton(topRow, "Sorties/Stn", new Color(0.18f, 0.36f, 0.48f), () =>
            {
                bool open = !IsSortiePlanningOpen;
                SetSortiePlanningOpen(open);
                if (open) _emitCommand?.Invoke(TacSimEconomyParsers.FormatSortiePlansCommand());
            });
            CreateButton(topRow, "Journeys/Mind", new Color(0.24f, 0.32f, 0.52f), () =>
            {
                bool open = !IsJourneyWorkshopOpen;
                SetJourneyWorkshopOpen(open);
                if (open)
                {
                    _emitCommand?.Invoke(TacSimEconomyParsers.FormatJourneyListCommand());
                    _emitCommand?.Invoke(TacSimEconomyParsers.FormatMindListCommand());
                    _emitCommand?.Invoke(TacSimEconomyParsers.FormatMindProvesCommand());
                }
            });
            CreateButton(topRow, "Loaners/Ctct", new Color(0.20f, 0.36f, 0.44f), () =>
            {
                bool open = !IsRecoveryContactsOpen;
                SetRecoveryContactsOpen(open);
                if (open)
                {
                    _emitCommand?.Invoke(TacSimEconomyParsers.FormatRecoveryStatusCommand());
                    _emitCommand?.Invoke(TacSimEconomyParsers.FormatContactsListCommand());
                    string envCmd = TacSimEconomyParsers.FormatPropEnvelopesCommand(_propEnvelopeSubjectInput != null ? _propEnvelopeSubjectInput.text : "me");
                    if (!string.IsNullOrEmpty(envCmd)) _emitCommand?.Invoke(envCmd);
                }
            });
            CreateButton(topRow, "Forces/Ops", new Color(0.26f, 0.30f, 0.48f), () =>
            {
                bool open = !IsCampaignForcesOpsOpen;
                SetCampaignForcesOpsOpen(open);
                if (open)
                {
                    _emitCommand?.Invoke(TacSimEconomyParsers.FormatFormationListCommand());
                    _emitCommand?.Invoke(TacSimEconomyParsers.FormatOpListCommand());
                }
            });
            CreateButton(topRow, "Smelt/Routes", new Color(0.16f, 0.42f, 0.36f), () =>
            {
                SetProfitAdvisorOpen(!_profitAdvisorOpen);
            });

            var recipeRow = CreateRow(IndustryTabBody.transform, "WorksRecipesRow", -82f, -44f);
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Refining, "Refining (5)");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Munitions, "Munitions (7)");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Parts, "Parts (13)");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Modules, "Modules (3)");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.LightYard, "Light Yard (6)");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.HeavyYard, "Heavy Yard (11)");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Chains, "Ore Chains (3)");
            AddIndustryCategoryButton(recipeRow, TacSimEconomyParsers.IndustryCatalogCategory.Drydock, "Co-op Drydock");

            var orderRow = CreateRow(IndustryTabBody.transform, "OrderEscrowRow", -126f, -88f);
            _industryBatchQtyInput = CreateMiniInput(orderRow, "Qty", "1");
            _industryOrgInput = CreateMiniInput(orderRow, "Org (opt)", string.Empty);
            _workOrderIdInput = CreateMiniInput(orderRow, "Order #", "1");
            CreateConfirmButton(orderRow, "works_buy", "Buy Works Bill", "CONFIRM BUY", new Color(0.16f, 0.46f, 0.38f),
                () =>
                {
                    string ord = _workOrderIdInput != null && !string.IsNullOrWhiteSpace(_workOrderIdInput.text) ? _workOrderIdInput.text.Trim() : "1";
                    NotifyIndustryConfirm($"Pay Works Bill #{ord}");
                },
                () =>
                {
                    string ord = _workOrderIdInput != null && !string.IsNullOrWhiteSpace(_workOrderIdInput.text) ? _workOrderIdInput.text.Trim() : "1";
                    _emitCommand?.Invoke($"+works/buy {ord}");
                });
            CreateButton(orderRow, "Collect Works", new Color(0.48f, 0.34f, 0.14f), () =>
            {
                string ord = _workOrderIdInput != null && !string.IsNullOrWhiteSpace(_workOrderIdInput.text) ? _workOrderIdInput.text.Trim() : "1";
                _emitCommand?.Invoke($"+works/collect {ord}");
            });
            CreateConfirmButton(orderRow, "yard_buy", "Buy Yard Bill", "CONFIRM BUY", new Color(0.16f, 0.46f, 0.54f),
                () =>
                {
                    string ord = _workOrderIdInput != null && !string.IsNullOrWhiteSpace(_workOrderIdInput.text) ? _workOrderIdInput.text.Trim() : "1";
                    NotifyIndustryConfirm($"Pay Shipyard Bill #{ord}");
                },
                () =>
                {
                    string ord = _workOrderIdInput != null && !string.IsNullOrWhiteSpace(_workOrderIdInput.text) ? _workOrderIdInput.text.Trim() : "1";
                    _emitCommand?.Invoke($"+yard/buy {ord}");
                });
            CreateConfirmButton(orderRow, "yard_collect", "Commission Hull", "CONFIRM COMM", new Color(0.50f, 0.32f, 0.16f),
                () =>
                {
                    string ord = _workOrderIdInput != null && !string.IsNullOrWhiteSpace(_workOrderIdInput.text) ? _workOrderIdInput.text.Trim() : "1";
                    NotifyIndustryConfirm($"Commission Hull #{ord}");
                },
                () =>
                {
                    string ord = _workOrderIdInput != null && !string.IsNullOrWhiteSpace(_workOrderIdInput.text) ? _workOrderIdInput.text.Trim() : "1";
                    _emitCommand?.Invoke($"+yard/collect {ord}");
                });

            _industryMarginStrip = CreatePanel(IndustryTabBody.transform, "IndustryRefiningMarginStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -166f), new Vector2(0f, -132f), new Color(0.05f, 0.14f, 0.22f, 0.94f));
            _industryMarginLabel = CreateText(_industryMarginStrip.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.88f, 0.96f, 1f));
            _industryMarginLabel.supportRichText = true;
            SetRect(_industryMarginLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-12f, -2f));
            _industryQuoteMaxBtn = CreateButton(_industryMarginStrip.transform, "QUOTE MAX", new Color(0.16f, 0.36f, 0.48f), () => TriggerQuoteMaxBatchForTests());
            _industryQuoteMaxBtnLabel = _industryQuoteMaxBtn.GetComponentInChildren<Text>();
            if (_industryQuoteMaxBtnLabel != null) _industryQuoteMaxBtnLabel.fontSize = 10;
            SetRect(_industryQuoteMaxBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-280f, 4f), new Vector2(-176f, -4f));
            _industryQuoteMaxBtn.gameObject.SetActive(false);
            _industryOrderMaxBtn = CreateButton(_industryMarginStrip.transform, "BOOK MAX", new Color(0.14f, 0.52f, 0.36f), () => TriggerOrderMaxBatchForTests());
            _industryOrderMaxBtnImg = _industryOrderMaxBtn.GetComponent<Image>();
            _industryOrderMaxBtnLabel = _industryOrderMaxBtn.GetComponentInChildren<Text>();
            if (_industryOrderMaxBtnLabel != null) _industryOrderMaxBtnLabel.fontSize = 10;
            SetRect(_industryOrderMaxBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-170f, 4f), new Vector2(-8f, -4f));
            _industryOrderMaxBtn.gameObject.SetActive(false);
            _industryMarginStrip.SetActive(false);

            _industryQuestBanner = CreatePanel(IndustryTabBody.transform, "IndustryQuestBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -170f), new Vector2(0f, -132f), new Color(0.32f, 0.24f, 0.08f, 0.94f));
            _industryQuestBannerBg = _industryQuestBanner.GetComponent<Image>();
            _industryQuestLabel = CreateText(_industryQuestBanner.transform, "[QUEST] REFIT DRAY-P", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.94f, 0.72f));
            SetRect(_industryQuestLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-216f, -2f));
            var iqBtn = CreateButton(_industryQuestBanner.transform, "Refit to Prospector", new Color(0.56f, 0.39f, 0.10f), () => TriggerIndustryQuestActionForTests());
            SetRect(iqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-8f, -4f));
            _industryQuestBtnLabel = iqBtn.GetComponentInChildren<Text>();
            _industryQuestBanner.SetActive(false);

            // Wave OG: Facility Terms & Custom Work-Order (`@facility/*`, `@wo/*`) Workbench
            _facilityWoPanel = CreatePanel(IndustryTabBody.transform, "FacilityWorkOrderPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -204f), new Vector2(0f, -132f), new Color(0.04f, 0.12f, 0.20f, 0.96f));
            var facRow = CreateRow(_facilityWoPanel.transform, "FacilityTermsRow", -32f, -4f);
            CreateButton(facRow, "List Fac", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatFacilityListCommand()));
            CreateButton(facRow, "List WOs", new Color(0.20f, 0.38f, 0.52f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatWorkOrderListCommand()));
            _facTermsIdInput = CreateMiniInput(facRow, "Fac #", string.Empty);
            _facTermsCustBtn = CreateButton(facRow, "Cust: Public", new Color(0.18f, 0.40f, 0.44f), () =>
            {
                _facTermsOwnerOnly = !_facTermsOwnerOnly;
                if (_facTermsCustBtnLbl != null) _facTermsCustBtnLbl.text = _facTermsOwnerOnly ? "Cust: Owner" : "Cust: Public";
            });
            _facTermsCustBtnLbl = _facTermsCustBtn.GetComponentInChildren<Text>();
            _facTermsMarginInput = CreateMiniInput(facRow, "Margin ‰", string.Empty);
            _facTermsSubmitBtn = CreateConfirmButton(
                facRow,
                "fac_terms_set",
                "Set Terms",
                "CONFIRM TERMS",
                new Color(0.16f, 0.50f, 0.38f),
                onFirstClickPreview: () =>
                {
                    int? margin = _facTermsMarginInput != null && int.TryParse(_facTermsMarginInput.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) && m >= 0 ? m : (int?)null;
                    string cmd = TacSimEconomyParsers.FormatFacilityTermsCommand(
                        _facTermsIdInput != null ? _facTermsIdInput.text : string.Empty,
                        _facTermsOwnerOnly ? "owner" : "public",
                        margin);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter valid Facility #" : cmd);
                },
                onConfirmed: () =>
                {
                    int? margin = _facTermsMarginInput != null && int.TryParse(_facTermsMarginInput.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int m) && m >= 0 ? m : (int?)null;
                    string cmd = TacSimEconomyParsers.FormatFacilityTermsCommand(
                        _facTermsIdInput != null ? _facTermsIdInput.text : string.Empty,
                        _facTermsOwnerOnly ? "owner" : "public",
                        margin);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _woRestampPolicyInput = CreateMiniInput(facRow, "Restamp Pol", string.Empty);

            var woDraftRow = CreateRow(_facilityWoPanel.transform, "WorkOrderDraftRow", -66f, -36f);
            _woPackInput = CreateMiniInput(woDraftRow, "Pack", "tacsim.industry");
            _woRecipeInput = CreateMiniInput(woDraftRow, "Recipe", "refine_metals");
            _woFacilityInput = CreateMiniInput(woDraftRow, "Fac #", string.Empty);
            _woQtyInput = CreateMiniInput(woDraftRow, "Qty", "1");
            _woAccountInput = CreateMiniInput(woDraftRow, "Acct #", string.Empty);
            _woSourceVaultInput = CreateMiniInput(woDraftRow, "Src V", "0");
            _woDestVaultInput = CreateMiniInput(woDraftRow, "Dst V", string.Empty);
            _woBeneficiaryInput = CreateMiniInput(woDraftRow, "Ben (opt)", string.Empty);
            _woDraftSubmitBtn = CreateButton(woDraftRow, "Draft WO", new Color(0.16f, 0.48f, 0.38f), () =>
            {
                int qty = _woQtyInput != null && int.TryParse(_woQtyInput.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int q) ? q : 0;
                string cmd = TacSimEconomyParsers.FormatWorkOrderDraftCommand(
                    _woPackInput != null ? _woPackInput.text : string.Empty,
                    _woRecipeInput != null ? _woRecipeInput.text : string.Empty,
                    1,
                    _woFacilityInput != null ? _woFacilityInput.text : string.Empty,
                    qty,
                    _woAccountInput != null ? _woAccountInput.text : string.Empty,
                    _woSourceVaultInput != null ? _woSourceVaultInput.text : "0",
                    _woDestVaultInput != null ? _woDestVaultInput.text : string.Empty,
                    _woBeneficiaryInput != null ? _woBeneficiaryInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _facilityWoPanel.SetActive(false);

            // Wave OH: Ore Deposits, Surveys, Claim Tenure & Collateral Pledging, Extraction & License Desk
            _extractionDeskPanel = CreatePanel(IndustryTabBody.transform, "ExtractionDeskPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -204f), new Vector2(0f, -132f), new Color(0.04f, 0.13f, 0.18f, 0.96f));
            var depRow = CreateRow(_extractionDeskPanel.transform, "ExtractionDepositRow", -32f, -4f);
            CreateButton(depRow, "Deposits", new Color(0.18f, 0.38f, 0.50f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatDepositListCommand(_extPlaceInput != null ? _extPlaceInput.text : string.Empty)));
            CreateButton(depRow, "License", new Color(0.22f, 0.34f, 0.48f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatLicenseShowCommand()));
            _extPlaceInput = CreateMiniInput(depRow, "Place #", string.Empty);
            _extDepositInput = CreateMiniInput(depRow, "deposit#", string.Empty);
            _extEndpointInput = CreateMiniInput(depRow, "Vault #", string.Empty);
            _extSurveyBtn = CreateButton(depRow, "Survey", new Color(0.16f, 0.46f, 0.40f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatDepositSurveyCommand(_extDepositInput != null ? _extDepositInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _extStartBtn = CreateButton(depRow, "Start Ext", new Color(0.14f, 0.50f, 0.36f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatExtractStartCommand(
                    _extDepositInput != null ? _extDepositInput.text : string.Empty,
                    _extEndpointInput != null ? _extEndpointInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _extCycleBtn = CreateButton(depRow, "Cycle", new Color(0.20f, 0.40f, 0.52f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatExtractCycleCommand(_extDepositInput != null ? _extDepositInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _extStopBtn = CreateButton(depRow, "Stop", new Color(0.50f, 0.22f, 0.20f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatExtractStopCommand(_extDepositInput != null ? _extDepositInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });

            var clmRow = CreateRow(_extractionDeskPanel.transform, "ExtractionClaimRow", -66f, -36f);
            _extClaimIdInput = CreateMiniInput(clmRow, "claim#", string.Empty);
            _extIssuerInput = CreateMiniInput(clmRow, "Issuer", string.Empty);
            _extPrincipalInput = CreateMiniInput(clmRow, "obj:/org:", string.Empty);
            _extContractInput = CreateMiniInput(clmRow, "Contract #", string.Empty);
            CreateButton(clmRow, "Show Clm", new Color(0.18f, 0.36f, 0.48f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatIndustryClaimShowCommand(_extClaimIdInput != null ? _extClaimIdInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _extClaimTransferBtn = CreateConfirmButton(
                clmRow,
                "ext_claim_transfer",
                "Xfer Claim",
                "CONFIRM XFER",
                new Color(0.16f, 0.48f, 0.36f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatIndustryClaimTransferCommand(
                        _extClaimIdInput != null ? _extClaimIdInput.text : string.Empty,
                        _extPrincipalInput != null ? _extPrincipalInput.text : string.Empty);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter claim#<16hex> and principal" : cmd);
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatIndustryClaimTransferCommand(
                        _extClaimIdInput != null ? _extClaimIdInput.text : string.Empty,
                        _extPrincipalInput != null ? _extPrincipalInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _extClaimPledgeBtn = CreateConfirmButton(
                clmRow,
                "ext_claim_pledge",
                "Pledge",
                "CONFIRM PLDG",
                new Color(0.46f, 0.30f, 0.14f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatIndustryClaimPledgeCommand(
                        _extClaimIdInput != null ? _extClaimIdInput.text : string.Empty,
                        _extContractInput != null ? _extContractInput.text : string.Empty);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter claim#<16hex> and contract #" : cmd);
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatIndustryClaimPledgeCommand(
                        _extClaimIdInput != null ? _extClaimIdInput.text : string.Empty,
                        _extContractInput != null ? _extContractInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _extEnforceModeBtn = CreateButton(clmRow, "Act: contest", new Color(0.32f, 0.26f, 0.44f), () =>
            {
                _selectedClaimEnforceIndex = (_selectedClaimEnforceIndex + 1) % ClaimEnforceActions.Length;
                if (_extEnforceModeBtnLbl != null)
                    _extEnforceModeBtnLbl.text = $"Act: {ClaimEnforceActions[_selectedClaimEnforceIndex]}";
            });
            _extEnforceModeBtnLbl = _extEnforceModeBtn.GetComponentInChildren<Text>();
            _extClaimEnforceBtn = CreateConfirmButton(
                clmRow,
                "ext_claim_enforce",
                "Apply Act",
                "CONFIRM ACT",
                new Color(0.54f, 0.20f, 0.22f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatIndustryClaimEnforceCommand(
                        _extClaimIdInput != null ? _extClaimIdInput.text : string.Empty,
                        ClaimEnforceActions[_selectedClaimEnforceIndex],
                        _extContractInput != null ? _extContractInput.text : string.Empty);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter claim#<16hex>" : cmd);
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatIndustryClaimEnforceCommand(
                        _extClaimIdInput != null ? _extClaimIdInput.text : string.Empty,
                        ClaimEnforceActions[_selectedClaimEnforceIndex],
                        _extContractInput != null ? _extContractInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _extractionDeskPanel.SetActive(false);

            // Wave OI: Ship-Mind Berth Sealing, Wreck Stranded-Lot Salvage & Endpoint Pool/Reservations
            _wreckLedgerPanel = CreatePanel(IndustryTabBody.transform, "WreckAndLedgerPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -204f), new Vector2(0f, -132f), new Color(0.05f, 0.11f, 0.21f, 0.96f));
            var mindRow = CreateRow(_wreckLedgerPanel.transform, "ShipMindBerthRow", -32f, -4f);
            CreateButton(mindRow, "Check Mind", new Color(0.22f, 0.34f, 0.52f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatShipMindStatusCommand()));
            _shipMindLicInput = CreateMiniInput(mindRow, "Lic #", string.Empty);
            _shipMindOrgInput = CreateMiniInput(mindRow, "Org (opt)", string.Empty);
            _shipMindSealBtn = CreateConfirmButton(
                mindRow,
                "ship_mind_seal",
                "Seal Mind",
                "CONFIRM SEAL",
                new Color(0.16f, 0.48f, 0.38f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatShipMindSealCommand(
                        _shipMindLicInput != null ? _shipMindLicInput.text : string.Empty,
                        _shipMindOrgInput != null ? _shipMindOrgInput.text : string.Empty,
                        confirm: false);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter filed mind License #" : cmd);
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatShipMindSealCommand(
                        _shipMindLicInput != null ? _shipMindLicInput.text : string.Empty,
                        _shipMindOrgInput != null ? _shipMindOrgInput.text : string.Empty,
                        confirm: true);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _shipMindUnsealBtn = CreateConfirmButton(
                mindRow,
                "ship_mind_unseal",
                "Unseal Mind",
                "CONFIRM OFF",
                new Color(0.52f, 0.22f, 0.20f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatShipMindUnsealCommand(false)),
                onConfirmed: () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatShipMindUnsealCommand(true)));
            _invLedgerEpInput = CreateMiniInput(mindRow, "Ep #", string.Empty);
            _invShowBtn = CreateButton(mindRow, "Pool Ledger", new Color(0.18f, 0.38f, 0.48f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatInvShowCommand(ResolveEffectiveInvLedgerEndpoint());
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _invResBtn = CreateButton(mindRow, "Reserves", new Color(0.20f, 0.36f, 0.50f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatInvReservationsCommand(ResolveEffectiveInvLedgerEndpoint());
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });

            var wrkRow = CreateRow(_wreckLedgerPanel.transform, "WreckSalvageRow", -66f, -36f);
            CreateButton(wrkRow, "Scan Wrecks", new Color(0.18f, 0.40f, 0.44f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatInvSalvageStatusCommand()));
            _wreckIdInput = CreateMiniInput(wrkRow, "Wreck #", string.Empty);
            _wreckFromEpInput = CreateMiniInput(wrkRow, "From Ep #", string.Empty);
            _wreckLotIdInput = CreateMiniInput(wrkRow, "lot#", string.Empty);
            _wreckToEpInput = CreateMiniInput(wrkRow, "To Ep #", string.Empty);
            _wreckRecoverBtn = CreateConfirmButton(
                wrkRow,
                "wreck_lot_recover",
                "Recover Lot",
                "CONFIRM REC",
                new Color(0.14f, 0.50f, 0.36f),
                onFirstClickPreview: () =>
                {
                    string dest = _wreckToEpInput != null && !string.IsNullOrWhiteSpace(_wreckToEpInput.text)
                        ? _wreckToEpInput.text.Trim()
                        : ResolveEffectiveInvLedgerEndpoint();
                    string cmd = TacSimEconomyParsers.FormatInvSalvageRecoverCommand(
                        _wreckIdInput != null ? _wreckIdInput.text : string.Empty,
                        _wreckFromEpInput != null ? _wreckFromEpInput.text : string.Empty,
                        _wreckLotIdInput != null ? _wreckLotIdInput.text : string.Empty,
                        dest);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter Wreck #, From Ep #, lot#<16hex>, and Dest Ep #" : cmd);
                },
                onConfirmed: () =>
                {
                    string dest = _wreckToEpInput != null && !string.IsNullOrWhiteSpace(_wreckToEpInput.text)
                        ? _wreckToEpInput.text.Trim()
                        : ResolveEffectiveInvLedgerEndpoint();
                    string cmd = TacSimEconomyParsers.FormatInvSalvageRecoverCommand(
                        _wreckIdInput != null ? _wreckIdInput.text : string.Empty,
                        _wreckFromEpInput != null ? _wreckFromEpInput.text : string.Empty,
                        _wreckLotIdInput != null ? _wreckLotIdInput.text : string.Empty,
                        dest);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _wreckLedgerPanel.SetActive(false);

            // Wave OJ: Ship & Rig Autonomy Posture, Mind-Guided Launch, Rig Cab Boarding, Permissions & Captives
            _autonomyCaptivesPanel = CreatePanel(IndustryTabBody.transform, "AutonomyAndCaptivesPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -204f), new Vector2(0f, -132f), new Color(0.05f, 0.13f, 0.22f, 0.96f));
            var postRow = CreateRow(_autonomyCaptivesPanel.transform, "AutonomyPostureRow", -32f, -4f);
            CreateButton(postRow, "Ship Posture", new Color(0.20f, 0.34f, 0.52f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatShipPostureCommand()));
            _autonomyShipReturnBtn = CreateButton(postRow, "RET", new Color(0.16f, 0.42f, 0.36f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatShipPostureCommand("return")));
            _autonomyShipGuardBtn = CreateButton(postRow, "GRD", new Color(0.22f, 0.38f, 0.54f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatShipPostureCommand("guard")));
            _autonomyShipHoldBtn = CreateButton(postRow, "HLD", new Color(0.46f, 0.34f, 0.16f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatShipPostureCommand("hold")));
            var slotCycleBtn = CreateButton(postRow, "Rig 1", new Color(0.26f, 0.30f, 0.44f), () =>
            {
                _autonomyRigSlot = (_autonomyRigSlot % 4) + 1;
                if (_autonomyRigSlotBtnLbl != null) _autonomyRigSlotBtnLbl.text = $"Rig {_autonomyRigSlot}";
            });
            _autonomyRigSlotBtnLbl = slotCycleBtn.GetComponentInChildren<Text>();
            _autonomyRigGuardBtn = CreateButton(postRow, "Rig GRD", new Color(0.20f, 0.40f, 0.50f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatTvPostureCommand(_autonomyRigSlot, "guard");
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _autonomyPermsReadBtn = CreateButton(postRow, "Perms", new Color(0.24f, 0.36f, 0.48f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatTvPermissionsCommand(_autonomyRigSlot, commit: false);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _autonomyCaptivesBtn = CreateButton(postRow, "Captives", new Color(0.38f, 0.24f, 0.38f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatShipCaptivesCommand()));

            var cabRow = CreateRow(_autonomyCaptivesPanel.transform, "RigCabAndMindRow", -66f, -36f);
            _autonomyBayInBtn = CreateButton(cabRow, "Bay In", new Color(0.18f, 0.38f, 0.44f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatTvBayAccessCommand(true)));
            CreateButton(cabRow, "Bay Out", new Color(0.22f, 0.34f, 0.42f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatTvBayAccessCommand(false)));
            _autonomyBoardRigBtn = CreateButton(cabRow, "Board", new Color(0.16f, 0.44f, 0.40f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatTvBoardCommand(_autonomyRigSlot);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _autonomyLeaveRigBtn = CreateButton(cabRow, "Leave", new Color(0.42f, 0.28f, 0.18f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatTvLeaveCommand(_autonomyRigSlot);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _autonomyLaunchMindInput = CreateMiniInput(cabRow, "Mind", string.Empty);
            _autonomyLaunchOrgInput = CreateMiniInput(cabRow, "Org", string.Empty);
            _autonomyLaunchMindBtn = CreateConfirmButton(
                cabRow,
                "tv_launch_mind",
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
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatTvLaunchMindCommand(
                        _autonomyRigSlot,
                        _autonomyLaunchMindInput != null ? _autonomyLaunchMindInput.text : string.Empty,
                        _autonomyLaunchOrgInput != null ? _autonomyLaunchOrgInput.text : string.Empty,
                        commit: true);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _autonomyCaptivesPanel.SetActive(false);

            // Wave OK: Corridor Hazard Atlas, Direct Physical Asset Vendor Custody Sale & World Clock / Pack Inspector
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

            var custRow = CreateRow(_corridorAtlasPanel.transform, "VendorCustodyAndPackRow", -66f, -36f);
            _custodySellObjInput = CreateMiniInput(custRow, "Asset #", string.Empty);
            _custodySellVendorInput = CreateMiniInput(custRow, "Vendor", string.Empty);
            _vendorCustodySellBtn = CreateConfirmButton(
                custRow,
                "vendor_custody_sell",
                "Sell Custody",
                "CONFIRM SELL",
                new Color(0.50f, 0.24f, 0.18f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatVendorCustodySellCommand(
                        _custodySellObjInput != null ? _custodySellObjInput.text : string.Empty,
                        _custodySellVendorInput != null ? _custodySellVendorInput.text : string.Empty);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter Asset #id/name and Vendor" : cmd);
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatVendorCustodySellCommand(
                        _custodySellObjInput != null ? _custodySellObjInput.text : string.Empty,
                        _custodySellVendorInput != null ? _custodySellVendorInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _rulesPackRefInput = CreateMiniInput(custRow, "Pack@v", string.Empty);
            _rulesPackShowBtn = CreateButton(custRow, "Show Pack", new Color(0.22f, 0.38f, 0.48f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatRulesPackShowCommand(_rulesPackRefInput != null ? _rulesPackRefInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _corridorAtlasPanel.SetActive(false);

            // Wave OL: Mind License Marketplace, Renewals, Peer Resale, Charter Trading & Counter Publishing
            _mindMarketPanel = CreatePanel(IndustryTabBody.transform, "MindMarketExchangePanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -204f), new Vector2(0f, -132f), new Color(0.08f, 0.10f, 0.24f, 0.96f));
            var mmTopRow = CreateRow(_mindMarketPanel.transform, "MindMarketTopRow", -32f, -4f);
            _mindMarketOrgInput = CreateMiniInput(mmTopRow, "Org (opt)", string.Empty);
            _mindListBtn = CreateButton(mmTopRow, "Counter", new Color(0.22f, 0.34f, 0.52f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatMindsListCommand()));
            _mindHoldingsBtn = CreateButton(mmTopRow, "Licenses", new Color(0.18f, 0.40f, 0.46f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatMindsHoldingsCommand(_mindMarketOrgInput != null ? _mindMarketOrgInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            var tradeKindBtn = CreateButton(mmTopRow, "Resale", new Color(0.28f, 0.28f, 0.44f), () =>
            {
                _mindTradeKindIndex = (_mindTradeKindIndex + 1) % 2;
                if (_mindTradeKindBtnLbl != null) _mindTradeKindBtnLbl.text = _mindTradeKindIndex == 1 ? "Charter" : "Resale";
            });
            _mindTradeKindBtnLbl = tradeKindBtn.GetComponentInChildren<Text>();
            _mindTradeSubjectInput = CreateMiniInput(mmTopRow, "Lic/Fld #", string.Empty);
            _mindTradePlayerInput = CreateMiniInput(mmTopRow, "Player", string.Empty);
            _mindTradePriceInput = CreateMiniInput(mmTopRow, "Price cr", string.Empty);
            _mindTradeOfferBtn = CreateConfirmButton(
                mmTopRow,
                "mind_trade_offer",
                "Offer",
                "CONFIRM",
                new Color(0.16f, 0.48f, 0.36f),
                onFirstClickPreview: () =>
                {
                    string cmd = _mindTradeKindIndex == 1
                        ? TacSimEconomyParsers.FormatMindsCharterOfferCommand(
                            _mindTradeSubjectInput != null ? _mindTradeSubjectInput.text : string.Empty,
                            _mindTradePlayerInput != null ? _mindTradePlayerInput.text : string.Empty,
                            _mindTradePriceInput != null ? _mindTradePriceInput.text : string.Empty)
                        : TacSimEconomyParsers.FormatMindsResellOfferCommand(
                            _mindTradeSubjectInput != null ? _mindTradeSubjectInput.text : string.Empty,
                            _mindTradePlayerInput != null ? _mindTradePlayerInput.text : string.Empty,
                            _mindTradePriceInput != null ? _mindTradePriceInput.text : string.Empty);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter ID, Player, and Price (cr)" : cmd);
                },
                onConfirmed: () =>
                {
                    string cmd = _mindTradeKindIndex == 1
                        ? TacSimEconomyParsers.FormatMindsCharterOfferCommand(
                            _mindTradeSubjectInput != null ? _mindTradeSubjectInput.text : string.Empty,
                            _mindTradePlayerInput != null ? _mindTradePlayerInput.text : string.Empty,
                            _mindTradePriceInput != null ? _mindTradePriceInput.text : string.Empty)
                        : TacSimEconomyParsers.FormatMindsResellOfferCommand(
                            _mindTradeSubjectInput != null ? _mindTradeSubjectInput.text : string.Empty,
                            _mindTradePlayerInput != null ? _mindTradePlayerInput.text : string.Empty,
                            _mindTradePriceInput != null ? _mindTradePriceInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _mindTradeCheckBtn = CreateButton(mmTopRow, "Check", new Color(0.24f, 0.36f, 0.48f), () =>
            {
                string id = _mindTradeSubjectInput != null ? _mindTradeSubjectInput.text : string.Empty;
                string cmd = _mindTradeKindIndex == 1
                    ? TacSimEconomyParsers.FormatMindsCharterAcceptCommand(id)
                    : TacSimEconomyParsers.FormatMindsResellAcceptCommand(id);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });

            var mmPubRow = CreateRow(_mindMarketPanel.transform, "MindPublishAndForkRow", -66f, -36f);
            _mindPubFiledInput = CreateMiniInput(mmPubRow, "Filed/Lic", string.Empty);
            var pubFormBtn = CreateButton(mmPubRow, "sealed", new Color(0.28f, 0.28f, 0.46f), () =>
            {
                _mindPubFormIndex = (_mindPubFormIndex + 1) % MindPublishForms.Length;
                if (_mindPubFormBtnLbl != null) _mindPubFormBtnLbl.text = MindPublishForms[_mindPubFormIndex];
            });
            _mindPubFormBtnLbl = pubFormBtn.GetComponentInChildren<Text>();
            _mindPubRoyaltyInput = CreateMiniInput(mmPubRow, "Roy 0-300", "0");
            _mindPublishBtn = CreateConfirmButton(
                mmPubRow,
                "mind_publish_counter",
                "Publish",
                "CONFIRM PUB",
                new Color(0.18f, 0.46f, 0.38f),
                onFirstClickPreview: () =>
                {
                    int.TryParse(_mindPubRoyaltyInput != null ? _mindPubRoyaltyInput.text : "0", NumberStyles.Integer, CultureInfo.InvariantCulture, out int roy);
                    string form = MindPublishForms[_mindPubFormIndex];
                    string cmd = TacSimEconomyParsers.FormatMindPublishCommand(
                        _mindPubFiledInput != null ? _mindPubFiledInput.text : string.Empty,
                        form,
                        form == "sealed" ? 0 : roy,
                        transferable: true);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter Filed # and valid form/royalty" : cmd);
                },
                onConfirmed: () =>
                {
                    int.TryParse(_mindPubRoyaltyInput != null ? _mindPubRoyaltyInput.text : "0", NumberStyles.Integer, CultureInfo.InvariantCulture, out int roy);
                    string form = MindPublishForms[_mindPubFormIndex];
                    string cmd = TacSimEconomyParsers.FormatMindPublishCommand(
                        _mindPubFiledInput != null ? _mindPubFiledInput.text : string.Empty,
                        form,
                        form == "sealed" ? 0 : roy,
                        transferable: true);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _mindForkDraftInput = CreateMiniInput(mmPubRow, "Fork Name", string.Empty);
            _mindForkBtn = CreateButton(mmPubRow, "Fork Open", new Color(0.22f, 0.38f, 0.50f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatMindForkCommand(
                    _mindPubFiledInput != null ? _mindPubFiledInput.text : string.Empty,
                    _mindForkDraftInput != null ? _mindForkDraftInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _mindMarketPanel.SetActive(false);

            // Wave OM: Sortie Planning, Consent Fences, Workpoints, Operations & Station Control
            _sortiePlanningPanel = CreatePanel(IndustryTabBody.transform, "SortiePlanningAndStationPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -204f), new Vector2(0f, -132f), new Color(0.05f, 0.13f, 0.22f, 0.96f));
            var spRow1 = CreateRow(_sortiePlanningPanel.transform, "SortiePlanRow", -32f, -4f);
            _sortiePlansBtn = CreateButton(spRow1, "Plans", new Color(0.20f, 0.34f, 0.52f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatSortiePlansCommand()));
            _sortieInvitesBtn = CreateButton(spRow1, "Invites", new Color(0.22f, 0.36f, 0.48f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatSortieInvitationsCommand()));
            CreateButton(spRow1, "Billets", new Color(0.18f, 0.40f, 0.46f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatStationsListCommand()));
            CreateButton(spRow1, "Driving", new Color(0.24f, 0.34f, 0.48f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatStationShowCommand()));
            _sortieDraftRevInput = CreateMiniInput(spRow1, "Dft:Rev", string.Empty);
            _sortieWpXInput = CreateMiniInput(spRow1, "X", string.Empty);
            _sortieWpYInput = CreateMiniInput(spRow1, "Y", string.Empty);
            _sortieWorkpointBtn = CreateButton(spRow1, "Set WP", new Color(0.18f, 0.42f, 0.40f), () =>
            {
                if (!int.TryParse(_sortieWpXInput != null ? _sortieWpXInput.text : string.Empty, NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ||
                    !int.TryParse(_sortieWpYInput != null ? _sortieWpYInput.text : string.Empty, NumberStyles.Integer, CultureInfo.InvariantCulture, out int y))
                    return;
                string cmd = TacSimEconomyParsers.FormatSortieWorkpointCommand(ResolveEffectiveSortieDraftRev(), x, y, clear: false);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            var dutyBtn = CreateButton(spRow1, "mining", new Color(0.28f, 0.28f, 0.44f), () =>
            {
                _sortieDutyIndex = (_sortieDutyIndex + 1) % SortieDuties.Length;
                if (_sortieDutyBtnLbl != null) _sortieDutyBtnLbl.text = SortieDuties[_sortieDutyIndex];
            });
            _sortieDutyBtnLbl = dutyBtn.GetComponentInChildren<Text>();
            _sortieActivateBtn = CreateConfirmButton(
                spRow1,
                "sortie_activate",
                "Activate",
                "CONFIRM ACT",
                new Color(0.16f, 0.48f, 0.36f),
                onFirstClickPreview: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatSortieActivateCommand(ResolveEffectiveSortieDraftRev(), SortieDuties[_sortieDutyIndex]);
                    NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter Draft:Rev (e.g. 1:2)" : cmd);
                },
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatSortieActivateCommand(ResolveEffectiveSortieDraftRev(), SortieDuties[_sortieDutyIndex]);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });

            var spRow2 = CreateRow(_sortiePlanningPanel.transform, "SortieOpRow", -66f, -36f);
            _sortiePresetNameInput = CreateMiniInput(spRow2, "Preset", string.Empty);
            CreateButton(spRow2, "Save Pst", new Color(0.22f, 0.36f, 0.48f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatSortieSavePresetCommand(ResolveEffectiveSortieDraftRev(), _sortiePresetNameInput != null ? _sortiePresetNameInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _sortieOpRefInput = CreateMiniInput(spRow2, "Op d:r", string.Empty);
            var opSlotBtn = CreateButton(spRow2, "S1", new Color(0.26f, 0.30f, 0.46f), () =>
            {
                _sortieOpSlot = (_sortieOpSlot % 6) + 1;
                if (_sortieOpSlotBtnLbl != null) _sortieOpSlotBtnLbl.text = $"S{_sortieOpSlot}";
            });
            _sortieOpSlotBtnLbl = opSlotBtn.GetComponentInChildren<Text>();
            _sortieOpLaunchAllBtn = CreateConfirmButton(
                spRow2,
                "sortie_launch_all",
                "Launch All",
                "CONFIRM GO",
                new Color(0.16f, 0.48f, 0.36f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatSortieSlotActionCommand(ResolveEffectiveSortieOpRef(), "launch", 0, all: true)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatSortieSlotActionCommand(ResolveEffectiveSortieOpRef(), "launch", 0, all: true);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _sortieOpRecoverBtn = CreateConfirmButton(
                spRow2,
                "sortie_recover_slot",
                "Recover",
                "CONFIRM REC",
                new Color(0.18f, 0.42f, 0.48f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatSortieSlotActionCommand(ResolveEffectiveSortieOpRef(), "recover", _sortieOpSlot)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatSortieSlotActionCommand(ResolveEffectiveSortieOpRef(), "recover", _sortieOpSlot);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _sortieOpEndBtn = CreateConfirmButton(
                spRow2,
                "sortie_end_op",
                "End Op",
                "CONFIRM END",
                new Color(0.52f, 0.20f, 0.22f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatSortieOperationCommand(ResolveEffectiveSortieOpRef(), "end")),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatSortieOperationCommand(ResolveEffectiveSortieOpRef(), "end");
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _sortiePlanningPanel.SetActive(false);

            // Wave ON: Carrier Journeys & Mind Workshop / Registry Filing / Proving / Doctrine Desk
            _journeyMindPanel = CreatePanel(IndustryTabBody.transform, "JourneyAndMindWorkshopPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -236f), new Vector2(0f, -132f), new Color(0.06f, 0.12f, 0.22f, 0.96f));
            var jmRow1 = CreateRow(_journeyMindPanel.transform, "JourneyControlRow", -32f, -4f);
            _journeyListBtn = CreateButton(jmRow1, "Journeys", new Color(0.18f, 0.36f, 0.48f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatJourneyListCommand()));
            _journeyCarrierInput = CreateMiniInput(jmRow1, "Carrier #", string.Empty);
            _journeyRouteInput = CreateMiniInput(jmRow1, "Route id", "ceres_stickney");
            _journeyLegsInput = CreateMiniInput(jmRow1, "Legs spec", string.Empty);
            CreateButton(jmRow1, "Show", new Color(0.16f, 0.38f, 0.46f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatJourneyShowCommand(ResolveEffectiveJourneyCarrier());
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _journeyPlanBtn = CreateButton(jmRow1, "Dry-Run", new Color(0.20f, 0.40f, 0.50f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatJourneyPlanCommand(
                    ResolveEffectiveJourneyCarrier(),
                    _journeyRouteInput != null ? _journeyRouteInput.text : string.Empty,
                    _journeyLegsInput != null ? _journeyLegsInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _journeyDepartBtn = CreateConfirmButton(
                jmRow1,
                "journey_depart",
                "Depart",
                "CONFIRM GO",
                new Color(0.52f, 0.22f, 0.20f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatJourneyDepartCommand(
                    ResolveEffectiveJourneyCarrier(),
                    _journeyRouteInput != null ? _journeyRouteInput.text : string.Empty,
                    _journeyLegsInput != null ? _journeyLegsInput.text : string.Empty)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatJourneyDepartCommand(
                        ResolveEffectiveJourneyCarrier(),
                        _journeyRouteInput != null ? _journeyRouteInput.text : string.Empty,
                        _journeyLegsInput != null ? _journeyLegsInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });

            var jmRow2 = CreateRow(_journeyMindPanel.transform, "MindWorkshopRow", -66f, -36f);
            _mindWorkshopListBtn = CreateButton(jmRow2, "Library", new Color(0.22f, 0.32f, 0.52f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatMindListCommand()));
            _mindDraftInput = CreateMiniInput(jmRow2, "Draft", string.Empty);
            _mindSourceInput = CreateMiniInput(jmRow2, "From", "Standard");
            _mindRevInput = CreateMiniInput(jmRow2, "Rev", "1");
            _mindCharterInput = CreateMiniInput(jmRow2, "Charter", string.Empty);
            _mindFiledInput = CreateMiniInput(jmRow2, "Filed #", string.Empty);
            _mindNewBtn = CreateButton(jmRow2, "New", new Color(0.16f, 0.44f, 0.36f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatMindNewCommand(
                    _mindDraftInput != null ? _mindDraftInput.text : string.Empty,
                    _mindSourceInput != null ? _mindSourceInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _mindCheckBtn = CreateButton(jmRow2, "Check", new Color(0.18f, 0.38f, 0.48f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatMindCheckCommand(ResolveEffectiveMindDraft());
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _mindSaveBtn = CreateButton(jmRow2, "Save", new Color(0.16f, 0.46f, 0.38f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatMindSaveCommand(ResolveEffectiveMindDraft(), "checkpoint");
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _mindRateBtn = CreateButton(jmRow2, "Rate", new Color(0.26f, 0.34f, 0.52f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatMindRateCommand(ResolveEffectiveMindDraft(), ResolveEffectiveMindRev());
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _mindFileBtn = CreateConfirmButton(
                jmRow2,
                "mind_file_rev",
                "File",
                "CONFIRM FILE",
                new Color(0.18f, 0.46f, 0.34f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatMindFileCommand(
                    ResolveEffectiveMindDraft(),
                    ResolveEffectiveMindRev(),
                    _mindCharterInput != null ? _mindCharterInput.text : string.Empty)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatMindFileCommand(
                        ResolveEffectiveMindDraft(),
                        ResolveEffectiveMindRev(),
                        _mindCharterInput != null ? _mindCharterInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _mindUpdateBtn = CreateConfirmButton(
                jmRow2,
                "mind_update_filed",
                "Update",
                "CONFIRM UPD",
                new Color(0.24f, 0.40f, 0.50f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatMindUpdateCommand(
                    _mindFiledInput != null ? _mindFiledInput.text : string.Empty,
                    ResolveEffectiveMindDraft(),
                    ResolveEffectiveMindRev())),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatMindUpdateCommand(
                        _mindFiledInput != null ? _mindFiledInput.text : string.Empty,
                        ResolveEffectiveMindDraft(),
                        ResolveEffectiveMindRev());
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _mindWithdrawBtn = CreateConfirmButton(
                jmRow2,
                "mind_withdraw_filed",
                "Withdraw",
                "CONFIRM WD",
                new Color(0.52f, 0.20f, 0.22f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatMindWithdrawCommand(
                    _mindFiledInput != null ? _mindFiledInput.text : string.Empty)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatMindWithdrawCommand(_mindFiledInput != null ? _mindFiledInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });

            var jmRow3 = CreateRow(_journeyMindPanel.transform, "MindProveDoctrineRow", -100f, -70f);
            _mindOpponentInput = CreateMiniInput(jmRow3, "Opponent", "Standard/Line");
            var scenBtn = CreateButton(jmRow3, "MUSTER 1v1", new Color(0.22f, 0.34f, 0.48f), () =>
            {
                _mindProveScenarioIndex = (_mindProveScenarioIndex + 1) % TacSimEconomyParsers.MindProvingScenarios.Length;
                if (_mindProveScenarioBtnLbl != null)
                    _mindProveScenarioBtnLbl.text = $"{TacSimEconomyParsers.MindProvingScenarios[_mindProveScenarioIndex]} {_mindProveTeamSize}v{_mindProveTeamSize}";
            });
            _mindProveScenarioBtnLbl = scenBtn.GetComponentInChildren<Text>();
            _mindProveBtn = CreateConfirmButton(
                jmRow3,
                "mind_prove_run",
                "Prove",
                "CONFIRM RUN",
                new Color(0.16f, 0.46f, 0.40f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatMindProveCommand(
                    ResolveEffectiveMindDraft(),
                    _mindOpponentInput != null ? _mindOpponentInput.text : "Standard/Line",
                    _mindProveGames,
                    TacSimEconomyParsers.MindProvingScenarios[_mindProveScenarioIndex],
                    _mindProveTeamSize)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatMindProveCommand(
                        ResolveEffectiveMindDraft(),
                        _mindOpponentInput != null ? _mindOpponentInput.text : "Standard/Line",
                        _mindProveGames,
                        TacSimEconomyParsers.MindProvingScenarios[_mindProveScenarioIndex],
                        _mindProveTeamSize);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _mindClaimHullsInput = CreateMiniInput(jmRow3, "Hulls #77", string.Empty);
            _mindClaimTextInput = CreateMiniInput(jmRow3, "Claim text", string.Empty);
            _mindClaimBtn = CreateConfirmButton(
                jmRow3,
                "mind_quirk_claim",
                "Claim",
                "CONFIRM CLM",
                new Color(0.36f, 0.28f, 0.48f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatMindClaimCommand(
                    _mindClaimHullsInput != null ? _mindClaimHullsInput.text : string.Empty,
                    _mindClaimTextInput != null ? _mindClaimTextInput.text : string.Empty)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatMindClaimCommand(
                        _mindClaimHullsInput != null ? _mindClaimHullsInput.text : string.Empty,
                        _mindClaimTextInput != null ? _mindClaimTextInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            var docCycBtn = CreateButton(jmRow3, "Doc: Line", new Color(0.24f, 0.30f, 0.46f), () =>
            {
                _mindDoctrineIndex = (_mindDoctrineIndex + 1) % TacSimEconomyParsers.MindDoctrinePresets.Length;
                if (_mindDoctrineBtnLbl != null)
                    _mindDoctrineBtnLbl.text = $"Doc: {TacSimEconomyParsers.MindDoctrinePresets[_mindDoctrineIndex]}";
            });
            _mindDoctrineBtnLbl = docCycBtn.GetComponentInChildren<Text>();
            _mindDoctrineReadBtn = CreateButton(jmRow3, "Read Doc", new Color(0.20f, 0.36f, 0.50f), () =>
            {
                _emitCommand?.Invoke(TacSimEconomyParsers.FormatMindDoctrineCommand(TacSimEconomyParsers.MindDoctrinePresets[_mindDoctrineIndex]));
            });
            _journeyMindPanel.SetActive(false);

            // Wave OO: Loss Recovery Loaners (@recovery/*) & Sensor Contacts / Traffic (+contacts, +order/report, @prop/envelopes)
            _recoveryContactsPanel = CreatePanel(IndustryTabBody.transform, "RecoveryAndContactsPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -204f), new Vector2(0f, -132f), new Color(0.05f, 0.14f, 0.22f, 0.96f));
            var rcRow1 = CreateRow(_recoveryContactsPanel.transform, "RecoveryLoanerRow", -32f, -4f);
            _recoveryStatusBtn = CreateButton(rcRow1, "Status", new Color(0.18f, 0.36f, 0.48f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatRecoveryStatusCommand()));
            _recoveryTierInput = CreateMiniInput(rcRow1, "Tier (opt)", string.Empty);
            _recoveryApplyBtn = CreateConfirmButton(
                rcRow1,
                "recovery_apply",
                "Apply Loaner",
                "CONFIRM APP",
                new Color(0.16f, 0.46f, 0.36f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatRecoveryApplyCommand(ResolveEffectiveRecoveryTier())),
                onConfirmed: () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatRecoveryApplyCommand(ResolveEffectiveRecoveryTier())));
            _recoveryReturnBtn = CreateConfirmButton(
                rcRow1,
                "recovery_return",
                "Return Loaner",
                "CONFIRM RET",
                new Color(0.52f, 0.22f, 0.20f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatRecoveryReturnCommand()),
                onConfirmed: () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatRecoveryReturnCommand()));

            var rcRow2 = CreateRow(_recoveryContactsPanel.transform, "SensorContactsRow", -66f, -36f);
            _contactsScanBtn = CreateButton(rcRow2, "Contacts", new Color(0.16f, 0.40f, 0.48f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatContactsListCommand()));
            _contactIdInput = CreateMiniInput(rcRow2, "Hex Id", string.Empty);
            _contactReportRecipientInput = CreateMiniInput(rcRow2, "Recipient", string.Empty);
            _contactInspectBtn = CreateButton(rcRow2, "Inspect", new Color(0.20f, 0.38f, 0.50f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatContactInspectCommand(ResolveEffectiveSensorContactId());
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _contactReportBtn = CreateConfirmButton(
                rcRow2,
                "contact_report",
                "Share Report",
                "CONFIRM SEND",
                new Color(0.16f, 0.46f, 0.38f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatOrderReportCommand(
                    _contactReportRecipientInput != null ? _contactReportRecipientInput.text : string.Empty,
                    ResolveEffectiveSensorContactId())),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatOrderReportCommand(
                        _contactReportRecipientInput != null ? _contactReportRecipientInput.text : string.Empty,
                        ResolveEffectiveSensorContactId());
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _propEnvelopeSubjectInput = CreateMiniInput(rcRow2, "Subj", "me");
            _propEnvelopesBtn = CreateButton(rcRow2, "Envelopes", new Color(0.24f, 0.34f, 0.50f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatPropEnvelopesCommand(_propEnvelopeSubjectInput != null ? _propEnvelopeSubjectInput.text : "me");
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _recoveryContactsPanel.SetActive(false);

            // Wave OP: Fleet Order of Battle (@formation/*, @force/*) & Declared Operations (@op/*)
            _campaignForcesOpsPanel = CreatePanel(IndustryTabBody.transform, "CampaignForcesAndOpsPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -236f), new Vector2(0f, -132f), new Color(0.06f, 0.12f, 0.24f, 0.96f));
            var foRow1 = CreateRow(_campaignForcesOpsPanel.transform, "FormationControlRow", -32f, -4f);
            _formationListBtn = CreateButton(foRow1, "Formations", new Color(0.18f, 0.36f, 0.48f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatFormationListCommand()));
            _forceKindInput = CreateMiniInput(foRow1, "Kind", "lance");
            _forceScopeInput = CreateMiniInput(foRow1, "Scope #", "1");
            _forceCreateBtn = CreateConfirmButton(
                foRow1,
                "force_create",
                "Create",
                "CONFIRM NEW",
                new Color(0.16f, 0.46f, 0.36f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatForceCreateCommand(_forceKindInput != null ? _forceKindInput.text : string.Empty, _forceScopeInput != null ? _forceScopeInput.text : string.Empty)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatForceCreateCommand(_forceKindInput != null ? _forceKindInput.text : string.Empty, _forceScopeInput != null ? _forceScopeInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _forceIdInput = CreateMiniInput(foRow1, "fm1", string.Empty);
            _forceParentInput = CreateMiniInput(foRow1, "Parent fm", string.Empty);
            _forceUnitInput = CreateMiniInput(foRow1, "Unit #", string.Empty);
            _forceAttachBtn = CreateConfirmButton(
                foRow1,
                "force_attach",
                "Attach",
                "CONFIRM ATT",
                new Color(0.20f, 0.40f, 0.50f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatForceAttachCommand(ResolveEffectiveFormationId(), _forceParentInput != null ? _forceParentInput.text : string.Empty)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatForceAttachCommand(ResolveEffectiveFormationId(), _forceParentInput != null ? _forceParentInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _forceDetachBtn = CreateConfirmButton(
                foRow1,
                "force_detach",
                "Detach",
                "CONFIRM DET",
                new Color(0.46f, 0.28f, 0.16f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatForceDetachCommand(ResolveEffectiveFormationId())),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatForceDetachCommand(ResolveEffectiveFormationId());
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _forceAssignBtn = CreateButton(foRow1, "Assign", new Color(0.16f, 0.44f, 0.38f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatForceAssignCommand(ResolveEffectiveFormationId(), _forceUnitInput != null ? _forceUnitInput.text : string.Empty, false);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _forceReleaseBtn = CreateConfirmButton(
                foRow1,
                "force_release",
                "Release",
                "CONFIRM REL",
                new Color(0.52f, 0.20f, 0.22f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatForceAssignCommand(ResolveEffectiveFormationId(), _forceUnitInput != null ? _forceUnitInput.text : string.Empty, true)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatForceAssignCommand(ResolveEffectiveFormationId(), _forceUnitInput != null ? _forceUnitInput.text : string.Empty, true);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });

            var foRow2 = CreateRow(_campaignForcesOpsPanel.transform, "OpDeclareRow", -66f, -36f);
            _opListBtn = CreateButton(foRow2, "Ops", new Color(0.20f, 0.34f, 0.50f), () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatOpListCommand()));
            _opObjectiveInput = CreateMiniInput(foRow2, "Objective", string.Empty);
            _opDeclareBtn = CreateConfirmButton(
                foRow2,
                "op_declare",
                "Declare",
                "CONFIRM OP",
                new Color(0.16f, 0.46f, 0.36f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatOpDeclareCommand(_opObjectiveInput != null ? _opObjectiveInput.text : string.Empty)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatOpDeclareCommand(_opObjectiveInput != null ? _opObjectiveInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _opIdInput = CreateMiniInput(foRow2, "op1", string.Empty);
            _opActivateBtn = CreateConfirmButton(
                foRow2,
                "op_activate",
                "Activate",
                "CONFIRM ACT",
                new Color(0.18f, 0.46f, 0.34f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatOpActivateCommand(ResolveEffectiveOpId())),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatOpActivateCommand(ResolveEffectiveOpId());
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _opConcedeBtn = CreateConfirmButton(
                foRow2,
                "op_concede",
                "Concede",
                "CONFIRM FAIL",
                new Color(0.54f, 0.20f, 0.22f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatOpConcedeFailureCommand(ResolveEffectiveOpId())),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatOpConcedeFailureCommand(ResolveEffectiveOpId());
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });

            var foRow3 = CreateRow(_campaignForcesOpsPanel.transform, "OpTermsRosterRow", -100f, -70f);
            var termBtn = CreateButton(foRow3, "visibility", new Color(0.24f, 0.32f, 0.48f), () =>
            {
                _opTermFieldIndex = (_opTermFieldIndex + 1) % TacSimEconomyParsers.OperationTermFields.Length;
                if (_opTermFieldBtnLbl != null) _opTermFieldBtnLbl.text = TacSimEconomyParsers.OperationTermFields[_opTermFieldIndex];
            });
            _opTermFieldBtnLbl = termBtn.GetComponentInChildren<Text>();
            _opTermValueInput = CreateMiniInput(foRow3, "Value", "public");
            _opSetTermBtn = CreateButton(foRow3, "Set Term", new Color(0.18f, 0.40f, 0.48f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatOpTermsCommand(ResolveEffectiveOpId(), TacSimEconomyParsers.OperationTermFields[_opTermFieldIndex], _opTermValueInput != null ? _opTermValueInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _opJoinTargetInput = CreateMiniInput(foRow3, "#unit/fm", string.Empty);
            _opJoinBtn = CreateButton(foRow3, "Join", new Color(0.16f, 0.46f, 0.38f), () =>
            {
                string cmd = TacSimEconomyParsers.FormatOpJoinCommand(ResolveEffectiveOpId(), _opJoinTargetInput != null ? _opJoinTargetInput.text : string.Empty);
                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
            });
            _opWithdrawUnitInput = CreateMiniInput(foRow3, "Wd #unit", string.Empty);
            _opWithdrawBtn = CreateConfirmButton(
                foRow3,
                "op_withdraw",
                "Withdraw",
                "CONFIRM WD",
                new Color(0.52f, 0.22f, 0.20f),
                onFirstClickPreview: () => NotifyIndustryConfirm(TacSimEconomyParsers.FormatOpWithdrawCommand(ResolveEffectiveOpId(), _opWithdrawUnitInput != null ? _opWithdrawUnitInput.text : string.Empty)),
                onConfirmed: () =>
                {
                    string cmd = TacSimEconomyParsers.FormatOpWithdrawCommand(ResolveEffectiveOpId(), _opWithdrawUnitInput != null ? _opWithdrawUnitInput.text : string.Empty);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
            _campaignForcesOpsPanel.SetActive(false);

            _industryOrderCardsPanel = BuildCardSection(IndustryTabBody.transform, "IndustryOrderCardsPanel", -286f, -134f, out _industryOrderCardsRoot);
            _industrySlotsLabel = CreateText(_industryOrderCardsPanel.transform, string.Empty, 11, FontStyle.Bold, TextAnchor.UpperRight, new Color(0.55f, 0.88f, 1f));
            SetRect(_industrySlotsLabel.rectTransform, new Vector2(0.45f, 1f), new Vector2(1f, 1f), new Vector2(0f, -20f), new Vector2(-10f, -2f));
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
            var btn = CreateButton(parent, label, new Color(0.14f, 0.28f, 0.40f), () =>
            {
                _selectedIndustryCategory = cat;
                _armedCatalogFundId = string.Empty;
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
                return Math.Max(1, Math.Min(99, q));
            }
            return 1;
        }

        private string ResolveIndustryOrg()
        {
            return _industryOrgInput != null ? (_industryOrgInput.text ?? string.Empty).Trim() : string.Empty;
        }

        public void RebuildIndustryCatalogCards(TacSimTradeAndShipState tradeOverride = null)
        {
            if (_industryCatalogRoot == null || _industryCatalogPanel == null) return;
            ClearCardsContainer(_industryCatalogRoot, _industryCatalogPanel);
            _firstCatalogQuoteBtn = null;
            _firstCatalogOrderBtn = null;
            _firstCatalogFundOrgBtn = null;
            _coopDrydockProspectorBtn = null;
            _coopDrydockStandardBtn = null;
            VisibleIndustryCatalogCountSnapshot = 0;
            IndustryCatalogSummarySnapshot = string.Empty;
            CoopDrydockSummarySnapshot = string.Empty;

            foreach (var kv in _industryCatButtonImgs)
            {
                if (kv.Value != null)
                {
                    kv.Value.color = kv.Key == _selectedIndustryCategory
                        ? new Color(0.14f, 0.50f, 0.66f)
                        : new Color(0.14f, 0.28f, 0.40f);
                }
            }

            var trade = tradeOverride ?? (_resolveTradeState != null ? _resolveTradeState() : null);
            int batchQty = ResolveIndustryBatchQty();
            string orgName = ResolveIndustryOrg();
            bool atStickney = trade != null && string.Equals((trade.ActiveVenue ?? string.Empty).Trim(), "stickney", StringComparison.OrdinalIgnoreCase);
            var summaryLines = new List<string>();

            _industryCatalogPanel.SetActive(true);
            if (_selectedIndustryCategory == TacSimEconomyParsers.IndustryCatalogCategory.Drydock)
            {
                var readiness = TacSimEconomyParsers.EvaluateCoopDrydockReadiness(trade, LatestBayReport);
                VisibleIndustryCatalogCountSnapshot = readiness.Checks.Count;
                var headRow = CreateCardRow(_industryCatalogRoot, "CoopDrydockHead", new Color(0.10f, 0.22f, 0.34f, 0.96f), 46f);
                string curLbl = readiness.CurrentVariant == "prospector"
                    ? "Current: Dray-P Prospector (86t + 2-rig bay)"
                    : (readiness.CurrentVariant == "standard"
                        ? "Current: Standard Dray (100t bulk hold)"
                        : "Co-op Dray <-> Dray-P Re-Dress");
                var hl = CreateText(headRow.transform, $"[CO-OP DRYDOCK] {curLbl}\nIn-place refit at programme Co-op desk (magazines preserved).", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(hl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-286f, -2f));

                Text pTxt = null;
                _coopDrydockProspectorBtn = CreateButton(headRow.transform, "REFIT DRAY-P",
                    readiness.CanRefitProspector ? new Color(0.14f, 0.50f, 0.36f) : new Color(0.24f, 0.26f, 0.30f),
                    () =>
                    {
                        if (!readiness.CanRefitProspector) return;
                        if (_armedCoopDrydockVariant != "prospector")
                        {
                            _armedCoopDrydockVariant = "prospector";
                            if (pTxt != null) pTxt.text = "CONFIRM P?";
                            NotifyIndustryConfirm("+coop/refit prospector");
                            return;
                        }
                        _armedCoopDrydockVariant = string.Empty;
                        if (pTxt != null) pTxt.text = "REFIT DRAY-P";
                        _emitCommand?.Invoke(TacSimEconomyParsers.BuildCoopRefitCommand(toProspector: true));
                    });
                _coopDrydockProspectorBtn.interactable = readiness.CanRefitProspector;
                pTxt = _coopDrydockProspectorBtn.GetComponentInChildren<Text>();
                if (pTxt != null) pTxt.fontSize = 9;
                SetRect(_coopDrydockProspectorBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-278f, 5f), new Vector2(-146f, -5f));

                Text sTxt = null;
                _coopDrydockStandardBtn = CreateButton(headRow.transform, "REFIT STANDARD",
                    readiness.CanRefitStandard ? new Color(0.20f, 0.44f, 0.58f) : new Color(0.24f, 0.26f, 0.30f),
                    () =>
                    {
                        if (!readiness.CanRefitStandard) return;
                        if (_armedCoopDrydockVariant != "standard")
                        {
                            _armedCoopDrydockVariant = "standard";
                            if (sTxt != null) sTxt.text = "CONFIRM STD?";
                            NotifyIndustryConfirm("+coop/refit standard");
                            return;
                        }
                        _armedCoopDrydockVariant = string.Empty;
                        if (sTxt != null) sTxt.text = "REFIT STANDARD";
                        _emitCommand?.Invoke(TacSimEconomyParsers.BuildCoopRefitCommand(toProspector: false));
                    });
                _coopDrydockStandardBtn.interactable = readiness.CanRefitStandard;
                sTxt = _coopDrydockStandardBtn.GetComponentInChildren<Text>();
                if (sTxt != null) sTxt.fontSize = 9;
                SetRect(_coopDrydockStandardBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-140f, 5f), new Vector2(-8f, -5f));

                var drySb = new List<string> { curLbl };
                for (int ci = 0; ci < readiness.Checks.Count; ci++)
                {
                    var chk = readiness.Checks[ci];
                    var cRow = CreateCardRow(_industryCatalogRoot, $"DrydockChk_{ci}",
                        chk.Ok ? new Color(0.08f, 0.24f, 0.18f, 0.92f) : new Color(0.30f, 0.12f, 0.14f, 0.92f), 26f);
                    string mark = chk.Ok ? "[OK]" : "[BLOCK]";
                    string txt = $"{mark} {chk.Label}: {chk.Detail}";
                    drySb.Add(txt);
                    summaryLines.Add(txt);
                    var cl = CreateText(cRow.transform, txt, 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(cl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }
                CoopDrydockSummarySnapshot = string.Join(" | ", drySb);
            }
            else if (_selectedIndustryCategory == TacSimEconomyParsers.IndustryCatalogCategory.Chains)
            {
                var chains = TacSimEconomyParsers.EvaluateOreRefiningChains(trade);
                VisibleIndustryCatalogCountSnapshot = chains.Count;
                for (int i = 0; i < chains.Count; i++)
                {
                    var ch = chains[i];
                    Color bg = ch.CraftableBatches > 0
                        ? new Color(0.08f, 0.28f, 0.22f, 0.94f)
                        : new Color(0.08f, 0.16f, 0.26f, 0.94f);
                    var row = CreateCardRow(_industryCatalogRoot, $"OreChain_{ch.OreSlug}", bg, 46f);
                    var stSb = new StringBuilder();
                    for (int s = 0; s < ch.Stages.Count; s++)
                    {
                        var st = ch.Stages[s];
                        if (s > 0) stSb.Append(" -> ");
                        stSb.Append($"{st.StageLabel} {st.ValueMinor / 100.0:0.00}cr");
                        if (st.UpliftVsRawMinor != 0)
                        {
                            string sg = st.UpliftVsRawMinor > 0 ? "+" : "-";
                            stSb.Append($" ({sg}{Math.Abs(st.UpliftVsRawMinor) / 100.0:0.00}cr)");
                        }
                    }
                    string holdBit = ch.HeldOreTonnes > 0 ? $" · Hold {ch.HeldOreTonnes}t ({ch.CraftableBatches}x)" : string.Empty;
                    string line = $"{ch.OreLabel} ({ch.BatchOreTonnes}t){holdBit} @ {ch.BestStage.BestPortName}\n{stSb}";
                    summaryLines.Add(line);
                    var lbl = CreateText(row.transform, line, 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-186f, -2f));

                    int qCnt = Math.Max(1, ch.CraftableBatches);
                    string qCmd = TacSimEconomyParsers.BuildWorksQuoteCommand(ch.PrimaryRecipeId, qCnt);
                    string oCmd = TacSimEconomyParsers.BuildWorksOrderCommand(ch.PrimaryRecipeId, qCnt, orgName);
                    var qBtn = CreateButton(row.transform, $"QUOTE {qCnt}x", new Color(0.18f, 0.34f, 0.48f), () => _emitCommand?.Invoke(qCmd));
                    SetRect(qBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-178f, 5f), new Vector2(-94f, -5f));
                    var mBtn = CreateButton(row.transform, $"MILL {qCnt}x", new Color(0.14f, 0.50f, 0.36f), () => _emitCommand?.Invoke(oCmd));
                    SetRect(mBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-88f, 5f), new Vector2(-8f, -5f));
                    if (_firstCatalogQuoteBtn == null) _firstCatalogQuoteBtn = qBtn;
                    if (_firstCatalogOrderBtn == null) _firstCatalogOrderBtn = mBtn;
                }
            }
            else
            {
                var entries = TacSimEconomyParsers.GetIndustryCatalogEntries(_selectedIndustryCategory);
                VisibleIndustryCatalogCountSnapshot = entries.Count;
                for (int i = 0; i < entries.Count; i++)
                {
                    var e = entries[i];
                    var row = CreateCardRow(_industryCatalogRoot, $"IndCat_{e.Id}",
                        e.HeavyYardOnly ? new Color(0.18f, 0.14f, 0.24f, 0.94f) : new Color(0.08f, 0.16f, 0.24f, 0.94f), 44f);
                    string heavyTag = e.HeavyYardOnly ? " [HEAVY]" : string.Empty;
                    string txt = $"{e.Label}{heavyTag} ({e.WorkUnits} WU)\n{e.InputsSummary} -> {e.OutputSummary}";
                    summaryLines.Add(txt);

                    bool showFundOrg = e.IsYard && !string.IsNullOrEmpty(orgName);
                    float textRight = showFundOrg ? -278f : -184f;
                    var lbl = CreateText(row.transform, txt, 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(textRight, -2f));

                    string qCmd = e.IsYard
                        ? $"+yard/quote {e.Id}"
                        : TacSimEconomyParsers.BuildWorksQuoteCommand(e.Id, batchQty);
                    string oCmd = e.IsYard
                        ? TacSimEconomyParsers.BuildYardOrderCommand(e.Id, orgName)
                        : TacSimEconomyParsers.BuildWorksOrderCommand(e.Id, batchQty, orgName);
                    string qLbl = !e.IsYard && batchQty > 1 ? $"QUOTE {batchQty}x" : "QUOTE";
                    string oLbl = e.IsYard ? "ORDER" : (batchQty > 1 ? $"BOOK {batchQty}x" : "BOOK");

                    var qBtn = CreateButton(row.transform, qLbl, new Color(0.18f, 0.34f, 0.48f), () => _emitCommand?.Invoke(qCmd));
                    SetRect(qBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f),
                        new Vector2(showFundOrg ? -272f : -178f, 5f), new Vector2(showFundOrg ? -190f : -96f, -5f));

                    var oBtn = CreateConfirmButton(
                        row.transform,
                        $"cat_order_{e.Id}_{batchQty}_{orgName}",
                        oLbl,
                        "CONFIRM",
                        e.IsYard ? new Color(0.24f, 0.44f, 0.58f) : new Color(0.14f, 0.48f, 0.36f),
                        () => NotifyIndustryConfirm($"{e.Label} ({oCmd})"),
                        () => _emitCommand?.Invoke(oCmd));
                    SetRect(oBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f),
                        new Vector2(showFundOrg ? -184f : -90f, 5f), new Vector2(showFundOrg ? -98f : -8f, -5f));

                    if (_firstCatalogQuoteBtn == null) _firstCatalogQuoteBtn = qBtn;
                    if (_firstCatalogOrderBtn == null) _firstCatalogOrderBtn = oBtn;

                    if (showFundOrg)
                    {
                        string fundCmd = TacSimEconomyParsers.BuildYardFundCommand(e.Id, orgName);
                        string capId = e.Id;
                        Button fBtn = null;
                        Text fTxt = null;
                        fBtn = CreateButton(row.transform, "FUND ORG",
                            atStickney ? new Color(0.46f, 0.30f, 0.14f) : new Color(0.24f, 0.24f, 0.28f),
                            () =>
                            {
                                if (!atStickney || string.IsNullOrEmpty(fundCmd)) return;
                                if (!string.Equals(_armedCatalogFundId, capId, StringComparison.OrdinalIgnoreCase))
                                {
                                    _armedCatalogFundId = capId;
                                    if (fTxt != null) fTxt.text = "CONFIRM?";
                                    NotifyIndustryConfirm($"Stickney Treasury Fund: {fundCmd}");
                                    return;
                                }
                                _armedCatalogFundId = string.Empty;
                                if (fTxt != null) fTxt.text = "FUND ORG";
                                _emitCommand?.Invoke(fundCmd);
                            });
                        fBtn.interactable = atStickney;
                        fTxt = fBtn.GetComponentInChildren<Text>();
                        if (fTxt != null) fTxt.fontSize = 9;
                        SetRect(fBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-92f, 5f), new Vector2(-8f, -5f));
                        if (_firstCatalogFundOrgBtn == null) _firstCatalogFundOrgBtn = fBtn;
                    }
                }
            }

            IndustryCatalogSummarySnapshot = string.Join(" | ", summaryLines);
            UpdateIndustryVerticalLayout();
        }

        private GameObject BuildCardSection(Transform parent, string name, float yMin, float yMax, out Transform contentRoot)
        {
            var panel = CreatePanel(parent, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, yMin), new Vector2(0f, yMax), new Color(0.03f, 0.08f, 0.14f, 0.96f));
            panel.AddComponent<RectMask2D>();
            var sr = panel.AddComponent<ScrollRect>();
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
            vlg.childControlHeight = false;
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

        private void RebuildHistoryDepthCard(IReadOnlyList<string> echoLines)
        {
            var depth = TacSimMarketDepthParser.ParseMarketDepthLines(echoLines);
            if (!depth.HasData) return;
            LatestMarketDepth = depth;
            if (_historyDepthCard == null || _historyDepthText == null) return;

            var sb = new StringBuilder(256);
            string vwapPart = depth.TotalDepthQty > 0 && depth.WeightedAvgMinor > 0L
                ? string.Format(CultureInfo.InvariantCulture, " · Depth: {0} units (VWAP {1:0.00}cr)", depth.TotalDepthQty, depth.WeightedAvgMinor / 100m)
                : (depth.EmptyDepth ? " · No public depth" : string.Empty);
            sb.AppendLine(
                $"<color=#66EECC><b>[PUBLIC DEPTH — {MushProtocol.EscapeUnityRichText(depth.GoodCode.ToUpperInvariant())} @ {MushProtocol.EscapeUnityRichText(depth.Venue.ToUpperInvariant())}]</b></color> " +
                $"Last: <b>{MushProtocol.EscapeUnityRichText(depth.LastTradeText)}</b> · Band: {MushProtocol.EscapeUnityRichText(depth.BandLoText)}..{MushProtocol.EscapeUnityRichText(depth.BandHiText)} · {depth.WindowDays}d Vol: <b>{MushProtocol.EscapeUnityRichText(depth.VolumeText)}</b>{vwapPart}");

            if (depth.Levels.Count > 0)
            {
                sb.Append("BOOK: ");
                int shown = Math.Min(5, depth.Levels.Count);
                for (int i = 0; i < shown; i++)
                {
                    var lv = depth.Levels[i];
                    if (i > 0) sb.Append("  |  ");
                    int blocks = Math.Max(1, (int)Math.Round(lv.SharePct / 16.0));
                    string bar = new string('█', Math.Min(6, blocks));
                    sb.Append($"<color=#77DDFF><b>{MushProtocol.EscapeUnityRichText(lv.PriceText)}</b></color> ×{lv.Quantity} <color=#55EEAA>{bar}</color> (cum {lv.CumulativeQty})");
                }
            }
            else
            {
                sb.Append("<color=#99B8CC>No open public asks on this venue book.</color>");
            }

            _historyDepthText.text = sb.ToString();
            _historyDepthCard.SetActive(true);
            UpdateHistoryVerticalLayout();
        }

        private void RebuildInventoryLotCards(IReadOnlyList<string> echoLines)
        {
            var view = TacSimEconomyParsers.ParseInventoryLotsLines(echoLines);
            bool hasContent = view.Lots.Count > 0 || view.Empty || view.InspectedDetail != null || !string.IsNullOrEmpty(view.Notice);
            if (!hasContent) return;
            LatestInventoryLots = view;
            if (_lotInspectorPanel == null || _lotCardsRoot == null) return;

            for (int c = _lotCardsRoot.childCount - 1; c >= 0; c--)
                UnityEngine.Object.Destroy(_lotCardsRoot.GetChild(c).gameObject);
            _lotUseAskButtons.Clear();
            _lotInspectButtons.Clear();
            _lotSplitButtons.Clear();
            _lotMergeToggleButtons.Clear();
            _lotDissolveButtons.Clear();
            _selectedMergeLots.Clear();
            _armedDissolveLotId = string.Empty;
            if (_lotMergeSelectedBtn != null) _lotMergeSelectedBtn.interactable = false;
            if (_lotMergeSelectedBtnLbl != null) _lotMergeSelectedBtnLbl.text = "Merge (0)";

            var hdrSb = new StringBuilder(128);
            hdrSb.Append(!string.IsNullOrEmpty(view.EndpointLabel) ? $"Vault {view.EndpointLabel}: {view.Lots.Count} lot(s)" : $"Vault Lots: {view.Lots.Count}");
            if (view.InspectedDetail != null)
            {
                var d = view.InspectedDetail;
                hdrSb.Append($" · Lineage {d.LotId} (depth {d.LineageDepth}");
                if (d.LineageLines.Count > 0) hdrSb.Append(": ").Append(string.Join("; ", d.LineageLines));
                hdrSb.Append(")");
            }
            if (!string.IsNullOrEmpty(view.Notice)) hdrSb.Append(" · ").Append(view.Notice);
            if (_lotInspectorHeaderText != null) _lotInspectorHeaderText.text = hdrSb.ToString();

            for (int i = 0; i < view.Lots.Count; i++)
            {
                var lot = view.Lots[i];
                string capLotId = lot.LotId;
                string capCommodity = lot.Commodity;
                int capSplitQty = Math.Max(1, lot.Quantity / 2);
                var row = CreateCardRow(_lotCardsRoot, $"LotCard_{lot.LotId}", new Color(0.08f, 0.16f, 0.25f, 0.95f), 34f);
                var lbl = CreateText(row.transform, $"{lot.LotId} · {lot.Quantity} x {lot.Commodity} (grade {lot.Grade})", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-340f, -2f));

                var useBtn = CreateButton(row.transform, "ASK", new Color(0.16f, 0.48f, 0.42f), () =>
                {
                    SetPersonalPostOpen(true);
                    _postPricingGoodRef = capCommodity;
                    if (_postTargetInput != null) _postTargetInput.text = capLotId;
                    RefreshPersonalPostPricingAssistant();
                });
                SetRect(useBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-334f, 3f), new Vector2(-282f, -3f));
                _lotUseAskButtons[capLotId] = useBtn;

                var infoBtn = CreateButton(row.transform, "INFO", new Color(0.18f, 0.36f, 0.50f), () =>
                {
                    string cmd = TacSimEconomyParsers.FormatInvLotInspectCommand(capLotId);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
                SetRect(infoBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-278f, 3f), new Vector2(-224f, -3f));
                _lotInspectButtons[capLotId] = infoBtn;

                Button mergeBtn = null;
                Text mergeLbl = null;
                mergeBtn = CreateButton(row.transform, "MRG+", new Color(0.22f, 0.34f, 0.48f), () =>
                {
                    if (!_selectedMergeLots.Add(capLotId)) _selectedMergeLots.Remove(capLotId);
                    bool picked = _selectedMergeLots.Contains(capLotId);
                    if (mergeLbl != null) mergeLbl.text = picked ? "MRG*" : "MRG+";
                    if (_lotMergeSelectedBtn != null) _lotMergeSelectedBtn.interactable = _selectedMergeLots.Count >= 2;
                    if (_lotMergeSelectedBtnLbl != null) _lotMergeSelectedBtnLbl.text = $"Merge ({_selectedMergeLots.Count})";
                });
                mergeLbl = mergeBtn.GetComponentInChildren<Text>();
                SetRect(mergeBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-220f, 3f), new Vector2(-162f, -3f));
                _lotMergeToggleButtons[capLotId] = mergeBtn;

                if (lot.Quantity >= 2)
                {
                    var splitBtn = CreateButton(row.transform, $"SPL {capSplitQty}", new Color(0.24f, 0.40f, 0.52f), () =>
                    {
                        string cmd = TacSimEconomyParsers.FormatInvSplitCommand(capLotId, capSplitQty);
                        if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                    });
                    SetRect(splitBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-158f, 3f), new Vector2(-94f, -3f));
                    _lotSplitButtons[capLotId] = splitBtn;
                }

                Button dissBtn = null;
                Text dissLbl = null;
                dissBtn = CreateButton(row.transform, "DISSOLVE", new Color(0.48f, 0.22f, 0.20f), () =>
                {
                    if (!string.Equals(_armedDissolveLotId, capLotId, StringComparison.OrdinalIgnoreCase))
                    {
                        _armedDissolveLotId = capLotId;
                        if (dissLbl != null) dissLbl.text = "CONFIRM";
                        return;
                    }
                    _armedDissolveLotId = string.Empty;
                    string cmd = TacSimEconomyParsers.FormatInvDissolveCommand(capLotId);
                    if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                });
                dissLbl = dissBtn.GetComponentInChildren<Text>();
                SetRect(dissBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-90f, 3f), new Vector2(-6f, -3f));
                _lotDissolveButtons[capLotId] = dissBtn;
            }

            if (!string.IsNullOrEmpty(view.ContinuationCommand))
            {
                string capCont = view.ContinuationCommand;
                var moreRow = CreateCardRow(_lotCardsRoot, "LotsLoadMoreRow", new Color(0.08f, 0.18f, 0.28f, 0.92f), 30f);
                var moreBtn = CreateButton(moreRow.transform, "LOAD MORE LOTS", new Color(0.18f, 0.42f, 0.56f), () => _emitCommand?.Invoke(capCont));
                SetRect(moreBtn.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, new Vector2(8f, 3f), new Vector2(-8f, -3f));
            }

            _lotInspectorPanel.SetActive(true);
            UpdateHistoryVerticalLayout();
        }

        private void RebuildMarketDirectoryCard(IReadOnlyList<string> echoLines)
        {
            var view = TacSimEconomyParsers.ParseMarketDirectoryLines(echoLines);
            bool hasContent = view.ListingDetail != null || view.Vendors.Count > 0 || view.EmptyVendors || !string.IsNullOrEmpty(view.Notice);
            if (!hasContent) return;
            LatestMarketDirectory = view;
            if (_marketDirectoryCard == null || _marketDirectoryText == null) return;

            var sb = new StringBuilder(192);
            if (!string.IsNullOrEmpty(view.Notice))
                sb.AppendLine($"<color=#FF9977><b>{MushProtocol.EscapeUnityRichText(view.Notice)}</b></color>");
            if (view.ListingDetail != null)
            {
                var ld = view.ListingDetail;
                string kind = ld.IsBid ? "BID" : "ASK";
                string priv = ld.IsPrivate ? " <color=#FFCC66>[PRIVATE]</color>" : string.Empty;
                string shop = !string.IsNullOrEmpty(ld.ShopName) ? $" at {MushProtocol.EscapeUnityRichText(ld.ShopName)}" : string.Empty;
                sb.AppendLine($"<color=#66EECC><b>[{kind} #{ld.ListingId}]</b></color> <b>{MushProtocol.EscapeUnityRichText(ld.ItemName)}</b> · {ld.QuantityText} x {MushProtocol.EscapeUnityRichText(ld.UnitPriceText)} [{MushProtocol.EscapeUnityRichText(ld.Venue)}]{shop}{priv} · Supply: <b>{MushProtocol.EscapeUnityRichText(ld.SupplyText)}</b>");
            }
            if (view.Vendors.Count > 0)
            {
                sb.Append($"<color=#88DDFF><b>VENDORS ({view.Vendors.Count}):</b></color> ");
                for (int i = 0; i < view.Vendors.Count; i++)
                {
                    if (i > 0) sb.Append("  |  ");
                    var v = view.Vendors[i];
                    sb.Append($"#{v.VendorId} {MushProtocol.EscapeUnityRichText(v.Name)} [{MushProtocol.EscapeUnityRichText(v.Venue)}]");
                }
            }
            else if (view.EmptyVendors)
            {
                sb.Append("Nobody is trading right now.");
            }
            _marketDirectoryText.text = sb.ToString().TrimEnd();
            _marketDirectoryCard.SetActive(true);
            UpdateHistoryVerticalLayout();
        }

        private void RebuildDebtCards(IReadOnlyList<string> echoLines)
        {
            ClearCardsContainer(_debtCardsRoot, _debtCardsPanel);
            var debts = TacSimEconomyParsers.ParseDebtLines(echoLines, out bool settledEmpty);
            var personalDesk = TacSimEconomyParsers.ParsePersonalMarketLines(echoLines);
            var treasuryDesk = TacSimEconomyParsers.ParseTreasuryGovernanceLines(echoLines);
            var custodyDesk = TacSimEconomyParsers.ParseFleetCustodyLines(echoLines);
            ParsedDebtCount = debts.Count;
            _lastParsedDebts.Clear();
            for (int di = 0; di < debts.Count; di++) _lastParsedDebts.Add(debts[di]);
            ParsedPersonalListingCount = personalDesk.Listings.Count;
            ParsedOpenQuoteCount = personalDesk.Quotes.Count;
            _lastPersonalMarketDesk = personalDesk;
            PersonalMarketNoticeSnapshot = personalDesk.Notice ?? string.Empty;
            LatestTreasuryDesk = treasuryDesk;
            TreasuryDeskSummarySnapshot = string.Empty;
            LatestFleetCustody = custodyDesk;
            FleetCustodySummarySnapshot = string.Empty;
            _custodyVaultCloseBtns.Clear();
            _custodyVaultWithdrawBtns.Clear();
            _custodyGrantRevokeBtns.Clear();
            _treasuryApprovalApproveBtns.Clear();
            _treasuryApprovalDenyBtns.Clear();
            _treasuryHoldReleaseBtns.Clear();
            _treasuryHoldCaptureBtns.Clear();
            _treasuryObligationReinstateBtns.Clear();
            _treasuryObligationAdvanceBtns.Clear();
            _treasuryObligationCancelBtns.Clear();
            _treasuryContractAcceptBtns.Clear();
            _treasuryContractAttestBtns.Clear();
            _treasuryContractSettleBtns.Clear();
            _treasuryContractCancelBtns.Clear();
            bool hasNotice = !string.IsNullOrEmpty(personalDesk.Notice);
            int totalItems = debts.Count + personalDesk.Listings.Count + personalDesk.Quotes.Count;
            if (_debtCardsRoot == null || _debtCardsPanel == null) return;
            if (totalItems == 0 && !settledEmpty && !hasNotice && !treasuryDesk.HasData && !custodyDesk.HasData)
            {
                UpdateHistoryVerticalLayout();
                return;
            }

            _debtCardsPanel.SetActive(true);
            UpdateHistoryVerticalLayout();

            if (hasNotice)
            {
                var noticeCard = CreateCardRow(_debtCardsRoot, "PersonalMarketNoticeCard", new Color(0.36f, 0.14f, 0.10f, 0.96f), 34f);
                var nLbl = CreateText(noticeCard.transform, personalDesk.Notice, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.86f, 0.66f));
                SetRect(nLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
            }

            if (totalItems == 0 && settledEmpty)
            {
                var okCard = CreateCardRow(_debtCardsRoot, "DebtClear", new Color(0.08f, 0.28f, 0.20f, 0.92f), 34f);
                var lbl = CreateText(okCard.transform, "All clear — no open debts or arrears.", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.62f, 0.98f, 0.78f));
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                return;
            }

            for (int i = 0; i < debts.Count; i++)
            {
                var d = debts[i];
                string capCmd = d.PayCommand;
                Color bg = d.IsDelinquent ? new Color(0.32f, 0.10f, 0.12f, 0.94f) : new Color(0.10f, 0.18f, 0.28f, 0.94f);
                var card = CreateCardRow(_debtCardsRoot, $"DebtCard_{d.Id}", bg, 40f);
                var lbl = CreateText(card.transform,
                    $"[{(d.IsDelinquent ? "DELINQUENT" : "DUE")}] Debt #{d.Id} · {d.AmountText} to {d.Creditor}",
                    12, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-128f, -2f));
                var btn = CreateButton(card.transform, "PAY NOW", new Color(0.56f, 0.26f, 0.16f), () => _emitCommand?.Invoke(capCmd));
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-120f, 4f), new Vector2(-8f, -4f));
            }

            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            PersonalListingAuditSummarySnapshot = string.Empty;
            _firstRepriceSuggestedCr = 0;
            _armedWithdrawListingId = string.Empty;
            _armedWithdrawAllStale = false;
            _staleListingWithdrawCmds.Clear();
            _listingShowButtons.Clear();
            _openQuoteAcceptCmds.Clear();
            OpenQuotesAuditSummarySnapshot = string.Empty;
            _openQuotesBatchAffordable = true;
            _acceptAllQuotesArmed = false;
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
                bool hasAudit = trade != null && trade.TryEvaluatePersonalListingAudit(
                    l.ListingId,
                    l.IsBid,
                    l.ItemName,
                    l.UnitPriceText,
                    l.Venue,
                    out audit);
                auditsByListing.Add((hasAudit, audit));
                if (hasAudit)
                {
                    auditSummaries.Add($"#{l.ListingId}: {audit.BadgeText}");
                    if (audit.IsStale)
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
                var capturedBatch = new List<string>(staleWithdrawBatch);
                var batchCard = CreateCardRow(_debtCardsRoot, "StaleListingsBatchCard", new Color(0.32f, 0.16f, 0.10f, 0.96f), 36f);
                var bLbl = CreateText(
                    batchCard.transform,
                    $"[MARKET AUDIT] {capturedBatch.Count} listings undercut/outbid — withdrawing forfeits listing fees.",
                    11,
                    FontStyle.Bold,
                    TextAnchor.MiddleLeft,
                    new Color(1f, 0.88f, 0.62f));
                SetRect(bLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-196f, -2f));
                Button batchBtn = null;
                Text batchBtnLbl = null;
                batchBtn = CreateButton(batchCard.transform, $"WITHDRAW ALL STALE ({capturedBatch.Count})", new Color(0.62f, 0.24f, 0.16f), () =>
                {
                    if (!_armedWithdrawAllStale)
                    {
                        _armedWithdrawAllStale = true;
                        if (batchBtnLbl != null) batchBtnLbl.text = $"CONFIRM WITHDRAW ({capturedBatch.Count})";
                        return;
                    }
                    _armedWithdrawAllStale = false;
                    // Review B-86: Pace batch withdrawals sequentially on server receipts.
                    BatchQueue.Enqueue(capturedBatch, cmd => _emitCommand?.Invoke(cmd));
                });
                batchBtnLbl = batchBtn.GetComponentInChildren<Text>();
                SetRect(batchBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 4f), new Vector2(-8f, -4f));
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
                var card = CreateCardRow(_debtCardsRoot, $"MyListingCard_{l.ListingId}", bgCol, 40f);
                string tag = l.IsBid ? "MY BID" : "MY ASK";
                string privTag = l.IsPrivate ? " [PRIVATE]" : string.Empty;
                string orgTag = !string.IsNullOrEmpty(l.OrgLabel) ? $" [ORG: {l.OrgLabel}]" : string.Empty;
                string targetHint = hasAudit && audit.IsStale && !l.IsBid && audit.SuggestedRepriceCr > 0
                    ? $" · Target ~{audit.SuggestedRepriceCr}cr"
                    : string.Empty;
                string auditSuffix = hasAudit ? $" · [{audit.BadgeText}]{targetHint}" : string.Empty;
                var lbl = CreateText(card.transform,
                    $"[{tag} #{l.ListingId}]{privTag}{orgTag} {l.ItemName} · {l.QuantityText} x {l.UnitPriceText} [{l.Venue}]{auditSuffix}",
                    11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-206f, -2f));
                string showCmd = string.IsNullOrEmpty(l.InspectCommand) ? $"+market/show {l.ListingId}" : l.InspectCommand;
                var showBtn = CreateButton(card.transform, "INFO", new Color(0.18f, 0.36f, 0.48f), () => _emitCommand?.Invoke(showCmd));
                SetRect(showBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-200f, 4f), new Vector2(-144f, -4f));
                _listingShowButtons[capListingId] = showBtn;
                Button btn = null;
                Text btnLbl = null;
                btn = CreateButton(card.transform, "WITHDRAW", new Color(0.46f, 0.20f, 0.22f), () =>
                {
                    if (!string.Equals(_armedWithdrawListingId, capListingId, StringComparison.Ordinal))
                    {
                        _armedWithdrawListingId = capListingId;
                        if (btnLbl != null) btnLbl.text = "CONFIRM WITHDRAW";
                        return;
                    }
                    _armedWithdrawListingId = string.Empty;
                    _emitCommand?.Invoke(wCmd);
                });
                btnLbl = btn.GetComponentInChildren<Text>();
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-140f, 4f), new Vector2(-8f, -4f));
            }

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
                openQuotesTotal += q.TotalMinor;
                if (!string.IsNullOrEmpty(q.AcceptCommand))
                    _openQuoteAcceptCmds.Add(q.AcceptCommand);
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
                var qBatchCard = CreateCardRow(_debtCardsRoot, "OpenQuotesBatchCard", batchCol, 36f);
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
                _acceptAllQuotesBtn.interactable = _openQuotesBatchAffordable;
                SetRect(_acceptAllQuotesBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 4f), new Vector2(-8f, -4f));
            }

            for (int i = 0; i < personalDesk.Quotes.Count; i++)
            {
                var q = personalDesk.Quotes[i];
                string aCmd = q.AcceptCommand;
                bool quoteShort = q.IsOpen && hasKnownCredits && q.TotalMinor > availCreditsMinor;
                string affordSuffix = string.Empty;
                if (q.IsOpen && hasKnownCredits && q.TotalMinor > 0L)
                {
                    affordSuffix = quoteShort
                        ? string.Format(CultureInfo.InvariantCulture, " · [SHORT {0:0.00}cr]", (q.TotalMinor - availCreditsMinor) / 100m)
                        : " · [AFFORDABLE]";
                }
                var card = CreateCardRow(
                    _debtCardsRoot,
                    $"OpenQuoteCard_{q.QuoteId}",
                    quoteShort ? new Color(0.30f, 0.16f, 0.10f, 0.95f) : new Color(0.08f, 0.24f, 0.24f, 0.95f),
                    40f);
                var lbl = CreateText(card.transform,
                    $"[QUOTE #{q.QuoteId}] {q.Summary} · {q.StateText}{affordSuffix}",
                    11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.88f, 0.98f, 0.95f));
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(q.IsOpen ? -136f : -10f, -2f));
                if (q.IsOpen)
                {
                    var btn = CreateButton(
                        card.transform,
                        quoteShort ? "SHORT CREDITS" : "ACCEPT QUOTE",
                        quoteShort ? new Color(0.42f, 0.22f, 0.18f) : new Color(0.14f, 0.52f, 0.36f),
                        () => { if (!quoteShort) _emitCommand?.Invoke(aCmd); });
                    btn.interactable = !quoteShort;
                    SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-128f, 4f), new Vector2(-8f, -4f));
                }
            }

            // Wave OE: Org Treasury Accounts, Four-Eyes Approvals, Escrow Holds, Obligations & Bilateral Contracts
            if (treasuryDesk.HasData)
            {
                var tSummary = new List<string>();
                if (treasuryDesk.Accounts.Count > 0) tSummary.Add($"Accounts: {treasuryDesk.Accounts.Count}");
                if (treasuryDesk.Approvals.Count > 0) tSummary.Add($"Approvals: {treasuryDesk.Approvals.Count}");
                if (treasuryDesk.Holds.Count > 0) tSummary.Add($"Holds: {treasuryDesk.Holds.Count}");
                if (treasuryDesk.Obligations.Count > 0) tSummary.Add($"Obligations: {treasuryDesk.Obligations.Count}");
                if (treasuryDesk.Contracts.Count > 0) tSummary.Add($"Contracts: {treasuryDesk.Contracts.Count}");
                if (!string.IsNullOrEmpty(treasuryDesk.LatestNotice)) tSummary.Add(treasuryDesk.LatestNotice);
                TreasuryDeskSummarySnapshot = string.Join(" | ", tSummary);

                for (int i = 0; i < treasuryDesk.Accounts.Count; i++)
                {
                    var acct = treasuryDesk.Accounts[i];
                    string aid = acct.Id;
                    var card = CreateCardRow(_debtCardsRoot, $"TreasuryAccountCard_{aid}", new Color(0.08f, 0.20f, 0.30f, 0.95f), 40f);
                    string ruleTag = acct.HasApprovalRule ? " [4-EYES]" : string.Empty;
                    var lbl = CreateText(card.transform,
                        $"[ACCT #{aid}] {acct.Name} ({acct.Instrument}) = {acct.BalanceText} [{acct.Status}]{ruleTag}",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-286f, -2f));
                    var fromBtn = CreateButton(card.transform, "FROM", new Color(0.18f, 0.34f, 0.48f), () => { if (_treasuryFromInput != null) _treasuryFromInput.text = aid; });
                    SetRect(fromBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-280f, 4f), new Vector2(-228f, -4f));
                    var toBtn = CreateButton(card.transform, "TO", new Color(0.18f, 0.42f, 0.38f), () => { if (_treasuryToInput != null) _treasuryToInput.text = aid; });
                    SetRect(toBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-224f, 4f), new Vector2(-180f, -4f));
                    var showBtn = CreateButton(card.transform, "SHOW", new Color(0.16f, 0.36f, 0.50f), () => _emitCommand?.Invoke(acct.ShowCommand));
                    SetRect(showBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-176f, 4f), new Vector2(-122f, -4f));
                    var histBtn = CreateButton(card.transform, "HIST", new Color(0.22f, 0.34f, 0.46f), () => _emitCommand?.Invoke(acct.HistoryCommand));
                    SetRect(histBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-118f, 4f), new Vector2(-66f, -4f));
                    var holdsBtn = CreateButton(card.transform, "HOLDS", new Color(0.20f, 0.38f, 0.42f), () => _emitCommand?.Invoke(acct.HoldsCommand));
                    SetRect(holdsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-62f, 4f), new Vector2(-6f, -4f));
                }

                for (int i = 0; i < treasuryDesk.Approvals.Count; i++)
                {
                    var appr = treasuryDesk.Approvals[i];
                    string rid = appr.Id;
                    var card = CreateCardRow(_debtCardsRoot, $"TreasuryApprovalCard_{rid}", new Color(0.28f, 0.20f, 0.08f, 0.95f), 40f);
                    string guardTag = appr.IsYours ? " [YOURS]" : (appr.AlreadyApproved ? " [APPROVED]" : string.Empty);
                    var lbl = CreateText(card.transform,
                        $"[APPROVAL #{rid}] by {appr.Requester} · {appr.ApprovalCount} ok · accts {appr.AccountsText}{guardTag}",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.94f, 0.78f));
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-196f, -2f));
                    var appBtn = CreateConfirmButton(
                        card.transform,
                        $"treasury_approve_{rid}",
                        appr.CanDecide ? "APPROVE" : (appr.IsYours ? "YOURS" : "SIGNED"),
                        "CONFIRM OK",
                        appr.CanDecide ? new Color(0.14f, 0.50f, 0.34f) : new Color(0.30f, 0.30f, 0.34f),
                        onFirstClickPreview: () =>
                        {
                            if (_historyOutputText != null)
                                _historyOutputText.text = $"<color=#FFCC66>Click CONFIRM OK to approve treasury request #{rid}.</color>";
                        },
                        onConfirmed: () => _emitCommand?.Invoke(appr.ApproveCommand));
                    appBtn.interactable = appr.CanDecide;
                    SetRect(appBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-190f, 4f), new Vector2(-98f, -4f));
                    _treasuryApprovalApproveBtns[rid] = appBtn;

                    var denyBtn = CreateConfirmButton(
                        card.transform,
                        $"treasury_deny_{rid}",
                        "DENY",
                        "CONFIRM DENY",
                        appr.CanDecide ? new Color(0.56f, 0.20f, 0.20f) : new Color(0.30f, 0.30f, 0.34f),
                        onFirstClickPreview: () =>
                        {
                            if (_historyOutputText != null)
                                _historyOutputText.text = $"<color=#FF9966>Click CONFIRM DENY to reject treasury request #{rid}.</color>";
                        },
                        onConfirmed: () => _emitCommand?.Invoke(appr.DenyCommand));
                    denyBtn.interactable = appr.CanDecide;
                    SetRect(denyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-94f, 4f), new Vector2(-6f, -4f));
                    _treasuryApprovalDenyBtns[rid] = denyBtn;
                }

                for (int i = 0; i < treasuryDesk.Holds.Count; i++)
                {
                    var hold = treasuryDesk.Holds[i];
                    string hid = hold.Id;
                    var card = CreateCardRow(_debtCardsRoot, $"TreasuryHoldCard_{hid}", hold.IsActive ? new Color(0.10f, 0.24f, 0.28f, 0.95f) : new Color(0.14f, 0.18f, 0.22f, 0.92f), 40f);
                    var lbl = CreateText(card.transform,
                        $"[HOLD #{hid}] {hold.AccountText} · {hold.AmountText} [{hold.Status.ToUpperInvariant()}]",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(hold.IsActive ? -246f : -72f, -2f));
                    var showBtn = CreateButton(card.transform, "INFO", new Color(0.18f, 0.36f, 0.48f), () => _emitCommand?.Invoke(hold.ShowCommand));
                    SetRect(showBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(hold.IsActive ? -240f : -66f, 4f), new Vector2(hold.IsActive ? -184f : -6f, -4f));
                    if (hold.IsActive)
                    {
                        var relBtn = CreateConfirmButton(
                            card.transform,
                            $"treasury_hold_release_{hid}",
                            "RELEASE",
                            "CONFIRM REL",
                            new Color(0.46f, 0.30f, 0.14f),
                            onFirstClickPreview: () =>
                            {
                                if (_historyOutputText != null)
                                    _historyOutputText.text = $"<color=#FFCC66>Click CONFIRM REL to release escrow hold #{hid}.</color>";
                            },
                            onConfirmed: () => _emitCommand?.Invoke(hold.ReleaseCommand));
                        SetRect(relBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-180f, 4f), new Vector2(-94f, -4f));
                        _treasuryHoldReleaseBtns[hid] = relBtn;

                        var capBtn = CreateConfirmButton(
                            card.transform,
                            $"treasury_hold_capture_{hid}",
                            "CAPTURE",
                            "CONFIRM CAP",
                            new Color(0.14f, 0.50f, 0.38f),
                            onFirstClickPreview: () =>
                            {
                                string cmd = TacSimEconomyParsers.FormatHoldCaptureCommand(
                                    hid,
                                    _treasuryToInput != null ? _treasuryToInput.text : string.Empty,
                                    ResolveTreasuryAmountCredits());
                                if (_historyOutputText != null)
                                    _historyOutputText.text = string.IsNullOrEmpty(cmd)
                                        ? "<color=#FF9966>Set To # and Credits in Treasury composer before capturing hold.</color>"
                                        : $"<color=#FFCC66>Preview capture: <b>{MushProtocol.EscapeUnityRichText(cmd)}</b> — click CONFIRM CAP.</color>";
                            },
                            onConfirmed: () =>
                            {
                                string cmd = TacSimEconomyParsers.FormatHoldCaptureCommand(
                                    hid,
                                    _treasuryToInput != null ? _treasuryToInput.text : string.Empty,
                                    ResolveTreasuryAmountCredits());
                                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                            });
                        SetRect(capBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-90f, 4f), new Vector2(-6f, -4f));
                        _treasuryHoldCaptureBtns[hid] = capBtn;
                    }
                }

                for (int i = 0; i < treasuryDesk.Obligations.Count; i++)
                {
                    var obl = treasuryDesk.Obligations[i];
                    string oid = obl.Id;
                    var card = CreateCardRow(_debtCardsRoot, $"TreasuryObligationCard_{oid}", obl.IsDelinquent ? new Color(0.32f, 0.12f, 0.14f, 0.95f) : new Color(0.16f, 0.16f, 0.28f, 0.95f), 40f);
                    var lbl = CreateText(card.transform,
                        $"[OBLIGATION #{oid}] {obl.DebitAccount} -> {obl.CreditAccount} · {obl.AmountText} [{obl.Status}]",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-286f, -2f));
                    var infoBtn = CreateButton(card.transform, "INFO", new Color(0.18f, 0.36f, 0.48f), () => _emitCommand?.Invoke(obl.ShowCommand));
                    SetRect(infoBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-280f, 4f), new Vector2(-228f, -4f));
                    if (obl.IsDelinquent)
                    {
                        var reinBtn = CreateButton(card.transform, "REINSTATE", new Color(0.18f, 0.50f, 0.36f), () => _emitCommand?.Invoke(obl.ReinstateCommand));
                        SetRect(reinBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-224f, 4f), new Vector2(-148f, -4f));
                        _treasuryObligationReinstateBtns[oid] = reinBtn;
                    }
                    var advBtn = CreateConfirmButton(
                        card.transform,
                        $"treasury_obl_adv_{oid}",
                        "ADVANCE",
                        "CONFIRM ADV",
                        new Color(0.24f, 0.40f, 0.54f),
                        onFirstClickPreview: () =>
                        {
                            if (_historyOutputText != null)
                                _historyOutputText.text = $"<color=#FFCC66>Click CONFIRM ADV to advance obligation #{oid} now.</color>";
                        },
                        onConfirmed: () => _emitCommand?.Invoke(obl.AdvanceCommand));
                    SetRect(advBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-144f, 4f), new Vector2(-76f, -4f));
                    _treasuryObligationAdvanceBtns[oid] = advBtn;

                    var canBtn = CreateConfirmButton(
                        card.transform,
                        $"treasury_obl_can_{oid}",
                        "CANCEL",
                        "CONFIRM CAN",
                        new Color(0.52f, 0.20f, 0.22f),
                        onFirstClickPreview: () =>
                        {
                            if (_historyOutputText != null)
                                _historyOutputText.text = $"<color=#FF9966>Click CONFIRM CAN to cancel obligation #{oid}.</color>";
                        },
                        onConfirmed: () => _emitCommand?.Invoke(obl.CancelCommand));
                    SetRect(canBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-72f, 4f), new Vector2(-6f, -4f));
                    _treasuryObligationCancelBtns[oid] = canBtn;
                }

                for (int i = 0; i < treasuryDesk.Contracts.Count; i++)
                {
                    var con = treasuryDesk.Contracts[i];
                    string cid = con.Id;
                    var card = CreateCardRow(_debtCardsRoot, $"TreasuryContractCard_{cid}", new Color(0.08f, 0.24f, 0.22f, 0.95f), 40f);
                    string pTag = con.PartyCount.HasValue ? $" ({con.PartyCount.Value}p)" : string.Empty;
                    var lbl = CreateText(card.transform,
                        $"[CONTRACT #{cid}] \"{con.Name}\" — {con.State}{pTag}",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-316f, -2f));
                    var infoBtn = CreateButton(card.transform, "INFO", new Color(0.18f, 0.36f, 0.48f), () => _emitCommand?.Invoke(con.ShowCommand));
                    SetRect(infoBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-310f, 4f), new Vector2(-262f, -4f));
                    var accBtn = CreateConfirmButton(
                        card.transform,
                        $"treasury_con_acc_{cid}",
                        "ACCEPT",
                        "CONFIRM ACC",
                        new Color(0.14f, 0.50f, 0.36f),
                        onFirstClickPreview: () =>
                        {
                            if (_historyOutputText != null)
                                _historyOutputText.text = $"<color=#FFCC66>Click CONFIRM ACC to accept contract #{cid}.</color>";
                        },
                        onConfirmed: () => _emitCommand?.Invoke(con.AcceptCommand));
                    SetRect(accBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-258f, 4f), new Vector2(-198f, -4f));
                    _treasuryContractAcceptBtns[cid] = accBtn;

                    var attBtn = CreateButton(card.transform, "ATTEST #1", new Color(0.22f, 0.42f, 0.56f), () =>
                    {
                        string cmd = TacSimEconomyParsers.FormatContractActionCommand(cid, "attest", 1);
                        if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                    });
                    SetRect(attBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-194f, 4f), new Vector2(-130f, -4f));
                    _treasuryContractAttestBtns[cid] = attBtn;

                    var setBtn = CreateConfirmButton(
                        card.transform,
                        $"treasury_con_settle_{cid}",
                        "SETTLE",
                        "CONFIRM SET",
                        new Color(0.20f, 0.46f, 0.40f),
                        onFirstClickPreview: () =>
                        {
                            if (_historyOutputText != null)
                                _historyOutputText.text = $"<color=#FFCC66>Click CONFIRM SET to agree settlement on contract #{cid}.</color>";
                        },
                        onConfirmed: () => _emitCommand?.Invoke(con.AgreeSettleCommand));
                    SetRect(setBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 4f), new Vector2(-68f, -4f));
                    _treasuryContractSettleBtns[cid] = setBtn;

                    var canBtn = CreateConfirmButton(
                        card.transform,
                        $"treasury_con_can_{cid}",
                        "CANCEL",
                        "CONFIRM CAN",
                        new Color(0.52f, 0.20f, 0.22f),
                        onFirstClickPreview: () =>
                        {
                            if (_historyOutputText != null)
                                _historyOutputText.text = $"<color=#FF9966>Click CONFIRM CAN to cancel contract #{cid}.</color>";
                        },
                        onConfirmed: () => _emitCommand?.Invoke(con.CancelCommand));
                    SetRect(canBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-64f, 4f), new Vector2(-6f, -4f));
                    _treasuryContractCancelBtns[cid] = canBtn;
                }

                if (treasuryDesk.Accounts.Count == 0 &&
                    treasuryDesk.Approvals.Count == 0 &&
                    treasuryDesk.Holds.Count == 0 &&
                    treasuryDesk.Obligations.Count == 0 &&
                    treasuryDesk.Contracts.Count == 0 &&
                    !string.IsNullOrEmpty(treasuryDesk.LatestNotice))
                {
                    var noteCard = CreateCardRow(_debtCardsRoot, "TreasuryNoticeCard", new Color(0.10f, 0.22f, 0.28f, 0.94f), 34f);
                    var nLbl = CreateText(noteCard.transform, $"[TREASURY] {treasuryDesk.LatestNotice}", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.94f, 1f));
                    SetRect(nLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }
            }

            // Wave OF: Fleet Assets, Vault Custody & Hull Unit-Grants cards
            if (custodyDesk.HasData)
            {
                var cSummary = new List<string>();
                if (custodyDesk.Assets.Count > 0) cSummary.Add($"Assets: {custodyDesk.Assets.Count}");
                if (custodyDesk.Vaults.Count > 0) cSummary.Add($"Vaults: {custodyDesk.Vaults.Count}");
                if (custodyDesk.UnitGrants.Count > 0) cSummary.Add($"Grants: {custodyDesk.UnitGrants.Count}");
                if (!string.IsNullOrEmpty(custodyDesk.PermissionCheckNotice)) cSummary.Add(custodyDesk.PermissionCheckNotice);
                else if (!string.IsNullOrEmpty(custodyDesk.LatestNotice)) cSummary.Add(custodyDesk.LatestNotice);
                FleetCustodySummarySnapshot = string.Join(" | ", cSummary);

                for (int i = 0; i < custodyDesk.Assets.Count; i++)
                {
                    var a = custodyDesk.Assets[i];
                    string aid = a.Id;
                    var card = CreateCardRow(_debtCardsRoot, $"CustodyAssetCard_{aid}", new Color(0.08f, 0.22f, 0.28f, 0.95f), 40f);
                    string frz = a.Frozen ? " [FROZEN]" : string.Empty;
                    var lbl = CreateText(card.transform,
                        $"[ASSET #{aid}] {a.Name} · {a.Owner} [{a.Lifecycle}]{frz}",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-212f, -2f));
                    var selBtn = CreateButton(card.transform, "SELECT", new Color(0.18f, 0.36f, 0.50f), () =>
                    {
                        if (_custodyObjInput != null) _custodyObjInput.text = aid;
                        if (_grantUnitInput != null) _grantUnitInput.text = aid;
                    });
                    SetRect(selBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-206f, 4f), new Vector2(-148f, -4f));
                    var showBtn = CreateButton(card.transform, "SHOW", new Color(0.16f, 0.38f, 0.48f), () => _emitCommand?.Invoke(a.ShowCommand));
                    SetRect(showBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-144f, 4f), new Vector2(-90f, -4f));
                    var unBtn = CreateButton(card.transform, "UNASSIGN", new Color(0.42f, 0.28f, 0.16f), () => _emitCommand?.Invoke(a.UnassignCommand));
                    SetRect(unBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-86f, 4f), new Vector2(-6f, -4f));
                }

                if (custodyDesk.AssetDetail != null)
                {
                    var ad = custodyDesk.AssetDetail;
                    string adId = ad.Id;
                    string stTag = !string.IsNullOrEmpty(ad.StolenText) ? $" · STOLEN: {ad.StolenText}" : string.Empty;
                    var card = CreateCardRow(_debtCardsRoot, $"CustodyAssetDetail_{adId}", !string.IsNullOrEmpty(ad.StolenText) ? new Color(0.34f, 0.14f, 0.12f, 0.95f) : new Color(0.10f, 0.24f, 0.32f, 0.95f), 38f);
                    var lbl = CreateText(card.transform,
                        $"[ASSET DETAIL #{adId}] Title {ad.TitleOwner} [{ad.Lifecycle}] · {ad.AssignmentText} · Enc: {ad.EncumbranceCount}{stTag}",
                        10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(ad.EncumbranceCount > 0 ? -112f : -10f, -2f));
                    if (ad.EncumbranceCount > 0)
                    {
                        var relBtn = CreateButton(card.transform, "RELEASE #1", new Color(0.50f, 0.24f, 0.18f), () =>
                        {
                            string cmd = TacSimEconomyParsers.FormatAssetReleaseCommand(adId, 1);
                            if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                        });
                        SetRect(relBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-106f, 4f), new Vector2(-6f, -4f));
                    }
                }

                for (int i = 0; i < custodyDesk.Vaults.Count; i++)
                {
                    var v = custodyDesk.Vaults[i];
                    string vid = v.Id;
                    var card = CreateCardRow(_debtCardsRoot, $"CustodyVaultCard_{vid}", new Color(0.08f, 0.24f, 0.24f, 0.95f), 40f);
                    var lbl = CreateText(card.transform,
                        $"[VAULT #{vid}] {v.Name} · owner {v.Owner} [{v.Status}]",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(v.IsActive ? -212f : -140f, -2f));
                    var useBtn = CreateButton(card.transform, "USE", new Color(0.18f, 0.36f, 0.48f), () => { if (_custodyVaultInput != null) _custodyVaultInput.text = vid; });
                    SetRect(useBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(v.IsActive ? -206f : -134f, 4f), new Vector2(v.IsActive ? -156f : -84f, -4f));
                    var showBtn = CreateButton(card.transform, "CONTENTS", new Color(0.16f, 0.42f, 0.40f), () => _emitCommand?.Invoke(v.ShowCommand));
                    SetRect(showBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(v.IsActive ? -152f : -80f, 4f), new Vector2(v.IsActive ? -84f : -6f, -4f));
                    if (v.IsActive)
                    {
                        var closeBtn = CreateConfirmButton(
                            card.transform,
                            $"custody_vault_close_{vid}",
                            "CLOSE",
                            "CONFIRM CLS",
                            new Color(0.52f, 0.20f, 0.20f),
                            onFirstClickPreview: () =>
                            {
                                if (_historyOutputText != null)
                                    _historyOutputText.text = $"<color=#FF9966>Click CONFIRM CLS to close empty vault #{vid}.</color>";
                            },
                            onConfirmed: () => _emitCommand?.Invoke(v.CloseCommand));
                        SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-80f, 4f), new Vector2(-6f, -4f));
                        _custodyVaultCloseBtns[vid] = closeBtn;
                    }
                }

                if (custodyDesk.VaultDetail != null)
                {
                    var vd = custodyDesk.VaultDetail;
                    for (int h = 0; h < vd.HeldObjects.Count; h++)
                    {
                        var item = vd.HeldObjects[h];
                        string oid = item.Id;
                        var card = CreateCardRow(_debtCardsRoot, $"CustodyVaultHeld_{vd.Id}_{oid}", new Color(0.10f, 0.26f, 0.24f, 0.95f), 38f);
                        var lbl = CreateText(card.transform,
                            $"[VAULT #{vd.Id} HOLDS #{oid}] {item.Name}",
                            11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                        SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-186f, -2f));
                        var wBtn = CreateButton(card.transform, "WITHDRAW", new Color(0.14f, 0.48f, 0.36f), () => _emitCommand?.Invoke(item.WithdrawCommand));
                        SetRect(wBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-180f, 4f), new Vector2(-96f, -4f));
                        _custodyVaultWithdrawBtns[oid] = wBtn;
                        var whBtn = CreateButton(card.transform, "TO HERE", new Color(0.20f, 0.38f, 0.50f), () => _emitCommand?.Invoke(item.WithdrawHereCommand));
                        SetRect(whBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-92f, 4f), new Vector2(-6f, -4f));
                    }
                }

                for (int i = 0; i < custodyDesk.UnitGrants.Count; i++)
                {
                    var g = custodyDesk.UnitGrants[i];
                    string gid = g.Id;
                    var card = CreateCardRow(_debtCardsRoot, $"CustodyGrantCard_{gid}", g.IsActive ? new Color(0.12f, 0.20f, 0.32f, 0.95f) : new Color(0.16f, 0.16f, 0.20f, 0.90f), 40f);
                    string flags = (g.Delegable ? " [DEL]" : string.Empty) + (g.ReturnOnly ? " [RET]" : string.Empty);
                    var lbl = CreateText(card.transform,
                        $"[GRANT #{gid}] {g.Capability} · {g.ScopeLabel} · {g.Grantor} -> {g.GranteeLabel}{flags} [{g.Status}]",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(g.IsActive ? -102f : -10f, -2f));
                    if (g.IsActive)
                    {
                        var revBtn = CreateConfirmButton(
                            card.transform,
                            $"custody_grant_revoke_{gid}",
                            "REVOKE",
                            "CONFIRM REV",
                            new Color(0.54f, 0.20f, 0.22f),
                            onFirstClickPreview: () =>
                            {
                                if (_historyOutputText != null)
                                    _historyOutputText.text = $"<color=#FF9966>Click CONFIRM REV to revoke unit grant #{gid}.</color>";
                            },
                            onConfirmed: () => _emitCommand?.Invoke(g.RevokeCommand));
                        SetRect(revBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-96f, 4f), new Vector2(-6f, -4f));
                        _custodyGrantRevokeBtns[gid] = revBtn;
                    }
                }

                if (custodyDesk.Assets.Count == 0 &&
                    custodyDesk.Vaults.Count == 0 &&
                    custodyDesk.UnitGrants.Count == 0 &&
                    custodyDesk.AssetDetail == null &&
                    custodyDesk.VaultDetail == null &&
                    !string.IsNullOrEmpty(custodyDesk.LatestNotice))
                {
                    var cNote = CreateCardRow(_debtCardsRoot, "CustodyNoticeCard", new Color(0.10f, 0.22f, 0.28f, 0.94f), 34f);
                    var cnLbl = CreateText(cNote.transform, $"[CUSTODY] {custodyDesk.LatestNotice}", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.94f, 1f));
                    SetRect(cnLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }
            }
        }

        private void RebuildJobCards(IReadOnlyList<string> echoLines)
        {
            if (echoLines != null && !ReferenceEquals(echoLines, _lastJobsEchoLines))
            {
                _lastJobsEchoLines.Clear();
                for (int i = 0; i < echoLines.Count; i++)
                    _lastJobsEchoLines.Add(echoLines[i]);
            }
            ClearCardsContainer(_jobCardsRoot, _jobCardsPanel);
            var cards = TacSimEconomyParsers.ParseJobBoardLines(echoLines);
            TacSimEconomyParsers.ParseActiveCrewAndPassages(echoLines, out var activeCrew, out var passengers);
            var activeContracts = TacSimEconomyParsers.ParseActiveContractsLines(echoLines);
            var sortieBoard = TacSimSortieParsers.ParseSortieBoardLines(echoLines);
            var salvageDesk = TacSimEconomyParsers.ParseSalvageDeskLines(echoLines);
            ParsedJobCardCount = cards.Count;
            ParsedActiveCrewCount = activeCrew.Count;
            ParsedPassengerCount = passengers.Count;
            ParsedActiveContractCount = activeContracts.Count;
            LatestSortieBoard = sortieBoard;
            LatestSalvageDesk = salvageDesk;
            SalvageDeskSummarySnapshot = string.Empty;
            int totalCards = cards.Count + activeCrew.Count + passengers.Count + activeContracts.Count
                + (sortieBoard.HasData ? 1 : 0)
                + (salvageDesk.HasData ? 1 : 0);
            if (_jobCardsRoot == null || _jobCardsPanel == null) return;
            if (totalCards == 0)
            {
                // Review B-205: Clear Wave NS job board snapshots & filter button on empty board.
                JobsSynergySummarySnapshot = string.Empty;
                FirstJobCardTextSnapshot = string.Empty;
                JobsCardsSummarySnapshot = string.Empty;
                TakeableJobCountSnapshot = 0;
                VisibleJobCardCountSnapshot = 0;
                FirstJobPrimaryInteractableSnapshot = false;
                FirstJobPrimaryLabelSnapshot = string.Empty;
                RefreshJobsTakeableFilterVisuals();
                UpdateJobsVerticalLayout();
                return;
            }

            _jobCardsPanel.SetActive(true);
            UpdateJobsVerticalLayout();

            // Wave OA: Salvage Claims Desk, Legal Recovery Actions & Restored Hull Dealership
            if (salvageDesk.HasData)
            {
                var salvSb = new List<string>();
                if (!string.IsNullOrEmpty(salvageDesk.BlackBoxLines))
                {
                    string bbTxt = $"[BLACK BOX: {salvageDesk.BlackBoxHullName}] {salvageDesk.BlackBoxLines}";
                    salvSb.Add(bbTxt);
                    var bbCard = CreateCardRow(_jobCardsRoot, "SalvageBlackBoxCard", new Color(0.10f, 0.28f, 0.30f, 0.95f), 40f);
                    var bbLbl = CreateText(bbCard.transform, bbTxt, 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.84f, 0.98f, 1f));
                    SetRect(bbLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }
                if (!string.IsNullOrEmpty(salvageDesk.BuyPreviewSummary))
                {
                    string bpTxt = $"[SALE QUOTE] {salvageDesk.BuyPreviewSummary}";
                    salvSb.Add(bpTxt);
                    var bpCard = CreateCardRow(_jobCardsRoot, "SalvageBuyPreviewCard", new Color(0.14f, 0.30f, 0.20f, 0.95f), 38f);
                    var bpLbl = CreateText(bpCard.transform, bpTxt, 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.88f, 1f, 0.88f));
                    SetRect(bpLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }
                if (!string.IsNullOrEmpty(salvageDesk.LatestNotice))
                    salvSb.Add(salvageDesk.LatestNotice);

                for (int h = 0; h < salvageDesk.ForSaleHulls.Count; h++)
                {
                    var hull = salvageDesk.ForSaleHulls[h];
                    string hid = hull.HullId;
                    string previewCmd = TacSimEconomyParsers.FormatSalvageBuyCommand(hull.HullRef, false);
                    string buyCmd = TacSimEconomyParsers.FormatSalvageBuyCommand(hull.HullRef, true);
                    salvSb.Add($"Used {hull.HullRef} {hull.HullName} {hull.PriceText}");
                    var hc = CreateCardRow(_jobCardsRoot, $"SalvageForSale_{hid}", new Color(0.08f, 0.26f, 0.24f, 0.95f), 44f);
                    var hl = CreateText(hc.transform,
                        $"[USED HULL {hull.HullRef}] {hull.HullName} · {hull.House} @ {hull.Port} · {hull.PriceText}",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(hl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-132f, -2f));
                    var buyBtn = CreateConfirmButton(
                        hc.transform,
                        $"salvage_buy_{hid}",
                        "BUY HULL",
                        "CONFIRM BUY",
                        new Color(0.14f, 0.50f, 0.36f),
                        onFirstClickPreview: () => _emitCommand?.Invoke(previewCmd),
                        onConfirmed: () => _emitCommand?.Invoke(buyCmd));
                    SetRect(buyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-124f, 5f), new Vector2(-8f, -5f));
                }

                for (int c = 0; c < salvageDesk.Claims.Count; c++)
                {
                    var claim = salvageDesk.Claims[c];
                    string cid = claim.HullId;
                    string cref = claim.HullRef;
                    string stageTag = claim.IsFiled ? $"CLAIM #{claim.ContractId} ({claim.ContestCount}c)" : "CLAIM OWED";
                    salvSb.Add($"Claim {cref} {stageTag} {claim.RolesText}");
                    var cc = CreateCardRow(_jobCardsRoot, $"SalvageClaim_{cid}",
                        claim.IsFiled ? new Color(0.22f, 0.16f, 0.28f, 0.95f) : new Color(0.24f, 0.20f, 0.12f, 0.95f), 46f);
                    var cl = CreateText(cc.transform,
                        $"[{stageTag}] {cref} {claim.HullName} · {claim.Site} ({claim.Carrier}) · {claim.RolesText}",
                        10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(cl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-228f, -2f));

                    var insBtn = CreateButton(cc.transform, "INSPECT", new Color(0.18f, 0.34f, 0.48f),
                        () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatSalvageInspectCommand(cref)));
                    SetRect(insBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-222f, 5f), new Vector2(-148f, -5f));

                    if (claim.IsCustodian && !claim.IsFiled)
                    {
                        var fileBtn = CreateConfirmButton(
                            cc.transform,
                            $"salvage_claim_{cid}",
                            "FILE CLAIM",
                            "CONFIRM CLAIM",
                            new Color(0.14f, 0.48f, 0.36f),
                            onFirstClickPreview: () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatSalvageClaimCommand(cref, false)),
                            onConfirmed: () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatSalvageClaimCommand(cref, true)));
                        SetRect(fileBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-142f, 5f), new Vector2(-8f, -5f));
                    }
                    else if (claim.IsFiled)
                    {
                        string groundSnap = _salvageContestGround;
                        var contBtn = CreateConfirmButton(
                            cc.transform,
                            $"salvage_contest_{cid}",
                            string.IsNullOrEmpty(groundSnap) ? "CONTEST" : $"CONTEST:{groundSnap.ToUpperInvariant()}",
                            "CONFIRM CONTEST",
                            new Color(0.54f, 0.22f, 0.16f),
                            onFirstClickPreview: () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatSalvageContestCommand(cref, _salvageContestGround, false)),
                            onConfirmed: () => _emitCommand?.Invoke(TacSimEconomyParsers.FormatSalvageContestCommand(cref, _salvageContestGround, true)));
                        SetRect(contBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-142f, 5f), new Vector2(-8f, -5f));
                    }
                }

                // Wave OA: Salvage Retrieval, Authority, Consent & Contest Ground toolbar
                var sRow = CreateCardRow(_jobCardsRoot, "SalvageActionComposerRow", new Color(0.10f, 0.16f, 0.24f, 0.94f), 40f);
                var sHlg = sRow.AddComponent<HorizontalLayoutGroup>();
                sHlg.spacing = 4f;
                sHlg.padding = new RectOffset(6, 6, 4, 4);
                sHlg.childControlWidth = true;
                sHlg.childControlHeight = true;
                sHlg.childForceExpandWidth = true;
                string prevTgt = _salvageTargetInput != null ? _salvageTargetInput.text : string.Empty;
                string prevWho = _salvageWhoOrPortInput != null ? _salvageWhoOrPortInput.text : string.Empty;
                string prevFee = _salvageFeeInput != null ? _salvageFeeInput.text : string.Empty;
                _salvageTargetInput = CreateMiniInput(sRow.transform, "#hull / site/blk", prevTgt);
                _salvageWhoOrPortInput = CreateMiniInput(sRow.transform, "Who / Port", prevWho);
                _salvageFeeInput = CreateMiniInput(sRow.transform, "Fee cr", prevFee);
                CreateButton(sRow.transform, string.IsNullOrEmpty(_salvageContestGround) ? "Ground: Auto" : $"Ground: {_salvageContestGround}", new Color(0.24f, 0.26f, 0.42f), () =>
                {
                    _salvageContestGround = _salvageContestGround switch
                    {
                        "" => "recovery",
                        "recovery" => "procedure",
                        "procedure" => "right",
                        _ => ""
                    };
                    RebuildJobCards(_lastJobsEchoLines);
                });
                CreateConfirmButton(
                    sRow.transform,
                    "salvage_retrieve_post",
                    "RETRIEVE",
                    "CONFIRM RET",
                    new Color(0.18f, 0.42f, 0.48f),
                    onFirstClickPreview: () =>
                    {
                        int? fee = int.TryParse(_salvageFeeInput?.text?.Trim(), out int fv) && fv > 0 ? fv : (int?)null;
                        string cmd = TacSimEconomyParsers.FormatSalvageRetrieveCommand(_salvageTargetInput?.text, _salvageWhoOrPortInput?.text, fee, false);
                        if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                    },
                    onConfirmed: () =>
                    {
                        int? fee = int.TryParse(_salvageFeeInput?.text?.Trim(), out int fv) && fv > 0 ? fv : (int?)null;
                        string cmd = TacSimEconomyParsers.FormatSalvageRetrieveCommand(_salvageTargetInput?.text, _salvageWhoOrPortInput?.text, fee, true);
                        if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                    });
                CreateConfirmButton(
                    sRow.transform,
                    "salvage_authorize",
                    "AUTHORIZE",
                    "CONFIRM AUTH",
                    new Color(0.16f, 0.44f, 0.34f),
                    onFirstClickPreview: () =>
                    {
                        string cmd = TacSimEconomyParsers.FormatSalvageAuthorizeCommand(_salvageTargetInput?.text, _salvageWhoOrPortInput?.text, null, false);
                        if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                    },
                    onConfirmed: () =>
                    {
                        string cmd = TacSimEconomyParsers.FormatSalvageAuthorizeCommand(_salvageTargetInput?.text, _salvageWhoOrPortInput?.text, null, true);
                        if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                    });
                SalvageDeskSummarySnapshot = string.Join(" | ", salvSb);
            }

            // Wave K: Sortie Roster & Launch Board cards (drafts, preflight lights, slot launch/seat/recover)
            if (sortieBoard.HasData)
            {
                if (sortieBoard.ActiveDraftId > 0 && sortieBoard.ActivationRev > 0)
                {
                    Color hdrBg = sortieBoard.DepartureBlocked || sortieBoard.BerthReady == false || sortieBoard.ReservationsOk == false
                        ? new Color(0.32f, 0.14f, 0.16f, 0.94f)
                        : new Color(0.10f, 0.22f, 0.34f, 0.95f);
                    var shCard = CreateCardRow(_jobCardsRoot, "SortieActiveCard", hdrBg, 46f);
                    string resTag = sortieBoard.ReservationsOk.HasValue ? (sortieBoard.ReservationsOk.Value ? "RES OK" : "RES STALE") : "ROSTER";
                    string berthTag = sortieBoard.BerthReady.HasValue ? (sortieBoard.BerthReady.Value ? "BERTH OK" : "NO BERTH") : string.Empty;
                    var shLbl = CreateText(shCard.transform,
                        $"[SORTIE DRAFT #{sortieBoard.ActiveDraftId} r{sortieBoard.ActivationRev}] {sortieBoard.DutyLabel} · {resTag} {berthTag}",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(shLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-206f, -2f));
                    string pfCmd = sortieBoard.PreflightCommand;
                    string laCmd = sortieBoard.LaunchAllCommand;
                    var pfBtn = CreateButton(shCard.transform, "PREFLIGHT", new Color(0.20f, 0.38f, 0.54f), () => _emitCommand?.Invoke(pfCmd));
                    SetRect(pfBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-198f, 5f), new Vector2(-104f, -5f));
                    var laBtn = CreateButton(shCard.transform, "LAUNCH ALL", new Color(0.14f, 0.50f, 0.34f), () => _emitCommand?.Invoke(laCmd));
                    SetRect(laBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 5f), new Vector2(-8f, -5f));
                }

                for (int s = 0; s < sortieBoard.Slots.Count; s++)
                {
                    var slot = sortieBoard.Slots[s];
                    string phaseLow = (slot.FlightPhase ?? string.Empty).ToLowerInvariant();
                    bool canRecover = phaseLow.Contains("field") || phaseLow.Contains("launched");
                    var sc = CreateCardRow(_jobCardsRoot, $"SortieSlot_{slot.Slot}", new Color(0.08f, 0.16f, 0.26f, 0.94f), 42f);
                    string readyInfo = !string.IsNullOrEmpty(slot.FlightPhase)
                        ? slot.FlightPhase
                        : (slot.PersonnelStatus ?? slot.UnitCondition ?? string.Empty);
                    var sl = CreateText(sc.transform,
                        $"[SLOT {slot.Slot}] Unit {slot.UnitId} ({slot.ControllerKind.ToUpperInvariant()} {slot.ControllerId}) · {readyInfo}",
                        11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
                    SetRect(sl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-196f, -2f));
                    if (!string.IsNullOrEmpty(slot.SeatCommand) && (slot.ControllerKind == "npc" || slot.NeedsNpcSeat))
                    {
                        string seatCmd = slot.SeatCommand;
                        var stBtn = CreateButton(sc.transform, "SEAT NPC", new Color(0.24f, 0.36f, 0.52f), () => _emitCommand?.Invoke(seatCmd));
                        SetRect(stBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 5f), new Vector2(-98f, -5f));
                    }
                    if (canRecover && !string.IsNullOrEmpty(slot.RecoverCommand))
                    {
                        string recCmd = slot.RecoverCommand;
                        var rcBtn = CreateButton(sc.transform, "RECOVER", new Color(0.54f, 0.36f, 0.12f), () => _emitCommand?.Invoke(recCmd));
                        SetRect(rcBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-92f, 5f), new Vector2(-8f, -5f));
                    }
                    else if (!string.IsNullOrEmpty(slot.LaunchCommand))
                    {
                        string lnCmd = slot.LaunchCommand;
                        var lnBtn = CreateButton(sc.transform, "LAUNCH", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(lnCmd));
                        SetRect(lnBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-92f, 5f), new Vector2(-8f, -5f));
                    }
                }

                for (int d = 0; d < sortieBoard.Drafts.Count; d++)
                {
                    var draft = sortieBoard.Drafts[d];
                    string actMining = draft.ActivateMiningCommand;
                    string actCombat = draft.ActivateCombatCommand;
                    var dc = CreateCardRow(_jobCardsRoot, $"SortieDraft_{draft.DraftId}", new Color(0.09f, 0.15f, 0.28f, 0.94f), 42f);
                    var dl = CreateText(dc.transform,
                        $"[DRAFT #{draft.DraftId} r{draft.Revision}] Organizer #{draft.OrganizerId}",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(dl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-206f, -2f));
                    var mBtn = CreateButton(dc.transform, "MINING", new Color(0.16f, 0.46f, 0.38f), () => _emitCommand?.Invoke(actMining));
                    SetRect(mBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-198f, 5f), new Vector2(-104f, -5f));
                    var cBtn = CreateButton(dc.transform, "COMBAT", new Color(0.48f, 0.24f, 0.18f), () => _emitCommand?.Invoke(actCombat));
                    SetRect(cBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 5f), new Vector2(-8f, -5f));
                }
            }

            for (int i = 0; i < activeContracts.Count; i++)
            {
                var c = activeContracts[i];
                Color bg = c.IsUrgentOrActive ? new Color(0.08f, 0.25f, 0.24f, 0.95f) : new Color(0.08f, 0.16f, 0.26f, 0.94f);
                var card = CreateCardRow(_jobCardsRoot, $"ContractCard_{c.Kind}_{c.ContractId}", bg, 46f);
                var lbl = CreateText(card.transform,
                    $"[{c.Kind.ToUpperInvariant()} {c.ContractId}] {c.Title}\nStatus: {c.Stage}",
                    11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.92f, 0.98f, 1f));
                bool hasPrimary = !string.IsNullOrEmpty(c.PrimaryCommand);
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(hasPrimary ? -154f : -10f, -2f));
                if (hasPrimary)
                {
                    string cmd = c.PrimaryCommand;
                    Color btnCol = c.PrimaryLabel.Contains("WITHDRAW") || c.PrimaryLabel.Contains("CANCEL")
                        ? new Color(0.46f, 0.20f, 0.22f)
                        : new Color(0.14f, 0.52f, 0.36f);
                    var btn = CreateButton(card.transform, c.PrimaryLabel, btnCol, () => _emitCommand?.Invoke(cmd));
                    SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-146f, 5f), new Vector2(-8f, -5f));
                }
            }

            for (int i = 0; i < activeCrew.Count; i++)
            {
                var c = activeCrew[i];
                string boardCmd = c.BoardCommand;
                string unseatCmd = c.UnseatCommand;
                string dischargeCmd = c.DischargeCommand;
                var card = CreateCardRow(_jobCardsRoot, $"ActiveCrewCard_{i}", new Color(0.08f, 0.22f, 0.28f, 0.95f), 48f);
                string wageTail = !string.IsNullOrEmpty(c.WageSummary) ? $"\n{c.WageSummary}" : string.Empty;
                var lbl = CreateText(card.transform,
                    $"[HIRED CREW {c.NpcId}] {c.RoleSummary}{wageTail}",
                    11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.90f, 0.98f, 1f));
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-274f, -2f));

                var boardBtn = CreateButton(card.transform, "BOARD", new Color(0.14f, 0.50f, 0.36f), () => _emitCommand?.Invoke(boardCmd));
                SetRect(boardBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-268f, 6f), new Vector2(-186f, -6f));

                var unseatBtn = CreateButton(card.transform, "UNSEAT", new Color(0.24f, 0.36f, 0.50f), () => _emitCommand?.Invoke(unseatCmd));
                SetRect(unseatBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-180f, 6f), new Vector2(-100f, -6f));

                var disBtn = CreateButton(card.transform, "DISCHARGE", new Color(0.46f, 0.18f, 0.20f), () => _emitCommand?.Invoke(dischargeCmd));
                SetRect(disBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-94f, 6f), new Vector2(-8f, -6f));
            }

            for (int i = 0; i < passengers.Count; i++)
            {
                var p = passengers[i];
                string boardCmd = p.BoardCommand;
                string cancelCmd = p.CancelCommand;
                Color bg = p.Phase == "aboard" ? new Color(0.08f, 0.26f, 0.20f, 0.95f) : new Color(0.12f, 0.18f, 0.28f, 0.95f);
                var card = CreateCardRow(_jobCardsRoot, $"PassengerCard_{i}", bg, 46f);
                var lbl = CreateText(card.transform,
                    $"[PASSENGER] {p.TravelerName} -> {p.Destination} ({p.FareText})\nStatus: {p.StatusText} · Hull: {p.HullName}",
                    11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.92f, 0.96f, 1f));
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-224f, -2f));

                if (p.CanBoard)
                {
                    var pBoardBtn = CreateButton(card.transform, "BOARD PASSENGER", new Color(0.14f, 0.52f, 0.36f), () => _emitCommand?.Invoke(boardCmd));
                    SetRect(pBoardBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-218f, 5f), new Vector2(-96f, -5f));
                }
                if (p.CanCancel)
                {
                    var pCanBtn = CreateButton(card.transform, "CANCEL", new Color(0.44f, 0.18f, 0.20f), () => _emitCommand?.Invoke(cancelCmd));
                    SetRect(pCanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-90f, 5f), new Vector2(-8f, -5f));
                }
            }

            JobsSynergySummarySnapshot = string.Empty;
            FirstJobCardTextSnapshot = string.Empty;
            JobsCardsSummarySnapshot = string.Empty;
            var trade = _resolveTradeState != null ? _resolveTradeState() : null;
            string selectedPort = _resolveSelectedPort != null ? _resolveSelectedPort() : string.Empty;
            string bestCargoPort = string.Empty;
            int freeHoldTonnes = 0;
            long? freeHoldKg = null;
            long? freeHoldL = null;
            long? freeTankKg = null;
            int? freeStoresDays = null;
            bool hasHoldCap = false;
            long availCreditsMinor = 0L;
            bool hasKnownBalance = false;
            string hullClass = string.Empty;
            string hullUnit = string.Empty;
            // Review B-158: Escort accept strictly requires `#<u32>` dbref — NEVER fall back to `ShipHullName`.
            string activeHullRef = trade != null
                ? (trade.ShipHullId ?? string.Empty)
                : (_resolveEscortHullRef != null ? (_resolveEscortHullRef() ?? string.Empty) : string.Empty);
            if (string.IsNullOrWhiteSpace(activeHullRef) && _resolveEscortHullRef != null)
                activeHullRef = _resolveEscortHullRef() ?? string.Empty;
            if (trade != null)
            {
                if (trade.TryEstimateBestDestinationCargoPayout(out string bestPortId, out _))
                    bestCargoPort = bestPortId;
                // Review B-174: Require authoritative stowage before claiming hold room (never phantom 100t when ship: null).
                if (trade.HasAuthoritativeStowage && trade.HoldMassLimitKg > 0L)
                {
                    hasHoldCap = true;
                    long fKg = Math.Max(0L, trade.HoldMassLimitKg - trade.HoldMassKg);
                    freeHoldKg = fKg;
                    freeHoldTonnes = (int)(fKg / 1000L);
                    if (trade.HoldVolumeLimitL > 0L)
                        freeHoldL = Math.Max(0L, trade.HoldVolumeLimitL - trade.HoldVolumeL);
                    if (trade.TankLimitTonnes > 0)
                        freeTankKg = Math.Max(0L, (long)(trade.TankLimitTonnes - trade.TankTonnes) * 1000L);
                    if (trade.StoresLimitCrewDays > 0)
                        freeStoresDays = Math.Max(0, trade.StoresLimitCrewDays - trade.StoresCrewDays);
                }
                availCreditsMinor = trade.CreditsMinor;
                hasKnownBalance = trade.HasCreditBalance;
                hullClass = trade.ShipHullClass ?? string.Empty;
                hullUnit = trade.ShipUnitId ?? string.Empty;
            }
            var rankedJobs = TacSimEconomyParsers.EvaluateAndRankJobCards(
                cards,
                selectedPort,
                bestCargoPort,
                freeHoldTonnes,
                hasHoldCap,
                availCreditsMinor,
                out string synergySummary,
                null,
                hasKnownBalance: hasKnownBalance,
                freeHoldKg: freeHoldKg,
                freeHoldL: freeHoldL,
                freeTankKg: freeTankKg,
                freeStoresDays: freeStoresDays,
                hullClass: hullClass,
                hullUnit: hullUnit,
                activeHullRef: activeHullRef,
                resolveGoodSpec: trade != null
                    ? (Func<string, (double massKg, double volumeL, string stowage)>)(g =>
                    {
                        var def = trade.FindGoodByNameOrCode(g);
                        return def != null
                            ? (def.MassKgPerUnit, def.VolumeLPerUnit, def.Stowage ?? string.Empty)
                            : (0.0, 0.0, string.Empty);
                    })
                    : null);
            int takeableCount = 0;
            for (int ti = 0; ti < rankedJobs.Count; ti++)
            {
                if (rankedJobs[ti].Economics.IsTakeable) takeableCount++;
            }
            TakeableJobCountSnapshot = takeableCount;
            RefreshJobsTakeableFilterVisuals();

            var displayJobs = _jobsTakeableOnly
                ? rankedJobs.FindAll(r => r.Economics.IsTakeable)
                : rankedJobs;
            VisibleJobCardCountSnapshot = displayJobs.Count;
            FirstJobPrimaryInteractableSnapshot = true;
            FirstJobPrimaryLabelSnapshot = string.Empty;

            JobsSynergySummarySnapshot = synergySummary;
            if (!string.IsNullOrEmpty(synergySummary))
            {
                var synCard = CreateCardRow(_jobCardsRoot, "JobsSynergySummaryCard", new Color(0.08f, 0.30f, 0.22f, 0.96f), 32f);
                var synLbl = CreateText(synCard.transform, synergySummary, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.66f, 1f, 0.84f));
                SetRect(synLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
            }

            var jobSummarySb = new StringBuilder();
            for (int i = 0; i < displayJobs.Count; i++)
            {
                var job = displayJobs[i].Card;
                var econ = displayJobs[i].Economics;
                // Review B-14: Substitute `<hull>` with active hull ref and never emit literal `<` or `>`.
                string capCmd = TacSimEconomyParsers.ResolveJobCommandWithHull(job.PrimaryCommand, activeHullRef);
                bool missingHull = string.IsNullOrEmpty(capCmd) &&
                    job.PrimaryCommand.IndexOf("<hull>", StringComparison.OrdinalIgnoreCase) >= 0;
                bool overHold = econ.HasHoldCheck && !econ.FitsHold;
                bool shortBond = econ.HasBondCheck && !econ.AffordsBond;
                bool takeable = econ.IsTakeable && !string.IsNullOrEmpty(capCmd);
                Color cardBg = !takeable
                    ? new Color(0.30f, 0.19f, 0.09f, 0.95f)
                    : (econ.IsRouteSynergy
                        ? new Color(0.08f, 0.25f, 0.20f, 0.96f)
                        : new Color(0.08f, 0.16f, 0.25f, 0.94f));
                var card = CreateCardRow(_jobCardsRoot, $"JobCard_{i}", cardBg, 46f);
                string bondClause = !string.IsNullOrEmpty(job.BondText) ? $" · Bond {job.BondText}" : string.Empty;
                string bondFitClause = econ.HasBondCheck && !string.IsNullOrEmpty(econ.BondFitText) ? $" · {econ.BondFitText}" : string.Empty;
                string synTag = econ.IsRouteSynergy ? "[ROUTE SYNERGY] " : string.Empty;
                string yieldClause = econ.PayPerTonneCr > 0 ? $" · {econ.PayPerTonneCr}cr/t" : string.Empty;
                string fitClause = econ.HasHoldCheck && !string.IsNullOrEmpty(econ.HoldFitText) ? $" · {econ.HoldFitText}" : string.Empty;
                string cardText = $"{synTag}[{job.Kind.ToUpperInvariant()}] {job.Subject}\nPays {job.PayText}{yieldClause}{fitClause}{bondFitClause}{bondClause} · {job.TermText} · {job.Poster}";
                if (i == 0) FirstJobCardTextSnapshot = cardText;
                if (jobSummarySb.Length > 0) jobSummarySb.Append("\n");
                jobSummarySb.Append(cardText);
                var lbl = CreateText(card.transform,
                    cardText,
                    11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-148f, -2f));
                string btnLabel = missingHull
                    ? "NEED HULL"
                    : (!econ.IsTakeable
                        ? (overHold ? "OVER HOLD" : "SHORT BOND")
                        : job.PrimaryLabel);
                Color btnCol = takeable ? new Color(0.14f, 0.48f, 0.34f) : new Color(0.42f, 0.22f, 0.18f);
                var btn = CreateButton(card.transform, btnLabel, btnCol, () =>
                {
                    if (takeable && !string.IsNullOrEmpty(capCmd)) _emitCommand?.Invoke(capCmd);
                });
                btn.interactable = takeable;
                if (i == 0)
                {
                    FirstJobPrimaryInteractableSnapshot = takeable;
                    FirstJobPrimaryLabelSnapshot = btnLabel;
                }
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-140f, 5f), new Vector2(-8f, -5f));
            }
            JobsCardsSummarySnapshot = jobSummarySb.ToString();
        }

        private void RebuildIndustryOrderCards(IReadOnlyList<string> echoLines)
        {
            ClearCardsContainer(_industryOrderCardsRoot, _industryOrderCardsPanel);
            var orders = TacSimEconomyParsers.ParseIndustryOrderLines(echoLines, out string slotsSummary);
            var bay = TacSimEconomyParsers.ParseBayLines(echoLines);
            var core = TacSimEconomyParsers.ParseCoreLines(echoLines);
            var latestQuote = TacSimEconomyParsers.ParseLatestIndustryQuote(echoLines);
            var commissioned = TacSimEconomyParsers.ParseLatestCommissionedHull(echoLines);
            var privateAsk = TacSimEconomyParsers.ParseLatestPrivateAskNotice(echoLines);
            var facWo = TacSimEconomyParsers.ParseFacilityWorkOrderLines(echoLines);
            var extDesk = TacSimEconomyParsers.ParseExtractionDeskLines(echoLines);
            var wrkDesk = TacSimEconomyParsers.ParseWreckAndLedgerLines(echoLines);
            var autoDesk = TacSimEconomyParsers.ParseAutonomyAndCaptivesLines(echoLines);
            var corridorDesk = TacSimEconomyParsers.ParseCorridorAtlasAndClockLines(echoLines);
            var mindMktDesk = TacSimEconomyParsers.ParseMindMarketLines(echoLines);
            var sortiePlanDesk = TacSimEconomyParsers.ParseSortiePlanningAndStationLines(echoLines);
            var journeyMindDesk = TacSimEconomyParsers.ParseJourneyAndMindWorkshopLines(echoLines);
            var recoveryDesk = TacSimEconomyParsers.ParseRecoveryAndContactsLines(echoLines);
            var campaignDesk = TacSimEconomyParsers.ParseCampaignForcesAndOpsLines(echoLines);
            ParsedIndustryOrderCount = orders.Count;
            LatestBayReport = bay;
            LatestCoreDesk = core;
            LatestIndustryQuote = latestQuote;
            LatestCommissionedHull = commissioned;
            LatestPrivateAskNotice = privateAsk;
            LatestFacilityWorkOrders = facWo;
            FacilityWorkOrderSummarySnapshot = string.Empty;
            LatestExtractionDesk = extDesk;
            ExtractionDeskSummarySnapshot = string.Empty;
            LatestWreckAndLedger = wrkDesk;
            WreckAndLedgerSummarySnapshot = string.Empty;
            LatestAutonomyDesk = autoDesk;
            AutonomySummarySnapshot = string.Empty;
            LatestCorridorAtlas = corridorDesk;
            CorridorAtlasSummarySnapshot = string.Empty;
            LatestMindMarket = mindMktDesk;
            MindMarketSummarySnapshot = string.Empty;
            LatestSortiePlanning = sortiePlanDesk;
            SortiePlanningSummarySnapshot = string.Empty;
            LatestJourneyWorkshop = journeyMindDesk;
            JourneyWorkshopSummarySnapshot = string.Empty;
            _journeyCommitPlannedBtn = null;
            _mindCompleteReserveFileBtn = null;
            _mindProvingReportNextBtn = null;
            _mindProvingCancelBtns.Clear();
            _mindProvingForgetBtns.Clear();
            LatestRecoveryAndContacts = recoveryDesk;
            RecoveryAndContactsSummarySnapshot = string.Empty;
            _recoveryLoanerLeaseBtn = null;
            _recoveryLoanerReturnBtn = null;
            _envelopeAckBtns.Clear();
            LatestCampaignForcesOps = campaignDesk;
            CampaignForcesOpsSummarySnapshot = string.Empty;
            _opCardActivateBtns.Clear();
            _opCardConcedeBtns.Clear();
            _formationCardDetachBtns.Clear();
            _sortieConsentAcceptBtn = null;
            _sortieConsentReadyBtn = null;
            _sortieConsentDeclineBtn = null;
            _sortieRosterDeactivateBtn = null;
            _stationDrivingReleaseBtn = null;
            _stationDrivingCancelBtn = null;
            _mindDetailPayBtn = null;
            _mindDetailCompleteBtn = null;
            _mindDetailRefundBtn = null;
            _mindRenewPayBtn = null;
            _mindRenewDeclineBtn = null;
            _mindPrivateAcceptBtns.Clear();
            _acceptVendorCustodyBtn = null;
            _inspectVendorCustodyBtn = null;
            _rulesPackNextPageBtn = null;
            _captiveReleaseBtns.Clear();
            _cabFocusBtn = null;
            _cabHandoffBtn = null;
            _acceptRigLoansBtn = null;
            _facReclaimBtns.Clear();
            _woSubmitBtns.Clear();
            _woDeliverBtns.Clear();
            _woRestampBtns.Clear();
            _woCancelBtns.Clear();
            _bomBookQuotedBtn = null;
            _stowCommissionedBtn = null;
            _takePrivateAskBtn = null;
            _firstOrderShortfallBuyBtns.Clear();
            _bayJobToggleBtns.Clear();
            _bayStripCompBtns.Clear();
            _selectedBayWorkTokens.Clear();
            _bayOrderSelectedBtn = null;
            _bayTriageFlightBtn = null;
            _bayTriageCombatBtn = null;
            _bayTriageAllBtn = null;
            _bayTriageClearBtn = null;
            _bayTriageBudgetLbl = null;
            LatestBayTriagePlan = null;
            BayTriageBudgetSnapshot = string.Empty;
            _refiningQuoteBtns.Clear();
            _refiningOrderBtns.Clear();
            _corridorOppRulesBtns.Clear();
            _corridorOppPlotBtns.Clear();
            _orePipelineStage1QuoteBtns.Clear();
            _orePipelineStage1OrderBtns.Clear();
            _orePipelineStage2QuoteBtns.Clear();
            _bomShortfallQuoteBtns.Clear();
            _bomQuoteRecipeBtn = null;
            _bomOrderRecipeBtn = null;
            _circuitQuoteOutBtns.Clear();
            _circuitRulesBtns.Clear();
            _circuitPlotBtns.Clear();
            _buyoutRefreshBtn = null;
            _buyoutSignBtn = null;
            LatestBayStripVsRepairPlan = null;
            _bayStripAdvisorBtns.Clear();
            _refitPartFitBtns.Clear();
            _refitPartBuyBtns.Clear();
            _refitPartCraftBtns.Clear();
            _miningClaimsRefreshBtn = null;
            _miningClaimPlotBtn = null;
            _miningClaimRenewBtn = null;
            _miningOreSurveyBtns.Clear();
            _miningOreCycleBtns.Clear();
            _miningOreSmeltBtns.Clear();
            _munitionsBayRearmBtn = null;
            _munitionsBuyBtns.Clear();
            _munitionsCraftBtns.Clear();
            _cargoSellLocalBtns.Clear();
            _cargoRefineBtns.Clear();
            _cargoPlotHaulBtns.Clear();
            _lockerCheckBtn = null;
            _lockerOpenBtn = null;
            _lockerDebtsBtn = null;
            _queueRefreshWorksBtn = null;
            _queueRefreshYardBtn = null;
            _queuePriorityActionBtn = null;
            _queueShortfallQuoteBtns.Clear();
            _mmSpreadDepthBtns.Clear();
            _mmSpreadHistoryBtns.Clear();
            _preflightQuoteFuelBtn = null;
            _preflightQuoteStoresBtn = null;
            _preflightInspectBayBtn = null;
            _preflightRearmBtn = null;
            _preflightPlotBtn = null;
            _solvencyRefreshDebtsBtn = null;
            _solvencyPayPriorityBtn = null;
            _cargoMixPlotBtn = null;
            _cargoMixRefreshJobsBtn = null;
            _cargoMixQuoteBtns.Clear();
            _stackedJobActionBtns.Clear();
            _facRouterRefreshFacBtn = null;
            _facRouterRefreshWoBtn = null;
            _facRouterPriorityBtn = null;
            _facRouterShowBtns.Clear();
            _salvageRefreshClaimsBtn = null;
            _salvageRefreshForSaleBtn = null;
            _salvageClaimFileBtns.Clear();
            _salvageClaimBoxBtns.Clear();
            _salvageHullPreviewBtns.Clear();
            _salvageHullBuyBtns.Clear();
            _triLoopQuoteBtns.Clear();
            _triLoopPlotBtns.Clear();
            _triLoopRulesBtns.Clear();
            _histScanBtns.Clear();
            _histSignalRefreshBtn = null;
            _histSignalDepthBtn = null;
            _histSignalBuyDipBtn = null;
            _histSignalSellPeakBtn = null;
            _payrollRefreshCrewBtn = null;
            _payrollRefreshPassagesBtn = null;
            _payrollBoardPaxBtn = null;
            _payrollTopUpStoresBtn = null;
            _coreUpgradeRefreshShopBtn = null;
            _coreUpgradeRefreshOffersBtn = null;
            _coreUpgradeCheckEndUserBtn = null;
            _coreUpgradeApplyEndUserBtn = null;
            _coreUpgradeQuoteTradeInBtn = null;
            _coreUpgradeConfirmTradeInBtn = null;
            _coreUpgradePreviewFitBtn = null;
            _coreUpgradeTierQuoteBtns.Clear();
            _coreUpgradeTierOrderBtns.Clear();
            _rigCycleDepositsBtn = null;
            _rigCycleClaimsBtn = null;
            _rigCycleBayOutBtn = null;
            _rigCycleAcceptLoanBtn = null;
            _rigCycleSurveyBtns.Clear();
            _rigCycleRunBtns.Clear();
            _fleetReadinessAssetsBtn = null;
            _fleetReadinessBayBtn = null;
            _fleetReadinessMindBtn = null;
            _fleetReadinessRearmBtn = null;
            _fleetReadinessUnsealPreviewBtn = null;
            _fleetReadinessUnsealConfirmBtn = null;
            _fleetReadinessReturnLoanerBtn = null;
            _personalBookMineBtn = null;
            _personalBookOrdersBtn = null;
            _personalBookDepthBtns.Clear();
            _personalBookWithdrawBtns.Clear();
            _baleInspectBayBtn = null;
            _baleTakeBerthBtn = null;
            _baleReturnBtn = null;
            _baleQuoteAlloysBtn = null;
            _baleQuotePartsBtn = null;
            _baleCraftAlloysBtn = null;
            _baleCraftPartsBtn = null;
            _mindEconHoldingsBtn = null;
            _mindEconBrowseBtn = null;
            _mindEconPriorityBtn = null;
            _contractPortHaulsBtn = null;
            _contractPortEscortsBtn = null;
            _contractPortFindEscortBtn = null;
            _contractPortPriorityBtn = null;
            _contractPortCorridorRulesBtn = null;
            _treasuryLiqAccountsBtn = null;
            _treasuryLiqApprovalsBtn = null;
            _treasuryLiqObligationsBtn = null;
            _treasuryLiqPriorityBtn = null;
            _wreckLogScanBtn = null;
            _wreckLogVaultsBtn = null;
            _wreckLogInspectDestBtn = null;
            _wreckLogListLotsBtns.Clear();
            _variantRefitBayBtn = null;
            _variantRefitProspectorBtn = null;
            _variantRefitStandardBtn = null;
            _journeyAdvRefreshBtn = null;
            _journeyAdvShowBtn = null;
            _journeyAdvCommitBtn = null;
            _spreadMatrixRefreshBtn = null;
            _spreadMatrixDepthBtns.Clear();
            _spreadMatrixSourceBtns.Clear();
            _supplyChainTopActionBtn = null;
            _supplyChainMaterialBtns.Clear();
            _claimReserveRefreshBtn = null;
            _claimReserveTopActionBtn = null;
            _claimReserveRenewCommitBtn = null;
            _loopAutopilotOrdersBtn = null;
            _loopAutopilotResumeBtn = null;
            _loopAutopilotQueueAllBtn = null;
            _netWorthDebtsBtn = null;
            _netWorthLockerBtn = null;
            _netWorthMineBtn = null;
            _netWorthAccountsBtn = null;
            _refitCashflowBayBtn = null;
            _refitCashflowOrderBatchBtn = null;
            _tariffAuditBayBtn = null;
            _tariffAuditAltBtn = null;
            _depthSlipRefreshBtn = null;
            _depthSlipSafeBuyBtn = null;
            _hullSmeltQuoteYardBtn = null;
            _hullSmeltMetalsBtn = null;
            _worksThroughputQuoteBtn = null;
            _modCraftQuoteBtn = null;
            _fuelBunkerBuyFuelBtn = null;
            _fuelBunkerBuyStoresBtn = null;
            _fuelBunkerPlanCheapBtn = null;
            _rigEnduranceSoundBtn = null;
            _rigEnduranceMineBtn = null;
            _relayMfgFacilitiesBtn = null;
            _relayMfgWorkOrdersBtn = null;
            _relayMfgDepthBtn = null;
            _rigLeasePreviewBtn = null;
            _rigBuildQuoteBtn = null;
            _bidVsAskMineBtn = null;
            _bidVsAskDepthBtn = null;
            _customsTerritoryBtn = null;
            _customsLawBtn = null;
            _customsLicenseBtn = null;
            _customsClaimsBtn = null;
            _reachSpikeChartBtn = null;
            _reachSpikeBulletinBtn = null;
            _reachSpikePlanBtn = null;
            _oreIntakeVendorsBtn = null;
            _oreIntakeDepthBtn = null;
            _oreIntakeRefineBtn = null;
            _spaceOrdBayBtn = null;
            _spaceOrdBuyBtn = null;
            _spaceOrdCraftBtn = null;
            _orbitalMineStatusBtn = null;
            _orbitalMinePingBtn = null;
            _orbitalMineAutopilotBtn = null;
            _plantCoreShopBtn = null;
            _plantCoreBayBtn = null;
            _plantCoreQuoteBtn = null;
            _haulerRadarMarketBtn = null;
            _haulerRadarChartBtn = null;
            _haulerRadarPlanBtn = null;
            _facUpkeepListBtn = null;
            _facUpkeepOrdersBtn = null;
            _facUpkeepAccountsBtn = null;
            _surfSitesClaimsBtn = null;
            _surfSitesLicenseBtn = null;
            _surfSitesPlanBtn = null;
            _hullResaleAssetsBtn = null;
            _hullResaleBayBtn = null;
            _hullResaleCoreBtn = null;
            _faucetSinkMarketBtn = null;
            _faucetSinkChartBtn = null;
            _faucetSinkPlanBtn = null;
            _landingTwrChartBtn = null;
            _landingTwrCeresBtn = null;
            _landingTwrEcoBtn = null;
            _relayTariffPairBtn = null;
            _relayTariffStockBtn = null;
            _relayTariffFleetBtn = null;
            _paxBerthPassageBtn = null;
            _paxBerthShipBtn = null;
            _paxBerthStoresBtn = null;
            _sortieCrewTermsBtn = null;
            _sortieCrewPlansBtn = null;
            _sortieCrewTvBtn = null;
            _portSvcBayBtn = null;
            _portSvcLockerBtn = null;
            _portSvcPlanBtn = null;
            _groundMunitionsQuoteBtn = null;
            _groundMunitionsMarketBtn = null;
            _groundMunitionsBayBtn = null;
            _coopDormancyDeskBtn = null;
            _coopDormancyOrdersBtn = null;
            _coopDormancyPlanCeresBtn = null;
            _millFeedPlanBtn = null;
            _millFeedDepthBtn = null;
            _millFeedMarketBtn = null;
            _sensorEwQuoteBtn = null;
            _sensorEwBayBtn = null;
            _sensorEwVendorsBtn = null;
            _cargoDensShipBtn = null;
            _cargoDensMarketBtn = null;
            _cargoDensChartBtn = null;
            _heavyRecSalvageBtn = null;
            _heavyRecCrawlerBtn = null;
            _heavyRecTvBtn = null;
            _laborSchedBayBtn = null;
            _laborSchedQuoteBtn = null;
            _laborSchedPlanBtn = null;
            _govCoreShopBtn = null;
            _govCoreModuleBtn = null;
            _govCoreMindsBtn = null;
            _raiderThreatChartBtn = null;
            _raiderThreatTvBtn = null;
            _raiderThreatSafeBtn = null;
            _drillEnergyTvBtn = null;
            _drillEnergySurveyBtn = null;
            _drillEnergyChartBtn = null;
            LatestSpaceInterdictionThreat = null;
            LatestShipyardHullCommission = null;
            _spaceThreatChartBtn = null;
            _spaceThreatShipBtn = null;
            _spaceThreatPlanBtn = null;
            _yardSchedQuoteBtn = null;
            _yardSchedAlloysBtn = null;
            _yardSchedPlanBtn = null;
            LatestGroundWeaponMountCraft = null;
            LatestHouseMindProving = null;
            _weaponMountTopBtn = null;
            _weaponMountLaserBtn = null;
            _weaponMountBayBtn = null;
            _mindProvingCatalogBtn = null;
            _mindProvingCoreBtn = null;
            _mindProvingShipBtn = null;
            LatestInterplanetaryCorridors = null;
            LatestTwoStageRelayChain = null;
            _corridorMatrixChartBtn = null;
            _corridorMatrixPlanBtn = null;
            _corridorMatrixShipBtn = null;
            _relayChainPairBtn = null;
            _relayChainStockBtn = null;
            _relayChainFleetBtn = null;
            LatestPowerPlantWorks = null;
            LatestCabAndCoreMatrix = null;
            _powerPlantTopBtn = null;
            _powerPlantVehicleBtn = null;
            _powerPlantBayBtn = null;
            _cabCoreShopBtn = null;
            _cabCoreMindsBtn = null;
            _cabCoreBayBtn = null;
            LatestSpaceOrdnanceWorks = null;
            LatestCorridorPassengers = null;
            _spaceOrdWorksPdBtn = null;
            _spaceOrdWorksTorpBtn = null;
            _spaceOrdWorksBayBtn = null;
            _passengerDirDeskBtn = null;
            _passengerDirQuestBtn = null;
            _passengerDirPlanBtn = null;
            LatestDrayPBayPairings = null;
            LatestHullArmorConsequence = null;
            _bayPairTvBtn = null;
            _bayPairShipBtn = null;
            _bayPairCoopBtn = null;
            _armorMatrixBayBtn = null;
            _armorMatrixQuoteBtn = null;
            _armorMatrixCoreBtn = null;
            LatestSensorEcmConcealment = null;
            LatestDirectFireBallistics = null;
            _sensorEcmThermalBtn = null;
            _sensorEcmFilterBtn = null;
            _sensorEcmBayBtn = null;
            _ballisticsBayBtn = null;
            _ballisticsCannonBtn = null;
            _ballisticsMissileBtn = null;
            LatestOuterSystemArbitrage = null;
            LatestFivePortPriceAtlas = null;
            _outerArbMarketBtn = null;
            _outerArbPlanBtn = null;
            _outerArbBoardsBtn = null;
            _portAtlasVendorsBtn = null;
            _portAtlasFuelBtn = null;
            _portAtlasStoresBtn = null;
            LatestWorksRefiningAndAmmo = null;
            LatestCoopFleetAndVesta = null;
            _worksRefiningMetalsBtn = null;
            _worksRefiningAlloysBtn = null;
            _worksRefiningHe105Btn = null;
            _vestaCoopDeskBtn = null;
            _vestaCoopMarketBtn = null;
            _vestaCoopChartBtn = null;
            LatestMiningSiteTenure = null;
            LatestSlackLineCrew = null;
            _siteTenureChartBtn = null;
            _siteTenureCommonsBtn = null;
            _siteTenureOccatorBtn = null;
            _slackCrewOffersBtn = null;
            _slackCrewPlansBtn = null;
            _slackCrewTvBtn = null;
            LatestSpacecraftHullComparison = null;
            LatestGroundAmmoKill = null;
            _spaceHullShipBtn = null;
            _spaceHullYardBtn = null;
            _spaceHullChartBtn = null;
            _ammoKillBayBtn = null;
            _ammoKill105Btn = null;
            _ammoKillMissileBtn = null;
            LatestLineTankVariantRefit = null;
            LatestCorridorQuestRoadmap = null;
            _tankRefitBayBtn = null;
            _tankRefitEcmBtn = null;
            _tankRefitLaserBtn = null;
            _questRoadListBtn = null;
            _questRoadCoopBtn = null;
            _questRoadPassageBtn = null;
            LatestSpaceCombatScreen = null;
            LatestRigBatteryBudget = null;
            _spaceScreenShipBtn = null;
            _spaceScreenPdBtn = null;
            _spaceScreenTorpBtn = null;
            _rigEnergyTvBtn = null;
            _rigEnergyChartBtn = null;
            _rigEnergySurveyBtn = null;
            LatestTychoRecoveryRisk = null;
            LatestArenaMobilityAtlas = null;
            _tychoSpecSalvageBtn = null;
            _tychoSpecLifterBtn = null;
            _tychoSpecCrawlerBtn = null;
            _arenaAtlasBayBtn = null;
            _arenaAtlasMindsBtn = null;
            _arenaAtlasCoreBtn = null;
            LatestRelayServiceSla = null;
            LatestRigLeaseCapex = null;
            _relaySlaPairBtn = null;
            _relaySlaFleetBtn = null;
            _relaySlaChartBtn = null;
            _rigLeaseCapexTvBtn = null;
            _rigLeaseCapexBayBtn = null;
            _rigLeaseCapexCoopBtn = null;
            LatestSystemExportSinks = null;
            LatestPortMillThroughput = null;
            _exportSinkMarketBtn = null;
            _exportSinkBoardsBtn = null;
            _exportSinkAlloysBtn = null;
            _portMillVendorsBtn = null;
            _portMillMetalsBtn = null;
            _portMillAlloysBtn = null;
            LatestPortOrgLiquidity = null;
            LatestSixPortCast = null;
            _orgCapMarketBtn = null;
            _orgCapVendorsBtn = null;
            _orgCapChartBtn = null;
            _portCastVendorsBtn = null;
            _portCastQuestBtn = null;
            _portCastPassageBtn = null;
            LatestStockAiDoctrines = null;
            LatestPicketAndProvingScenarios = null;
            _aiDoctrineMindsBtn = null;
            _aiDoctrineCoreBtn = null;
            _aiDoctrineBayBtn = null;
            _picketCastChartBtn = null;
            _picketCastShipBtn = null;
            _picketCastMindsBtn = null;
            LatestOuterSystemBodies = null;
            LatestGroundFleetMobility = null;
            _outerBodiesChartBtn = null;
            _outerBodiesShipBtn = null;
            _outerBodiesSurveyBtn = null;
            _groundMobTvBtn = null;
            _groundMobChartBtn = null;
            _groundMobBayBtn = null;
            LatestShipInteriorAndStowage = null;
            LatestMasterGoodsDensity = null;
            _shipInteriorShipBtn = null;
            _shipInteriorBayBtn = null;
            _shipInteriorPassageBtn = null;
            _goodsDensityMarketBtn = null;
            _goodsDensityBoardsBtn = null;
            _goodsDensityAlloysBtn = null;
            LatestWorkshopLaborTariff = null;
            LatestHouseMindEnvelopes = null;
            _laborTariffBayBtn = null;
            _laborTariffQuoteBtn = null;
            _laborTariffMarketBtn = null;
            _houseMindMindsBtn = null;
            _houseMindCoreBtn = null;
            _houseMindBayBtn = null;
            LatestGroundWeaponCycle = null;
            LatestRelayTrunkCoverage = null;
            _groundWeaponBayBtn = null;
            _groundWeaponMarketBtn = null;
            _groundWeaponHe105Btn = null;
            _relayTrunkPairBtn = null;
            _relayTrunkFleetBtn = null;
            _relayTrunkChartBtn = null;
            LatestSurfaceFieldTerrain = null;
            LatestGovernedCoresAndSlipway = null;
            _fieldTerrainChartBtn = null;
            _fieldTerrainTvBtn = null;
            _fieldTerrainCrewBtn = null;
            _coreGovCoreBtn = null;
            _coreGovTankBtn = null;
            _coreGovDrayBtn = null;
            LatestSpaceRcsAndMagazines = null;
            LatestWorks28Recipes = null;
            _spaceRcsShipBtn = null;
            _spaceRcsBayBtn = null;
            _spaceRcsMarketBtn = null;
            _worksCatalogAlloysBtn = null;
            _worksCatalogTorpedoBtn = null;
            _worksCatalogPlantBtn = null;
            LatestHullScrapAndStrip = null;
            LatestOrbitalClusterMatch = null;
            _scrapYieldBayBtn = null;
            _scrapYieldQuoteBtn = null;
            _scrapYieldSalvageBtn = null;
            _clusterMatchChartBtn = null;
            _clusterMatchShipBtn = null;
            _clusterMatchSurveyBtn = null;
            _bayBerthBtn = null;
            _bayStowBtn = null;
            _bayReturnBaleBtn = null;
            _bayScrapBtn = null;
            _bayFitPartBtn = null;
            _bayFitSlotInput = null;
            _bayFitPartInput = null;
            _armedBayStripComp = string.Empty;
            _armedBayScrapHull = string.Empty;
            BayWorkbenchSummarySnapshot = string.Empty;
            if (_industrySlotsLabel != null)
            {
                if (!string.IsNullOrEmpty(slotsSummary))
                    _industrySlotsLabel.text = slotsSummary;
                else if (bay.HasReport)
                    _industrySlotsLabel.text = $"BAY: {(string.IsNullOrEmpty(bay.ConditionState) ? "INSPECTED" : bay.ConditionState.ToUpperInvariant())}";
                else if (core.HasData && !string.IsNullOrEmpty(core.ShopLocation))
                    _industrySlotsLabel.text = $"CORE SHOP: {core.ShopLocation}";
                else
                    _industrySlotsLabel.text = string.Empty;
            }
            if (_industryOrderCardsRoot == null || _industryOrderCardsPanel == null) return;
            if (orders.Count == 0 && !bay.HasReport && !core.HasData && latestQuote == null && commissioned == null && privateAsk == null && !facWo.HasData && !extDesk.HasData && !wrkDesk.HasData && !autoDesk.HasData && !corridorDesk.HasData && !mindMktDesk.HasData && !sortiePlanDesk.HasData && !journeyMindDesk.HasData && !recoveryDesk.HasData && !campaignDesk.HasData && !_profitAdvisorOpen)
            {
                UpdateIndustryVerticalLayout();
                return;
            }

            _industryOrderCardsPanel.SetActive(true);
            UpdateIndustryVerticalLayout();

            var tradeForIndustry = _resolveTradeState != null ? _resolveTradeState() : null;

            // Wave NV: Post-commission Rig Stow Handoff card
            if (commissioned != null)
            {
                string carrierHullId = tradeForIndustry != null ? tradeForIndustry.ShipHullId : string.Empty;
                string stowCmd = TacSimEconomyParsers.BuildBayStowCommand(commissioned.Mark, carrierHullId);
                string inspCmd = $"+bay {commissioned.Mark}";
                var cc = CreateCardRow(_industryOrderCardsRoot, $"CommCard_{commissioned.OrderId}", new Color(0.08f, 0.30f, 0.22f, 0.96f), 44f);
                var cl = CreateText(cc.transform,
                    $"[COMMISSIONED #{commissioned.OrderId}] {commissioned.Mark} ready on yard floor\nStow ground rigs directly into docked carrier bay.",
                    10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-224f, -2f));
                if (!string.IsNullOrEmpty(stowCmd))
                {
                    _stowCommissionedBtn = CreateButton(cc.transform, "STOW TO BAY", new Color(0.14f, 0.54f, 0.38f), () => _emitCommand?.Invoke(stowCmd));
                    SetRect(_stowCommissionedBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-216f, 5f), new Vector2(-104f, -5f));
                }
                var inspBtn = CreateButton(cc.transform, "INSPECT", new Color(0.18f, 0.34f, 0.48f), () => _emitCommand?.Invoke(inspCmd));
                SetRect(inspBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 5f), new Vector2(-8f, -5f));
            }

            // Wave NV: BoM Quote Inspector card
            if (latestQuote != null)
            {
                var bomSb = new StringBuilder();
                for (int bi = 0; bi < latestQuote.BillItems.Count; bi++)
                {
                    var item = latestQuote.BillItems[bi];
                    if (bi > 0) bomSb.Append(" · ");
                    int held = tradeForIndustry != null ? tradeForIndustry.GetHoldCommodityQuantity(item.GoodSlug) : 0;
                    string pTag = item.IsPart ? "[PART] " : string.Empty;
                    bomSb.Append($"{pTag}{item.GoodSlug} {held}/{item.RequiredQty}");
                }
                string orgName = ResolveIndustryOrg();
                string bookCmd = latestQuote.IsYard
                    ? TacSimEconomyParsers.BuildYardOrderCommand(latestQuote.Recipe, orgName)
                    : TacSimEconomyParsers.BuildWorksOrderCommand(latestQuote.Recipe, latestQuote.Quantity, orgName);
                var qc = CreateCardRow(_industryOrderCardsRoot, $"QuoteCard_{latestQuote.Recipe}", new Color(0.10f, 0.22f, 0.34f, 0.95f), 48f);
                var ql = CreateText(qc.transform,
                    $"[BOM QUOTE] {latestQuote.Recipe} x{latestQuote.Quantity} · {latestQuote.IcDaysText} ICd ({latestQuote.WorkUnits} WU) · Fee {latestQuote.FeeText}\n{bomSb}",
                    10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(ql.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-136f, -2f));
                _bomBookQuotedBtn = CreateButton(qc.transform, "BOOK QUOTED", new Color(0.16f, 0.50f, 0.40f), () => _emitCommand?.Invoke(bookCmd));
                SetRect(_bomBookQuotedBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-128f, 5f), new Vector2(-8f, -5f));
            }

            // Wave NV: Private Ask Listed Notice card
            if (privateAsk != null)
            {
                bool isYardCtx = !string.IsNullOrEmpty(slotsSummary) && slotsSummary.StartsWith("Shipyard", StringComparison.OrdinalIgnoreCase);
                string takeCmd = TacSimEconomyParsers.BuildIndustryBuyShortfallCommand(isYardCtx, privateAsk.OrderId, privateAsk.GoodSlug);
                var pc = CreateCardRow(_industryOrderCardsRoot, $"PrivAsk_{privateAsk.OrderId}", new Color(0.24f, 0.20f, 0.10f, 0.95f), 40f);
                var pl = CreateText(pc.transform,
                    $"[ASK LISTED] {privateAsk.Seller} listed {privateAsk.Quantity} {privateAsk.GoodSlug} @ {privateAsk.PriceText} for Order #{privateAsk.OrderId}",
                    10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.94f, 0.72f));
                SetRect(pl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-132f, -2f));
                if (!string.IsNullOrEmpty(takeCmd))
                {
                    _takePrivateAskBtn = CreateButton(pc.transform, "TAKE ASK", new Color(0.56f, 0.38f, 0.12f), () => _emitCommand?.Invoke(takeCmd));
                    SetRect(_takePrivateAskBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-124f, 5f), new Vector2(-8f, -5f));
                }
            }

            // Wave J: Ship Bay & Ordnance visual summary + 1-click work actions
            if (bay.HasReport)
            {
                string bayTarget = !string.IsNullOrEmpty(bay.HullRef) ? bay.HullRef : ResolveBayTarget();
                string condTag = string.IsNullOrEmpty(bay.ConditionState) ? "BAY" : bay.ConditionState.ToUpperInvariant();
                Color bayBg = bay.HasDamage || bay.HasShortAmmo
                    ? new Color(0.30f, 0.20f, 0.08f, 0.94f)
                    : new Color(0.08f, 0.26f, 0.20f, 0.94f);
                var bayCard = CreateCardRow(_industryOrderCardsRoot, "BaySummaryCard", bayBg, 48f);
                string quoteInfo = bay.NothingNeedsDoing
                    ? "Nothing needs doing"
                    : (!string.IsNullOrEmpty(bay.AllQuoteCost) ? $"Full service {bay.AllQuoteCost} ({bay.AllQuoteHours})" : bay.FacilitySummary);
                var bayLbl = CreateText(bayCard.transform,
                    $"[BAY {condTag}] {bay.HullName} ({bayTarget}) · {bay.Sections.Count} sec · {bay.Components.Count} comp\n{quoteInfo}",
                    11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(bayLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-288f, -2f));

                if (bay.ActiveOrderStatus == "open")
                {
                    var canBayBtn = CreateButton(bayCard.transform, "CANCEL BAY", new Color(0.46f, 0.18f, 0.20f), () => _emitCommand?.Invoke($"+bay/cancel {bayTarget}"));
                    SetRect(canBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-280f, 5f), new Vector2(-186f, -5f));
                }
                else if (bay.HasShortAmmo)
                {
                    var rearmBtn = CreateButton(bayCard.transform, "REARM", new Color(0.54f, 0.36f, 0.12f), () => _emitCommand?.Invoke($"+bay/order {bayTarget}=rearm"));
                    SetRect(rearmBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-280f, 5f), new Vector2(-186f, -5f));
                }
                if (bay.HasDamage)
                {
                    var armorBtn = CreateButton(bayCard.transform, "ARMOR", new Color(0.18f, 0.42f, 0.50f), () => _emitCommand?.Invoke($"+bay/order {bayTarget}=armor"));
                    SetRect(armorBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-180f, 5f), new Vector2(-96f, -5f));
                }
                var allBtn = CreateButton(bayCard.transform, "FULL SVC", new Color(0.14f, 0.48f, 0.36f), () => _emitCommand?.Invoke($"+bay/order {bayTarget}=all"));
                SetRect(allBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-90f, 5f), new Vector2(-8f, -5f));

                for (int s = 0; s < bay.Sections.Count && s < 4; s++)
                {
                    var sec = bay.Sections[s];
                    Color secBg = sec.Pct < 50 ? new Color(0.32f, 0.12f, 0.14f, 0.92f)
                        : sec.Pct < 95 ? new Color(0.28f, 0.22f, 0.10f, 0.92f)
                        : new Color(0.08f, 0.18f, 0.24f, 0.92f);
                    var sc = CreateCardRow(_industryOrderCardsRoot, $"BaySec_{s}", secBg, 28f);
                    var sl = CreateText(sc.transform,
                        $"  {sec.Name}  [{sec.Condition.ToUpperInvariant()}]  {sec.Current}/{sec.Max} ({sec.Pct}%)",
                        11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.90f, 0.96f, 1f));
                    SetRect(sl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                // Wave NW: Full Bay Workbench — alerts, components + strip, itemized quoted jobs + selective order, bale/floor/elsewhere, berth/stow/return/scrap/fit
                var baySb = new List<string>();
                if (bay.SalvorAtRisk)
                {
                    var riskCard = CreateCardRow(_industryOrderCardsRoot, "BaySalvorRisk", new Color(0.38f, 0.14f, 0.14f, 0.95f), 28f);
                    string rTxt = "[AT RISK] Salvage claim open — failed claim repays nothing.";
                    baySb.Add(rTxt);
                    var rl = CreateText(riskCard.transform, rTxt, 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.85f, 0.85f));
                    SetRect(rl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                if (bay.Components.Count > 0)
                {
                    for (int ci = 0; ci < bay.Components.Count && ci < 6; ci++)
                    {
                        var comp = bay.Components[ci];
                        string ammoStr = comp.HasAmmo ? $" · {comp.AmmoCurrent}/{comp.AmmoMax} rds" : string.Empty;
                        var ccRow = CreateCardRow(_industryOrderCardsRoot, $"BayComp_{ci}",
                            comp.Condition != "nominal" ? new Color(0.28f, 0.18f, 0.10f, 0.92f) : new Color(0.08f, 0.16f, 0.24f, 0.92f), 28f);
                        var cLbl = CreateText(ccRow.transform, $"  [COMP] {comp.Name} ({comp.Condition}){ammoStr}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                        SetRect(cLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-116f, -2f));
                        if (bay.InWorkshop && !bay.IsScrapped)
                        {
                            string compName = comp.Name;
                            string stripCmd = TacSimEconomyParsers.BuildBayStripCommand(bayTarget, compName);
                            Text stTxt = null;
                            var stBtn = CreateButton(ccRow.transform, "STRIP", new Color(0.42f, 0.24f, 0.16f), () =>
                            {
                                if (string.IsNullOrEmpty(stripCmd)) return;
                                if (!string.Equals(_armedBayStripComp, compName, StringComparison.OrdinalIgnoreCase))
                                {
                                    _armedBayStripComp = compName;
                                    if (stTxt != null) stTxt.text = "CONFIRM?";
                                    NotifyIndustryConfirm($"Strip {compName} ({stripCmd})");
                                    return;
                                }
                                _armedBayStripComp = string.Empty;
                                if (stTxt != null) stTxt.text = "STRIP";
                                _emitCommand?.Invoke(stripCmd);
                            });
                            stTxt = stBtn.GetComponentInChildren<Text>();
                            if (stTxt != null) stTxt.fontSize = 9;
                            SetRect(stBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 3f), new Vector2(-8f, -3f));
                            _bayStripCompBtns.Add(stBtn);
                        }
                    }
                }

                if (bay.QuotedJobs.Count > 0)
                {
                    var qHead = CreateCardRow(_industryOrderCardsRoot, "BayQuotedJobsHead", new Color(0.10f, 0.20f, 0.30f, 0.95f), 32f);
                    var qhLbl = CreateText(qHead.transform, $"ITEMIZED QUOTE ({bay.QuotedJobs.Count} jobs) — toggle jobs or pick a triage preset", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.70f, 0.92f, 1f));
                    SetRect(qhLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-168f, -2f));
                    Text selOrdTxt = null;
                    long bayCreditsMinor = tradeForIndustry != null ? tradeForIndustry.CreditsMinor : 0L;
                    LatestBayTriagePlan = TacSimEconomyParsers.BuildBayTriagePlan(bay, bayCreditsMinor, _selectedBayWorkTokens, bayTarget);
                    var jobToggleLabels = new List<(string Token, Text Label)>();

                    void RefreshBayTriageSelectionUi()
                    {
                        LatestBayTriagePlan = TacSimEconomyParsers.BuildBayTriagePlan(bay, bayCreditsMinor, _selectedBayWorkTokens, bayTarget);
                        if (selOrdTxt != null) selOrdTxt.text = $"ORDER SELECTED ({_selectedBayWorkTokens.Count})";
                        if (_bayOrderSelectedBtn != null) _bayOrderSelectedBtn.interactable = _selectedBayWorkTokens.Count > 0;
                        for (int ti = 0; ti < jobToggleLabels.Count; ti++)
                        {
                            bool sel = _selectedBayWorkTokens.Exists(t => string.Equals(t, jobToggleLabels[ti].Token, StringComparison.OrdinalIgnoreCase));
                            if (jobToggleLabels[ti].Label != null) jobToggleLabels[ti].Label.text = sel ? "[x] SEL" : "[ ] ADD";
                        }
                        var sp = LatestBayTriagePlan.Selected;
                        if (sp.JobCount > 0)
                        {
                            string budgetNote = sp.Affordable ? "Fits credits" : $"Short {TacSimEconomyParsers.FormatMinorCreditsCompact(sp.ShortfallMinor)}";
                            string missNote = sp.MissingStorePartsCount > 0 ? $" · {sp.MissingStorePartsCount} NO_PART" : string.Empty;
                            BayTriageBudgetSnapshot = $"Selected: {sp.JobCount} job(s) · Est. {sp.EstimatedCostText} · {sp.EstimatedTimeText} · {budgetNote}{missNote}";
                        }
                        else
                        {
                            BayTriageBudgetSnapshot = "Select jobs or pick Flight-Ready / Combat-Ready / All preset";
                        }
                        if (_bayTriageBudgetLbl != null) _bayTriageBudgetLbl.text = BayTriageBudgetSnapshot;
                    }

                    _bayOrderSelectedBtn = CreateButton(qHead.transform, "ORDER SELECTED (0)", new Color(0.14f, 0.50f, 0.38f), () =>
                    {
                        string selCmd = TacSimEconomyParsers.BuildBaySelectiveOrderCommand(bayTarget, _selectedBayWorkTokens);
                        if (string.IsNullOrEmpty(selCmd)) return;
                        _selectedBayWorkTokens.Clear();
                        RefreshBayTriageSelectionUi();
                        _emitCommand?.Invoke(selCmd);
                    });
                    _bayOrderSelectedBtn.interactable = false;
                    selOrdTxt = _bayOrderSelectedBtn.GetComponentInChildren<Text>();
                    if (selOrdTxt != null) selOrdTxt.fontSize = 9;
                    SetRect(_bayOrderSelectedBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-160f, 4f), new Vector2(-8f, -4f));

                    // Wave OQ: 1-Click Bay Battle-Damage Triage Presets + Live Budget Bar
                    var triageRow = CreateCardRow(_industryOrderCardsRoot, "BayTriagePresetRow", new Color(0.08f, 0.17f, 0.27f, 0.94f), 32f);
                    _bayTriageBudgetLbl = CreateText(triageRow.transform, "Select jobs or pick Flight-Ready / Combat-Ready / All preset", 9, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.84f, 0.96f, 0.92f));
                    SetRect(_bayTriageBudgetLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-340f, -2f));
                    var flPre = LatestBayTriagePlan.FlightReady;
                    var cbPre = LatestBayTriagePlan.CombatReady;
                    var allPre = LatestBayTriagePlan.FullOverhaul;
                    _bayTriageFlightBtn = CreateButton(triageRow.transform, $"FLIGHT ({flPre.JobCount})", new Color(0.16f, 0.42f, 0.38f), () =>
                    {
                        _selectedBayWorkTokens.Clear();
                        _selectedBayWorkTokens.AddRange(flPre.Tokens);
                        RefreshBayTriageSelectionUi();
                    });
                    _bayTriageFlightBtn.interactable = flPre.JobCount > 0;
                    SetRect(_bayTriageFlightBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-334f, 4f), new Vector2(-244f, -4f));
                    _bayTriageCombatBtn = CreateButton(triageRow.transform, $"COMBAT ({cbPre.JobCount})", new Color(0.32f, 0.26f, 0.46f), () =>
                    {
                        _selectedBayWorkTokens.Clear();
                        _selectedBayWorkTokens.AddRange(cbPre.Tokens);
                        RefreshBayTriageSelectionUi();
                    });
                    _bayTriageCombatBtn.interactable = cbPre.JobCount > 0;
                    SetRect(_bayTriageCombatBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-240f, 4f), new Vector2(-148f, -4f));
                    _bayTriageAllBtn = CreateButton(triageRow.transform, $"ALL ({allPre.JobCount})", new Color(0.20f, 0.36f, 0.50f), () =>
                    {
                        _selectedBayWorkTokens.Clear();
                        _selectedBayWorkTokens.AddRange(allPre.Tokens);
                        RefreshBayTriageSelectionUi();
                    });
                    SetRect(_bayTriageAllBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-144f, 4f), new Vector2(-72f, -4f));
                    _bayTriageClearBtn = CreateButton(triageRow.transform, "CLR", new Color(0.26f, 0.24f, 0.30f), () =>
                    {
                        _selectedBayWorkTokens.Clear();
                        RefreshBayTriageSelectionUi();
                    });
                    SetRect(_bayTriageClearBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-68f, 4f), new Vector2(-8f, -4f));

                    for (int ji = 0; ji < bay.QuotedJobs.Count; ji++)
                    {
                        var job = bay.QuotedJobs[ji];
                        string tok = job.OrderToken;
                        string partNote = !string.IsNullOrEmpty(job.StorePartCostText)
                            ? $" · Store part {job.StorePartCostText}"
                            : (!string.IsNullOrEmpty(job.StorePartUnavailable) ? " · NO_PART in stores" : string.Empty);
                        string jLine = $"{job.Description} · {job.CostText} ({job.HoursText}){partNote}";
                        baySb.Add(jLine);
                        var jRow = CreateCardRow(_industryOrderCardsRoot, $"BayJob_{ji}", new Color(0.06f, 0.14f, 0.22f, 0.92f), 28f);
                        var jl = CreateText(jRow.transform, jLine, 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                        SetRect(jl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-96f, -2f));
                        Text togTxt = null;
                        var togBtn = CreateButton(jRow.transform, "[ ] ADD", new Color(0.16f, 0.30f, 0.44f), () =>
                        {
                            int idx = _selectedBayWorkTokens.FindIndex(t => string.Equals(t, tok, StringComparison.OrdinalIgnoreCase));
                            if (idx >= 0) _selectedBayWorkTokens.RemoveAt(idx);
                            else _selectedBayWorkTokens.Add(tok);
                            RefreshBayTriageSelectionUi();
                        });
                        togTxt = togBtn.GetComponentInChildren<Text>();
                        if (togTxt != null) togTxt.fontSize = 9;
                        jobToggleLabels.Add((tok, togTxt));
                        SetRect(togBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-88f, 3f), new Vector2(-8f, -3f));
                        _bayJobToggleBtns.Add(togBtn);
                    }
                }

                if (!string.IsNullOrEmpty(bay.FloorCostText) || !string.IsNullOrEmpty(bay.HoldDrawSummary) || !string.IsNullOrEmpty(bay.MagazineSplitSummary) || bay.HasBale || bay.ElsewhereNotices.Count > 0)
                {
                    var metaParts = new List<string>();
                    if (!string.IsNullOrEmpty(bay.FloorCostText)) metaParts.Add($"Floor {bay.FloorCostText}");
                    if (!string.IsNullOrEmpty(bay.HoldDrawSummary)) metaParts.Add($"Hold: {bay.HoldDrawSummary}");
                    if (!string.IsNullOrEmpty(bay.MagazineSplitSummary)) metaParts.Add(bay.MagazineSplitSummary);
                    if (bay.HasBale) metaParts.Add($"Bale after: {bay.BaleAlloysKg}kg alloys / {bay.BaleFittingsKg}kg fittings");
                    if (bay.ElsewhereNotices.Count > 0) metaParts.Add($"Workshop only: {string.Join(", ", bay.ElsewhereNotices)}");
                    string metaLine = string.Join(" · ", metaParts);
                    baySb.Add(metaLine);
                    var mRow = CreateCardRow(_industryOrderCardsRoot, "BayMetaStrip", new Color(0.06f, 0.14f, 0.20f, 0.92f), 30f);
                    var ml = CreateText(mRow.transform, metaLine, 10, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.84f, 0.94f, 1f));
                    SetRect(ml.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                // Drydock lifecycle controls: Berth / Stow / Return Bale / Scrap + Fit Part
                var ddRow = CreateCardRow(_industryOrderCardsRoot, "BayDrydockActions", new Color(0.08f, 0.14f, 0.22f, 0.94f), 34f);
                var ddLayout = ddRow.AddComponent<HorizontalLayoutGroup>();
                ddLayout.spacing = 4f;
                ddLayout.padding = new RectOffset(6, 6, 4, 4);
                ddLayout.childControlWidth = true;
                ddLayout.childControlHeight = true;
                ddLayout.childForceExpandWidth = true;
                ddLayout.childForceExpandHeight = true;

                string berthCmd = TacSimEconomyParsers.BuildBayBerthCommand(bayTarget);
                string carrierId = bay.BerthState == "yard_floor" && tradeForIndustry != null ? tradeForIndustry.ShipHullId : string.Empty;
                string stowBayCmd = TacSimEconomyParsers.BuildBayStowCommand(bayTarget, carrierId);
                string retBaleCmd = TacSimEconomyParsers.BuildBayReturnBaleCommand(bayTarget);
                string scrapCmd = TacSimEconomyParsers.BuildBayScrapCommand(bayTarget);

                if (bay.InCarrierBay && !bay.AwayFromPort && !string.IsNullOrEmpty(berthCmd))
                    _bayBerthBtn = CreateButton(ddRow.transform, "BERTH", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(berthCmd));
                if ((bay.BerthState == "workshop" || bay.BerthState == "yard_floor") && !string.IsNullOrEmpty(stowBayCmd))
                    _bayStowBtn = CreateButton(ddRow.transform, "STOW", new Color(0.14f, 0.50f, 0.38f), () => _emitCommand?.Invoke(stowBayCmd));
                if (bay.InWorkshop && !bay.IsScrapped && !string.IsNullOrEmpty(retBaleCmd))
                    _bayReturnBaleBtn = CreateButton(ddRow.transform, "RETURN BALE", new Color(0.22f, 0.36f, 0.44f), () => _emitCommand?.Invoke(retBaleCmd));
                if (bay.InWorkshop && bay.HasTitleRight && !bay.IsScrapped && !string.IsNullOrEmpty(scrapCmd))
                {
                    Text scTxt = null;
                    _bayScrapBtn = CreateButton(ddRow.transform, "SCRAP HULL", new Color(0.48f, 0.18f, 0.18f), () =>
                    {
                        if (!string.Equals(_armedBayScrapHull, bayTarget, StringComparison.OrdinalIgnoreCase))
                        {
                            _armedBayScrapHull = bayTarget;
                            if (scTxt != null) scTxt.text = "CONFIRM SCRAP?";
                            NotifyIndustryConfirm($"Scrap {bayTarget} ({scrapCmd})");
                            return;
                        }
                        _armedBayScrapHull = string.Empty;
                        if (scTxt != null) scTxt.text = "SCRAP HULL";
                        _emitCommand?.Invoke(scrapCmd);
                    });
                    scTxt = _bayScrapBtn.GetComponentInChildren<Text>();
                }
                if ((bay.InWorkshop || bay.AwayFromPort) && !bay.IsScrapped)
                {
                    _bayFitSlotInput = CreateMiniInput(ddRow.transform, "Slot", string.Empty);
                    _bayFitPartInput = CreateMiniInput(ddRow.transform, "Part/Lot", string.Empty);
                    _bayFitPartBtn = CreateButton(ddRow.transform, "FIT PART", new Color(0.16f, 0.46f, 0.40f), () =>
                    {
                        string fCmd = TacSimEconomyParsers.BuildBayFitCommand(
                            bayTarget,
                            _bayFitSlotInput != null ? _bayFitSlotInput.text : string.Empty,
                            _bayFitPartInput != null ? _bayFitPartInput.text : string.Empty);
                        if (!string.IsNullOrEmpty(fCmd)) _emitCommand?.Invoke(fCmd);
                    });
                }
                // Wave OT: Strip-vs-Repair Hardware Appraisal card
                LatestBayStripVsRepairPlan = TacSimEconomyParsers.BuildBayStripVsRepairPlan(bay, tradeForIndustry, bayTarget);
                if (LatestBayStripVsRepairPlan.Parts.Count > 0 || LatestBayStripVsRepairPlan.TotalBaleMetalsValueMinor > 0L)
                {
                    var sp = LatestBayStripVsRepairPlan;
                    string baleTxt = sp.TotalBaleMetalsValueMinor > 0L
                        ? $" · Bale ~{TacSimEconomyParsers.FormatMinorCreditsCompact(sp.TotalBaleMetalsValueMinor)}"
                        : string.Empty;
                    var spCard = CreateCardRow(_industryOrderCardsRoot, "BayStripVsRepairCard", sp.Verdict == "strip_first" ? new Color(0.32f, 0.18f, 0.14f, 0.96f) : new Color(0.08f, 0.24f, 0.22f, 0.96f), 38f);
                    var spLbl = CreateText(spCard.transform, $"[{sp.VerdictLabel.ToUpperInvariant()}] Repair {TacSimEconomyParsers.FormatMinorCreditsCompact(sp.TotalRepairCostMinor)} vs Intact Parts ~{TacSimEconomyParsers.FormatMinorCreditsCompact(sp.TotalIntactPartsValueMinor)}{baleTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(spLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                    baySb.Add($"Appraisal: {sp.VerdictLabel}");

                    for (int pi = 0; pi < sp.Parts.Count; pi++)
                    {
                        var part = sp.Parts[pi];
                        if (string.IsNullOrEmpty(part.StripCommand)) continue;
                        string cKey = part.ComponentName;
                        string sCmd = part.StripCommand;
                        var pRow = CreateCardRow(_industryOrderCardsRoot, $"BayStripAppraisal_{cKey}", new Color(0.16f, 0.18f, 0.24f, 0.94f), 30f);
                        var pLbl = CreateText(pRow.transform, $"  {part.ComponentName} ({part.Condition}) · ~{TacSimEconomyParsers.FormatMinorCreditsCompact(part.EstimatedValueMinor)} ({part.MassKg} kg)", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                        SetRect(pLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-124f, -2f));
                        var stBtn = CreateConfirmButton(pRow.transform, $"strip_adv_{cKey}", "STRIP", "CONFIRM", new Color(0.42f, 0.26f, 0.16f),
                            () => NotifyIndustryConfirm(sCmd),
                            () => _emitCommand?.Invoke(sCmd));
                        SetRect(stBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-118f, 3f), new Vector2(-6f, -3f));
                        _bayStripAdvisorBtns[cKey] = stBtn;
                    }
                }

                BayWorkbenchSummarySnapshot = string.Join(" | ", baySb);
                if (_selectedIndustryCategory == TacSimEconomyParsers.IndustryCatalogCategory.Drydock)
                    RebuildIndustryCatalogCards(tradeForIndustry);
            }

            // Wave J + Wave NZ: Governed Core Shop cards (catalogue tiers, Class III end-user gate, fixed buy-back =go, private offer composer & withdraw)
            CoreDeskSummarySnapshot = string.Empty;
            if (core.HasData)
            {
                var coreSb = new List<string>();
                string hull = ResolveBayTarget();
                var shopCard = CreateCardRow(_industryOrderCardsRoot, "CoreShopHeaderCard", new Color(0.14f, 0.14f, 0.30f, 0.94f), 44f);
                string statusText = !string.IsNullOrEmpty(core.CounterStatus)
                    ? core.CounterStatus
                    : (!string.IsNullOrEmpty(core.BuyPreviewClass)
                        ? $"Quote Class {core.BuyPreviewClass}: {core.BuyPreviewPrice} ({core.BuyPreviewHours} IC hrs)"
                        : (string.IsNullOrEmpty(core.ShopName) ? "Governed Core Counter" : $"{core.ShopName} — {core.ShopLocation}"));
                coreSb.Add(statusText);
                var shLbl = CreateText(shopCard.transform, $"[CORE SHOP]\n{statusText}", 11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(shLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-248f, -2f));
                var c1 = CreateButton(shopCard.transform, "CLASS I", new Color(0.20f, 0.38f, 0.56f), () => _emitCommand?.Invoke("+core/buy I"));
                SetRect(c1.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-240f, 5f), new Vector2(-166f, -5f));
                var c2 = CreateButton(shopCard.transform, "CLASS II", new Color(0.24f, 0.34f, 0.58f), () => _emitCommand?.Invoke("+core/buy II"));
                SetRect(c2.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-160f, 5f), new Vector2(-86f, -5f));
                var c3 = CreateButton(shopCard.transform, "CLASS III", new Color(0.38f, 0.24f, 0.52f), () => _emitCommand?.Invoke("+core/buy III"));
                SetRect(c3.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-80f, 5f), new Vector2(-8f, -5f));

                // Wave NZ: Class III End-User Registry gate card (+enduser/show, +enduser/apply [go])
                bool euReg = core.EndUserStatus != null && core.EndUserStatus.State == EndUserStandingState.Registered;
                bool euSusp = core.EndUserStatus != null && core.EndUserStatus.State == EndUserStandingState.Suspended;
                Color euBg = euReg
                    ? new Color(0.08f, 0.28f, 0.20f, 0.94f)
                    : (euSusp ? new Color(0.38f, 0.14f, 0.14f, 0.94f) : new Color(0.18f, 0.14f, 0.30f, 0.94f));
                string euText = core.EndUserStatus != null && !string.IsNullOrEmpty(core.EndUserStatus.DetailText)
                    ? $"[END-USER] {core.EndUserStatus.DetailText}"
                    : "[END-USER] Class III Command Cores require one-time Registry registration.";
                coreSb.Add(euText);
                var euCard = CreateCardRow(_industryOrderCardsRoot, "CoreEndUserCard", euBg, 38f);
                var euLbl = CreateText(euCard.transform, euText, 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(euLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-204f, -2f));
                var euChk = CreateButton(euCard.transform, "CHECK", new Color(0.22f, 0.32f, 0.46f), () => _emitCommand?.Invoke("+enduser/show"));
                SetRect(euChk.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-196f, 5f), new Vector2(-128f, -5f));
                if (!euReg && !euSusp)
                {
                    var euRegBtn = CreateConfirmButton(
                        euCard.transform,
                        "core_enduser_apply",
                        "REGISTER III",
                        "CONFIRM REG",
                        new Color(0.38f, 0.22f, 0.54f),
                        onFirstClickPreview: () => _emitCommand?.Invoke("+enduser/apply"),
                        onConfirmed: () => _emitCommand?.Invoke("+enduser/apply go"));
                    SetRect(euRegBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-122f, 5f), new Vector2(-8f, -5f));
                }

                // Wave NZ: Live buy-back sell quote confirmation banner (+core/sell #<id>=go)
                if (core.SellQuote != null && !string.IsNullOrEmpty(core.SellQuote.CoreId))
                {
                    string sqId = core.SellQuote.CoreId;
                    string sqCmd = core.SellQuote.ConfirmCommand;
                    string sqText = $"[BUY-BACK QUOTE] Core #{sqId}: {core.SellQuote.PriceText}";
                    coreSb.Add(sqText);
                    var sqCard = CreateCardRow(_industryOrderCardsRoot, $"CoreSellQuote_{sqId}", new Color(0.32f, 0.22f, 0.10f, 0.95f), 40f);
                    var sqLbl = CreateText(sqCard.transform, sqText, 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.94f, 0.78f));
                    SetRect(sqLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-132f, -2f));
                    var sqBtn = CreateConfirmButton(
                        sqCard.transform,
                        $"core_sell_quote_{sqId}",
                        "SELL CORE",
                        "CONFIRM SELL",
                        new Color(0.56f, 0.26f, 0.14f),
                        onFirstClickPreview: () => NotifyIndustryConfirm($"Confirm buy-back of Core #{sqId} for {core.SellQuote.PriceText}"),
                        onConfirmed: () => _emitCommand?.Invoke(sqCmd));
                    SetRect(sqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-124f, 5f), new Vector2(-8f, -5f));
                }

                if (!string.IsNullOrEmpty(core.OfferStatusNotice))
                {
                    coreSb.Add(core.OfferStatusNotice);
                    var onCard = CreateCardRow(_industryOrderCardsRoot, "CoreOfferNoticeCard", new Color(0.10f, 0.26f, 0.34f, 0.94f), 34f);
                    var onLbl = CreateText(onCard.transform, $"[OFFER] {core.OfferStatusNotice}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.84f, 0.96f, 1f));
                    SetRect(onLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                for (int c = 0; c < core.CoresInHand.Count; c++)
                {
                    var item = core.CoresInHand[c];
                    string coreRef = item.CoreRef;
                    string sellQuoteCmd = TacSimEconomyParsers.FormatCoreSellCommand(coreRef, false);
                    string sellConfirmCmd = TacSimEconomyParsers.FormatCoreSellCommand(coreRef, true);
                    coreSb.Add($"Hand {coreRef} (Class {item.CoreClass})");
                    var hc = CreateCardRow(_industryOrderCardsRoot, $"CoreHand_{c}", new Color(0.08f, 0.28f, 0.22f, 0.94f), 42f);
                    var hl = CreateText(hc.transform, $"[CLASS {item.CoreClass} CORE] {item.Label} (in hand -> {hull})", 11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(hl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-264f, -2f));
                    var fitBtn = CreateConfirmButton(
                        hc.transform,
                        $"core_fit_{coreRef}_{hull}",
                        "FIT HULL",
                        "CONFIRM FIT",
                        new Color(0.14f, 0.48f, 0.36f),
                        onFirstClickPreview: () => _emitCommand?.Invoke($"+core/fit {coreRef}={hull}"),
                        onConfirmed: () => _emitCommand?.Invoke($"+core/fit {coreRef}={hull} go"));
                    SetRect(fitBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-258f, 5f), new Vector2(-174f, -5f));
                    var sellBtn = CreateConfirmButton(
                        hc.transform,
                        $"core_sell_{coreRef}",
                        "SELL",
                        "CONFIRM SELL",
                        new Color(0.46f, 0.28f, 0.14f),
                        onFirstClickPreview: () => _emitCommand?.Invoke(sellQuoteCmd),
                        onConfirmed: () => _emitCommand?.Invoke(sellConfirmCmd));
                    SetRect(sellBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-168f, 5f), new Vector2(-82f, -5f));
                    var offerFillBtn = CreateButton(hc.transform, "OFFER", new Color(0.22f, 0.34f, 0.52f), () =>
                    {
                        if (_coreOfferTargetInput != null) _coreOfferTargetInput.text = coreRef;
                    });
                    SetRect(offerFillBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-76f, 5f), new Vector2(-8f, -5f));
                }

                // Wave NZ: Private Core / Cored-Hull Resale Offer Composer (+core/offer <ref>=<buyer> price=<minor>)
                var offerRowCard = CreateCardRow(_industryOrderCardsRoot, "CoreOfferComposerCard", new Color(0.10f, 0.16f, 0.28f, 0.94f), 40f);
                var offerHlg = offerRowCard.AddComponent<HorizontalLayoutGroup>();
                offerHlg.spacing = 4f;
                offerHlg.padding = new RectOffset(6, 6, 4, 4);
                offerHlg.childControlWidth = true;
                offerHlg.childControlHeight = true;
                offerHlg.childForceExpandWidth = true;
                string prevTarget = _coreOfferTargetInput != null ? _coreOfferTargetInput.text : (core.CoresInHand.Count > 0 ? core.CoresInHand[0].CoreRef : hull);
                string prevBuyer = _coreOfferBuyerInput != null ? _coreOfferBuyerInput.text : string.Empty;
                string prevPrice = _coreOfferPriceInput != null ? _coreOfferPriceInput.text : string.Empty;
                _coreOfferTargetInput = CreateMiniInput(offerRowCard.transform, "#core/#hull", prevTarget);
                _coreOfferBuyerInput = CreateMiniInput(offerRowCard.transform, "Buyer", prevBuyer);
                _coreOfferPriceInput = CreateMiniInput(offerRowCard.transform, "Price cr", prevPrice);
                CreateConfirmButton(
                    offerRowCard.transform,
                    "core_offer_post",
                    "POST OFFER",
                    "CONFIRM OFFER",
                    new Color(0.16f, 0.44f, 0.54f),
                    onFirstClickPreview: () => NotifyIndustryConfirm("Post 28d private core offer (3% venue + 1% Registry cut)"),
                    onConfirmed: () =>
                    {
                        string tgt = _coreOfferTargetInput != null && !string.IsNullOrWhiteSpace(_coreOfferTargetInput.text)
                            ? _coreOfferTargetInput.text.Trim()
                            : ResolveBayTarget();
                        string buyer = _coreOfferBuyerInput != null ? _coreOfferBuyerInput.text.Trim() : string.Empty;
                        string rawCr = _coreOfferPriceInput != null ? _coreOfferPriceInput.text.Trim() : string.Empty;
                        if (decimal.TryParse(rawCr, System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out decimal cr) && cr > 0m)
                        {
                            string cmd = TacSimEconomyParsers.FormatCoreOfferCommand(tgt, buyer, cr);
                            if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                        }
                    });

                for (int o = 0; o < core.Offers.Count; o++)
                {
                    var off = core.Offers[o];
                    string acceptCmd = off.AcceptCommand;
                    string withdrawCmd = !string.IsNullOrEmpty(off.WithdrawCommand)
                        ? off.WithdrawCommand
                        : TacSimEconomyParsers.FormatCoreOfferWithdrawCommand(off.CoreId);
                    string offerId = off.CoreId;
                    coreSb.Add($"Offer #{offerId} {off.Seller}->{off.Buyer} {off.PriceText}");
                    var oc = CreateCardRow(_industryOrderCardsRoot, $"CoreOffer_{offerId}", new Color(0.12f, 0.20f, 0.32f, 0.94f), 42f);
                    var ol = CreateText(oc.transform,
                        $"[CORE OFFER #{offerId}] {off.Seller} -> {off.Buyer} · {off.PriceText} ({off.DaysLeft}d left)",
                        11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(ol.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-216f, -2f));
                    var accBtn = CreateConfirmButton(
                        oc.transform,
                        $"core_accept_{offerId}",
                        "ACCEPT",
                        "CONFIRM BUY",
                        new Color(0.14f, 0.48f, 0.36f),
                        onFirstClickPreview: () => _emitCommand?.Invoke(off.InspectCommand),
                        onConfirmed: () => _emitCommand?.Invoke(acceptCmd));
                    SetRect(accBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 5f), new Vector2(-108f, -5f));
                    var wdBtn = CreateConfirmButton(
                        oc.transform,
                        $"core_withdraw_{offerId}",
                        "WITHDRAW",
                        "CONFIRM WD",
                        new Color(0.50f, 0.22f, 0.16f),
                        onFirstClickPreview: () => NotifyIndustryConfirm($"Withdraw private offer on Core #{offerId}"),
                        onConfirmed: () => _emitCommand?.Invoke(withdrawCmd));
                    SetRect(wdBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-102f, 5f), new Vector2(-8f, -5f));
                }
                CoreDeskSummarySnapshot = string.Join(" | ", coreSb);
            }

            _firstOrderDeliverCmd = string.Empty;
            _firstOrderDeliverLabel = string.Empty;
            _firstOrderDeliverAllCmds.Clear();
            _readyOrderCollectCmds.Clear();
            _orderCancelCmdByKey.Clear();
            _orderCancelBtnByKey.Clear();
            _orderCancelLblByKey.Clear();
            _orderCancelPastHalfByKey.Clear();
            _armedIndustryCancelKey = string.Empty;
            IndustryOrdersSummarySnapshot = string.Empty;
            FirstOrderPayBillInteractableSnapshot = true;
            FirstOrderPayBillLabelSnapshot = string.Empty;
            var tradeForDeliver = _resolveTradeState != null ? _resolveTradeState() : null;
            long availCreditsMinor = tradeForDeliver != null ? tradeForDeliver.CreditsMinor : 0L;
            bool hasKnownBalance = tradeForDeliver != null && tradeForDeliver.HasCreditBalance;
            var summaryParts = new List<string>();
            bool recordedFirstPayBill = false;

            for (int i = 0; i < orders.Count; i++)
            {
                if (orders[i].Phase == IndustryOrderPhase.Ready && !string.IsNullOrEmpty(orders[i].CollectCommand))
                    _readyOrderCollectCmds.Add(orders[i].CollectCommand);
            }
            if (_readyOrderCollectCmds.Count >= 2)
            {
                var bulkCard = CreateCardRow(_industryOrderCardsRoot, "CollectAllReadyOrdersRow", new Color(0.10f, 0.30f, 0.22f, 0.96f), 34f);
                var bulkLbl = CreateText(bulkCard.transform, $"[READY] {_readyOrderCollectCmds.Count} completed orders ready for collection", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.65f, 1f, 0.80f));
                SetRect(bulkLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-190f, 0f));
                var bulkBtn = CreateButton(bulkCard.transform, $"COLLECT ALL ({_readyOrderCollectCmds.Count})", new Color(0.56f, 0.38f, 0.12f), () => TriggerCollectAllReadyOrdersForTests());
                SetRect(bulkBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-182f, 4f), new Vector2(-8f, -4f));
            }

            for (int i = 0; i < orders.Count; i++)
            {
                var ord = orders[i];
                Color bg = ord.Phase == IndustryOrderPhase.Ready
                    ? new Color(0.08f, 0.28f, 0.20f, 0.94f)
                    : new Color(0.08f, 0.16f, 0.25f, 0.94f);
                var card = CreateCardRow(_industryOrderCardsRoot, $"OrderCard_{ord.OrderId}", bg, 46f);
                string tag = ord.IsYard ? "YARD" : "WORKS";
                string orderKey = $"{(ord.IsYard ? "yard" : "works")}:{ord.OrderId}";

                var audit = TacSimEconomyParsers.AuditIndustryOrder(
                    ord,
                    slug => tradeForDeliver != null ? tradeForDeliver.GetHoldCommodityQuantity(slug) : 0,
                    (slug, reqQty) =>
                    {
                        if (tradeForDeliver == null) return (0L, 0L, 0L);
                        tradeForDeliver.EvaluateLocalAskBook(slug, reqQty, out long nextC, out long fullC, out long unitP);
                        return (nextC, fullC, unitP);
                    },
                    availCreditsMinor,
                    hasKnownBalance);

                bool hasDeliver = audit.DeliverAllCommands.Count > 0;
                if (hasDeliver && string.IsNullOrEmpty(_firstOrderDeliverCmd))
                {
                    _firstOrderDeliverCmd = audit.DeliverAllCommands[0];
                    _firstOrderDeliverLabel = audit.DeliverAllLabel;
                    _firstOrderDeliverAllCmds.AddRange(audit.DeliverAllCommands);
                }

                string stateLine = string.IsNullOrEmpty(audit.SummaryBadge)
                    ? ord.StateText
                    : $"{ord.StateText} · {audit.SummaryBadge}";
                string cardText = $"[{tag} #{ord.OrderId}] {ord.Recipe} x{ord.Quantity}\n{stateLine}";
                summaryParts.Add(cardText);

                float textRight = hasDeliver ? -378f : -216f;
                var lbl = CreateText(card.transform, cardText, 11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(textRight, -2f));

                if (ord.Phase == IndustryOrderPhase.NeedsBill)
                {
                    if (hasDeliver)
                    {
                        var capDeliverCmds = new List<string>(audit.DeliverAllCommands);
                        var delBtn = CreateButton(card.transform, audit.DeliverAllLabel, new Color(0.14f, 0.56f, 0.42f), () =>
                        {
                            // Review B-86: Pace multi-input deliveries sequentially on server receipts.
                            BatchQueue.Enqueue(capDeliverCmds, cmd => _emitCommand?.Invoke(cmd));
                        });
                        var delTxt = delBtn.GetComponentInChildren<Text>();
                        if (delTxt != null) delTxt.fontSize = 9;
                        SetRect(delBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-372f, 5f), new Vector2(-214f, -5f));
                    }
                    string buyCmd = ord.BuyCommand;
                    string payLbl = audit.CanAffordNextLine ? "PAY BILL" : "SHORT BILL";
                    Color payCol = audit.CanAffordNextLine ? new Color(0.14f, 0.48f, 0.36f) : new Color(0.30f, 0.24f, 0.22f);
                    var buyBtn = CreateButton(card.transform, payLbl, payCol, () => _emitCommand?.Invoke(buyCmd));
                    buyBtn.interactable = audit.CanAffordNextLine;
                    SetRect(buyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 5f), new Vector2(-102f, -5f));
                    if (!recordedFirstPayBill)
                    {
                        recordedFirstPayBill = true;
                        FirstOrderPayBillInteractableSnapshot = audit.CanAffordNextLine;
                        FirstOrderPayBillLabelSnapshot = payLbl;
                    }

                    // Wave NV: Per-shortfall targeted buy buttons (`+works/buy <id>=<good>` / `+yard/buy <id>=<good>`)
                    if (ord.Shortfalls != null && ord.Shortfalls.Count > 0)
                    {
                        var sfRow = CreateCardRow(_industryOrderCardsRoot, $"OrderSf_{ord.OrderId}", new Color(0.06f, 0.12f, 0.20f, 0.90f), 30f);
                        var sfLayout = sfRow.AddComponent<HorizontalLayoutGroup>();
                        sfLayout.spacing = 4f;
                        sfLayout.padding = new RectOffset(8, 8, 3, 3);
                        sfLayout.childControlWidth = true;
                        sfLayout.childControlHeight = true;
                        sfLayout.childForceExpandWidth = true;
                        sfLayout.childForceExpandHeight = true;
                        for (int sfi = 0; sfi < ord.Shortfalls.Count && sfi < 4; sfi++)
                        {
                            var sf = ord.Shortfalls[sfi];
                            string lineCmd = TacSimEconomyParsers.BuildIndustryBuyShortfallCommand(ord.IsYard, ord.OrderId, sf.GoodSlug);
                            if (string.IsNullOrEmpty(lineCmd)) continue;
                            var sfBtn = CreateButton(sfRow.transform, $"BUY {sf.RequiredQty} {sf.GoodSlug.ToUpperInvariant()}", new Color(0.16f, 0.30f, 0.44f), () => _emitCommand?.Invoke(lineCmd));
                            var sfTxt = sfBtn.GetComponentInChildren<Text>();
                            if (sfTxt != null) sfTxt.fontSize = 9;
                            if (i == 0) _firstOrderShortfallBuyBtns.Add(sfBtn);
                        }
                    }
                }
                else if (ord.Phase == IndustryOrderPhase.Ready)
                {
                    string colCmd = ord.CollectCommand;
                    string colLbl = ord.IsYard ? "COMMISSION" : "COLLECT";
                    var colBtn = CreateButton(card.transform, colLbl, new Color(0.54f, 0.36f, 0.12f), () => _emitCommand?.Invoke(colCmd));
                    SetRect(colBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 5f), new Vector2(-102f, -5f));
                }

                if (ord.Phase != IndustryOrderPhase.Ready && ord.Phase != IndustryOrderPhase.Closed)
                {
                    _orderCancelPastHalfByKey[orderKey] = audit.IsCancelPastHalf;
                    string canCmd = ord.CancelCommand;
                    _orderCancelCmdByKey[orderKey] = canCmd;
                    if (audit.IsCancelPastHalf)
                    {
                        var canBtn = CreateButton(card.transform, "PAST HALF", new Color(0.26f, 0.28f, 0.32f), null);
                        canBtn.interactable = false;
                        var canTxt = canBtn.GetComponentInChildren<Text>();
                        if (canTxt != null) canTxt.fontSize = 9;
                        SetRect(canBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-96f, 5f), new Vector2(-8f, -5f));
                        _orderCancelBtnByKey[orderKey] = canBtn;
                        _orderCancelLblByKey[orderKey] = canTxt;
                    }
                    else
                    {
                        string capKey = orderKey;
                        string capCmd = canCmd;
                        Button canBtn = null;
                        Text canTxt = null;
                        canBtn = CreateButton(card.transform, "CANCEL", new Color(0.42f, 0.18f, 0.20f), () => HandleIndustryOrderCancelClick(capKey, capCmd, canBtn, canTxt));
                        canTxt = canBtn.GetComponentInChildren<Text>();
                        if (canTxt != null) canTxt.fontSize = 9;
                        SetRect(canBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-96f, 5f), new Vector2(-8f, -5f));
                        _orderCancelBtnByKey[orderKey] = canBtn;
                        _orderCancelLblByKey[orderKey] = canTxt;
                    }
                }
            }
            // Wave OG: Production Facilities & Custom Work-Order (`@facility/*`, `@wo/*`) cards
            if (facWo.HasData)
            {
                var fwParts = new List<string>();
                if (facWo.Facilities.Count > 0) fwParts.Add($"Facilities: {facWo.Facilities.Count}");
                if (facWo.WorkOrders.Count > 0) fwParts.Add($"WorkOrders: {facWo.WorkOrders.Count}");
                if (!string.IsNullOrEmpty(facWo.LatestNotice)) fwParts.Add(facWo.LatestNotice);
                FacilityWorkOrderSummarySnapshot = string.Join(" | ", fwParts);

                for (int f = 0; f < facWo.Facilities.Count; f++)
                {
                    var fac = facWo.Facilities[f];
                    string fid = fac.Id;
                    string ownerTag = !string.IsNullOrEmpty(fac.Owner) ? $" · owner {fac.Owner}" : string.Empty;
                    string capsTag = fac.Capabilities.Count > 0 ? $" · [{string.Join(", ", fac.Capabilities)}]" : string.Empty;
                    string termsTag = !string.IsNullOrEmpty(fac.CustomersText)
                        ? (fac.MarginPermille.HasValue ? $" · {fac.CustomersText} ({fac.MarginPermille.Value}‰)" : $" · {fac.CustomersText}")
                        : string.Empty;
                    var fc = CreateCardRow(_industryOrderCardsRoot, $"FacilityCard_{fid}", new Color(0.08f, 0.22f, 0.30f, 0.95f), 40f);
                    var fl = CreateText(fc.transform,
                        $"[FACILITY #{fid}] {fac.AvailableSlots}/{fac.MaxSlots} free{ownerTag}{capsTag}{termsTag}",
                        10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(fl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-224f, -2f));
                    var selBtn = CreateButton(fc.transform, "SELECT", new Color(0.18f, 0.36f, 0.50f), () =>
                    {
                        if (_facTermsIdInput != null) _facTermsIdInput.text = fid;
                        if (_woFacilityInput != null) _woFacilityInput.text = fid;
                    });
                    SetRect(selBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-218f, 4f), new Vector2(-160f, -4f));
                    var showBtn = CreateButton(fc.transform, "SHOW", new Color(0.16f, 0.40f, 0.48f), () => _emitCommand?.Invoke(fac.ShowCommand));
                    SetRect(showBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-156f, 4f), new Vector2(-102f, -4f));
                    var recBtn = CreateConfirmButton(
                        fc.transform,
                        $"fac_reclaim_{fid}",
                        "RECLAIM",
                        "CONFIRM REC",
                        new Color(0.52f, 0.24f, 0.16f),
                        onFirstClickPreview: () => NotifyIndustryConfirm(fac.ReclaimCommand),
                        onConfirmed: () => _emitCommand?.Invoke(fac.ReclaimCommand));
                    SetRect(recBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 4f), new Vector2(-6f, -4f));
                    _facReclaimBtns[fid] = recBtn;
                }

                for (int w = 0; w < facWo.WorkOrders.Count; w++)
                {
                    var wo = facWo.WorkOrders[w];
                    string wid = wo.Id;
                    string detailTag = (!string.IsNullOrEmpty(wo.FacilityId) ? $" @ Fac #{wo.FacilityId}" : string.Empty)
                        + (wo.Quantity.HasValue ? $" · qty {wo.Quantity.Value}" : string.Empty)
                        + (!string.IsNullOrEmpty(wo.QuoteSummary) ? $" · {wo.QuoteSummary}" : string.Empty);
                    var wc = CreateCardRow(_industryOrderCardsRoot, $"WorkOrderCard_{wid}", wo.IsReadyOrCompleted ? new Color(0.08f, 0.28f, 0.22f, 0.95f) : new Color(0.10f, 0.19f, 0.30f, 0.95f), 40f);
                    var wl = CreateText(wc.transform,
                        $"[{wid}] {wo.State}{detailTag}",
                        10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(wl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-316f, -2f));
                    var showBtn = CreateButton(wc.transform, "SHOW", new Color(0.18f, 0.36f, 0.48f), () => _emitCommand?.Invoke(wo.ShowCommand));
                    SetRect(showBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-310f, 4f), new Vector2(-262f, -4f));
                    var qBtn = CreateButton(wc.transform, "QUOTE", new Color(0.22f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wo.QuoteCommand));
                    SetRect(qBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-258f, 4f), new Vector2(-202f, -4f));
                    if (wo.IsDraft)
                    {
                        var subBtn = CreateConfirmButton(
                            wc.transform,
                            $"wo_sub_{wid}",
                            "SUBMIT",
                            "CONFIRM SUB",
                            new Color(0.14f, 0.52f, 0.36f),
                            onFirstClickPreview: () => NotifyIndustryConfirm(wo.SubmitCommand),
                            onConfirmed: () => _emitCommand?.Invoke(wo.SubmitCommand));
                        SetRect(subBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-198f, 4f), new Vector2(-130f, -4f));
                        _woSubmitBtns[wid] = subBtn;
                    }
                    else if (wo.IsReadyOrCompleted)
                    {
                        var delBtn = CreateButton(wc.transform, "DELIVER", new Color(0.14f, 0.54f, 0.38f), () => _emitCommand?.Invoke(wo.DeliverCommand));
                        SetRect(delBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-198f, 4f), new Vector2(-130f, -4f));
                        _woDeliverBtns[wid] = delBtn;
                    }
                    else if (wo.IsInterrupted)
                    {
                        var rstBtn = CreateConfirmButton(
                            wc.transform,
                            $"wo_rest_{wid}",
                            "RESTAMP",
                            "CONFIRM RST",
                            new Color(0.46f, 0.32f, 0.14f),
                            onFirstClickPreview: () =>
                            {
                                string cmd = TacSimEconomyParsers.FormatWorkOrderRestampCommand(wid, _woRestampPolicyInput != null ? _woRestampPolicyInput.text : string.Empty);
                                NotifyIndustryConfirm(string.IsNullOrEmpty(cmd) ? "Enter Restamp Policy first" : cmd);
                            },
                            onConfirmed: () =>
                            {
                                string cmd = TacSimEconomyParsers.FormatWorkOrderRestampCommand(wid, _woRestampPolicyInput != null ? _woRestampPolicyInput.text : string.Empty);
                                if (!string.IsNullOrEmpty(cmd)) _emitCommand?.Invoke(cmd);
                            });
                        SetRect(rstBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-198f, 4f), new Vector2(-130f, -4f));
                        _woRestampBtns[wid] = rstBtn;
                    }
                    if (!wo.IsTerminal)
                    {
                        var canBtn = CreateConfirmButton(
                            wc.transform,
                            $"wo_can_{wid}",
                            "CANCEL",
                            "CONFIRM CAN",
                            new Color(0.54f, 0.20f, 0.22f),
                            onFirstClickPreview: () => NotifyIndustryConfirm(wo.CancelCommand),
                            onConfirmed: () => _emitCommand?.Invoke(wo.CancelCommand));
                        SetRect(canBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 4f), new Vector2(-6f, -4f));
                        _woCancelBtns[wid] = canBtn;
                    }
                }
            }

            // Wave OH: Ore Deposits, Surveyed Bands, Claims & Extraction License cards
            if (extDesk.HasData)
            {
                var extParts = new List<string>();
                if (extDesk.Deposits.Count > 0) extParts.Add($"Deposits: {extDesk.Deposits.Count}");
                if (extDesk.Claims.Count > 0) extParts.Add($"Claims: {extDesk.Claims.Count}");
                if (!string.IsNullOrEmpty(extDesk.LicenseStatus)) extParts.Add(extDesk.LicenseStatus);
                else if (!string.IsNullOrEmpty(extDesk.LatestNotice)) extParts.Add(extDesk.LatestNotice);
                ExtractionDeskSummarySnapshot = string.Join(" | ", extParts);

                if (!string.IsNullOrEmpty(extDesk.LicenseStatus))
                {
                    var licCard = CreateCardRow(_industryOrderCardsRoot, "ExtractionLicenseCard", new Color(0.08f, 0.24f, 0.30f, 0.95f), 34f);
                    var licLbl = CreateText(licCard.transform, $"[EXTRACTION LICENSE] {extDesk.LicenseStatus}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.96f, 1f));
                    SetRect(licLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                for (int d = 0; d < extDesk.Deposits.Count; d++)
                {
                    var dep = extDesk.Deposits[d];
                    string did = dep.Id;
                    string bandTag = !string.IsNullOrEmpty(dep.GradeBand) || !string.IsNullOrEmpty(dep.ReserveBand)
                        ? $" · Grade {dep.GradeBand} / Reserve {dep.ReserveBand}"
                        : string.Empty;
                    var dc = CreateCardRow(_industryOrderCardsRoot, $"DepositCard_{did}", new Color(0.08f, 0.26f, 0.24f, 0.95f), 40f);
                    var dl = CreateText(dc.transform,
                        $"[{did}] {dep.Commodity} @ #{dep.PlaceId}{bandTag}",
                        10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(dl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-246f, -2f));
                    var selBtn = CreateButton(dc.transform, "SEL", new Color(0.18f, 0.36f, 0.48f), () => { if (_extDepositInput != null) _extDepositInput.text = did; });
                    SetRect(selBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-240f, 4f), new Vector2(-194f, -4f));
                    var survBtn = CreateButton(dc.transform, "SURVEY", new Color(0.16f, 0.46f, 0.40f), () => _emitCommand?.Invoke(dep.SurveyCommand));
                    SetRect(survBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-190f, 4f), new Vector2(-128f, -4f));
                    var cycBtn = CreateButton(dc.transform, "CYCLE", new Color(0.18f, 0.40f, 0.52f), () => _emitCommand?.Invoke(dep.CycleCommand));
                    SetRect(cycBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-124f, 4f), new Vector2(-66f, -4f));
                    var stpBtn = CreateButton(dc.transform, "STOP", new Color(0.50f, 0.22f, 0.20f), () => _emitCommand?.Invoke(dep.StopCommand));
                    SetRect(stpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-62f, 4f), new Vector2(-6f, -4f));
                }

                for (int c = 0; c < extDesk.Claims.Count; c++)
                {
                    var cl = extDesk.Claims[c];
                    string cid = cl.Id;
                    string pldg = cl.IsPledged ? " [PLEDGED]" : string.Empty;
                    var cc = CreateCardRow(_industryOrderCardsRoot, $"IndustryClaimCard_{cid}", cl.IsPledged ? new Color(0.30f, 0.20f, 0.10f, 0.95f) : new Color(0.10f, 0.20f, 0.32f, 0.95f), 40f);
                    var clbl = CreateText(cc.transform,
                        $"[{cid}] {cl.Subject} · issuer {cl.Issuer} · holder {cl.Holder} · prio {cl.Priority} [{cl.ContestState}]{pldg}",
                        10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(clbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-132f, -2f));
                    var selBtn = CreateButton(cc.transform, "SEL", new Color(0.18f, 0.36f, 0.48f), () => { if (_extClaimIdInput != null) _extClaimIdInput.text = cid; });
                    SetRect(selBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 4f), new Vector2(-72f, -4f));
                    var refBtn = CreateButton(cc.transform, "SHOW", new Color(0.20f, 0.38f, 0.50f), () => _emitCommand?.Invoke(cl.ShowCommand));
                    SetRect(refBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-68f, 4f), new Vector2(-6f, -4f));
                }
            }

            // Wave OI: Ship-Mind Berth Status, Wreck Sites & Endpoint Ledger cards
            if (wrkDesk.HasData)
            {
                var wlParts = new List<string>();
                if (wrkDesk.ShipMind.State != "unknown") wlParts.Add(wrkDesk.ShipMind.SummaryText);
                if (wrkDesk.WreckSites.Count > 0) wlParts.Add($"Wrecks: {wrkDesk.WreckSites.Count}");
                if (!string.IsNullOrEmpty(wrkDesk.EndpointHeader)) wlParts.Add(wrkDesk.EndpointHeader);
                if (wrkDesk.Reservations.Count > 0) wlParts.Add($"Reserves: {wrkDesk.Reservations.Count}");
                WreckAndLedgerSummarySnapshot = string.Join(" | ", wlParts);

                if (wrkDesk.ShipMind.State != "unknown")
                {
                    var smCard = CreateCardRow(_industryOrderCardsRoot, "ShipMindBerthCard", wrkDesk.ShipMind.RefitBlocked ? new Color(0.32f, 0.18f, 0.10f, 0.95f) : new Color(0.08f, 0.24f, 0.28f, 0.95f), 38f);
                    string warn = wrkDesk.ShipMind.RefitBlocked ? " [REFIT BLOCKED]" : string.Empty;
                    var smLbl = CreateText(smCard.transform, $"[SHIP MIND{warn}] {wrkDesk.ShipMind.SummaryText}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(smLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                for (int w = 0; w < wrkDesk.WreckSites.Count; w++)
                {
                    var ws = wrkDesk.WreckSites[w];
                    string wid = ws.WreckId;
                    string ep = ws.EndpointId;
                    var wc = CreateCardRow(_industryOrderCardsRoot, $"WreckSiteCard_{wid}_{ep}", new Color(0.16f, 0.22f, 0.30f, 0.95f), 38f);
                    var wl = CreateText(wc.transform, $"[WRECK #{wid}] in #{ws.SiteId} · Endpoint #{ep}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(wl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-176f, -2f));
                    var selBtn = CreateButton(wc.transform, "SELECT", new Color(0.18f, 0.36f, 0.48f), () =>
                    {
                        if (_wreckIdInput != null) _wreckIdInput.text = wid;
                        if (_wreckFromEpInput != null) _wreckFromEpInput.text = ep;
                        if (_invLedgerEpInput != null) _invLedgerEpInput.text = ep;
                    });
                    SetRect(selBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-170f, 4f), new Vector2(-106f, -4f));
                    var listBtn = CreateButton(wc.transform, "LOTS", new Color(0.16f, 0.42f, 0.40f), () => _emitCommand?.Invoke(ws.ListLotsCommand));
                    SetRect(listBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-102f, 4f), new Vector2(-6f, -4f));
                }

                if (!string.IsNullOrEmpty(wrkDesk.EndpointHeader))
                {
                    string qTag = !string.IsNullOrEmpty(wrkDesk.QuarantineReason) ? $" · QUARANTINED: {wrkDesk.QuarantineReason}" : string.Empty;
                    var epCard = CreateCardRow(_industryOrderCardsRoot, "InvEndpointLedgerCard", !string.IsNullOrEmpty(wrkDesk.QuarantineReason) ? new Color(0.36f, 0.12f, 0.14f, 0.95f) : new Color(0.08f, 0.20f, 0.28f, 0.95f), 34f);
                    var epLbl = CreateText(epCard.transform, $"[LEDGER] {wrkDesk.EndpointHeader} · {wrkDesk.PoolRows.Count} pool(s){qTag}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(epLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                for (int r = 0; r < wrkDesk.Reservations.Count; r++)
                {
                    var res = wrkDesk.Reservations[r];
                    var rc = CreateCardRow(_industryOrderCardsRoot, $"InvReservationCard_{r}", new Color(0.10f, 0.18f, 0.28f, 0.94f), 34f);
                    var rl = CreateText(rc.transform, $"[RESERVE] {res.Commodity} · {res.Amount} x {res.ReservationHex} [{res.State}]", 10, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.88f, 0.96f, 1f));
                    SetRect(rl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }
            }

            // Wave OJ: Autonomy Posture, Rig Cab Console Handoff, Occator Operational Loans & Captives cards
            if (autoDesk.HasData)
            {
                var auParts = new List<string>();
                if (!string.IsNullOrEmpty(autoDesk.ShipPosture)) auParts.Add($"Ship: {autoDesk.ShipPosture}");
                if (autoDesk.RigPostures.Count > 0) auParts.Add($"Rigs: {autoDesk.RigPostures.Count}");
                if (autoDesk.RigLoans.Count > 0) auParts.Add($"Loans: {autoDesk.RigLoans.Count}");
                if (autoDesk.Captives.Count > 0) auParts.Add($"Captives: {autoDesk.Captives.Count}");
                else if (autoDesk.CaptivesEmpty) auParts.Add("Captives: 0");
                AutonomySummarySnapshot = string.Join(" | ", auParts);

                if (!string.IsNullOrEmpty(autoDesk.ShipPosture))
                {
                    var spCard = CreateCardRow(_industryOrderCardsRoot, "ShipPostureCard", new Color(0.08f, 0.22f, 0.30f, 0.95f), 34f);
                    string unitTag = !string.IsNullOrEmpty(autoDesk.ShipUnitName) ? $" ({autoDesk.ShipUnitName})" : string.Empty;
                    var spLbl = CreateText(spCard.transform, $"[POSTURE] Ship{unitTag}: {autoDesk.ShipPosture}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(spLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                for (int rp = 0; rp < autoDesk.RigPostures.Count; rp++)
                {
                    var row = autoDesk.RigPostures[rp];
                    Color bg = row.Delivery == "jammed" ? new Color(0.36f, 0.14f, 0.14f, 0.95f) : new Color(0.09f, 0.20f, 0.28f, 0.94f);
                    var card = CreateCardRow(_industryOrderCardsRoot, $"RigPostureCard_{row.Slot}", bg, 34f);
                    var lbl = CreateText(card.transform, $"[RIG {row.Slot} POSTURE] {row.Posture} [{row.Delivery}]", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                if (autoDesk.ActiveCabConsole != null)
                {
                    var cab = autoDesk.ActiveCabConsole;
                    var cabCard = CreateCardRow(_industryOrderCardsRoot, "RigCabConsoleCard", new Color(0.10f, 0.28f, 0.24f, 0.95f), 38f);
                    var cabLbl = CreateText(cabCard.transform, $"[CAB] Rig {cab.Slot} {cab.Station} (#{cab.UnitId})", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(cabLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-190f, -2f));
                    _cabFocusBtn = CreateButton(cabCard.transform, "FOCUS", new Color(0.18f, 0.38f, 0.50f), () => _emitCommand?.Invoke(cab.FocusCommand));
                    SetRect(_cabFocusBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-184f, 4f), new Vector2(-104f, -4f));
                    _cabHandoffBtn = CreateButton(cabCard.transform, "CONTROL", new Color(0.14f, 0.50f, 0.36f), () => _emitCommand?.Invoke(cab.HandoffCommand));
                    SetRect(_cabHandoffBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 4f), new Vector2(-6f, -4f));
                }

                if (autoDesk.PendingLoanOffer != null)
                {
                    var offer = autoDesk.PendingLoanOffer;
                    var offerCard = CreateCardRow(_industryOrderCardsRoot, $"RigLoanOfferCard_{offer.Slot}", new Color(0.24f, 0.22f, 0.10f, 0.95f), 38f);
                    var offerLbl = CreateText(offerCard.transform, $"[OCCATOR LOANS] Rig {offer.Slot} operational loan agreement ready", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(offerLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-124f, -2f));
                    _acceptRigLoansBtn = CreateConfirmButton(
                        offerCard.transform,
                        $"accept_rig_loans_{offer.Slot}",
                        "ACCEPT",
                        "CONFIRM",
                        new Color(0.16f, 0.48f, 0.34f),
                        onFirstClickPreview: () => NotifyIndustryConfirm(offer.AcceptCommand),
                        onConfirmed: () => _emitCommand?.Invoke(offer.AcceptCommand));
                    SetRect(_acceptRigLoansBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-118f, 4f), new Vector2(-6f, -4f));
                }

                for (int rl = 0; rl < autoDesk.RigLoans.Count; rl++)
                {
                    var loan = autoDesk.RigLoans[rl];
                    var lc = CreateCardRow(_industryOrderCardsRoot, $"RigLoanCard_{loan.Slot}_{loan.GrantId}", new Color(0.10f, 0.19f, 0.29f, 0.94f), 34f);
                    string stateTxt = loan.Allowed ? "allowed now" : "inactive";
                    string delTxt = loan.Delegable ? "delegable" : "no onward delegation";
                    var ll = CreateText(lc.transform, $"[LOAN #{loan.GrantId}] Rig {loan.Slot} · {loan.Capability} · {stateTxt} · {delTxt}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(ll.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                for (int ci = 0; ci < autoDesk.Captives.Count; ci++)
                {
                    var cap = autoDesk.Captives[ci];
                    string cid = cap.Id;
                    string relCmd = cap.ReleaseCommand;
                    var cc = CreateCardRow(_industryOrderCardsRoot, $"CaptiveCard_{cid}", new Color(0.28f, 0.14f, 0.24f, 0.95f), 38f);
                    var cl = CreateText(cc.transform, $"[CAPTIVE] {cap.Name} (#{cid}) · {cap.Carrier} · {cap.Condition} · {cap.HoursHeld} IC h", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(cl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-114f, -2f));
                    var relBtn = CreateConfirmButton(
                        cc.transform,
                        $"release_captive_{cid}",
                        "RELEASE",
                        "CONFIRM",
                        new Color(0.56f, 0.20f, 0.22f),
                        onFirstClickPreview: () => NotifyIndustryConfirm(relCmd),
                        onConfirmed: () => _emitCommand?.Invoke(relCmd));
                    SetRect(relBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 4f), new Vector2(-6f, -4f));
                    _captiveReleaseBtns[cid] = relBtn;
                }
            }

            // Wave OK: Corridor Hazard Atlas, Vendor Custody Sale Contract & World Time / Rules Packs cards
            if (corridorDesk.HasData)
            {
                var caParts = new List<string>();
                if (!string.IsNullOrEmpty(corridorDesk.CorridorId))
                {
                    string verdict = corridorDesk.InterdictedVerdict == "interdicted" ? "INTERDICTED" :
                        (corridorDesk.InterdictedVerdict == "clear" ? "CLEAR" : $"{corridorDesk.LegCount} leg(s)");
                    caParts.Add($"Corridor {corridorDesk.CorridorId} ({verdict})");
                }
                if (corridorDesk.VendorCustodyOffer != null) caParts.Add($"Custody Contract #{corridorDesk.VendorCustodyOffer.ContractId}");
                if (corridorDesk.HasWorldTime) caParts.Add(corridorDesk.WorldTimeSummaryText);
                if (corridorDesk.Packs.Count > 0) caParts.Add($"Packs: {corridorDesk.Packs.Count}");
                CorridorAtlasSummarySnapshot = string.Join(" | ", caParts);

                if (!string.IsNullOrEmpty(corridorDesk.CorridorId))
                {
                    bool interdicted = corridorDesk.InterdictedVerdict == "interdicted";
                    var headCard = CreateCardRow(_industryOrderCardsRoot, "CorridorAtlasHeadCard", interdicted ? new Color(0.36f, 0.14f, 0.12f, 0.95f) : new Color(0.08f, 0.22f, 0.30f, 0.95f), 36f);
                    string vTag = interdicted ? " [INTERDICTED]" : (corridorDesk.InterdictedVerdict == "clear" ? " [CLEAR]" : string.Empty);
                    var headLbl = CreateText(headCard.transform, $"[CORRIDOR{vTag}] {corridorDesk.CorridorId} · {corridorDesk.LegCount} leg(s) · {corridorDesk.Controller}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(headLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                for (int li = 0; li < corridorDesk.Legs.Count; li++)
                {
                    var leg = corridorDesk.Legs[li];
                    bool risky = leg.RaisesInterception || leg.DomainStatus == "promotes";
                    var lc = CreateCardRow(_industryOrderCardsRoot, $"CorridorLegCard_{leg.LegNumber}", risky ? new Color(0.32f, 0.16f, 0.12f, 0.94f) : new Color(0.10f, 0.19f, 0.28f, 0.94f), 34f);
                    string hazTxt = leg.Hazard >= 0 ? $" · Haz {leg.Hazard}/Int {leg.Interdiction}" : string.Empty;
                    string domTxt = !string.IsNullOrEmpty(leg.DomainNote) ? $" · {leg.DomainNote}" : string.Empty;
                    var ll = CreateText(lc.transform, $"[LEG {leg.LegNumber}] -> #{leg.ToPlaceId}{hazTxt}{domTxt}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(ll.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                if (corridorDesk.VendorCustodyOffer != null)
                {
                    var offer = corridorDesk.VendorCustodyOffer;
                    var oc = CreateCardRow(_industryOrderCardsRoot, $"VendorCustodyOfferCard_{offer.ContractId}", new Color(0.18f, 0.26f, 0.14f, 0.95f), 38f);
                    var ol = CreateText(oc.transform, $"[CUSTODY OFFER] Contract #{offer.ContractId} payment escrowed", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(ol.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-194f, -2f));
                    _inspectVendorCustodyBtn = CreateButton(oc.transform, "SHOW", new Color(0.20f, 0.36f, 0.48f), () => _emitCommand?.Invoke(offer.ShowCommand));
                    SetRect(_inspectVendorCustodyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 4f), new Vector2(-114f, -4f));
                    _acceptVendorCustodyBtn = CreateConfirmButton(
                        oc.transform,
                        $"accept_vendor_custody_{offer.ContractId}",
                        "ACCEPT",
                        "CONFIRM",
                        new Color(0.14f, 0.50f, 0.34f),
                        onFirstClickPreview: () => NotifyIndustryConfirm(offer.AcceptCommand),
                        onConfirmed: () => _emitCommand?.Invoke(offer.AcceptCommand));
                    SetRect(_acceptVendorCustodyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 4f), new Vector2(-6f, -4f));
                }

                if (corridorDesk.HasWorldTime)
                {
                    var tc = CreateCardRow(_industryOrderCardsRoot, "WorldTimeClockCard", !string.IsNullOrEmpty(corridorDesk.WorldTimeFrozenText) ? new Color(0.32f, 0.18f, 0.12f, 0.95f) : new Color(0.08f, 0.24f, 0.28f, 0.95f), 34f);
                    string fTag = !string.IsNullOrEmpty(corridorDesk.WorldTimeFrozenText) ? $" · {corridorDesk.WorldTimeFrozenText}" : string.Empty;
                    var tl = CreateText(tc.transform, $"[WORLD CLOCK] {corridorDesk.WorldTimeSummaryText}{fTag}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(tl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                if (!string.IsNullOrEmpty(corridorDesk.PackNextShowCommand))
                {
                    string nextPackCmd = corridorDesk.PackNextShowCommand;
                    var pc = CreateCardRow(_industryOrderCardsRoot, "RulesPackNextCard", new Color(0.12f, 0.20f, 0.32f, 0.94f), 36f);
                    var pl = CreateText(pc.transform, $"[PACK] {corridorDesk.PackShowHeader} ({corridorDesk.PackEntries.Count} entries shown)", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(pl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-118f, -2f));
                    _rulesPackNextPageBtn = CreateButton(pc.transform, "NEXT PAGE", new Color(0.20f, 0.38f, 0.50f), () => _emitCommand?.Invoke(nextPackCmd));
                    SetRect(_rulesPackNextPageBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-112f, 4f), new Vector2(-6f, -4f));
                }
            }

            // Wave OL: Mind License Marketplace, Renewals & Private Trade Offer cards
            if (mindMktDesk.HasData)
            {
                var mmParts = new List<string>();
                if (mindMktDesk.Listings.Count > 0) mmParts.Add($"Listings: {mindMktDesk.Listings.Count}");
                if (mindMktDesk.Holdings.Count > 0) mmParts.Add($"Licenses: {mindMktDesk.Holdings.Count}");
                if (mindMktDesk.WaitingPurchases.Count > 0) mmParts.Add($"Escrows: {mindMktDesk.WaitingPurchases.Count}");
                if (mindMktDesk.RenewalOffer != null) mmParts.Add($"Renew #{mindMktDesk.RenewalOffer.LicenseId}");
                if (mindMktDesk.PrivateTradeOffers.Count > 0) mmParts.Add($"Offers: {mindMktDesk.PrivateTradeOffers.Count}");
                MindMarketSummarySnapshot = string.Join(" | ", mmParts);

                string orgFilter = _mindMarketOrgInput != null ? _mindMarketOrgInput.text : string.Empty;

                for (int ml = 0; ml < mindMktDesk.Listings.Count; ml++)
                {
                    var row = mindMktDesk.Listings[ml];
                    string code = row.Code;
                    var lc = CreateCardRow(_industryOrderCardsRoot, $"MindListingCard_{code}", new Color(0.10f, 0.17f, 0.30f, 0.95f), 38f);
                    var ll = CreateText(lc.transform, $"[MIND {code}] {row.Name} ({row.Form} · Cls {row.CoreClass}) · {row.PriceText}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(ll.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-176f, -2f));
                    var termsBtn = CreateButton(lc.transform, "TERMS", new Color(0.20f, 0.34f, 0.50f), () => _emitCommand?.Invoke(row.DetailCommand));
                    SetRect(termsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-170f, 4f), new Vector2(-94f, -4f));
                    var qBtn = CreateButton(lc.transform, "QUOTE", new Color(0.16f, 0.46f, 0.36f), () =>
                    {
                        string c = TacSimEconomyParsers.FormatMindsBuyStepCommand(code, "quote", orgFilter);
                        if (!string.IsNullOrEmpty(c)) _emitCommand?.Invoke(c);
                    });
                    SetRect(qBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-88f, 4f), new Vector2(-6f, -4f));
                }

                if (mindMktDesk.Detail != null)
                {
                    var det = mindMktDesk.Detail;
                    string dCode = det.Code;
                    string payCmd = TacSimEconomyParsers.FormatMindsBuyStepCommand(dCode, "pay", orgFilter);
                    string compCmd = TacSimEconomyParsers.FormatMindsBuyStepCommand(dCode, "complete", orgFilter);
                    string refCmd = TacSimEconomyParsers.FormatMindsBuyStepCommand(dCode, "refund", orgFilter);
                    var dc = CreateCardRow(_industryOrderCardsRoot, $"MindDetailCard_{dCode}", new Color(0.14f, 0.22f, 0.34f, 0.96f), 40f);
                    var dl = CreateText(dc.transform, $"[LISTING {dCode}] {det.Name} · {det.QuoteState.ToUpperInvariant()}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(dl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-282f, -2f));
                    _mindDetailPayBtn = CreateConfirmButton(dc.transform, $"mind_pay_{dCode}", "PAY", "CONFIRM", new Color(0.16f, 0.48f, 0.34f),
                        () => NotifyIndustryConfirm(payCmd),
                        () => { if (!string.IsNullOrEmpty(payCmd)) _emitCommand?.Invoke(payCmd); });
                    SetRect(_mindDetailPayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-276f, 4f), new Vector2(-190f, -4f));
                    _mindDetailCompleteBtn = CreateConfirmButton(dc.transform, $"mind_comp_{dCode}", "COMPLETE", "CONFIRM", new Color(0.18f, 0.44f, 0.48f),
                        () => NotifyIndustryConfirm(compCmd),
                        () => { if (!string.IsNullOrEmpty(compCmd)) _emitCommand?.Invoke(compCmd); });
                    SetRect(_mindDetailCompleteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-184f, 4f), new Vector2(-96f, -4f));
                    _mindDetailRefundBtn = CreateConfirmButton(dc.transform, $"mind_ref_{dCode}", "REFUND", "CONFIRM", new Color(0.52f, 0.22f, 0.20f),
                        () => NotifyIndustryConfirm(refCmd),
                        () => { if (!string.IsNullOrEmpty(refCmd)) _emitCommand?.Invoke(refCmd); });
                    SetRect(_mindDetailRefundBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-90f, 4f), new Vector2(-6f, -4f));
                }

                if (mindMktDesk.RenewalOffer != null)
                {
                    var ren = mindMktDesk.RenewalOffer;
                    string rPay = TacSimEconomyParsers.FormatMindsRenewCommand(ren.LicenseId, "pay", orgFilter);
                    string rDec = TacSimEconomyParsers.FormatMindsRenewCommand(ren.LicenseId, "decline", orgFilter);
                    var rc = CreateCardRow(_industryOrderCardsRoot, $"MindRenewCard_{ren.LicenseId}", new Color(0.24f, 0.22f, 0.10f, 0.95f), 38f);
                    var rl = CreateText(rc.transform, $"[RENEW LIC #{ren.LicenseId}] {ren.PriceText} ({ren.TermDays}+{ren.GraceDays}d · {ren.HoursLeft}h left)", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(rl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-196f, -2f));
                    _mindRenewPayBtn = CreateConfirmButton(rc.transform, $"mind_rpay_{ren.LicenseId}", "PAY", "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                        () => NotifyIndustryConfirm(rPay),
                        () => { if (!string.IsNullOrEmpty(rPay)) _emitCommand?.Invoke(rPay); });
                    SetRect(_mindRenewPayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-190f, 4f), new Vector2(-102f, -4f));
                    _mindRenewDeclineBtn = CreateConfirmButton(rc.transform, $"mind_rdec_{ren.LicenseId}", "DECLINE", "CONFIRM", new Color(0.52f, 0.20f, 0.22f),
                        () => NotifyIndustryConfirm(rDec),
                        () => { if (!string.IsNullOrEmpty(rDec)) _emitCommand?.Invoke(rDec); });
                    SetRect(_mindRenewDeclineBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-96f, 4f), new Vector2(-6f, -4f));
                }

                for (int ti = 0; ti < mindMktDesk.PrivateTradeOffers.Count; ti++)
                {
                    var off = mindMktDesk.PrivateTradeOffers[ti];
                    string key = $"{off.Kind}:{off.SubjectId}";
                    string accCmd = off.AcceptCommand;
                    var tc = CreateCardRow(_industryOrderCardsRoot, $"MindTradeOfferCard_{off.Kind}_{off.SubjectId}", new Color(0.16f, 0.24f, 0.16f, 0.95f), 38f);
                    var tl = CreateText(tc.transform, $"[{(off.Kind == "resale" ? "RESALE" : "CHARTER")} #{off.SubjectId}] {off.PriceText} ({off.MinutesLeft}m left)", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(tl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-114f, -2f));
                    if (!string.IsNullOrEmpty(accCmd))
                    {
                        var accBtn = CreateConfirmButton(tc.transform, $"mind_tacc_{off.Kind}_{off.SubjectId}", "ACCEPT", "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                            () => NotifyIndustryConfirm(accCmd),
                            () => _emitCommand?.Invoke(accCmd));
                        SetRect(accBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 4f), new Vector2(-6f, -4f));
                        _mindPrivateAcceptBtns[key] = accBtn;
                    }
                }
            }

            // Wave OM: Sortie Planning, Consent Fences, Active Roster & Station Lease Control cards
            if (sortiePlanDesk.HasData)
            {
                var spParts = new List<string>();
                if (sortiePlanDesk.Presets.Count > 0) spParts.Add($"Presets: {sortiePlanDesk.Presets.Count}");
                if (sortiePlanDesk.Drafts.Count > 0) spParts.Add($"Drafts: {sortiePlanDesk.Drafts.Count}");
                if (sortiePlanDesk.ActiveRoster != null) spParts.Add($"Roster: {sortiePlanDesk.ActiveRoster.Status}");
                if (sortiePlanDesk.Billets.Count > 0) spParts.Add($"Billets: {sortiePlanDesk.Billets.Count}");
                SortiePlanningSummarySnapshot = string.Join(" | ", spParts);

                if (!string.IsNullOrEmpty(sortiePlanDesk.AcceptFenceCommand) || !string.IsNullOrEmpty(sortiePlanDesk.ReadyFenceCommand))
                {
                    var fc = CreateCardRow(_industryOrderCardsRoot, "SortieConsentFenceCard", new Color(0.14f, 0.26f, 0.22f, 0.96f), 40f);
                    var fl = CreateText(fc.transform, "[SORTIE CONSENT] Assignment consent fence ready", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(fl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-280f, -2f));
                    if (!string.IsNullOrEmpty(sortiePlanDesk.AcceptFenceCommand))
                    {
                        string acc = sortiePlanDesk.AcceptFenceCommand;
                        _sortieConsentAcceptBtn = CreateButton(fc.transform, "ACCEPT", new Color(0.16f, 0.48f, 0.36f), () => _emitCommand?.Invoke(acc));
                        SetRect(_sortieConsentAcceptBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-274f, 4f), new Vector2(-190f, -4f));
                    }
                    if (!string.IsNullOrEmpty(sortiePlanDesk.ReadyFenceCommand))
                    {
                        string rdy = sortiePlanDesk.ReadyFenceCommand;
                        _sortieConsentReadyBtn = CreateButton(fc.transform, "READY", new Color(0.18f, 0.44f, 0.50f), () => _emitCommand?.Invoke(rdy));
                        SetRect(_sortieConsentReadyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-184f, 4f), new Vector2(-100f, -4f));
                    }
                    if (!string.IsNullOrEmpty(sortiePlanDesk.DeclineFenceCommand))
                    {
                        string dec = sortiePlanDesk.DeclineFenceCommand;
                        _sortieConsentDeclineBtn = CreateConfirmButton(fc.transform, "sortie_fence_decline", "DECLINE", "CONFIRM", new Color(0.54f, 0.20f, 0.22f),
                            () => NotifyIndustryConfirm(dec),
                            () => _emitCommand?.Invoke(dec));
                        SetRect(_sortieConsentDeclineBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-94f, 4f), new Vector2(-6f, -4f));
                    }
                }

                if (sortiePlanDesk.ActiveRoster != null)
                {
                    var ar = sortiePlanDesk.ActiveRoster;
                    var rc = CreateCardRow(_industryOrderCardsRoot, $"SortieRosterCard_{ar.DraftId}_{ar.ActivationRev}", new Color(0.10f, 0.20f, 0.32f, 0.95f), 38f);
                    var rl = CreateText(rc.transform, $"[ROSTER {ar.Status.ToUpperInvariant()}] Draft #{ar.DraftId}:{ar.ActivationRev} · {ar.Duty} · {ar.Slots.Count} slot(s)", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(rl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-124f, -2f));
                    if (!string.IsNullOrEmpty(ar.DeactivateCommand))
                    {
                        string deact = ar.DeactivateCommand;
                        _sortieRosterDeactivateBtn = CreateConfirmButton(rc.transform, $"sortie_deact_{ar.DraftId}", "DEACTIVATE", "CONFIRM", new Color(0.52f, 0.20f, 0.22f),
                            () => NotifyIndustryConfirm(deact),
                            () => _emitCommand?.Invoke(deact));
                        SetRect(_sortieRosterDeactivateBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-118f, 4f), new Vector2(-6f, -4f));
                    }
                }

                if (!string.IsNullOrEmpty(sortiePlanDesk.DrivingStatusText))
                {
                    var sc = CreateCardRow(_industryOrderCardsRoot, "StationDrivingCard", new Color(0.10f, 0.24f, 0.30f, 0.95f), 38f);
                    var sl = CreateText(sc.transform, $"[STATION] {sortiePlanDesk.DrivingStatusText}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(sl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-202f, -2f));
                    if (!string.IsNullOrEmpty(sortiePlanDesk.DrivingUnitId) && !string.IsNullOrEmpty(sortiePlanDesk.DrivingStation))
                    {
                        string relCmd = TacSimEconomyParsers.FormatStationReleaseCommand(sortiePlanDesk.DrivingUnitId, sortiePlanDesk.DrivingStation);
                        string canCmd = TacSimEconomyParsers.FormatStationCancelCommand(sortiePlanDesk.DrivingUnitId, sortiePlanDesk.DrivingStation);
                        _stationDrivingReleaseBtn = CreateConfirmButton(sc.transform, "station_rel_driving", "RELEASE", "CONFIRM", new Color(0.52f, 0.20f, 0.22f),
                            () => NotifyIndustryConfirm(relCmd),
                            () => { if (!string.IsNullOrEmpty(relCmd)) _emitCommand?.Invoke(relCmd); });
                        SetRect(_stationDrivingReleaseBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-196f, 4f), new Vector2(-106f, -4f));
                        _stationDrivingCancelBtn = CreateButton(sc.transform, "CANCEL", new Color(0.24f, 0.34f, 0.48f), () =>
                        {
                            if (!string.IsNullOrEmpty(canCmd)) _emitCommand?.Invoke(canCmd);
                        });
                        SetRect(_stationDrivingCancelBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-100f, 4f), new Vector2(-6f, -4f));
                    }
                }
            }

            // Wave ON: Carrier Journeys & Mind Workshop / Proving / Doctrine cards
            if (journeyMindDesk.HasData)
            {
                var jmParts = new List<string>();
                if (journeyMindDesk.Journeys.Count > 0) jmParts.Add($"Journeys: {journeyMindDesk.Journeys.Count}");
                if (journeyMindDesk.JourneyDetail != null) jmParts.Add($"{(journeyMindDesk.JourneyDetail.IsPlanned ? "Plan" : "Journey")}: {journeyMindDesk.JourneyDetail.Carrier}");
                if (journeyMindDesk.DraftNames.Count > 0) jmParts.Add($"Drafts: {journeyMindDesk.DraftNames.Count}");
                if (journeyMindDesk.ProvingRuns.Count > 0) jmParts.Add($"Runs: {journeyMindDesk.ProvingRuns.Count}");
                if (journeyMindDesk.DoctrinePage != null) jmParts.Add($"Doctrine: {journeyMindDesk.DoctrinePage.Preset}");
                JourneyWorkshopSummarySnapshot = string.Join(" | ", jmParts);

                if (journeyMindDesk.JourneyDetail != null)
                {
                    var jd = journeyMindDesk.JourneyDetail;
                    string tag = jd.IsPlanned ? "PLANNED DRY-RUN" : $"JOURNEY #{jd.Id}";
                    string anom = !string.IsNullOrEmpty(jd.Anomaly) ? $" · ANOMALY: {jd.Anomaly}" : string.Empty;
                    var jdc = CreateCardRow(_industryOrderCardsRoot, $"JourneyDetailCard_{jd.Id}", !string.IsNullOrEmpty(jd.Anomaly) ? new Color(0.36f, 0.16f, 0.14f, 0.96f) : new Color(0.08f, 0.22f, 0.34f, 0.96f), 40f);
                    var jdl = CreateText(jdc.transform, $"[{tag}] {jd.Carrier} on `{jd.RouteId}` · {jd.State} ({jd.Cursor}/{jd.TotalLegs} legs){anom}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(jdl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-132f, -2f));
                    if (!string.IsNullOrEmpty(jd.CommitDepartCommand))
                    {
                        string commitCmd = jd.CommitDepartCommand;
                        _journeyCommitPlannedBtn = CreateConfirmButton(jdc.transform, "journey_commit_plan", "COMMIT GO", "CONFIRM", new Color(0.14f, 0.48f, 0.34f),
                            () => NotifyIndustryConfirm(commitCmd),
                            () => _emitCommand?.Invoke(commitCmd));
                        SetRect(_journeyCommitPlannedBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 4f), new Vector2(-6f, -4f));
                    }
                }

                if (!string.IsNullOrEmpty(journeyMindDesk.PendingReserveFileCommand))
                {
                    string fileCmd = journeyMindDesk.PendingReserveFileCommand;
                    var rfc = CreateCardRow(_industryOrderCardsRoot, "MindReserveFileCard", new Color(0.30f, 0.24f, 0.10f, 0.96f), 38f);
                    var rfl = CreateText(rfc.transform, $"[CHARTER RESERVED] Complete filing: {fileCmd}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(rfl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-132f, -2f));
                    _mindCompleteReserveFileBtn = CreateConfirmButton(rfc.transform, "mind_complete_file", "FILE NOW", "CONFIRM", new Color(0.16f, 0.48f, 0.34f),
                        () => NotifyIndustryConfirm(fileCmd),
                        () => _emitCommand?.Invoke(fileCmd));
                    SetRect(_mindCompleteReserveFileBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 4f), new Vector2(-6f, -4f));
                }

                if (journeyMindDesk.DraftInfo != null)
                {
                    var di = journeyMindDesk.DraftInfo;
                    var dic = CreateCardRow(_industryOrderCardsRoot, $"MindDraftInfoCard_{di.Name}", new Color(0.12f, 0.20f, 0.34f, 0.95f), 36f);
                    var dil = CreateText(dic.transform, $"[MIND DRAFT] {di.Name} · {di.Bytes} B · Class {di.DeclaredClass} · Edit {di.Edit} · Rev {di.Revision} · {di.NamedVersions} named", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(dil.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-10f, -2f));
                }

                for (int ri = 0; ri < journeyMindDesk.ProvingRuns.Count; ri++)
                {
                    var run = journeyMindDesk.ProvingRuns[ri];
                    string rid = run.Id;
                    var rc = CreateCardRow(_industryOrderCardsRoot, $"ProvingRunCard_{rid}", new Color(0.10f, 0.20f, 0.30f, 0.95f), 38f);
                    var rl = CreateText(rc.transform, $"[PROVE #{rid}] {run.Status} · {run.Games} games · {run.UnitMinutes} unit-min", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(rl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-260f, -2f));
                    if (!string.IsNullOrEmpty(run.ReportCommand))
                    {
                        string repCmd = run.ReportCommand;
                        var repBtn = CreateButton(rc.transform, "REPORT", new Color(0.16f, 0.44f, 0.38f), () => _emitCommand?.Invoke(repCmd));
                        SetRect(repBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-254f, 4f), new Vector2(-180f, -4f));
                    }
                    if (!string.IsNullOrEmpty(run.CancelCommand))
                    {
                        string canCmd = run.CancelCommand;
                        var canBtn = CreateConfirmButton(rc.transform, $"prove_can_{rid}", "CANCEL", "CONFIRM", new Color(0.52f, 0.20f, 0.22f),
                            () => NotifyIndustryConfirm(canCmd),
                            () => _emitCommand?.Invoke(canCmd));
                        SetRect(canBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-174f, 4f), new Vector2(-94f, -4f));
                        _mindProvingCancelBtns[rid] = canBtn;
                    }
                    string fgtCmd = run.ForgetCommand;
                    var fgtBtn = CreateConfirmButton(rc.transform, $"prove_fgt_{rid}", "FORGET", "CONFIRM", new Color(0.32f, 0.24f, 0.38f),
                        () => NotifyIndustryConfirm(fgtCmd),
                        () => _emitCommand?.Invoke(fgtCmd));
                    SetRect(fgtBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-88f, 4f), new Vector2(-6f, -4f));
                    _mindProvingForgetBtns[rid] = fgtBtn;
                }

                if (journeyMindDesk.ProvingReport != null)
                {
                    var pr = journeyMindDesk.ProvingReport;
                    var prc = CreateCardRow(_industryOrderCardsRoot, $"ProvingReportCard_{pr.RunId}_{pr.Page}", new Color(0.10f, 0.24f, 0.26f, 0.95f), 38f);
                    string preview = pr.Lines.Count > 0 ? pr.Lines[0] : "(empty page)";
                    var prl = CreateText(prc.transform, $"[REPORT #{pr.RunId} P{pr.Page}/{pr.TotalPages}] {preview}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(prl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-106f, -2f));
                    if (!string.IsNullOrEmpty(pr.NextCommand))
                    {
                        string nextCmd = pr.NextCommand;
                        _mindProvingReportNextBtn = CreateButton(prc.transform, "NEXT P", new Color(0.18f, 0.38f, 0.50f), () => _emitCommand?.Invoke(nextCmd));
                        SetRect(_mindProvingReportNextBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-100f, 4f), new Vector2(-6f, -4f));
                    }
                }
            }

            // Wave OO: Loss Recovery Loaners & Sensor Contacts / Propagation Envelopes cards
            if (recoveryDesk.HasData)
            {
                var rcParts = new List<string>();
                if (recoveryDesk.WaitingCount.HasValue) rcParts.Add($"Queue: {recoveryDesk.WaitingCount.Value}");
                if (recoveryDesk.ActiveLoaner != null) rcParts.Add($"Loaner #{recoveryDesk.ActiveLoaner.LoanerId}");
                if (recoveryDesk.Contacts.Count > 0) rcParts.Add($"Contacts: {recoveryDesk.Contacts.Count}");
                if (recoveryDesk.Envelopes.Count > 0) rcParts.Add($"Envelopes: {recoveryDesk.Envelopes.Count}");
                RecoveryAndContactsSummarySnapshot = string.Join(" | ", rcParts);

                if (recoveryDesk.ActiveLoaner != null)
                {
                    var ln = recoveryDesk.ActiveLoaner;
                    string leaseCmd = ln.ContractShowCommand;
                    string retCmd = ln.ReturnCommand;
                    var lc = CreateCardRow(_industryOrderCardsRoot, $"RecoveryLoanerCard_{ln.LoanerId}", new Color(0.10f, 0.26f, 0.28f, 0.96f), 40f);
                    var ll = CreateText(lc.transform, $"[LOANER #{ln.LoanerId}] Tier `{ln.Tier}` · Lease Contract #{ln.ContractId}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(ll.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-212f, -2f));
                    _recoveryLoanerLeaseBtn = CreateButton(lc.transform, "LEASE", new Color(0.18f, 0.38f, 0.50f), () => _emitCommand?.Invoke(leaseCmd));
                    SetRect(_recoveryLoanerLeaseBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-206f, 4f), new Vector2(-116f, -4f));
                    _recoveryLoanerReturnBtn = CreateConfirmButton(lc.transform, "recovery_card_return", "RETURN", "CONFIRM", new Color(0.52f, 0.20f, 0.22f),
                        () => NotifyIndustryConfirm(retCmd),
                        () => _emitCommand?.Invoke(retCmd));
                    SetRect(_recoveryLoanerReturnBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-110f, 4f), new Vector2(-6f, -4f));
                }

                for (int ci = 0; ci < recoveryDesk.Contacts.Count; ci++)
                {
                    var ct = recoveryDesk.Contacts[ci];
                    string cid = ct.Id;
                    var cc = CreateCardRow(_industryOrderCardsRoot, $"SensorContactCard_{cid}", ct.State == "held" ? new Color(0.08f, 0.24f, 0.26f, 0.95f) : new Color(0.24f, 0.18f, 0.12f, 0.95f), 36f);
                    var cl = CreateText(cc.transform, $"[CONTACT {cid}] {ct.State.ToUpperInvariant()} · g{ct.Generation}r{ct.Revision} · {ct.Age} · {ct.Band} · {ct.Source}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(cl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-92f, -2f));
                    var selBtn = CreateButton(cc.transform, "SELECT", new Color(0.18f, 0.36f, 0.48f), () =>
                    {
                        if (_contactIdInput != null) _contactIdInput.text = cid;
                        _emitCommand?.Invoke(ct.InspectCommand);
                    });
                    SetRect(selBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-86f, 4f), new Vector2(-6f, -4f));
                }

                for (int ei = 0; ei < recoveryDesk.Envelopes.Count; ei++)
                {
                    var env = recoveryDesk.Envelopes[ei];
                    string eid = env.Id;
                    var ec = CreateCardRow(_industryOrderCardsRoot, $"PropEnvelopeCard_{eid}", new Color(0.12f, 0.20f, 0.32f, 0.95f), 38f);
                    string payloadPart = !string.IsNullOrEmpty(env.Payload) ? $" \"{env.Payload}\"" : string.Empty;
                    var el = CreateText(ec.transform, $"[ENV #{eid}] {env.State} r{env.Revision} · {env.Age} · from {env.From}{payloadPart}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(el.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-96f, -2f));
                    if (!string.IsNullOrEmpty(env.AckCommand))
                    {
                        string ackCmd = env.AckCommand;
                        var ackBtn = CreateButton(ec.transform, "ACK", new Color(0.16f, 0.48f, 0.36f), () => _emitCommand?.Invoke(ackCmd));
                        SetRect(ackBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-90f, 4f), new Vector2(-6f, -4f));
                        _envelopeAckBtns[eid] = ackBtn;
                    }
                }
            }

            // Wave OP: Fleet Order of Battle & Declared Operations cards
            if (campaignDesk.HasData)
            {
                var foParts = new List<string>();
                if (campaignDesk.Formations.Count > 0) foParts.Add($"Formations: {campaignDesk.Formations.Count}");
                if (campaignDesk.Operations.Count > 0) foParts.Add($"Ops: {campaignDesk.Operations.Count}");
                CampaignForcesOpsSummarySnapshot = string.Join(" | ", foParts);

                for (int fi = 0; fi < campaignDesk.Formations.Count; fi++)
                {
                    var fm = campaignDesk.Formations[fi];
                    string fid = fm.Id;
                    string parTxt = !string.IsNullOrEmpty(fm.ParentId) ? $" · parent {fm.ParentId}" : string.Empty;
                    var fc = CreateCardRow(_industryOrderCardsRoot, $"FormationCard_{fid}", new Color(0.08f, 0.22f, 0.32f, 0.95f), 38f);
                    var fl = CreateText(fc.transform, $"[{fid.ToUpperInvariant()}] {fm.Kind} · scope {fm.ScopeId} · {fm.MemberCount} member(s){parTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(fl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-190f, -2f));
                    var showBtn = CreateButton(fc.transform, "SHOW", new Color(0.18f, 0.38f, 0.50f), () =>
                    {
                        if (_forceIdInput != null) _forceIdInput.text = fid;
                        _emitCommand?.Invoke(fm.ShowCommand);
                    });
                    SetRect(showBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-184f, 4f), new Vector2(-104f, -4f));
                    if (!string.IsNullOrEmpty(fm.DetachCommand))
                    {
                        string detCmd = fm.DetachCommand;
                        var detBtn = CreateConfirmButton(fc.transform, $"fm_det_{fid}", "DETACH", "CONFIRM", new Color(0.50f, 0.24f, 0.18f),
                            () => NotifyIndustryConfirm(detCmd),
                            () => _emitCommand?.Invoke(detCmd));
                        SetRect(detBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 4f), new Vector2(-6f, -4f));
                        _formationCardDetachBtns[fid] = detBtn;
                    }
                }

                for (int oi = 0; oi < campaignDesk.Operations.Count; oi++)
                {
                    var op = campaignDesk.Operations[oi];
                    string oid = op.Id;
                    string stTag = !string.IsNullOrEmpty(op.State) ? op.State.ToUpperInvariant() : (op.NoticeOnly ? "DEFENDER NOTICE" : "DECLARED");
                    string objPart = !string.IsNullOrEmpty(op.Objective) ? $" · {op.Objective}" : string.Empty;
                    var oc = CreateCardRow(_industryOrderCardsRoot, $"CampaignOpCard_{oid}", new Color(0.14f, 0.18f, 0.30f, 0.95f), 40f);
                    var ol = CreateText(oc.transform, $"[{oid.ToUpperInvariant()} {stTag}] win {op.WindowOpen}-{op.WindowClose}{objPart}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(ol.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-212f, -2f));
                    var fullBtn = CreateButton(oc.transform, "PLAN", new Color(0.18f, 0.38f, 0.50f), () =>
                    {
                        if (_opIdInput != null) _opIdInput.text = oid;
                        _emitCommand?.Invoke(op.ShowFullCommand);
                    });
                    SetRect(fullBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-206f, 4f), new Vector2(-120f, -4f));
                    if (!string.IsNullOrEmpty(op.ActivateCommand))
                    {
                        string actCmd = op.ActivateCommand;
                        var actBtn = CreateConfirmButton(oc.transform, $"op_act_{oid}", "ACTIVATE", "CONFIRM", new Color(0.16f, 0.48f, 0.36f),
                            () => NotifyIndustryConfirm(actCmd),
                            () => _emitCommand?.Invoke(actCmd));
                        SetRect(actBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));
                        _opCardActivateBtns[oid] = actBtn;
                    }
                    else if (!string.IsNullOrEmpty(op.ConcedeCommand))
                    {
                        string conCmd = op.ConcedeCommand;
                        var conBtn = CreateConfirmButton(oc.transform, $"op_con_{oid}", "CONCEDE", "CONFIRM", new Color(0.54f, 0.20f, 0.22f),
                            () => NotifyIndustryConfirm(conCmd),
                            () => _emitCommand?.Invoke(conCmd));
                        SetRect(conBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));
                        _opCardConcedeBtns[oid] = conBtn;
                    }
                }
            }

            // Wave OQ: Live Refining Profit Analyzer ("Smelt vs Sell Raw") & Corridor Hazard Trade Matrix cards
            if (_profitAdvisorOpen && tradeForIndustry != null)
            {
                LatestRefiningMargins = TacSimEconomyParsers.AnalyzeRefiningMargins(tradeForIndustry);
                LatestCorridorTradeOpps = TacSimEconomyParsers.RankCorridorTradeOpportunities(tradeForIndustry, 6);

                for (int ri = 0; ri < LatestRefiningMargins.Count; ri++)
                {
                    var rm = LatestRefiningMargins[ri];
                    string recId = rm.RecipeId;
                    string tag = rm.Verdict == "smelt" ? "SMELT PROFIT" : (rm.Verdict == "sell_raw" ? "SELL RAW" : "NO QUOTE");
                    string deltaTxt = rm.SmeltVsRawDeltaMinor.HasValue
                        ? $" · {(rm.SmeltVsRawDeltaMinor.Value >= 0L ? "+" : string.Empty)}{TacSimEconomyParsers.FormatMinorCreditsCompact(rm.SmeltVsRawDeltaMinor.Value)}/batch"
                        : string.Empty;
                    string batchTxt = rm.StowedBatches > 0 ? $" · {rm.StowedBatches} stowed" : string.Empty;
                    var rc = CreateCardRow(_industryOrderCardsRoot, $"RefiningMarginCard_{recId}", rm.Verdict == "smelt" ? new Color(0.08f, 0.26f, 0.22f, 0.95f) : new Color(0.14f, 0.18f, 0.26f, 0.95f), 38f);
                    var rl = CreateText(rc.transform, $"[{tag}] {rm.Label} ({rm.InputsSummary} -> {rm.OutputSummary}){deltaTxt}{batchTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(rl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-216f, -2f));
                    string qCmd = rm.QuoteCommand;
                    string oCmd = rm.OrderCommand;
                    var qBtn = CreateButton(rc.transform, $"QUOTE x{rm.RecommendedBatches}", new Color(0.18f, 0.38f, 0.50f), () => _emitCommand?.Invoke(qCmd));
                    SetRect(qBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-114f, -4f));
                    _refiningQuoteBtns[recId] = qBtn;
                    var oBtn = CreateConfirmButton(rc.transform, $"ref_ord_{recId}", $"ORDER x{rm.RecommendedBatches}", "CONFIRM", new Color(0.14f, 0.48f, 0.34f),
                        () => NotifyIndustryConfirm(oCmd),
                        () => _emitCommand?.Invoke(oCmd));
                    SetRect(oBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 4f), new Vector2(-6f, -4f));
                    _refiningOrderBtns[recId] = oBtn;
                }

                for (int ci = 0; ci < LatestCorridorTradeOpps.Count; ci++)
                {
                    var opp = LatestCorridorTradeOpps[ci];
                    string key = $"{opp.GoodId}:{opp.DestPortId}";
                    var cc = CreateCardRow(_industryOrderCardsRoot, $"CorridorOppCard_{opp.GoodId}_{opp.DestPortId}", opp.RiskTier == "high" ? new Color(0.32f, 0.16f, 0.14f, 0.95f) : new Color(0.08f, 0.22f, 0.30f, 0.95f), 38f);
                    var cl = CreateText(cc.transform, $"[{opp.RiskTier.ToUpperInvariant()} RISK · {opp.HazardHint}] {opp.ItemLabel} -> {opp.DestPortName} x{opp.RecommendedQty} · +{TacSimEconomyParsers.FormatMinorCreditsCompact(opp.TripProfitMinor)} ({opp.RoiPct}% ROI)", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(cl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-202f, -2f));
                    if (!string.IsNullOrEmpty(opp.InspectCorridorCommand))
                    {
                        string rCmd = opp.InspectCorridorCommand;
                        var rBtn = CreateButton(cc.transform, "RULES", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rCmd));
                        SetRect(rBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-196f, 4f), new Vector2(-104f, -4f));
                        _corridorOppRulesBtns[key] = rBtn;
                    }
                    if (!string.IsNullOrEmpty(opp.PlotRouteCommand))
                    {
                        string pCmd = opp.PlotRouteCommand;
                        var pBtn = CreateButton(cc.transform, "PLOT", new Color(0.16f, 0.46f, 0.36f), () => _emitCommand?.Invoke(pCmd));
                        SetRect(pBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 4f), new Vector2(-6f, -4f));
                        _corridorOppPlotBtns[key] = pBtn;
                    }
                }

                // Wave OR: Multi-Stage Ore Haul Refining Pipeline & Shipyard/Refit BOM Procurement Readiness cards
                LatestOreHaulPipelines = TacSimEconomyParsers.BuildOreHaulPipelinePlan(tradeForIndustry);
                for (int pi = 0; pi < LatestOreHaulPipelines.Count; pi++)
                {
                    var pipe = LatestOreHaulPipelines[pi];
                    string pid = pipe.Id;
                    string s1MassTxt = pipe.Stage1MassSavedTonnes >= 0 ? $"-{pipe.Stage1MassSavedTonnes}t" : $"+{Math.Abs(pipe.Stage1MassSavedTonnes)}t";
                    string s1VolTxt = pipe.Stage1VolumeSavedLiters >= 0 ? $"-{pipe.Stage1VolumeSavedLiters:N0}L" : $"+{Math.Abs(pipe.Stage1VolumeSavedLiters):N0}L";
                    string s2Txt = (!string.IsNullOrEmpty(pipe.Stage2RecipeId) && pipe.Stage2Batches > 0)
                        ? $" | S2: {pipe.Stage2OutputQty}t {pipe.Stage2OutputGood} ({pipe.Stage2TotalWorkUnits}WU)"
                        : string.Empty;
                    string modeTxt = pipe.IsPreview ? $"Preview {pipe.EvaluatedQty}t" : $"{pipe.StowedQty}t stowed";
                    var pc = CreateCardRow(_industryOrderCardsRoot, $"OrePipelineCard_{pid}", (pipe.BestStage == "stage2" || pipe.BestStage == "stage1") ? new Color(0.08f, 0.25f, 0.24f, 0.95f) : new Color(0.15f, 0.18f, 0.25f, 0.95f), 40f);
                    var pl = CreateText(pc.transform, $"[{pipe.BestStageLabel}] {pipe.Label} ({modeTxt}) · S1 {s1MassTxt}/{s1VolTxt}{s2Txt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    float rightReserve = !string.IsNullOrEmpty(pipe.Stage2QuoteCommand) ? -298f : -206f;
                    SetRect(pl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(rightReserve, -2f));

                    string s1q = pipe.Stage1QuoteCommand;
                    string s1o = pipe.Stage1OrderCommand;
                    var s1qBtn = CreateButton(pc.transform, $"S1 Qx{pipe.Stage1Batches}", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(s1q));
                    SetRect(s1qBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(rightReserve + 6f, 4f), new Vector2(rightReserve + 94f, -4f));
                    _orePipelineStage1QuoteBtns[pid] = s1qBtn;

                    var s1oBtn = CreateConfirmButton(pc.transform, $"pipe_s1_{pid}", $"S1 ORDx{pipe.Stage1Batches}", "CONFIRM", new Color(0.14f, 0.48f, 0.34f),
                        () => NotifyIndustryConfirm(s1o),
                        () => _emitCommand?.Invoke(s1o));
                    SetRect(s1oBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(rightReserve + 100f, 4f), new Vector2(rightReserve + 194f, -4f));
                    _orePipelineStage1OrderBtns[pid] = s1oBtn;

                    if (!string.IsNullOrEmpty(pipe.Stage2QuoteCommand))
                    {
                        string s2q = pipe.Stage2QuoteCommand;
                        var s2qBtn = CreateButton(pc.transform, $"S2 Qx{pipe.Stage2Batches}", new Color(0.24f, 0.36f, 0.56f), () => _emitCommand?.Invoke(s2q));
                        SetRect(s2qBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 4f), new Vector2(-6f, -4f));
                        _orePipelineStage2QuoteBtns[pid] = s2qBtn;
                    }
                }

                LatestTopProcurementPlans = TacSimEconomyParsers.RankProcurementReadyRecipes(tradeForIndustry, "all", 5);
                LatestBomProcurementPlan = TacSimEconomyParsers.BuildRecipeProcurementPlan(tradeForIndustry, _bomRecipeId, _bomBatches);
                if (LatestBomProcurementPlan != null)
                {
                    var bom = LatestBomProcurementPlan;
                    string costTxt = bom.AllStowed
                        ? "All materials stowed"
                        : bom.EstimatedShortfallCostMinor.HasValue
                            ? (bom.Affordable
                                ? $"Shortfall buy {TacSimEconomyParsers.FormatMinorCreditsCompact(bom.EstimatedShortfallCostMinor.Value)}"
                                : $"Shortfall buy {TacSimEconomyParsers.FormatMinorCreditsCompact(bom.EstimatedShortfallCostMinor.Value)} (short {TacSimEconomyParsers.FormatMinorCreditsCompact(bom.CreditShortfallMinor)})")
                            : "Missing local asks";
                    var bc = CreateCardRow(_industryOrderCardsRoot, $"BomProcurementCard_{bom.RecipeId}", bom.AllStowed ? new Color(0.08f, 0.28f, 0.22f, 0.96f) : new Color(0.14f, 0.20f, 0.30f, 0.96f), 40f);
                    var bl = CreateText(bc.transform, $"[BOM {bom.ReadinessPct}%] {bom.Label} x{bom.Batches} ({bom.TotalWorkUnits} WU) · {costTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(bl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-214f, -2f));

                    string bqCmd = bom.QuoteRecipeCommand;
                    string boCmd = bom.OrderRecipeCommand;
                    _bomQuoteRecipeBtn = CreateButton(bc.transform, "QUOTE BUILD", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(bqCmd));
                    SetRect(_bomQuoteRecipeBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-112f, -4f));

                    _bomOrderRecipeBtn = CreateConfirmButton(bc.transform, $"bom_ord_{bom.RecipeId}_{bom.Batches}", "ORDER BUILD", "CONFIRM", new Color(0.14f, 0.48f, 0.34f),
                        () => NotifyIndustryConfirm(boCmd),
                        () => _emitCommand?.Invoke(boCmd));
                    SetRect(_bomOrderRecipeBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-106f, 4f), new Vector2(-6f, -4f));

                    for (int ii = 0; ii < bom.Ingredients.Count; ii++)
                    {
                        var ing = bom.Ingredients[ii];
                        if (ing.ShortfallQty <= 0) continue;
                        string gKey = ing.GoodId;
                        string buyCostStr = ing.EstimatedBuyCostMinor.HasValue
                            ? TacSimEconomyParsers.FormatMinorCreditsCompact(ing.EstimatedBuyCostMinor.Value)
                            : "no asks";
                        var ic = CreateCardRow(_industryOrderCardsRoot, $"BomShortfallRow_{bom.RecipeId}_{gKey}", new Color(0.18f, 0.17f, 0.24f, 0.94f), 32f);
                        var il = CreateText(ic.transform, $"  Shortfall {ing.GoodId}: {ing.StowedQty}/{ing.RequiredQty} stowed · Need {ing.ShortfallQty} ({buyCostStr}, {ing.LocalAvailableQty} local)", 10, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.92f, 0.94f, 0.98f));
                        SetRect(il.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-132f, -2f));
                        if (!string.IsNullOrEmpty(ing.MarketQuoteCommand))
                        {
                            string mqCmd = ing.MarketQuoteCommand;
                            var mqBtn = CreateButton(ic.transform, $"QUOTE BUY x{ing.QuoteShortfallQty}", new Color(0.22f, 0.42f, 0.56f), () => _emitCommand?.Invoke(mqCmd));
                            SetRect(mqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 3f), new Vector2(-6f, -3f));
                            _bomShortfallQuoteBtns[gKey] = mqBtn;
                        }
                    }
                }

                // Wave OS: Volume-Aware Round-Trip Net Profit Circuits & Co-op Charter Buyout Forecaster
                ParsedCoopStatement parsedCoop = (tradeForIndustry.CoopStatementLines != null && tradeForIndustry.CoopStatementLines.Count > 0)
                    ? TacSimEconomyParsers.ParseCoopStatementLines(tradeForIndustry.CoopStatementLines)
                    : null;
                LatestRoundTripCircuits = TacSimEconomyParsers.BuildRoundTripCircuitPlan(tradeForIndustry, parsedCoop, _circuitCrewCount, 5);
                for (int ci = 0; ci < LatestRoundTripCircuits.Count; ci++)
                {
                    var cir = LatestRoundTripCircuits[ci];
                    string cid = cir.Id;
                    string backTxt = cir.Backhaul != null
                        ? $" + Back {cir.Backhaul.RecommendedQty}t {cir.Backhaul.ItemLabel} ({cir.Backhaul.LimitReason})"
                        : " + Empty return";
                    string shareTxt = cir.CoopShareDeductionMinor > 0L
                        ? $" · Share -{TacSimEconomyParsers.FormatMinorCreditsCompact(cir.CoopShareDeductionMinor)}"
                        : string.Empty;
                    var cc = CreateCardRow(_industryOrderCardsRoot, $"RoundTripCircuitCard_{cid}", cir.NetTakeHomeMinor > 0L ? new Color(0.08f, 0.24f, 0.26f, 0.96f) : new Color(0.24f, 0.16f, 0.16f, 0.96f), 42f);
                    var cl = CreateText(cc.transform,
                        $"[NET {(cir.NetTakeHomeMinor >= 0L ? "+" : string.Empty)}{TacSimEconomyParsers.FormatMinorCreditsCompact(cir.NetTakeHomeMinor)} · {cir.RoundTripIcDays}d] {cir.OriginPortName} <-> {cir.DestPortName}: Out {cir.Outbound.RecommendedQty}t {cir.Outbound.ItemLabel} ({cir.Outbound.LimitReason}){backTxt} · Fuel/Stores -{TacSimEconomyParsers.FormatMinorCreditsCompact(cir.OperatingCostMinor)}{shareTxt}",
                        10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(cl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-286f, -2f));

                    if (!string.IsNullOrEmpty(cir.Outbound.MarketQuoteCommand))
                    {
                        string qOutCmd = cir.Outbound.MarketQuoteCommand;
                        var qoBtn = CreateButton(cc.transform, $"QUOTE x{cir.Outbound.RecommendedQty}", new Color(0.20f, 0.40f, 0.54f), () => _emitCommand?.Invoke(qOutCmd));
                        SetRect(qoBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-280f, 4f), new Vector2(-186f, -4f));
                        _circuitQuoteOutBtns[cid] = qoBtn;
                    }
                    if (!string.IsNullOrEmpty(cir.InspectCorridorCommand))
                    {
                        string rCmd = cir.InspectCorridorCommand;
                        var rBtn = CreateButton(cc.transform, "RULES", new Color(0.22f, 0.34f, 0.48f), () => _emitCommand?.Invoke(rCmd));
                        SetRect(rBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-180f, 4f), new Vector2(-102f, -4f));
                        _circuitRulesBtns[cid] = rBtn;
                    }
                    if (!string.IsNullOrEmpty(cir.PlotRouteCommand))
                    {
                        string pCmd = cir.PlotRouteCommand;
                        var pBtn = CreateButton(cc.transform, "PLOT", new Color(0.14f, 0.48f, 0.36f), () => _emitCommand?.Invoke(pCmd));
                        SetRect(pBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-96f, 4f), new Vector2(-6f, -4f));
                        _circuitPlotBtns[cid] = pBtn;
                    }
                }

                LatestCoopBuyoutForecast = TacSimEconomyParsers.BuildCoopBuyoutForecast(parsedCoop, tradeForIndustry, LatestRoundTripCircuits);
                var bf = LatestCoopBuyoutForecast;
                string bfSummary = bf.HasCharter
                    ? (bf.ReadyForBuyout
                        ? $"[BUYOUT READY {bf.ProgressPct}%] {bf.HullName} ({bf.Mark}) · Cash {TacSimEconomyParsers.FormatMinorCreditsCompact(bf.AvailableCashMinor)} / {TacSimEconomyParsers.FormatMinorCreditsCompact(bf.BuyoutMinor)}"
                        : bf.TripsToBuyout.HasValue
                            ? $"[CHARTER {bf.ProgressPct}%] {bf.HullName} ({bf.Mark}) · Shortfall {TacSimEconomyParsers.FormatMinorCreditsCompact(bf.RemainingShortfallMinor)} · Est {bf.TripsToBuyout.Value} trip(s) (~{bf.EstIcDaysToBuyout ?? 0}d)"
                            : $"[CHARTER {bf.ProgressPct}%] {bf.HullName} ({bf.Mark}) · Shortfall {TacSimEconomyParsers.FormatMinorCreditsCompact(bf.RemainingShortfallMinor)}")
                    : "[CHARTER FORECAST] No active Co-op statement loaded — refresh +coop/statement";
                var bfc = CreateCardRow(_industryOrderCardsRoot, "CoopBuyoutForecastCard", bf.ReadyForBuyout ? new Color(0.08f, 0.32f, 0.22f, 0.96f) : new Color(0.14f, 0.20f, 0.28f, 0.96f), 40f);
                var bfl = CreateText(bfc.transform, bfSummary, 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(bfl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-220f, -2f));
                string stmtCmd = bf.StatementCommand;
                _buyoutRefreshBtn = CreateButton(bfc.transform, "STATEMENT", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(stmtCmd));
                SetRect(_buyoutRefreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-214f, 4f), new Vector2(-114f, -4f));
                if (!string.IsNullOrEmpty(bf.BuyoutCommand))
                {
                    string boCmd = bf.BuyoutCommand;
                    _buyoutSignBtn = CreateConfirmButton(bfc.transform, "coop_buyout_forecast", "BUY OUT", "CONFIRM", new Color(0.14f, 0.52f, 0.34f),
                        () => NotifyIndustryConfirm(boCmd),
                        () => _emitCommand?.Invoke(boCmd));
                    SetRect(_buyoutSignBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 4f), new Vector2(-6f, -4f));
                }

                // Wave OT: Refit Hardware Sourcing Matrix (Stowed vs Buy Local vs Craft at Works)
                string refitHull = !string.IsNullOrEmpty(bay.HullRef) ? bay.HullRef : (!string.IsNullOrEmpty(tradeForIndustry.ShipHullId) ? tradeForIndustry.ShipHullId : "ship");
                LatestBayRefitParts = TacSimEconomyParsers.BuildBayRefitPartsPlan(tradeForIndustry, bay, refitHull, 8);
                for (int rpi = 0; rpi < LatestBayRefitParts.Count; rpi++)
                {
                    var rp = LatestBayRefitParts[rpi];
                    string pid = rp.PartId;
                    string needTag = rp.NeededByCurrentBay ? " [NEEDED]" : string.Empty;
                    string saveTxt = (rp.BuyVsCraftSavingsMinor.HasValue && rp.BuyVsCraftSavingsMinor.Value > 0L)
                        ? $" · Save {TacSimEconomyParsers.FormatMinorCreditsCompact(rp.BuyVsCraftSavingsMinor.Value)} craft"
                        : string.Empty;
                    var rpc = CreateCardRow(_industryOrderCardsRoot, $"RefitPartCard_{rpi}", rp.NeededByCurrentBay ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.10f, 0.20f, 0.28f, 0.96f), 38f);
                    var rpl = CreateText(rpc.transform, $"[{rp.VerdictLabel}]{needTag} {rp.Label} ({rp.MassKg} kg) · Stowed {rp.StowedQty} · Works {rp.WorksBomReadinessPct}% ({rp.WorksWorkUnits}WU){saveTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(rpl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-280f, -2f));

                    if (!string.IsNullOrEmpty(rp.FitCommand))
                    {
                        string fCmd = rp.FitCommand;
                        var fBtn = CreateButton(rpc.transform, "FIT", new Color(0.14f, 0.50f, 0.36f), () => _emitCommand?.Invoke(fCmd));
                        SetRect(fBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-274f, 4f), new Vector2(-194f, -4f));
                        _refitPartFitBtns[pid] = fBtn;
                    }
                    if (!string.IsNullOrEmpty(rp.MarketQuoteCommand))
                    {
                        string mqCmd = rp.MarketQuoteCommand;
                        var bBtn = CreateButton(rpc.transform, "BUY Q", new Color(0.20f, 0.40f, 0.54f), () => _emitCommand?.Invoke(mqCmd));
                        SetRect(bBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 4f), new Vector2(-104f, -4f));
                        _refitPartBuyBtns[pid] = bBtn;
                    }
                    string wqCmd = rp.WorksQuoteCommand;
                    var cBtn = CreateButton(rpc.transform, "CRAFT Q", new Color(0.26f, 0.34f, 0.52f), () => _emitCommand?.Invoke(wqCmd));
                    SetRect(cBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 4f), new Vector2(-6f, -4f));
                    _refitPartCraftBtns[pid] = cBtn;
                }

                // Wave OU: Mining Haul & Deposit Yield Advisor + Bay Ordnance & Munitions Restock Planner
                ParsedClaimsPortfolio parsedClaims = (tradeForIndustry.MiningClaimLines != null && tradeForIndustry.MiningClaimLines.Count > 0)
                    ? TacSimClaimsParsers.ParseClaimsAndRegistryLines(tradeForIndustry.MiningClaimLines)
                    : null;
                LatestMiningYieldAdvisor = TacSimEconomyParsers.BuildMiningYieldAdvisor(tradeForIndustry, extDesk, parsedClaims);
                var mHead = CreateCardRow(_industryOrderCardsRoot, "MiningYieldAdvisorHead", new Color(0.10f, 0.22f, 0.26f, 0.96f), 36f);
                string clTxt = LatestMiningYieldAdvisor.ClaimsUrgency.TotalClaims > 0
                    ? $" · Claims: {LatestMiningYieldAdvisor.ClaimsUrgency.TotalClaims} ({LatestMiningYieldAdvisor.ClaimsUrgency.WorkFloorRemainingTonnes}t floor rem, {LatestMiningYieldAdvisor.ClaimsUrgency.RenewalReadyCount} renew-ready)"
                    : string.Empty;
                var mhLbl = CreateText(mHead.transform, $"[MINING YIELD] Top Ore: {LatestMiningYieldAdvisor.BestOreLabel} ({TacSimEconomyParsers.FormatMinorCreditsCompact(LatestMiningYieldAdvisor.BestFullHoldRevenueMinor)}/hold){clTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(mhLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string rcCmd = LatestMiningYieldAdvisor.RefreshClaimsCommand;
                _miningClaimsRefreshBtn = CreateButton(mHead.transform, "CLAIMS", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(rcCmd));
                SetRect(_miningClaimsRefreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-214f, -4f));
                if (!string.IsNullOrEmpty(LatestMiningYieldAdvisor.ClaimsUrgency.TopClaimPlotCommand))
                {
                    string pltCmd = LatestMiningYieldAdvisor.ClaimsUrgency.TopClaimPlotCommand;
                    _miningClaimPlotBtn = CreateButton(mHead.transform, "PLOT CLAIM", new Color(0.20f, 0.42f, 0.48f), () => _emitCommand?.Invoke(pltCmd));
                    SetRect(_miningClaimPlotBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-108f, -4f));
                }
                if (!string.IsNullOrEmpty(LatestMiningYieldAdvisor.ClaimsUrgency.TopClaimRenewCommand))
                {
                    string renCmd = LatestMiningYieldAdvisor.ClaimsUrgency.TopClaimRenewCommand;
                    _miningClaimRenewBtn = CreateButton(mHead.transform, "RENEW", new Color(0.14f, 0.50f, 0.34f), () => _emitCommand?.Invoke(renCmd));
                    SetRect(_miningClaimRenewBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-102f, 4f), new Vector2(-6f, -4f));
                }

                for (int oi = 0; oi < LatestMiningYieldAdvisor.Ores.Count; oi++)
                {
                    var ore = LatestMiningYieldAdvisor.Ores[oi];
                    string og = ore.OreGood;
                    string mode = ore.RecommendRefine ? "Refine Hold" : "Sell Raw";
                    string depTxt = ore.MatchingDepositCount > 0 ? $" · {ore.MatchingDepositCount} dep ({ore.TopDepositGradeBand})" : string.Empty;
                    var oc = CreateCardRow(_industryOrderCardsRoot, $"MiningOreYield_{og}", ore.StowedTonnes > 0 ? new Color(0.08f, 0.26f, 0.22f, 0.95f) : new Color(0.12f, 0.18f, 0.26f, 0.95f), 36f);
                    var ol = CreateText(oc.transform, $"[{mode}] {ore.Label}: {TacSimEconomyParsers.FormatMinorCreditsCompact(ore.BestFullHoldValueMinor)}/hold (max {ore.MaxFullHoldTonnes}t) · Stowed {ore.StowedTonnes}t{depTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(ol.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-276f, -2f));
                    if (!string.IsNullOrEmpty(ore.SurveyCommand))
                    {
                        string svCmd = ore.SurveyCommand;
                        var svBtn = CreateButton(oc.transform, "SURVEY", new Color(0.20f, 0.38f, 0.52f), () => _emitCommand?.Invoke(svCmd));
                        SetRect(svBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-270f, 4f), new Vector2(-186f, -4f));
                        _miningOreSurveyBtns[og] = svBtn;
                    }
                    if (!string.IsNullOrEmpty(ore.CycleCommand))
                    {
                        string cyCmd = ore.CycleCommand;
                        var cyBtn = CreateButton(oc.transform, "CYCLE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(cyCmd));
                        SetRect(cyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-180f, 4f), new Vector2(-100f, -4f));
                        _miningOreCycleBtns[og] = cyBtn;
                    }
                    if (!string.IsNullOrEmpty(ore.WorksQuoteCommand))
                    {
                        string smCmd = ore.WorksQuoteCommand;
                        var smBtn = CreateButton(oc.transform, "SMELT Q", new Color(0.26f, 0.34f, 0.52f), () => _emitCommand?.Invoke(smCmd));
                        SetRect(smBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-94f, 4f), new Vector2(-6f, -4f));
                        _miningOreSmeltBtns[og] = smBtn;
                    }
                }

                LatestMunitionsRestock = TacSimEconomyParsers.BuildMunitionsRestockPlan(tradeForIndustry, bay, refitHull);
                if (!string.IsNullOrEmpty(LatestMunitionsRestock.BayRearmCommand))
                {
                    var mrHead = CreateCardRow(_industryOrderCardsRoot, "MunitionsBayRearmCard", new Color(0.28f, 0.22f, 0.10f, 0.96f), 36f);
                    var mrLbl = CreateText(mrHead.transform, $"[ORDNANCE RESTOCK] Bay magazines short ({LatestMunitionsRestock.TotalShortfallUnits} shortfall units, est. {TacSimEconomyParsers.FormatMinorCreditsCompact(LatestMunitionsRestock.TotalEstimatedBuyCostMinor)})", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(mrLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-132f, -2f));
                    string rearmCmd = LatestMunitionsRestock.BayRearmCommand;
                    _munitionsBayRearmBtn = CreateButton(mrHead.transform, "BAY REARM", new Color(0.16f, 0.50f, 0.34f), () => _emitCommand?.Invoke(rearmCmd));
                    SetRect(_munitionsBayRearmBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 4f), new Vector2(-6f, -4f));
                }
                for (int mi = 0; mi < LatestMunitionsRestock.Rows.Count; mi++)
                {
                    var mun = LatestMunitionsRestock.Rows[mi];
                    string mg = mun.GoodId;
                    string needTxt = mun.UnitsNeededForBay > 0 ? $" · Bay needs {mun.UnitsNeededForBay} ({mun.MissingRoundsInBay} rds)" : string.Empty;
                    var mc = CreateCardRow(_industryOrderCardsRoot, $"MunitionsRow_{mg}", mun.ShortfallUnits > 0 ? new Color(0.28f, 0.18f, 0.14f, 0.95f) : new Color(0.10f, 0.18f, 0.26f, 0.95f), 36f);
                    var ml = CreateText(mc.transform, $"[{mun.VerdictLabel}] {mun.Label}{needTxt} · Stowed {mun.StowedUnits} · Works {mun.WorksOutputUnitsTotal} ({mun.WorksWorkUnits}WU)", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(ml.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-206f, -2f));
                    if (!string.IsNullOrEmpty(mun.MarketQuoteCommand))
                    {
                        string mbCmd = mun.MarketQuoteCommand;
                        var mbBtn = CreateButton(mc.transform, "BUY Q", new Color(0.20f, 0.40f, 0.54f), () => _emitCommand?.Invoke(mbCmd));
                        SetRect(mbBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-200f, 4f), new Vector2(-108f, -4f));
                        _munitionsBuyBtns[mg] = mbBtn;
                    }
                    string mwCmd = mun.WorksQuoteCommand;
                    var mwBtn = CreateButton(mc.transform, $"CRAFT x{mun.WorksBatchesNeeded}", new Color(0.26f, 0.34f, 0.52f), () => _emitCommand?.Invoke(mwCmd));
                    SetRect(mwBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-102f, 4f), new Vector2(-6f, -4f));
                    _munitionsCraftBtns[mg] = mwBtn;
                }

                // Wave OV: Cargo Portfolio Liquidation & Cross-Port Arbitrage + Port Locker Rent Break-Even Advisor
                LatestCargoLiquidation = TacSimEconomyParsers.BuildCargoLiquidationPlan(tradeForIndustry);
                for (int li = 0; li < LatestCargoLiquidation.Rows.Count; li++)
                {
                    var cr = LatestCargoLiquidation.Rows[li];
                    string cg = cr.GoodId;
                    string srcTxt = cr.LockerQty > 0 ? $"{cr.HoldQty}h+{cr.LockerQty}lk" : $"{cr.HoldQty}h";
                    string remTxt = (!string.IsNullOrEmpty(cr.RemoteBestPortName) && cr.RemoteValueMinor.HasValue)
                        ? $" · {cr.RemoteBestPortName} {TacSimEconomyParsers.FormatMinorCreditsCompact(cr.RemoteValueMinor.Value)}"
                        : string.Empty;
                    var lc = CreateCardRow(_industryOrderCardsRoot, $"CargoLiqCard_{cg}", (cr.BestAction == "refine_first" || cr.BestAction == "haul_remote") ? new Color(0.08f, 0.25f, 0.22f, 0.95f) : new Color(0.12f, 0.18f, 0.26f, 0.95f), 38f);
                    var ll = CreateText(lc.transform, $"[{cr.BestActionLabel}] {cr.Label} ({srcTxt}) · Best {TacSimEconomyParsers.FormatMinorCreditsCompact(cr.BestValueMinor)} (Local {TacSimEconomyParsers.FormatMinorCreditsCompact(cr.LocalValueMinor)}){remTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(ll.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-296f, -2f));
                    if (!string.IsNullOrEmpty(cr.SellLocalCommand))
                    {
                        string slCmd = cr.SellLocalCommand;
                        var slBtn = CreateConfirmButton(lc.transform, $"cargo_sell_{cg}", $"SELL x{cr.LocalSellQty}", "CONFIRM", new Color(0.42f, 0.28f, 0.16f),
                            () => NotifyIndustryConfirm(slCmd),
                            () => _emitCommand?.Invoke(slCmd));
                        SetRect(slBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-290f, 4f), new Vector2(-196f, -4f));
                        _cargoSellLocalBtns[cg] = slBtn;
                    }
                    if (!string.IsNullOrEmpty(cr.RefineQuoteCommand))
                    {
                        string rfCmd = cr.RefineQuoteCommand;
                        var rfBtn = CreateButton(lc.transform, $"SMELT x{cr.RefineBatches}", new Color(0.24f, 0.36f, 0.54f), () => _emitCommand?.Invoke(rfCmd));
                        SetRect(rfBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-190f, 4f), new Vector2(-100f, -4f));
                        _cargoRefineBtns[cg] = rfBtn;
                    }
                    if (!string.IsNullOrEmpty(cr.PlotHaulCommand))
                    {
                        string phCmd = cr.PlotHaulCommand;
                        var phBtn = CreateButton(lc.transform, "PLOT", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(phCmd));
                        SetRect(phBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-94f, 4f), new Vector2(-6f, -4f));
                        _cargoPlotHaulBtns[cg] = phBtn;
                    }
                }

                LatestLockerEconomics = TacSimEconomyParsers.BuildLockerEconomicsAdvisor(tradeForIndustry, LatestCargoLiquidation);
                var lk = LatestLockerEconomics;
                string lkDetail = lk.IsOpen
                    ? $"{lk.UtilizationPct}% ({lk.BindingConstraint}) · Rent {TacSimEconomyParsers.FormatMinorCreditsCompact(lk.DailyRentMinor)}/d" +
                      (lk.ArrearsMinor > 0L ? $" · Arrears {TacSimEconomyParsers.FormatMinorCreditsCompact(lk.ArrearsMinor)}" : string.Empty) +
                      (lk.BreakEvenHoldDays.HasValue ? $" · Break-even {lk.BreakEvenHoldDays.Value}d" : string.Empty)
                    : "Closed at current venue";
                var lkc = CreateCardRow(_industryOrderCardsRoot, "LockerEconomicsCard", (lk.Status == "arrears" || lk.Status == "high_drag") ? new Color(0.32f, 0.18f, 0.14f, 0.96f) : new Color(0.10f, 0.22f, 0.28f, 0.96f), 38f);
                var lkl = CreateText(lkc.transform, $"[LOCKER: {lk.StatusLabel}] {lkDetail}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(lkl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-284f, -2f));
                string lChkCmd = lk.CheckLockerCommand;
                _lockerCheckBtn = CreateButton(lkc.transform, "LOCKER", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(lChkCmd));
                SetRect(_lockerCheckBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-278f, 4f), new Vector2(-190f, -4f));
                if (!string.IsNullOrEmpty(lk.OpenLockerCommand))
                {
                    string lOpCmd = lk.OpenLockerCommand;
                    _lockerOpenBtn = CreateButton(lkc.transform, "OPEN", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(lOpCmd));
                    SetRect(_lockerOpenBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-184f, 4f), new Vector2(-98f, -4f));
                }
                if (!string.IsNullOrEmpty(lk.CheckDebtsCommand))
                {
                    string lDbCmd = lk.CheckDebtsCommand;
                    _lockerDebtsBtn = CreateButton(lkc.transform, "DEBTS", new Color(0.42f, 0.24f, 0.16f), () => _emitCommand?.Invoke(lDbCmd));
                    SetRect(_lockerDebtsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-92f, 4f), new Vector2(-6f, -4f));
                }

                // Wave OW: Active Works & Yard Queue Aggregator + Local Market-Making Spread Advisor
                LatestIndustryQueueTracker = TacSimEconomyParsers.BuildIndustryQueueTracker(orders, tradeForIndustry);
                var qt = LatestIndustryQueueTracker;
                string qtCostTxt = (qt.ConsolidatedShortfalls.Count > 0 && qt.TotalEstimatedShortfallCostMinor.HasValue)
                    ? $" · Shortfall {TacSimEconomyParsers.FormatMinorCreditsCompact(qt.TotalEstimatedShortfallCostMinor.Value)}" +
                      (!qt.Affordable ? $" (short {TacSimEconomyParsers.FormatMinorCreditsCompact(qt.CreditShortfallMinor)})" : string.Empty)
                    : string.Empty;
                var qtc = CreateCardRow(_industryOrderCardsRoot, "IndustryQueueTrackerCard", qt.ReadyCount > 0 ? new Color(0.08f, 0.28f, 0.20f, 0.96f) : new Color(0.12f, 0.20f, 0.30f, 0.96f), 40f);
                var qtl = CreateText(qtc.transform, $"[QUEUE {qt.ActiveOrderCount}] Ready {qt.ReadyCount} · Bill {qt.NeedsBillCount} · Run {qt.RunningCount} · Q {qt.QueuedCount}{qtCostTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(qtl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-334f, -2f));
                string rwCmd = qt.RefreshWorksCommand;
                string ryCmd = qt.RefreshYardCommand;
                _queueRefreshWorksBtn = CreateButton(qtc.transform, "WORKS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rwCmd));
                SetRect(_queueRefreshWorksBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-328f, 4f), new Vector2(-254f, -4f));
                _queueRefreshYardBtn = CreateButton(qtc.transform, "YARD", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ryCmd));
                SetRect(_queueRefreshYardBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-248f, 4f), new Vector2(-178f, -4f));
                if (!string.IsNullOrEmpty(qt.PriorityActionCommand))
                {
                    string paCmd = qt.PriorityActionCommand;
                    string paLbl = qt.PriorityActionLabel;
                    _queuePriorityActionBtn = qt.PriorityRequiresConfirm
                        ? CreateConfirmButton(qtc.transform, "queue_priority_buy", paLbl, "CONFIRM", new Color(0.16f, 0.48f, 0.34f),
                            () => NotifyIndustryConfirm(paCmd),
                            () => _emitCommand?.Invoke(paCmd))
                        : CreateButton(qtc.transform, paLbl, new Color(0.14f, 0.50f, 0.34f), () => _emitCommand?.Invoke(paCmd));
                    SetRect(_queuePriorityActionBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-172f, 4f), new Vector2(-6f, -4f));
                }
                for (int si = 0; si < qt.ConsolidatedShortfalls.Count; si++)
                {
                    var sf = qt.ConsolidatedShortfalls[si];
                    if (sf.NetShortfallQty <= 0) continue;
                    string sg = sf.GoodId;
                    string cStr = sf.EstimatedBuyCostMinor.HasValue ? TacSimEconomyParsers.FormatMinorCreditsCompact(sf.EstimatedBuyCostMinor.Value) : "no asks";
                    var sfc = CreateCardRow(_industryOrderCardsRoot, $"QueueShortfall_{sg}", new Color(0.18f, 0.17f, 0.24f, 0.94f), 30f);
                    var sfl = CreateText(sfc.transform, $"  Queue Need {sf.GoodId}: {sf.StowedQty}/{sf.TotalNeededQty} stowed · Buy {sf.NetShortfallQty} ({cStr})", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(sfl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-126f, -2f));
                    if (!string.IsNullOrEmpty(sf.MarketQuoteCommand))
                    {
                        string sqCmd = sf.MarketQuoteCommand;
                        var sqBtn = CreateButton(sfc.transform, $"QUOTE x{sf.QuoteQty}", new Color(0.20f, 0.40f, 0.54f), () => _emitCommand?.Invoke(sqCmd));
                        SetRect(sqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-120f, 3f), new Vector2(-6f, -3f));
                        _queueShortfallQuoteBtns[sg] = sqBtn;
                    }
                }

                LatestMarketMakerSpreads = TacSimEconomyParsers.BuildMarketMakerSpreadAdvisor(tradeForIndustry, 6);
                for (int mmi = 0; mmi < LatestMarketMakerSpreads.Count; mmi++)
                {
                    var mm = LatestMarketMakerSpreads[mmi];
                    string mg = mm.GoodId;
                    var mmc = CreateCardRow(_industryOrderCardsRoot, $"MarketMakerCard_{mg}", mm.Tier == "wide" ? new Color(0.08f, 0.26f, 0.24f, 0.95f) : new Color(0.12f, 0.18f, 0.26f, 0.95f), 36f);
                    var mml = CreateText(mmc.transform, $"[{mm.TierLabel} · +{mm.NetFlipRoiPct}%] {mm.Label} · Inside Bid {mm.SuggestedBidCrText}cr / Ask {mm.SuggestedAskCrText}cr (+{TacSimEconomyParsers.FormatMinorCreditsCompact(mm.NetFlipMarginMinor)}/u)", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(mml.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-188f, -2f));
                    string dpCmd = mm.DepthCommand;
                    string hsCmd = mm.HistoryCommand;
                    var dpBtn = CreateButton(mmc.transform, "DEPTH", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(dpCmd));
                    SetRect(dpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-182f, 4f), new Vector2(-98f, -4f));
                    _mmSpreadDepthBtns[mg] = dpBtn;
                    var hsBtn = CreateButton(mmc.transform, "HISTORY", new Color(0.24f, 0.34f, 0.50f), () => _emitCommand?.Invoke(hsCmd));
                    SetRect(hsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-92f, 4f), new Vector2(-6f, -4f));
                    _mmSpreadHistoryBtns[mg] = hsBtn;
                }

                // Wave OX: Voyage Pre-Flight Supply Readiness Checklist & Debt Solvency Paydown Planner
                string pfDest = !string.IsNullOrEmpty(_preflightDestPortId)
                    ? _preflightDestPortId
                    : (LatestRoundTripCircuits.Count > 0 ? LatestRoundTripCircuits[0].DestPortId : "stickney");
                LatestVoyagePreflight = TacSimEconomyParsers.BuildVoyagePreflightChecklist(
                    tradeForIndustry, pfDest, bay, _circuitCrewCount, _preflightRoundTripReserve, refitHull);
                var pf = LatestVoyagePreflight;
                string pfTopUpTxt = pf.TotalTopUpCostMinor > 0L
                    ? $" · Top-up {TacSimEconomyParsers.FormatMinorCreditsCompact(pf.TotalTopUpCostMinor)}" +
                      (!pf.Affordable ? $" (short {TacSimEconomyParsers.FormatMinorCreditsCompact(pf.CreditShortfallMinor)})" : string.Empty)
                    : string.Empty;
                var pfc = CreateCardRow(_industryOrderCardsRoot, "VoyagePreflightCard", pf.Status == "ready" ? new Color(0.08f, 0.28f, 0.22f, 0.96f) : new Color(0.28f, 0.20f, 0.14f, 0.96f), 40f);
                var pfl = CreateText(pfc.transform, $"[PREFLIGHT: {pf.StatusLabel}] {pf.DestPortName} ({pf.EstTransitDays}d, {pf.CrewCount}c) · Fuel {pf.HavePropellantTonnes}/{pf.RequiredPropellantTonnes}t · Stores {pf.HaveProvisionsDays}/{pf.RequiredProvisionsDays}d{pfTopUpTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(pfl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-370f, -2f));
                if (!string.IsNullOrEmpty(pf.PropellantQuoteCommand))
                {
                    string fqCmd = pf.PropellantQuoteCommand;
                    _preflightQuoteFuelBtn = CreateButton(pfc.transform, $"FUEL x{pf.MissingPropellantTonnes}", new Color(0.20f, 0.40f, 0.54f), () => _emitCommand?.Invoke(fqCmd));
                    SetRect(_preflightQuoteFuelBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-364f, 4f), new Vector2(-280f, -4f));
                }
                if (!string.IsNullOrEmpty(pf.ProvisionsQuoteCommand))
                {
                    string sqCmd = pf.ProvisionsQuoteCommand;
                    _preflightQuoteStoresBtn = CreateButton(pfc.transform, $"STORES x{pf.MissingProvisionsDays}", new Color(0.22f, 0.38f, 0.52f), () => _emitCommand?.Invoke(sqCmd));
                    SetRect(_preflightQuoteStoresBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-274f, 4f), new Vector2(-180f, -4f));
                }
                if (!string.IsNullOrEmpty(pf.InspectBayCommand))
                {
                    string ibCmd = pf.InspectBayCommand;
                    _preflightInspectBayBtn = CreateButton(pfc.transform, "BAY", new Color(0.36f, 0.26f, 0.18f), () => _emitCommand?.Invoke(ibCmd));
                    SetRect(_preflightInspectBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-174f, 4f), new Vector2(-132f, -4f));
                }
                if (!string.IsNullOrEmpty(pf.RearmBayCommand))
                {
                    string raCmd = pf.RearmBayCommand;
                    _preflightRearmBtn = CreateButton(pfc.transform, "REARM", new Color(0.32f, 0.28f, 0.18f), () => _emitCommand?.Invoke(raCmd));
                    SetRect(_preflightRearmBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 4f), new Vector2(-72f, -4f));
                }
                if (!string.IsNullOrEmpty(pf.PlotRouteCommand))
                {
                    string prCmd = pf.PlotRouteCommand;
                    _preflightPlotBtn = CreateButton(pfc.transform, "PLOT", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(prCmd));
                    SetRect(_preflightPlotBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-66f, 4f), new Vector2(-6f, -4f));
                }

                LatestDebtSolvency = TacSimEconomyParsers.BuildDebtSolvencyPlan(_lastParsedDebts, tradeForIndustry, LatestRoundTripCircuits);
                var ds = LatestDebtSolvency;
                string dsExtra = ds.TripsToDebtFree.HasValue && ds.TripsToDebtFree.Value > 0
                    ? $" · Est. {ds.TripsToDebtFree.Value} trip(s) (~{ds.EstIcDaysToDebtFree ?? 0}d)"
                    : (ds.CanClearAllNow && ds.TotalObligationsMinor > 0L ? $" · Post-pay {TacSimEconomyParsers.FormatMinorCreditsCompact(ds.PostClearanceCashMinor)}" : string.Empty);
                var dsc = CreateCardRow(_industryOrderCardsRoot, "DebtSolvencyCard", (ds.Status == "debt_free" || ds.Status == "clearable_now") ? new Color(0.08f, 0.26f, 0.22f, 0.96f) : new Color(0.32f, 0.16f, 0.14f, 0.96f), 40f);
                var dsl = CreateText(dsc.transform, $"[SOLVENCY: {ds.StatusLabel}] {ds.DebtCount} debt(s) · Total {TacSimEconomyParsers.FormatMinorCreditsCompact(ds.TotalObligationsMinor)} (Delinq {ds.DelinquentCount}){dsExtra}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(dsl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-236f, -2f));
                string rdCmd = ds.RefreshDebtsCommand;
                _solvencyRefreshDebtsBtn = CreateButton(dsc.transform, "DEBTS", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(rdCmd));
                SetRect(_solvencyRefreshDebtsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-230f, 4f), new Vector2(-150f, -4f));
                if (ds.PriorityDebt != null && !string.IsNullOrEmpty(ds.PriorityDebt.PayCommand))
                {
                    string pdCmd = ds.PriorityDebt.PayCommand;
                    string pdId = ds.PriorityDebt.Id;
                    _solvencyPayPriorityBtn = CreateConfirmButton(dsc.transform, $"solvency_pay_{pdId}", $"PAY #{pdId}", "CONFIRM", new Color(0.42f, 0.24f, 0.16f),
                        () => NotifyIndustryConfirm(pdCmd),
                        () => _emitCommand?.Invoke(pdCmd));
                    SetRect(_solvencyPayPriorityBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-144f, 4f), new Vector2(-6f, -4f));
                }

                // Wave OY: Optimal Dense/Bulky Cargo Mix Solver & Haulage Contract Stacking Planner
                var cachedJobs = (_lastJobsEchoLines != null && _lastJobsEchoLines.Count > 0)
                    ? TacSimEconomyParsers.ParseJobBoardLines(_lastJobsEchoLines)
                    : new List<ParsedJobBoardCard>();
                LatestOptimalCargoMix = TacSimEconomyParsers.BuildOptimalCargoMixPlan(tradeForIndustry, pfDest);
                LatestJobAndTradeStack = TacSimEconomyParsers.BuildJobAndTradeStackPlan(cachedJobs, tradeForIndustry, pfDest);
                var cmx = LatestOptimalCargoMix;
                var jst = LatestJobAndTradeStack;
                string bonusTxt = cmx.MixProfitBonusMinor > 0L
                    ? $" (+{TacSimEconomyParsers.FormatMinorCreditsCompact(cmx.MixProfitBonusMinor)} mix bonus)"
                    : string.Empty;
                string stackTxt = jst.MatchedJobCount > 0
                    ? $" · +{jst.MatchedJobCount} job(s) => {TacSimEconomyParsers.FormatMinorCreditsCompact(jst.CombinedVoyageGrossMinor)} total"
                    : string.Empty;
                var cmc = CreateCardRow(_industryOrderCardsRoot, "OptimalCargoMixCard", cmx.MixProfitBonusMinor > 0L ? new Color(0.08f, 0.28f, 0.24f, 0.96f) : new Color(0.12f, 0.20f, 0.28f, 0.96f), 40f);
                var cml = CreateText(cmc.transform, $"[CARGO MIX -> {cmx.DestPortName}] {cmx.MassUtilizationPct}%M/{cmx.VolumeUtilizationPct}%V · +{TacSimEconomyParsers.FormatMinorCreditsCompact(cmx.TotalExpectedProfitMinor)}{bonusTxt}{stackTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cml.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-206f, -2f));
                string rjCmd = jst.RefreshJobsCommand;
                _cargoMixRefreshJobsBtn = CreateButton(cmc.transform, "JOBS", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(rjCmd));
                SetRect(_cargoMixRefreshJobsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-200f, 4f), new Vector2(-112f, -4f));
                if (!string.IsNullOrEmpty(cmx.PlotRouteCommand))
                {
                    string mpCmd = cmx.PlotRouteCommand;
                    _cargoMixPlotBtn = CreateButton(cmc.transform, "PLOT", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(mpCmd));
                    SetRect(_cargoMixPlotBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-106f, 4f), new Vector2(-6f, -4f));
                }
                for (int ai = 0; ai < cmx.Allocations.Count; ai++)
                {
                    var al = cmx.Allocations[ai];
                    string ag = al.GoodId;
                    var ac = CreateCardRow(_industryOrderCardsRoot, $"CargoMixAlloc_{ag}", new Color(0.14f, 0.18f, 0.26f, 0.94f), 30f);
                    var alb = CreateText(ac.transform, $"  Load {al.AllocatedQty}t {al.Label} · +{TacSimEconomyParsers.FormatMinorCreditsCompact(al.ExpectedProfitMinor)} ({al.VolumeUsedL / 1000.0:0.1} m3)", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(alb.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-126f, -2f));
                    if (!string.IsNullOrEmpty(al.MarketQuoteCommand))
                    {
                        string mqCmd = al.MarketQuoteCommand;
                        var mqBtn = CreateButton(ac.transform, $"QUOTE x{al.AllocatedQty}", new Color(0.20f, 0.40f, 0.54f), () => _emitCommand?.Invoke(mqCmd));
                        SetRect(mqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-120f, 3f), new Vector2(-6f, -3f));
                        _cargoMixQuoteBtns[ag] = mqBtn;
                    }
                }
                for (int ji = 0; ji < jst.StackedJobs.Count; ji++)
                {
                    var sj = jst.StackedJobs[ji];
                    string sKey = sj.Key;
                    var jc = CreateCardRow(_industryOrderCardsRoot, $"StackedJob_{ji}", new Color(0.14f, 0.22f, 0.24f, 0.94f), 30f);
                    var jl = CreateText(jc.transform, $"  [{sj.Kind}] {sj.Subject} · Pays {sj.PayText}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(jl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-126f, -2f));
                    if (!string.IsNullOrEmpty(sj.PrimaryCommand))
                    {
                        string jCmd = sj.PrimaryCommand;
                        var jBtn = CreateButton(jc.transform, sj.PrimaryLabel, new Color(0.16f, 0.46f, 0.36f), () => _emitCommand?.Invoke(jCmd));
                        SetRect(jBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-120f, 3f), new Vector2(-6f, -3f));
                        _stackedJobActionBtns[sKey] = jBtn;
                    }
                }

                // Wave OZ: Facility Capacity & Work-Order Margin Router + Salvage & Restored Hull Deal Advisor
                LatestFacilityWorkOrderRouter = TacSimEconomyParsers.BuildFacilityWorkOrderRouter(facWo);
                var fwr = LatestFacilityWorkOrderRouter;
                string fwrBestTxt = !string.IsNullOrEmpty(fwr.BestFacilityId)
                    ? $" · Best #{fwr.BestFacilityId} ({(fwr.BestFacilityMarginPermille.HasValue ? $"{fwr.BestFacilityMarginPermille.Value}‰" : "margin?")})"
                    : string.Empty;
                var fwrc = CreateCardRow(_industryOrderCardsRoot, "FacilityRouterHeadCard", fwr.ReadyWorkOrderCount > 0 ? new Color(0.08f, 0.28f, 0.22f, 0.96f) : new Color(0.12f, 0.20f, 0.30f, 0.96f), 40f);
                var fwrl = CreateText(fwrc.transform, $"[FACILITIES {fwr.FacilityCount}] {fwr.AvailableSlots}/{fwr.TotalSlots} free ({fwr.SaturationPct}% sat){fwrBestTxt} · Active WOs {fwr.ActiveWorkOrderCount} ({fwr.ReadyWorkOrderCount} ready)", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(fwrl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-334f, -2f));
                string facRefCmd = fwr.RefreshFacilitiesCommand;
                string rwoCmd = fwr.RefreshWorkOrdersCommand;
                _facRouterRefreshFacBtn = CreateButton(fwrc.transform, "FAC LIST", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(facRefCmd));
                SetRect(_facRouterRefreshFacBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-328f, 4f), new Vector2(-254f, -4f));
                _facRouterRefreshWoBtn = CreateButton(fwrc.transform, "WO LIST", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rwoCmd));
                SetRect(_facRouterRefreshWoBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-248f, 4f), new Vector2(-178f, -4f));
                if (!string.IsNullOrEmpty(fwr.PriorityActionCommand))
                {
                    string fpaCmd = fwr.PriorityActionCommand;
                    string fpaLbl = fwr.PriorityActionLabel;
                    _facRouterPriorityBtn = fwr.PriorityRequiresConfirm
                        ? CreateConfirmButton(fwrc.transform, "fac_wo_priority_sub", fpaLbl, "CONFIRM", new Color(0.16f, 0.48f, 0.34f),
                            () => NotifyIndustryConfirm(fpaCmd),
                            () => _emitCommand?.Invoke(fpaCmd))
                        : CreateButton(fwrc.transform, fpaLbl, new Color(0.14f, 0.50f, 0.34f), () => _emitCommand?.Invoke(fpaCmd));
                    SetRect(_facRouterPriorityBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-172f, 4f), new Vector2(-6f, -4f));
                }
                for (int fi = 0; fi < fwr.RankedFacilities.Count && fi < 4; fi++)
                {
                    var fr = fwr.RankedFacilities[fi];
                    string frId = fr.Id;
                    string mTxt = fr.MarginPermille.HasValue ? $"{fr.MarginPermille.Value}‰" : "margin?";
                    var frc = CreateCardRow(_industryOrderCardsRoot, $"RankedFacility_{frId}", fr.HasOpenSlot ? new Color(0.10f, 0.22f, 0.28f, 0.94f) : new Color(0.22f, 0.16f, 0.16f, 0.94f), 30f);
                    var frl = CreateText(frc.transform, $"  Fac #{frId} · {fr.AvailableSlots}/{fr.MaxSlots} free ({fr.UtilizationPct}% used) · {mTxt}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(frl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-96f, -2f));
                    string shCmd = fr.ShowCommand;
                    var shBtn = CreateButton(frc.transform, "SHOW", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(shCmd));
                    SetRect(shBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-90f, 3f), new Vector2(-6f, -3f));
                    _facRouterShowBtns[frId] = shBtn;
                }

                var cachedSalvage = (_lastJobsEchoLines != null && _lastJobsEchoLines.Count > 0)
                    ? TacSimEconomyParsers.ParseSalvageDeskLines(_lastJobsEchoLines)
                    : null;
                LatestSalvagePortfolioAdvisor = TacSimEconomyParsers.BuildSalvagePortfolioAdvisor(cachedSalvage, tradeForIndustry);
                var sp = LatestSalvagePortfolioAdvisor;
                var spc = CreateCardRow(_industryOrderCardsRoot, "SalvageAdvisorHeadCard", sp.AffordableDealCount > 0 ? new Color(0.08f, 0.28f, 0.24f, 0.96f) : new Color(0.12f, 0.20f, 0.28f, 0.96f), 40f);
                var spl = CreateText(spc.transform, $"[SALVAGE] Claims {sp.ClaimCount} ({sp.UnfiledClaimCount} unfiled, {sp.ContestedClaimCount} contested) · Restored {sp.ForSaleCount} ({sp.AffordableDealCount} affordable)", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(spl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-206f, -2f));
                string scRefCmd = sp.RefreshClaimsCommand;
                string sfRefCmd = sp.RefreshForSaleCommand;
                _salvageRefreshClaimsBtn = CreateButton(spc.transform, "CLAIMS", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(scRefCmd));
                SetRect(_salvageRefreshClaimsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-200f, 4f), new Vector2(-112f, -4f));
                _salvageRefreshForSaleBtn = CreateButton(spc.transform, "FOR SALE", new Color(0.16f, 0.46f, 0.36f), () => _emitCommand?.Invoke(sfRefCmd));
                SetRect(_salvageRefreshForSaleBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-106f, 4f), new Vector2(-6f, -4f));

                for (int ci = 0; ci < sp.Claims.Count && ci < 4; ci++)
                {
                    var cl = sp.Claims[ci];
                    string clRef = cl.HullRef;
                    var clc = CreateCardRow(_industryOrderCardsRoot, $"SalvageClaim_{cl.HullId}", !cl.IsFiled ? new Color(0.28f, 0.20f, 0.14f, 0.94f) : new Color(0.14f, 0.18f, 0.26f, 0.94f), 32f);
                    var cll = CreateText(clc.transform, $"  [{cl.UrgencyLabel}] {cl.HullRef} {cl.HullName} @ {cl.Site}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(cll.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-188f, -2f));
                    if (!string.IsNullOrEmpty(cl.ClaimCommand))
                    {
                        string clCmd = cl.ClaimCommand;
                        var fBtn = CreateButton(clc.transform, "FILE CLAIM", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(clCmd));
                        SetRect(fBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-182f, 3f), new Vector2(-94f, -3f));
                        _salvageClaimFileBtns[clRef] = fBtn;
                    }
                    string bxCmd = cl.BlackBoxCommand;
                    var bxBtn = CreateButton(clc.transform, "BLACK BOX", new Color(0.22f, 0.34f, 0.50f), () => _emitCommand?.Invoke(bxCmd));
                    SetRect(bxBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-88f, 3f), new Vector2(-6f, -3f));
                    _salvageClaimBoxBtns[clRef] = bxBtn;
                }

                for (int hi = 0; hi < sp.ForSaleDeals.Count && hi < 4; hi++)
                {
                    var hd = sp.ForSaleDeals[hi];
                    string hRef = hd.HullRef;
                    string bomTxt = hd.EstNewBuildMaterialMinor.HasValue
                        ? $" vs BOM {TacSimEconomyParsers.FormatMinorCreditsCompact(hd.EstNewBuildMaterialMinor.Value)}" +
                          (hd.SavingsVsNewBuildMinor.HasValue && hd.SavingsVsNewBuildMinor.Value > 0L
                              ? $" (Save {TacSimEconomyParsers.FormatMinorCreditsCompact(hd.SavingsVsNewBuildMinor.Value)})"
                              : string.Empty)
                        : string.Empty;
                    var hdc = CreateCardRow(_industryOrderCardsRoot, $"RestoredHullDeal_{hd.HullId}", hd.DealVerdict == "bargain" ? new Color(0.08f, 0.28f, 0.22f, 0.94f) : new Color(0.14f, 0.18f, 0.26f, 0.94f), 34f);
                    var hdl = CreateText(hdc.transform, $"  [{hd.DealLabel}] {hd.HullRef} {hd.HullName} · {hd.PriceText}{bomTxt}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(hdl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-194f, -2f));
                    string prvCmd = hd.PreviewCommand;
                    string buyCmd = hd.BuyCommand;
                    var prvBtn = CreateButton(hdc.transform, "PREVIEW", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(prvCmd));
                    SetRect(prvBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 3f), new Vector2(-106f, -3f));
                    _salvageHullPreviewBtns[hRef] = prvBtn;
                    var buyBtn = CreateConfirmButton(hdc.transform, $"salvage_buy_{hd.HullId}", "BUY HULL", "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                        () => NotifyIndustryConfirm(buyCmd),
                        () => _emitCommand?.Invoke(buyCmd));
                    SetRect(buyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-100f, 3f), new Vector2(-6f, -3f));
                    _salvageHullBuyBtns[hRef] = buyBtn;
                }

                // Wave PA: Multi-Port 3-Leg Triangle Trade Loop Finder & 24-Week Price History Mean-Reversion Signal
                LatestTriangleTradeLoops = TacSimEconomyParsers.BuildTriangleTradeLoopPlan(tradeForIndustry, parsedCoop, _circuitCrewCount, 4);
                for (int ti = 0; ti < LatestTriangleTradeLoops.Count; ti++)
                {
                    var tri = LatestTriangleTradeLoops[ti];
                    string tid = tri.Id;
                    string l2Txt = tri.Leg2 != null ? $" -> {tri.Leg2.ItemLabel}" : string.Empty;
                    string l3Txt = tri.Leg3 != null ? $" -> {tri.Leg3.ItemLabel}" : string.Empty;
                    var tc = CreateCardRow(_industryOrderCardsRoot, $"TriangleLoopCard_{tid}", tri.NetTakeHomeMinor > 0L ? new Color(0.08f, 0.26f, 0.26f, 0.96f) : new Color(0.24f, 0.16f, 0.16f, 0.96f), 42f);
                    var tl = CreateText(tc.transform,
                        $"[TRIANGLE {tri.LoadedLegsCount}/3 · {(tri.NetTakeHomeMinor >= 0L ? "+" : string.Empty)}{TacSimEconomyParsers.FormatMinorCreditsCompact(tri.NetTakeHomeMinor)} · {tri.TotalIcDays}d] {tri.RouteLabel}: {tri.Leg1.ItemLabel}{l2Txt}{l3Txt}",
                        10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                    SetRect(tl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-286f, -2f));
                    if (!string.IsNullOrEmpty(tri.Leg1QuoteCommand))
                    {
                        string tqCmd = tri.Leg1QuoteCommand;
                        var tqBtn = CreateButton(tc.transform, $"L1 Qx{tri.Leg1.RecommendedQty}", new Color(0.20f, 0.40f, 0.54f), () => _emitCommand?.Invoke(tqCmd));
                        SetRect(tqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-280f, 4f), new Vector2(-186f, -4f));
                        _triLoopQuoteBtns[tid] = tqBtn;
                    }
                    if (!string.IsNullOrEmpty(tri.Leg1CorridorRulesCommand))
                    {
                        string trCmd = tri.Leg1CorridorRulesCommand;
                        var trBtn = CreateButton(tc.transform, "RULES", new Color(0.22f, 0.34f, 0.48f), () => _emitCommand?.Invoke(trCmd));
                        SetRect(trBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-180f, 4f), new Vector2(-102f, -4f));
                        _triLoopRulesBtns[tid] = trBtn;
                    }
                    if (!string.IsNullOrEmpty(tri.Leg1PlotCommand))
                    {
                        string tpCmd = tri.Leg1PlotCommand;
                        var tpBtn = CreateButton(tc.transform, "PLOT", new Color(0.14f, 0.48f, 0.36f), () => _emitCommand?.Invoke(tpCmd));
                        SetRect(tpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-96f, 4f), new Vector2(-6f, -4f));
                        _triLoopPlotBtns[tid] = tpBtn;
                    }
                }

                LatestHistoryPriceSignal = TacSimEconomyParsers.BuildHistoryPriceSignalAdvisor(LatestHistory, tradeForIndustry);
                var hsp = LatestHistoryPriceSignal;
                var hsc = CreateCardRow(_industryOrderCardsRoot, "HistoryPriceSignalCard", (hsp.Verdict == "buy_dip" || hsp.Verdict == "sell_peak") ? new Color(0.08f, 0.28f, 0.22f, 0.96f) : new Color(0.12f, 0.20f, 0.28f, 0.96f), 40f);
                var hsl = CreateText(hsc.transform, $"[HISTORY SIGNAL: {hsp.VerdictLabel}] {hsp.GoodLabel} · {hsp.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(hsl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-340f, -2f));
                if (!string.IsNullOrEmpty(hsp.RefreshHistoryCommand))
                {
                    string hRefCmd = hsp.RefreshHistoryCommand;
                    _histSignalRefreshBtn = CreateButton(hsc.transform, "HIST", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(hRefCmd));
                    SetRect(_histSignalRefreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-334f, 4f), new Vector2(-268f, -4f));
                }
                if (!string.IsNullOrEmpty(hsp.DepthCommand))
                {
                    string hDepCmd = hsp.DepthCommand;
                    _histSignalDepthBtn = CreateButton(hsc.transform, "DEPTH", new Color(0.22f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hDepCmd));
                    SetRect(_histSignalDepthBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-262f, 4f), new Vector2(-190f, -4f));
                }
                if (!string.IsNullOrEmpty(hsp.BuyDipQuoteCommand))
                {
                    string hBuyCmd = hsp.BuyDipQuoteCommand;
                    _histSignalBuyDipBtn = CreateButton(hsc.transform, $"BUY x{hsp.RecommendedBuyQty}", new Color(0.14f, 0.50f, 0.34f), () => _emitCommand?.Invoke(hBuyCmd));
                    SetRect(_histSignalBuyDipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-184f, 4f), new Vector2(-102f, -4f));
                }
                if (!string.IsNullOrEmpty(hsp.SellPeakCommand))
                {
                    string hSellCmd = hsp.SellPeakCommand;
                    _histSignalSellPeakBtn = CreateConfirmButton(hsc.transform, $"hist_sell_peak_{hsp.GoodId}", $"SELL x{hsp.RecommendedSellQty}", "CONFIRM", new Color(0.42f, 0.24f, 0.16f),
                        () => NotifyIndustryConfirm(hSellCmd),
                        () => _emitCommand?.Invoke(hSellCmd));
                    SetRect(_histSignalSellPeakBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-96f, 4f), new Vector2(-6f, -4f));
                }
                if (hsp.QuickScanGoods.Count > 0)
                {
                    var qRow = CreateCardRow(_industryOrderCardsRoot, "HistoryQuickScanRow", new Color(0.10f, 0.16f, 0.24f, 0.94f), 30f);
                    var qh = qRow.AddComponent<HorizontalLayoutGroup>();
                    qh.spacing = 4f;
                    qh.padding = new RectOffset(6, 6, 3, 3);
                    qh.childControlWidth = true;
                    qh.childControlHeight = true;
                    qh.childForceExpandWidth = true;
                    for (int qi = 0; qi < hsp.QuickScanGoods.Count; qi++)
                    {
                        var qg = hsp.QuickScanGoods[qi];
                        string qCmd = qg.HistoryCommand;
                        var qBtn = CreateButton(qRow.transform, $"SCAN {qg.Label.ToUpperInvariant()}", new Color(0.18f, 0.34f, 0.48f), () => _emitCommand?.Invoke(qCmd));
                        _histScanBtns[qg.GoodId] = qBtn;
                    }
                }

                // Wave PB: Crew Payroll & Passage Burn Economics + Governed Core Shop Upgrade & End-User Planner
                TacSimEconomyParsers.ParseActiveCrewAndPassages(_lastJobsEchoLines, out var cachedCrew, out var cachedPax);
                LatestCrewPayrollBurn = TacSimEconomyParsers.BuildCrewPayrollBurnAdvisor(cachedCrew, cachedPax, tradeForIndustry, LatestRoundTripCircuits);
                var cpb = LatestCrewPayrollBurn;
                string fareTxt = cpb.PendingPassengerFareMinor > 0L
                    ? $" · Fares +{TacSimEconomyParsers.FormatMinorCreditsCompact(cpb.PendingPassengerFareMinor)}"
                    : string.Empty;
                var cpbc = CreateCardRow(_industryOrderCardsRoot, "CrewPayrollBurnCard", cpb.Status == "bleeding" ? new Color(0.32f, 0.16f, 0.14f, 0.96f) : new Color(0.08f, 0.24f, 0.26f, 0.96f), 40f);
                var cpbl = CreateText(cpbc.transform, $"[PAYROLL: {cpb.StatusLabel}] {cpb.TotalSoulsAboard} aboard ({cpb.CrewCount}c/{cpb.ActivePassengerCount}p) · Burn {TacSimEconomyParsers.FormatMinorCreditsCompact(cpb.DailyOperatingBurnMinor)}/d · Galley {cpb.ProvisionsRunwayDays}d{fareTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cpbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-346f, -2f));
                string pCrewCmd = cpb.RefreshCrewCommand;
                string pPaxCmd = cpb.RefreshPassagesCommand;
                _payrollRefreshCrewBtn = CreateButton(cpbc.transform, "CREW", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pCrewCmd));
                SetRect(_payrollRefreshCrewBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-340f, 4f), new Vector2(-276f, -4f));
                _payrollRefreshPassagesBtn = CreateButton(cpbc.transform, "PAX", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pPaxCmd));
                SetRect(_payrollRefreshPassagesBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-270f, 4f), new Vector2(-214f, -4f));
                if (!string.IsNullOrEmpty(cpb.BoardNextPassengerCommand))
                {
                    string bpCmd = cpb.BoardNextPassengerCommand;
                    _payrollBoardPaxBtn = CreateButton(cpbc.transform, "BOARD PAX", new Color(0.14f, 0.50f, 0.34f), () => _emitCommand?.Invoke(bpCmd));
                    SetRect(_payrollBoardPaxBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-114f, -4f));
                }
                if (!string.IsNullOrEmpty(cpb.TopUpProvisionsCommand))
                {
                    string tpCmd = cpb.TopUpProvisionsCommand;
                    _payrollTopUpStoresBtn = CreateButton(cpbc.transform, $"STORES +{cpb.MissingProvisionsDays}", new Color(0.24f, 0.38f, 0.54f), () => _emitCommand?.Invoke(tpCmd));
                    SetRect(_payrollTopUpStoresBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 4f), new Vector2(-6f, -4f));
                }

                LatestCoreUpgradePlanner = TacSimEconomyParsers.BuildCoreUpgradePlanner(core, tradeForIndustry, refitHull);
                var cup = LatestCoreUpgradePlanner;
                string bbTxt = cup.BuyBackQuoteMinor > 0L
                    ? $" · Trade-In {TacSimEconomyParsers.FormatMinorCreditsCompact(cup.BuyBackQuoteMinor)}"
                    : string.Empty;
                var cupc = CreateCardRow(_industryOrderCardsRoot, "CoreUpgradeHeadCard", cup.EndUserRegistered ? new Color(0.08f, 0.26f, 0.28f, 0.96f) : new Color(0.18f, 0.16f, 0.30f, 0.96f), 40f);
                var cupl = CreateText(cupc.transform, $"[CORE PLANNER] {cup.EndUserLabel} · In Hand {cup.CoresInHandCount}{bbTxt} · Offers {cup.StandingOffersCount}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cupl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-384f, -2f));
                string cShopCmd = cup.RefreshCoreShopCommand;
                string cOffCmd = cup.RefreshCoreOffersCommand;
                string cEuCmd = cup.CheckEndUserCommand;
                _coreUpgradeRefreshShopBtn = CreateButton(cupc.transform, "CORE", new Color(0.24f, 0.30f, 0.50f), () => _emitCommand?.Invoke(cShopCmd));
                SetRect(_coreUpgradeRefreshShopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-378f, 4f), new Vector2(-322f, -4f));
                _coreUpgradeRefreshOffersBtn = CreateButton(cupc.transform, "OFFERS", new Color(0.24f, 0.28f, 0.48f), () => _emitCommand?.Invoke(cOffCmd));
                SetRect(_coreUpgradeRefreshOffersBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-316f, 4f), new Vector2(-248f, -4f));
                _coreUpgradeCheckEndUserBtn = CreateButton(cupc.transform, "REG", new Color(0.28f, 0.24f, 0.48f), () => _emitCommand?.Invoke(cEuCmd));
                SetRect(_coreUpgradeCheckEndUserBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-242f, 4f), new Vector2(-190f, -4f));
                if (!string.IsNullOrEmpty(cup.ApplyEndUserCommand))
                {
                    string aEuCmd = cup.ApplyEndUserCommand;
                    _coreUpgradeApplyEndUserBtn = cup.ApplyEndUserRequiresConfirm
                        ? CreateConfirmButton(cupc.transform, "core_enduser_apply", "APPLY III", "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                            () => NotifyIndustryConfirm(aEuCmd),
                            () => _emitCommand?.Invoke(aEuCmd))
                        : CreateButton(cupc.transform, "APPLY III", new Color(0.18f, 0.44f, 0.36f), () => _emitCommand?.Invoke(aEuCmd));
                    SetRect(_coreUpgradeApplyEndUserBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-184f, 4f), new Vector2(-96f, -4f));
                }
                if (!string.IsNullOrEmpty(cup.BuyBackConfirmCommand))
                {
                    string bbCmd = cup.BuyBackConfirmCommand;
                    _coreUpgradeConfirmTradeInBtn = CreateConfirmButton(cupc.transform, $"core_sell_{cup.BuyBackQuoteCoreId}", "TRADE IN", "CONFIRM", new Color(0.42f, 0.24f, 0.16f),
                        () => NotifyIndustryConfirm(bbCmd),
                        () => _emitCommand?.Invoke(bbCmd));
                    SetRect(_coreUpgradeConfirmTradeInBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-90f, 4f), new Vector2(-6f, -4f));
                }
                else if (!string.IsNullOrEmpty(cup.QuoteTradeInCommand))
                {
                    string qtCmd = cup.QuoteTradeInCommand;
                    _coreUpgradeQuoteTradeInBtn = CreateButton(cupc.transform, "QUOTE SELL", new Color(0.32f, 0.28f, 0.44f), () => _emitCommand?.Invoke(qtCmd));
                    SetRect(_coreUpgradeQuoteTradeInBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-90f, 4f), new Vector2(-6f, -4f));
                }
                if (!string.IsNullOrEmpty(cup.PreviewFitCommand))
                {
                    string pfFitCmd = cup.PreviewFitCommand;
                    var fitCard = CreateCardRow(_industryOrderCardsRoot, "CoreUpgradeFitCard", new Color(0.14f, 0.20f, 0.28f, 0.94f), 30f);
                    var fitLbl = CreateText(fitCard.transform, $"  Core In Hand: {cup.FirstCoreInHandRef} (Class {cup.FirstCoreInHandClass}) ready to fit on {refitHull}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(fitLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-120f, -2f));
                    _coreUpgradePreviewFitBtn = CreateButton(fitCard.transform, "PREVIEW FIT", new Color(0.20f, 0.38f, 0.52f), () => _emitCommand?.Invoke(pfFitCmd));
                    SetRect(_coreUpgradePreviewFitBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 3f), new Vector2(-6f, -3f));
                }
                for (int cti = 0; cti < cup.Tiers.Count; cti++)
                {
                    var tr = cup.Tiers[cti];
                    string cls = tr.CoreClass;
                    string tag = tr.BlockedByEndUser ? " [REG REQ]" : (tr.HeldInHand ? " [HELD]" : string.Empty);
                    string qTxt = tr.QuotedPriceMinor.HasValue
                        ? $" · Quote {TacSimEconomyParsers.FormatMinorCreditsCompact(tr.QuotedPriceMinor.Value)}" +
                          (cup.BuyBackQuoteMinor > 0L && tr.NetOutlayAfterBuyBackMinor.HasValue ? $" (Net {TacSimEconomyParsers.FormatMinorCreditsCompact(tr.NetOutlayAfterBuyBackMinor.Value)})" : string.Empty)
                        : string.Empty;
                    var trc = CreateCardRow(_industryOrderCardsRoot, $"CoreTierRow_{cls}", tr.AffordableNow ? new Color(0.08f, 0.26f, 0.22f, 0.94f) : new Color(0.14f, 0.17f, 0.26f, 0.94f), 32f);
                    var trl = CreateText(trc.transform, $"  {tr.Title}{tag}{qTxt}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(trl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-194f, -2f));
                    string pqCmd = tr.PreviewBuyCommand;
                    var pqBtn = CreateButton(trc.transform, $"QUOTE {cls}", new Color(0.20f, 0.38f, 0.52f), () => _emitCommand?.Invoke(pqCmd));
                    SetRect(pqBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 3f), new Vector2(-104f, -3f));
                    _coreUpgradeTierQuoteBtns[cls] = pqBtn;
                    if (!string.IsNullOrEmpty(tr.BuyConfirmCommand))
                    {
                        string obCmd = tr.BuyConfirmCommand;
                        var obBtn = CreateConfirmButton(trc.transform, $"core_buy_{cls}", $"ORDER {cls}", "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                            () => NotifyIndustryConfirm(obCmd),
                            () => _emitCommand?.Invoke(obCmd));
                        SetRect(obBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 3f), new Vector2(-6f, -3f));
                        _coreUpgradeTierOrderBtns[cls] = obBtn;
                    }
                }

                // Wave PC: Ground Mining Prospector Hopper Cycle Planner & Fleet Custody / Bay Readiness Advisor
                LatestMiningRigCyclePlanner = TacSimEconomyParsers.BuildMiningRigCyclePlanner(tradeForIndustry, extDesk, autoDesk);
                var mrc = LatestMiningRigCyclePlanner;
                var mrcc = CreateCardRow(_industryOrderCardsRoot, "MiningRigCycleHeadCard", new Color(0.08f, 0.24f, 0.26f, 0.96f), 40f);
                var mrcl = CreateText(mrcc.transform, $"[RIG CYCLES] Top: {mrc.BestOreLabel} ({TacSimEconomyParsers.FormatMinorCreditsCompact(mrc.BestRigTripRevenueMinor)}/trip) · Hold {mrc.CarrierFreeMassTonnes}t · Rigs {mrc.TrackedRigCount} ({mrc.JammedRigCount} jam)", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(mrcl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-346f, -2f));
                string mDepCmd = mrc.RefreshDepositsCommand;
                string mClmCmd = mrc.RefreshClaimsCommand;
                string mBayCmd = mrc.BayAccessOutCommand;
                _rigCycleDepositsBtn = CreateButton(mrcc.transform, "DEPOSITS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(mDepCmd));
                SetRect(_rigCycleDepositsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-340f, 4f), new Vector2(-262f, -4f));
                _rigCycleClaimsBtn = CreateButton(mrcc.transform, "CLAIMS", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(mClmCmd));
                SetRect(_rigCycleClaimsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-256f, 4f), new Vector2(-190f, -4f));
                _rigCycleBayOutBtn = CreateButton(mrcc.transform, "BAY OUT", new Color(0.16f, 0.44f, 0.36f), () => _emitCommand?.Invoke(mBayCmd));
                SetRect(_rigCycleBayOutBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-184f, 4f), new Vector2(-106f, -4f));
                if (!string.IsNullOrEmpty(mrc.PendingLoanOfferCommand))
                {
                    string lnCmd = mrc.PendingLoanOfferCommand;
                    _rigCycleAcceptLoanBtn = CreateConfirmButton(mrcc.transform, "rig_cycle_loan_accept", "LOANS", "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                        () => NotifyIndustryConfirm(lnCmd),
                        () => _emitCommand?.Invoke(lnCmd));
                    SetRect(_rigCycleAcceptLoanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-100f, 4f), new Vector2(-6f, -4f));
                }
                for (int ri = 0; ri < mrc.Ores.Count; ri++)
                {
                    var ro = mrc.Ores[ri];
                    string og = ro.OreGood;
                    var roc = CreateCardRow(_industryOrderCardsRoot, $"MiningRigOreRow_{og}", ro.HopperConstraint == "volume" ? new Color(0.24f, 0.18f, 0.16f, 0.94f) : new Color(0.12f, 0.18f, 0.26f, 0.94f), 30f);
                    var rol = CreateText(roc.transform, $"  {ro.Label}: {ro.RigHopperTonnes}t/trip ({ro.HopperConstraintLabel}) · {TacSimEconomyParsers.FormatMinorCreditsCompact(ro.RigTripRevenueMinor)}/trip · {ro.TripsToFillCarrier} trips", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(rol.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-180f, -2f));
                    if (!string.IsNullOrEmpty(ro.SurveyCommand))
                    {
                        string svCmd = ro.SurveyCommand;
                        var svBtn = CreateButton(roc.transform, "SURVEY", new Color(0.20f, 0.38f, 0.52f), () => _emitCommand?.Invoke(svCmd));
                        SetRect(svBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-174f, 3f), new Vector2(-94f, -3f));
                        _rigCycleSurveyBtns[og] = svBtn;
                    }
                    if (!string.IsNullOrEmpty(ro.CycleCommand))
                    {
                        string cyCmd = ro.CycleCommand;
                        var cyBtn = CreateButton(roc.transform, "CYCLE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(cyCmd));
                        SetRect(cyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-88f, 3f), new Vector2(-6f, -3f));
                        _rigCycleRunBtns[og] = cyBtn;
                    }
                }

                LatestFleetBayReadiness = TacSimEconomyParsers.BuildFleetBayReadinessAdvisor(
                    LatestFleetCustody, bay, wrkDesk, recoveryDesk, refitHull);
                var fbr = LatestFleetBayReadiness;
                var fbrc = CreateCardRow(_industryOrderCardsRoot, "FleetBayReadinessCard", fbr.Verdict == "fleet_ready" ? new Color(0.08f, 0.28f, 0.22f, 0.96f) : new Color(0.32f, 0.16f, 0.14f, 0.96f), 40f);
                var fbrl = CreateText(fbrc.transform, $"[FLEET {fbr.ReadinessScorePct}% · {fbr.VerdictLabel}] Assets {fbr.TotalAssets} ({fbr.FrozenAssetCount} frz) · Vaults {fbr.ActiveVaultCount} · {fbr.ShipMindSummary}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(fbrl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-396f, -2f));
                string fAssCmd = fbr.RefreshAssetsCommand;
                string fBayCmd = fbr.InspectBayCommand;
                string fMndCmd = fbr.CheckMindCommand;
                _fleetReadinessAssetsBtn = CreateButton(fbrc.transform, "ASSETS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(fAssCmd));
                SetRect(_fleetReadinessAssetsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-390f, 4f), new Vector2(-328f, -4f));
                _fleetReadinessBayBtn = CreateButton(fbrc.transform, "BAY", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(fBayCmd));
                SetRect(_fleetReadinessBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-322f, 4f), new Vector2(-276f, -4f));
                _fleetReadinessMindBtn = CreateButton(fbrc.transform, "MIND", new Color(0.24f, 0.32f, 0.50f), () => _emitCommand?.Invoke(fMndCmd));
                SetRect(_fleetReadinessMindBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-270f, 4f), new Vector2(-218f, -4f));
                if (!string.IsNullOrEmpty(fbr.RearmBayCommand))
                {
                    string rrmCmd = fbr.RearmBayCommand;
                    _fleetReadinessRearmBtn = CreateButton(fbrc.transform, "REARM", new Color(0.36f, 0.26f, 0.16f), () => _emitCommand?.Invoke(rrmCmd));
                    SetRect(_fleetReadinessRearmBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-212f, 4f), new Vector2(-150f, -4f));
                }
                if (!string.IsNullOrEmpty(fbr.UnsealMindPreviewCommand))
                {
                    string upCmd = fbr.UnsealMindPreviewCommand;
                    string ucCmd = fbr.UnsealMindConfirmCommand;
                    var uRow = CreateCardRow(_industryOrderCardsRoot, "FleetReadinessUnsealRow", new Color(0.26f, 0.18f, 0.14f, 0.94f), 30f);
                    var uLbl = CreateText(uRow.transform, "  Ship mind sealed — unseal to unlock bay refits", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(uLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-202f, -2f));
                    _fleetReadinessUnsealPreviewBtn = CreateButton(uRow.transform, "PRE UNSEAL", new Color(0.22f, 0.34f, 0.48f), () => _emitCommand?.Invoke(upCmd));
                    SetRect(_fleetReadinessUnsealPreviewBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-196f, 3f), new Vector2(-104f, -3f));
                    _fleetReadinessUnsealConfirmBtn = CreateConfirmButton(uRow.transform, "fleet_unseal_mind", "UNSEAL", "CONFIRM", new Color(0.46f, 0.22f, 0.18f),
                        () => NotifyIndustryConfirm(ucCmd),
                        () => _emitCommand?.Invoke(ucCmd));
                    SetRect(_fleetReadinessUnsealConfirmBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 3f), new Vector2(-6f, -3f));
                }
                if (!string.IsNullOrEmpty(fbr.ReturnLoanerCommand))
                {
                    string rlCmd = fbr.ReturnLoanerCommand;
                    _fleetReadinessReturnLoanerBtn = CreateConfirmButton(fbrc.transform, "fleet_return_loaner", "RET LOANER", "CONFIRM", new Color(0.44f, 0.24f, 0.16f),
                        () => NotifyIndustryConfirm(rlCmd),
                        () => _emitCommand?.Invoke(rlCmd));
                    SetRect(_fleetReadinessReturnLoanerBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-144f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PD: Personal Order Book Competitiveness Auditor & Field Repair Bale Logistics Planner
                LatestPersonalOrderBook = TacSimEconomyParsers.BuildPersonalOrderBookAdvisor(_lastPersonalMarketDesk, tradeForIndustry);
                var pob = LatestPersonalOrderBook;
                var pobc = CreateCardRow(_industryOrderCardsRoot, "PersonalBookHeadCard", pob.UndercutCount > 0 ? new Color(0.32f, 0.18f, 0.14f, 0.96f) : new Color(0.10f, 0.22f, 0.28f, 0.96f), 40f);
                var pobl = CreateText(pobc.transform, $"[MY BOOK {pob.ListingCount}] {(pob.UndercutCount > 0 ? $"{pob.UndercutCount} undercut/outbid" : "All top of book")} · Asks {TacSimEconomyParsers.FormatMinorCreditsCompact(pob.TotalAskInventoryMinor)} · Bid Escrow {TacSimEconomyParsers.FormatMinorCreditsCompact(pob.TotalEscrowedBidMinor)}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(pobl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-196f, -2f));
                string pmCmd = pob.RefreshMineCommand;
                string poCmd = pob.RefreshOrdersCommand;
                _personalBookMineBtn = CreateButton(pobc.transform, "MINE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pmCmd));
                SetRect(_personalBookMineBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-190f, 4f), new Vector2(-104f, -4f));
                _personalBookOrdersBtn = CreateButton(pobc.transform, $"QUOTES ({pob.OpenQuoteCount})", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(poCmd));
                SetRect(_personalBookOrdersBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-98f, 4f), new Vector2(-6f, -4f));
                for (int pi = 0; pi < pob.Rows.Count && pi < 4; pi++)
                {
                    var pr = pob.Rows[pi];
                    string lid = pr.ListingId;
                    string sugTxt = pr.SuggestedPriceMinor.HasValue
                        ? $" · Beat @ {TacSimEconomyParsers.FormatMinorCreditsCompact(pr.SuggestedPriceMinor.Value)}"
                        : string.Empty;
                    var prc = CreateCardRow(_industryOrderCardsRoot, $"PersonalBookRow_{lid}", pr.Status != "competitive" ? new Color(0.28f, 0.18f, 0.14f, 0.94f) : new Color(0.12f, 0.18f, 0.26f, 0.94f), 32f);
                    var prl = CreateText(prc.transform, $"  [{pr.StatusLabel}] #{lid} {pr.Side.ToUpperInvariant()} {pr.Quantity}x {pr.ItemName} @ {TacSimEconomyParsers.FormatMinorCreditsCompact(pr.UnitPriceMinor)}{sugTxt}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(prl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-194f, -2f));
                    string pdCmd = pr.DepthCommand;
                    string pwCmd = pr.WithdrawCommand;
                    var pdBtn = CreateButton(prc.transform, "DEPTH", new Color(0.18f, 0.38f, 0.52f), () => _emitCommand?.Invoke(pdCmd));
                    SetRect(pdBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 3f), new Vector2(-106f, -3f));
                    _personalBookDepthBtns[lid] = pdBtn;
                    var pwBtn = CreateConfirmButton(prc.transform, $"pbook_wd_{lid}", "WITHDRAW", "CONFIRM", new Color(0.46f, 0.22f, 0.18f),
                        () => NotifyIndustryConfirm(pwCmd),
                        () => _emitCommand?.Invoke(pwCmd));
                    SetRect(pwBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-100f, 3f), new Vector2(-6f, -3f));
                    _personalBookWithdrawBtns[lid] = pwBtn;
                }

                LatestFieldRepairBale = TacSimEconomyParsers.BuildFieldRepairBalePlanner(bay, tradeForIndustry, refitHull);
                var frb = LatestFieldRepairBale;
                string baleTxt = frb.HasBale ? $" · Bale {frb.BaleAlloysKg}kg/{frb.BaleFittingsKg}kg" : string.Empty;
                var frbc = CreateCardRow(_industryOrderCardsRoot, "FieldRepairBaleCard", frb.Status == "ready" ? new Color(0.08f, 0.26f, 0.22f, 0.96f) : new Color(0.28f, 0.20f, 0.14f, 0.96f), 40f);
                var frbl = CreateText(frbc.transform, $"[SPARES: {frb.StatusLabel}] {frb.StowedAlloysTonnes}t alloys / {frb.StowedPartsTonnes}t parts{baleTxt}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(frbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-384f, -2f));
                string bInspCmd = frb.InspectBayCommand;
                string bCAllCmd = frb.CraftAlloysCommand;
                string bCPrtCmd = frb.CraftPartsCommand;
                _baleInspectBayBtn = CreateButton(frbc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(bInspCmd));
                SetRect(_baleInspectBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-378f, 4f), new Vector2(-332f, -4f));
                _baleCraftAlloysBtn = CreateButton(frbc.transform, "CRAFT AL", new Color(0.24f, 0.34f, 0.50f), () => _emitCommand?.Invoke(bCAllCmd));
                SetRect(_baleCraftAlloysBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-326f, 4f), new Vector2(-252f, -4f));
                _baleCraftPartsBtn = CreateButton(frbc.transform, "CRAFT PT", new Color(0.24f, 0.34f, 0.50f), () => _emitCommand?.Invoke(bCPrtCmd));
                SetRect(_baleCraftPartsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-246f, 4f), new Vector2(-172f, -4f));
                if (!string.IsNullOrEmpty(frb.ReturnBaleCommand))
                {
                    string retCmd = frb.ReturnBaleCommand;
                    _baleReturnBtn = CreateButton(frbc.transform, "RET BALE", new Color(0.14f, 0.50f, 0.34f), () => _emitCommand?.Invoke(retCmd));
                    SetRect(_baleReturnBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-166f, 4f), new Vector2(-88f, -4f));
                }
                else if (!string.IsNullOrEmpty(frb.TakeBerthCommand))
                {
                    string bthCmd = frb.TakeBerthCommand;
                    _baleTakeBerthBtn = CreateButton(frbc.transform, "BERTH", new Color(0.16f, 0.48f, 0.36f), () => _emitCommand?.Invoke(bthCmd));
                    SetRect(_baleTakeBerthBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-166f, 4f), new Vector2(-88f, -4f));
                }
                else if (!string.IsNullOrEmpty(frb.QuoteAlloysCommand))
                {
                    string qaCmd = frb.QuoteAlloysCommand;
                    _baleQuoteAlloysBtn = CreateButton(frbc.transform, $"ALLOY +{frb.MissingAlloysTonnes}", new Color(0.20f, 0.40f, 0.54f), () => _emitCommand?.Invoke(qaCmd));
                    SetRect(_baleQuoteAlloysBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-166f, 4f), new Vector2(-88f, -4f));
                }
                if (!string.IsNullOrEmpty(frb.QuotePartsCommand))
                {
                    string qpCmd = frb.QuotePartsCommand;
                    _baleQuotePartsBtn = CreateButton(frbc.transform, $"PART +{frb.MissingPartsTonnes}", new Color(0.20f, 0.40f, 0.54f), () => _emitCommand?.Invoke(qpCmd));
                    SetRect(_baleQuotePartsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-82f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PE: Mind License Economics & Active Contract / Escort Risk Advisor
                LatestMindLicenseEconomics = TacSimEconomyParsers.BuildMindLicenseEconomicsAdvisor(mindMktDesk, tradeForIndustry, wrkDesk);
                var mle = LatestMindLicenseEconomics;
                var mlec = CreateCardRow(_industryOrderCardsRoot, "MindLicenseEconCard", mle.Status == "healthy" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.18f, 0.16f, 0.96f), 40f);
                var mlel = CreateText(mlec.transform, $"[MIND ECON: {mle.StatusLabel}] Held {mle.HoldingsCount} · Escrows {mle.WaitingEscrowCount} · Offers {mle.PrivateOfferCount}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(mlel.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-326f, -2f));
                string mHldCmd = mle.RefreshHoldingsCommand;
                string mBrwCmd = mle.BrowseMarketCommand;
                _mindEconHoldingsBtn = CreateButton(mlec.transform, "HOLDINGS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(mHldCmd));
                SetRect(_mindEconHoldingsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-320f, 4f), new Vector2(-240f, -4f));
                _mindEconBrowseBtn = CreateButton(mlec.transform, "MARKET", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(mBrwCmd));
                SetRect(_mindEconBrowseBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-234f, 4f), new Vector2(-162f, -4f));
                if (!string.IsNullOrEmpty(mle.PriorityActionCommand))
                {
                    string mpCmd = mle.PriorityActionCommand;
                    string mpLbl = mle.PriorityActionLabel;
                    _mindEconPriorityBtn = mle.PriorityRequiresConfirm
                        ? CreateConfirmButton(mlec.transform, "mind_econ_prio", mpLbl, "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                            () => NotifyIndustryConfirm(mpCmd),
                            () => _emitCommand?.Invoke(mpCmd))
                        : CreateButton(mlec.transform, mpLbl, new Color(0.14f, 0.50f, 0.34f), () => _emitCommand?.Invoke(mpCmd));
                    SetRect(_mindEconPriorityBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-156f, 4f), new Vector2(-6f, -4f));
                }

                var cachedContracts = (_lastJobsEchoLines != null && _lastJobsEchoLines.Count > 0)
                    ? TacSimEconomyParsers.ParseActiveContractsLines(_lastJobsEchoLines)
                    : new List<ParsedActiveContractCard>();
                LatestActiveContractPortfolio = TacSimEconomyParsers.BuildActiveContractPortfolioAdvisor(cachedContracts, corridorDesk);
                var acp = LatestActiveContractPortfolio;
                var acpc = CreateCardRow(_industryOrderCardsRoot, "ActiveContractPortfolioCard", acp.UnescortedHaulRisk ? new Color(0.36f, 0.16f, 0.14f, 0.96f) : new Color(0.10f, 0.22f, 0.28f, 0.96f), 40f);
                var acpl = CreateText(acpc.transform, $"[CONTRACTS: {acp.StatusLabel}] H:{acp.HaulCount} E:{acp.EscortCount} S:{acp.SurveyCount} R:{acp.RetrievalCount}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(acpl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-380f, -2f));
                string chCmd = acp.RefreshHaulsCommand;
                string ceCmd = acp.RefreshEscortsCommand;
                string cfeCmd = acp.FindEscortsCommand;
                _contractPortHaulsBtn = CreateButton(acpc.transform, "HAULS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(chCmd));
                SetRect(_contractPortHaulsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-374f, 4f), new Vector2(-316f, -4f));
                _contractPortEscortsBtn = CreateButton(acpc.transform, "ESCORTS", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ceCmd));
                SetRect(_contractPortEscortsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-310f, 4f), new Vector2(-240f, -4f));
                _contractPortFindEscortBtn = CreateButton(acpc.transform, "HIRE ESC", new Color(0.38f, 0.26f, 0.14f), () => _emitCommand?.Invoke(cfeCmd));
                SetRect(_contractPortFindEscortBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-234f, 4f), new Vector2(-156f, -4f));
                if (!string.IsNullOrEmpty(acp.InspectCorridorRulesCommand))
                {
                    string crCmd = acp.InspectCorridorRulesCommand;
                    _contractPortCorridorRulesBtn = CreateButton(acpc.transform, "RULES", new Color(0.22f, 0.34f, 0.48f), () => _emitCommand?.Invoke(crCmd));
                    SetRect(_contractPortCorridorRulesBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-150f, 4f), new Vector2(-84f, -4f));
                }
                if (!string.IsNullOrEmpty(acp.PriorityContractCommand))
                {
                    string cpCmd = acp.PriorityContractCommand;
                    string cpLbl = !string.IsNullOrEmpty(acp.PriorityContractLabel) ? acp.PriorityContractLabel : "ACT";
                    _contractPortPriorityBtn = CreateButton(acpc.transform, cpLbl, new Color(0.14f, 0.50f, 0.34f), () => _emitCommand?.Invoke(cpCmd));
                    SetRect(_contractPortPriorityBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-78f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PF: Treasury Liquidity & Governance Action Advisor + Wreck Salvage Recovery Logistics Planner
                LatestTreasuryLiquidity = TacSimEconomyParsers.BuildTreasuryLiquidityAdvisor(LatestTreasuryDesk);
                var tlq = LatestTreasuryLiquidity;
                var tlqc = CreateCardRow(_industryOrderCardsRoot, "TreasuryLiquidityCard", tlq.Status == "liquid" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.32f, 0.16f, 0.14f, 0.96f), 40f);
                var tlql = CreateText(tlqc.transform, $"[TREASURY: {tlq.StatusLabel}] Free {TacSimEconomyParsers.FormatMinorCreditsCompact(tlq.FreeLiquidCapitalMinor)} / {TacSimEconomyParsers.FormatMinorCreditsCompact(tlq.TotalTreasuryBalanceMinor)} (Held {TacSimEconomyParsers.FormatMinorCreditsCompact(tlq.TotalHeldCapitalMinor)})", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(tlql.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-384f, -2f));
                string tAccCmd = tlq.RefreshAccountsCommand;
                string tAppCmd = tlq.RefreshApprovalsCommand;
                string tOblCmd = tlq.RefreshObligationsCommand;
                _treasuryLiqAccountsBtn = CreateButton(tlqc.transform, "ACCTS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(tAccCmd));
                SetRect(_treasuryLiqAccountsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-378f, 4f), new Vector2(-318f, -4f));
                _treasuryLiqApprovalsBtn = CreateButton(tlqc.transform, $"APPR ({tlq.ActionableApprovalCount})", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(tAppCmd));
                SetRect(_treasuryLiqApprovalsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-312f, 4f), new Vector2(-236f, -4f));
                _treasuryLiqObligationsBtn = CreateButton(tlqc.transform, "OBLIG", new Color(0.22f, 0.34f, 0.48f), () => _emitCommand?.Invoke(tOblCmd));
                SetRect(_treasuryLiqObligationsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-230f, 4f), new Vector2(-164f, -4f));
                if (!string.IsNullOrEmpty(tlq.PriorityActionCommand))
                {
                    string tpCmd = tlq.PriorityActionCommand;
                    string tpLbl = tlq.PriorityActionLabel;
                    _treasuryLiqPriorityBtn = tlq.PriorityRequiresConfirm
                        ? CreateConfirmButton(tlqc.transform, "treasury_liq_prio", tpLbl, "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                            () => NotifyIndustryConfirm(tpCmd),
                            () => _emitCommand?.Invoke(tpCmd))
                        : CreateButton(tlqc.transform, tpLbl, new Color(0.14f, 0.50f, 0.34f), () => _emitCommand?.Invoke(tpCmd));
                    SetRect(_treasuryLiqPriorityBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-158f, 4f), new Vector2(-6f, -4f));
                }

                LatestWreckRecoveryLogistics = TacSimEconomyParsers.BuildWreckRecoveryLogisticsAdvisor(wrkDesk, LatestFleetCustody, tradeForIndustry);
                var wrl = LatestWreckRecoveryLogistics;
                string destTag = !string.IsNullOrEmpty(wrl.RecommendedDestEndpointId) ? $" · Dest #{wrl.RecommendedDestEndpointId}" : string.Empty;
                var wrlc = CreateCardRow(_industryOrderCardsRoot, "WreckRecoveryLogisticsCard", wrl.Quarantined ? new Color(0.36f, 0.14f, 0.14f, 0.96f) : new Color(0.10f, 0.24f, 0.28f, 0.96f), 40f);
                var wrll = CreateText(wrlc.transform, $"[WRECK LOGISTICS: {wrl.StatusLabel}] Pools {wrl.ActivePoolCount} · Res {wrl.HeldReservationCount}{destTag}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(wrll.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-290f, -2f));
                string wScnCmd = wrl.RefreshWrecksCommand;
                string wVltCmd = wrl.RefreshVaultsCommand;
                _wreckLogScanBtn = CreateButton(wrlc.transform, "WRECKS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wScnCmd));
                SetRect(_wreckLogScanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-284f, 4f), new Vector2(-206f, -4f));
                _wreckLogVaultsBtn = CreateButton(wrlc.transform, "VAULTS", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wVltCmd));
                SetRect(_wreckLogVaultsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-200f, 4f), new Vector2(-126f, -4f));
                if (!string.IsNullOrEmpty(wrl.InspectDestPoolCommand))
                {
                    string wDstCmd = wrl.InspectDestPoolCommand;
                    _wreckLogInspectDestBtn = CreateButton(wrlc.transform, $"DEST #{wrl.RecommendedDestEndpointId}", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(wDstCmd));
                    SetRect(_wreckLogInspectDestBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-120f, 4f), new Vector2(-6f, -4f));
                }
                for (int wsi = 0; wsi < wrl.Sites.Count && wsi < 4; wsi++)
                {
                    var ws = wrl.Sites[wsi];
                    string wid = ws.WreckId;
                    string lCmd = ws.ListLotsCommand;
                    var wsc = CreateCardRow(_industryOrderCardsRoot, $"WreckLogSite_{wid}", new Color(0.12f, 0.20f, 0.28f, 0.94f), 30f);
                    var wsl = CreateText(wsc.transform, $"  Wreck #{wid} (in #{ws.SiteId}) · Endpoint #{ws.EndpointId}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(wsl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-114f, -2f));
                    var lBtn = CreateButton(wsc.transform, "WRECK LOTS", new Color(0.16f, 0.46f, 0.36f), () => _emitCommand?.Invoke(lCmd));
                    SetRect(lBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 3f), new Vector2(-6f, -3f));
                    _wreckLogListLotsBtns[wid] = lBtn;
                }

                // Wave PG: Dray <-> Prospector Variant Refit Economics & Carrier Journey Departure Readiness Advisor
                var drydockReadiness = TacSimEconomyParsers.EvaluateCoopDrydockReadiness(tradeForIndustry, bay.HasReport ? bay : null);
                LatestHullVariantRefit = TacSimEconomyParsers.BuildHullVariantRefitAdvisor(
                    drydockReadiness, LatestMiningYieldAdvisor, LatestRoundTripCircuits, refitHull);
                var hvr = LatestHullVariantRefit;
                var hvrc = CreateCardRow(_industryOrderCardsRoot, "HullVariantRefitCard", hvr.AllDrydockChecksGreen ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.18f, 0.14f, 0.96f), 40f);
                var hvrl = CreateText(hvrc.transform, $"[REFIT: {hvr.RecommendationLabel}] {hvr.CurrentVariant.ToUpperInvariant()} ({hvr.PassedCheckCount}/{hvr.TotalCheckCount} gates) · Mine {TacSimEconomyParsers.FormatMinorCreditsCompact(hvr.BestMiningHoldRevenueMinor)} vs Freight {TacSimEconomyParsers.FormatMinorCreditsCompact(hvr.BestFreightLoopNetMinor)}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(hvrl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-284f, -2f));
                string vrBayCmd = hvr.InspectBayCommand;
                _variantRefitBayBtn = CreateButton(hvrc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(vrBayCmd));
                SetRect(_variantRefitBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-278f, 4f), new Vector2(-224f, -4f));
                if (!string.IsNullOrEmpty(hvr.RefitProspectorCommand))
                {
                    string rpCmd = hvr.RefitProspectorCommand;
                    _variantRefitProspectorBtn = CreateConfirmButton(hvrc.transform, "variant_refit_prosp", "PROSPECTOR", "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                        () => NotifyIndustryConfirm(rpCmd),
                        () => _emitCommand?.Invoke(rpCmd));
                    SetRect(_variantRefitProspectorBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-218f, 4f), new Vector2(-114f, -4f));
                }
                if (!string.IsNullOrEmpty(hvr.RefitStandardCommand))
                {
                    string rsCmd = hvr.RefitStandardCommand;
                    _variantRefitStandardBtn = CreateConfirmButton(hvrc.transform, "variant_refit_std", "STANDARD", "CONFIRM", new Color(0.16f, 0.46f, 0.38f),
                        () => NotifyIndustryConfirm(rsCmd),
                        () => _emitCommand?.Invoke(rsCmd));
                    SetRect(_variantRefitStandardBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 4f), new Vector2(-6f, -4f));
                }

                LatestCarrierJourneyAdvisor = TacSimEconomyParsers.BuildCarrierJourneyAdvisor(journeyMindDesk, LatestVoyagePreflight);
                var cja = LatestCarrierJourneyAdvisor;
                var cjac = CreateCardRow(_industryOrderCardsRoot, "CarrierJourneyAdvisorCard", (cja.Status == "planned_ready" || cja.Status == "en_route") ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.18f, 0.14f, 0.96f), 40f);
                var cjal = CreateText(cjac.transform, $"[JOURNEY: {cja.StatusLabel}] {(string.IsNullOrEmpty(cja.CurrentCarrier) ? "Carrier" : cja.CurrentCarrier)} · Leg {cja.CursorLeg}/{cja.TotalLegs} · ~{Math.Round(cja.RemainingTransitSeconds / 60.0)}m rem", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cjal.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-296f, -2f));
                string jRefCmd = cja.RefreshJourneysCommand;
                _journeyAdvRefreshBtn = CreateButton(cjac.transform, "JOURNEYS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(jRefCmd));
                SetRect(_journeyAdvRefreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-290f, 4f), new Vector2(-206f, -4f));
                if (!string.IsNullOrEmpty(cja.ShowTopJourneyCommand))
                {
                    string jShCmd = cja.ShowTopJourneyCommand;
                    _journeyAdvShowBtn = CreateButton(cjac.transform, "SHOW", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(jShCmd));
                    SetRect(_journeyAdvShowBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-200f, 4f), new Vector2(-128f, -4f));
                }
                if (!string.IsNullOrEmpty(cja.CommitDepartCommand))
                {
                    string jComCmd = cja.CommitDepartCommand;
                    _journeyAdvCommitBtn = CreateConfirmButton(cjac.transform, "journey_adv_commit", "DEPART", "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                        () => NotifyIndustryConfirm(jComCmd),
                        () => _emitCommand?.Invoke(jComCmd));
                    SetRect(_journeyAdvCommitBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-122f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PH: System-Wide Commodity Spread Matrix & Industrial Supply-Chain Bottleneck Analyzer
                LatestCommoditySpreadMatrix = TacSimEconomyParsers.BuildCommoditySpreadMatrixAdvisor(tradeForIndustry);
                var csm = LatestCommoditySpreadMatrix;
                var csmc = CreateCardRow(_industryOrderCardsRoot, "CommoditySpreadMatrixCard", csm.Status == "arbitrage_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f), 40f);
                var csml = CreateText(csmc.transform, $"[SPREAD MATRIX: {csm.StatusLabel}] {csm.TotalGoodsScanned} good(s) · {csm.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(csml.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-114f, -2f));
                string csmRefCmd = csm.RefreshBulletinCommand;
                _spreadMatrixRefreshBtn = CreateButton(csmc.transform, "REFRESH", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(csmRefCmd));
                SetRect(_spreadMatrixRefreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 4f), new Vector2(-6f, -4f));
                int maxSpreadRows = Math.Min(4, csm.Rows.Count);
                for (int si = 0; si < maxSpreadRows; si++)
                {
                    var srow = csm.Rows[si];
                    var sGo = CreateCardRow(_industryOrderCardsRoot, $"SpreadRow_{srow.GoodSlug}", srow.UnitSpreadMinor > 0L ? new Color(0.08f, 0.22f, 0.20f, 0.92f) : new Color(0.14f, 0.18f, 0.24f, 0.92f), 32f);
                    string sPrice = srow.CheapestAskMinor.HasValue ? $"Buy {TacSimEconomyParsers.FormatMinorCreditsCompact(srow.CheapestAskMinor.Value)}@{srow.CheapestAskPortName}" : "No ask";
                    string sBid = srow.BestBidMinor.HasValue ? $" -> {TacSimEconomyParsers.FormatMinorCreditsCompact(srow.BestBidMinor.Value)}@{srow.BestBidPortName}" : string.Empty;
                    string sDelta = srow.UnitSpreadMinor > 0L ? $" (+{srow.SpreadPct}% · ~{TacSimEconomyParsers.FormatMinorCreditsCompact(srow.EstExecutableProfitMinor)})" : string.Empty;
                    var sLbl = CreateText(sGo.transform, $"  {srow.GoodSlug} [{srow.RoleLabel}]: {sPrice}{sBid}{sDelta}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(sLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-186f, -2f));
                    string depCmd = srow.DepthCommand;
                    var depBtn = CreateButton(sGo.transform, "DEPTH", new Color(0.20f, 0.34f, 0.48f), () => _emitCommand?.Invoke(depCmd));
                    SetRect(depBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-180f, 3f), new Vector2(-108f, -3f));
                    _spreadMatrixDepthBtns[srow.GoodSlug] = depBtn;
                    if (!string.IsNullOrEmpty(srow.PlotSourceCommand))
                    {
                        string srcCmd = srow.PlotSourceCommand;
                        var srcBtn = CreateButton(sGo.transform, "SOURCE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(srcCmd));
                        SetRect(srcBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-102f, 3f), new Vector2(-6f, -3f));
                        _spreadMatrixSourceBtns[srow.GoodSlug] = srcBtn;
                    }
                }

                LatestSupplyChainBottleneck = TacSimEconomyParsers.BuildSupplyChainBottleneckAdvisor(
                    tradeForIndustry, orders, latestQuote, bay.HasReport ? bay : null);
                var scb = LatestSupplyChainBottleneck;
                var scbc = CreateCardRow(_industryOrderCardsRoot, "SupplyChainBottleneckCard", scb.Status == "all_covered" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (scb.Status == "no_demand" ? new Color(0.16f, 0.22f, 0.28f, 0.96f) : new Color(0.28f, 0.18f, 0.14f, 0.96f)), 40f);
                var scbl = CreateText(scbc.transform, $"[SUPPLY CHAIN: {scb.StatusLabel}] {scb.ReadinessPct}% · Hold {scb.CoveredCount} / Locker {scb.NeedsLockerStageCount} / Short {scb.ShortfallMaterialCount} · {scb.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(scbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-150f, -2f));
                if (!string.IsNullOrEmpty(scb.TopActionCommand))
                {
                    string scTopCmd = scb.TopActionCommand;
                    string scTopLbl = string.IsNullOrEmpty(scb.TopActionLabel) ? "RESOLVE" : scb.TopActionLabel.ToUpperInvariant();
                    _supplyChainTopActionBtn = CreateButton(scbc.transform, scTopLbl, new Color(0.14f, 0.50f, 0.34f), () => _emitCommand?.Invoke(scTopCmd));
                    SetRect(_supplyChainTopActionBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-144f, 4f), new Vector2(-6f, -4f));
                }
                int maxMatRows = Math.Min(4, scb.Materials.Count);
                for (int mi = 0; mi < maxMatRows; mi++)
                {
                    var mrow = scb.Materials[mi];
                    var mGo = CreateCardRow(_industryOrderCardsRoot, $"SupplyMatRow_{mrow.GoodSlug}", mrow.CoverageStatus == "covered_hold" ? new Color(0.08f, 0.22f, 0.20f, 0.92f) : new Color(0.24f, 0.16f, 0.14f, 0.92f), 32f);
                    var mLbl = CreateText(mGo.transform, $"  {mrow.GoodSlug}: need {mrow.RequiredQty}t (hold {mrow.HoldQty}t, locker {mrow.LockerQty}t) · {mrow.CoverageLabel}", 10, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(mLbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-132f, -2f));
                    if (!string.IsNullOrEmpty(mrow.ActionCommand))
                    {
                        string mCmd = mrow.ActionCommand;
                        string mActLbl = string.IsNullOrEmpty(mrow.ActionLabel) ? "ACT" : mrow.ActionLabel.ToUpperInvariant();
                        var mBtn = CreateButton(mGo.transform, mActLbl, new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(mCmd));
                        SetRect(mBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 3f), new Vector2(-6f, -3f));
                        _supplyChainMaterialBtns[mrow.GoodSlug] = mBtn;
                    }
                }

                // Wave PI: Mining Claim Work-Floor & Renewal Cash-Reserve Planner + Multi-Leg Loop Autopilot Sequencer
                LatestClaimWorkFloorReserve = TacSimEconomyParsers.BuildClaimWorkFloorReserveAdvisor(parsedClaims, tradeForIndustry);
                var cwr = LatestClaimWorkFloorReserve;
                var cwrc = CreateCardRow(_industryOrderCardsRoot, "ClaimWorkFloorReserveCard", cwr.Status == "renew_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (cwr.Status == "no_claims" ? new Color(0.16f, 0.22f, 0.28f, 0.96f) : new Color(0.28f, 0.18f, 0.14f, 0.96f)), 40f);
                var cwrl = CreateText(cwrc.transform, $"[CLAIM RESERVE: {cwr.StatusLabel}] {cwr.ClaimsCount}/{cwr.ClaimsCap} · Reserve {TacSimEconomyParsers.FormatMinorCreditsCompact(cwr.TotalRenewalReserveMinor)} · {cwr.TotalRemainingTonnes}t (~{cwr.TotalProspectorTripsRemaining} trips)", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cwrl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string cwrRefCmd = cwr.RefreshClaimsCommand;
                _claimReserveRefreshBtn = CreateButton(cwrc.transform, "CLAIMS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cwrRefCmd));
                SetRect(_claimReserveRefreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-232f, -4f));
                if (!string.IsNullOrEmpty(cwr.TopActionCommand))
                {
                    string cwrTopCmd = cwr.TopActionCommand;
                    string cwrTopLbl = string.IsNullOrEmpty(cwr.TopActionLabel) ? "INSPECT" : cwr.TopActionLabel.ToUpperInvariant();
                    _claimReserveTopActionBtn = CreateButton(cwrc.transform, cwrTopLbl, new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cwrTopCmd));
                    SetRect(_claimReserveTopActionBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-226f, 4f), new Vector2(-118f, -4f));
                }
                if (!string.IsNullOrEmpty(cwr.TopRenewCommitCommand))
                {
                    string cwrRenCmd = cwr.TopRenewCommitCommand;
                    _claimReserveRenewCommitBtn = CreateConfirmButton(cwrc.transform, "claim_reserve_renew", "RENEW", "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                        () => NotifyIndustryConfirm(cwrRenCmd),
                        () => _emitCommand?.Invoke(cwrRenCmd));
                    SetRect(_claimReserveRenewCommitBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-112f, 4f), new Vector2(-6f, -4f));
                }

                var parsedSailing = TacSimEconomyParsers.ParseSailingPlanLines(tradeForIndustry.SailingOrderLines);
                LatestLoopAutopilotSequence = TacSimEconomyParsers.BuildLoopAutopilotSequencer(
                    tradeForIndustry, parsedSailing, LatestRoundTripCircuits, LatestTriangleTradeLoops, true);
                var las = LatestLoopAutopilotSequence;
                var lasc = CreateCardRow(_industryOrderCardsRoot, "LoopAutopilotSequencerCard", las.Status == "ready_to_queue" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (las.Status == "no_loop" ? new Color(0.16f, 0.22f, 0.28f, 0.96f) : new Color(0.28f, 0.18f, 0.14f, 0.96f)), 40f);
                var lasl = CreateText(lasc.transform, $"[AUTOPILOT: {las.StatusLabel}] {(string.IsNullOrEmpty(las.RouteLabel) ? "Loop" : las.RouteLabel)} · Est +{TacSimEconomyParsers.FormatMinorCreditsCompact(las.EstNetProfitMinor)} · Slots {las.RemainingQueueSlots}/16", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(lasl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string lasOrdCmd = las.RefreshOrdersCommand;
                _loopAutopilotOrdersBtn = CreateButton(lasc.transform, "ORDERS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(lasOrdCmd));
                SetRect(_loopAutopilotOrdersBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-232f, -4f));
                if (!string.IsNullOrEmpty(las.ResumePlanCommand))
                {
                    string lasResCmd = las.ResumePlanCommand;
                    _loopAutopilotResumeBtn = CreateButton(lasc.transform, "RESUME", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(lasResCmd));
                    SetRect(_loopAutopilotResumeBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-226f, 4f), new Vector2(-132f, -4f));
                }
                if (las.CanQueueAll && las.Commands.Count > 0)
                {
                    var batchCmds = new List<string>(las.Commands);
                    string batchPreview = $"Queue {batchCmds.Count} orders ({batchCmds[0]})";
                    _loopAutopilotQueueAllBtn = CreateConfirmButton(lasc.transform, "loop_autopilot_queue", $"QUEUE ({batchCmds.Count})", "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                        () => NotifyIndustryConfirm(batchPreview),
                        () =>
                        {
                            for (int bi = 0; bi < batchCmds.Count; bi++) _emitCommand?.Invoke(batchCmds[bi]);
                        });
                    SetRect(_loopAutopilotQueueAllBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PJ: Portfolio Net Worth & Working Capital Ledger + Bay Repair & Refit Cashflow Sequencer
                LatestNetWorthAllocation = TacSimEconomyParsers.BuildNetWorthAllocationAdvisor(
                    tradeForIndustry,
                    LatestCargoLiquidation,
                    LatestLockerEconomics,
                    LatestPersonalOrderBook,
                    LatestDebtSolvency,
                    LatestTreasuryLiquidity,
                    LatestCoopBuyoutForecast);
                var nwa = LatestNetWorthAllocation;
                var nwac = CreateCardRow(_industryOrderCardsRoot, "NetWorthAllocationCard", nwa.Status == "balanced" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (nwa.Status == "empty" ? new Color(0.16f, 0.22f, 0.28f, 0.96f) : new Color(0.28f, 0.18f, 0.14f, 0.96f)), 40f);
                var nwal = CreateText(nwac.transform, $"[NET WORTH: {nwa.StatusLabel}] Cash {TacSimEconomyParsers.FormatMinorCreditsCompact(nwa.LiquidCashMinor)} · Hold {TacSimEconomyParsers.FormatMinorCreditsCompact(nwa.HoldCargoMinor)} · Locker {TacSimEconomyParsers.FormatMinorCreditsCompact(nwa.LockerCargoMinor)} · Debt {TacSimEconomyParsers.FormatMinorCreditsCompact(nwa.LiabilitiesMinor)}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(nwal.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-316f, -2f));
                string nwDebtsCmd = nwa.CheckDebtsCommand;
                string nwLockerCmd = nwa.CheckLockerCommand;
                string nwMineCmd = nwa.CheckMineCommand;
                string nwAccCmd = nwa.CheckAccountsCommand;
                _netWorthDebtsBtn = CreateButton(nwac.transform, "DEBTS", new Color(0.20f, 0.34f, 0.48f), () => _emitCommand?.Invoke(nwDebtsCmd));
                SetRect(_netWorthDebtsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-310f, 4f), new Vector2(-238f, -4f));
                _netWorthLockerBtn = CreateButton(nwac.transform, "LOCKER", new Color(0.20f, 0.34f, 0.48f), () => _emitCommand?.Invoke(nwLockerCmd));
                SetRect(_netWorthLockerBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-232f, 4f), new Vector2(-160f, -4f));
                _netWorthMineBtn = CreateButton(nwac.transform, "BOOK", new Color(0.20f, 0.34f, 0.48f), () => _emitCommand?.Invoke(nwMineCmd));
                SetRect(_netWorthMineBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-154f, 4f), new Vector2(-86f, -4f));
                _netWorthAccountsBtn = CreateButton(nwac.transform, "ACCTS", new Color(0.20f, 0.34f, 0.48f), () => _emitCommand?.Invoke(nwAccCmd));
                SetRect(_netWorthAccountsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-80f, 4f), new Vector2(-6f, -4f));

                LatestRefitCashflowSequence = TacSimEconomyParsers.BuildRefitCashflowSequencer(
                    bay.HasReport ? bay : null,
                    tradeForIndustry.CreditsMinor,
                    refitHull);
                var rcs = LatestRefitCashflowSequence;
                var rcsc = CreateCardRow(_industryOrderCardsRoot, "RefitCashflowSequencerCard", rcs.Status == "all_funded" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (rcs.Status == "no_quotes" ? new Color(0.16f, 0.22f, 0.28f, 0.96f) : new Color(0.28f, 0.18f, 0.14f, 0.96f)), 40f);
                var rcsl = CreateText(rcsc.transform, $"[REFIT BUDGET: {rcs.StatusLabel}] Funded {TacSimEconomyParsers.FormatMinorCreditsCompact(rcs.AffordableBatchCostMinor)}/{TacSimEconomyParsers.FormatMinorCreditsCompact(rcs.TotalSequenceCostMinor)} · Left {TacSimEconomyParsers.FormatMinorCreditsCompact(rcs.RemainingCashAfterAffordableMinor)}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(rcsl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-248f, -2f));
                string rcsBayCmd = rcs.InspectBayCommand;
                _refitCashflowBayBtn = CreateButton(rcsc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rcsBayCmd));
                SetRect(_refitCashflowBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-242f, 4f), new Vector2(-170f, -4f));
                if (!string.IsNullOrEmpty(rcs.MaxAffordableOrderCommand))
                {
                    string rcsOrdCmd = rcs.MaxAffordableOrderCommand;
                    _refitCashflowOrderBatchBtn = CreateConfirmButton(rcsc.transform, "refit_cashflow_order", $"ORDER ({rcs.AffordableJobCount})", "CONFIRM", new Color(0.14f, 0.50f, 0.34f),
                        () => NotifyIndustryConfirm(rcsOrdCmd),
                        () => _emitCommand?.Invoke(rcsOrdCmd));
                    SetRect(_refitCashflowOrderBatchBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-164f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PK: Bay Workshop Tariff Multiplier Auditor & Order-Book Depth VWAP Slippage Calculator
                LatestWorkshopTariffAudit = TacSimEconomyParsers.BuildWorkshopTariffAuditor(
                    bay.HasReport ? bay : null,
                    tradeForIndustry.ActiveVenue,
                    refitHull);
                var wta = LatestWorkshopTariffAudit;
                var wtac = CreateCardRow(_industryOrderCardsRoot, "WorkshopTariffAuditCard", (wta.Verdict == "bargain" || wta.Verdict == "standard") ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (wta.Verdict == "undamaged" ? new Color(0.16f, 0.22f, 0.28f, 0.96f) : new Color(0.28f, 0.18f, 0.14f, 0.96f)), 40f);
                var wtal = CreateText(wtac.transform, $"[TARIFF: {wta.VerdictLabel}] Base {TacSimEconomyParsers.FormatMinorCreditsCompact(wta.BaselineTariffMinor)} ({TacSimEconomyParsers.FormatMinorCreditsCompact(wta.MinBandMinor)}–{TacSimEconomyParsers.FormatMinorCreditsCompact(wta.MaxBandMinor)})", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(wtal.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-236f, -2f));
                string wtaBayCmd = wta.InspectBayCommand;
                _tariffAuditBayBtn = CreateButton(wtac.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wtaBayCmd));
                SetRect(_tariffAuditBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-230f, 4f), new Vector2(-158f, -4f));
                if (!string.IsNullOrEmpty(wta.AltWorkshopPlanCommand))
                {
                    string wtaAltCmd = wta.AltWorkshopPlanCommand;
                    _tariffAuditAltBtn = CreateButton(wtac.transform, "ALT PORT", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(wtaAltCmd));
                    SetRect(_tariffAuditAltBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-152f, 4f), new Vector2(-6f, -4f));
                }

                LatestMarketDepthSlippage = TacSimEconomyParsers.BuildMarketDepthSlippageAdvisor(LatestMarketDepth, tradeForIndustry);
                var mds = LatestMarketDepthSlippage;
                var mdsc = CreateCardRow(_industryOrderCardsRoot, "MarketDepthSlippageCard", mds.LiquidityGrade == "deep" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (mds.LiquidityGrade == "no_depth" ? new Color(0.16f, 0.22f, 0.28f, 0.96f) : new Color(0.28f, 0.18f, 0.14f, 0.96f)), 40f);
                var mdsl = CreateText(mdsc.transform, $"[DEPTH SLIP: {mds.GradeLabel}] {(string.IsNullOrEmpty(mds.GoodSlug) ? "Book" : mds.GoodSlug)} · Top {TacSimEconomyParsers.FormatMinorCreditsCompact(mds.TopPriceMinor)} · VWAP {TacSimEconomyParsers.FormatMinorCreditsCompact(mds.VwapMinor)} · Safe {mds.LowSlippageQty}t", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(mdsl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-248f, -2f));
                string mdsRefCmd = mds.RefreshDepthCommand;
                _depthSlipRefreshBtn = CreateButton(mdsc.transform, "DEPTH", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(mdsRefCmd));
                SetRect(_depthSlipRefreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-242f, 4f), new Vector2(-170f, -4f));
                if (!string.IsNullOrEmpty(mds.SafeBuyQuoteCommand))
                {
                    string mdsBuyCmd = mds.SafeBuyQuoteCommand;
                    _depthSlipSafeBuyBtn = CreateButton(mdsc.transform, $"QUOTE {Math.Max(1, mds.LowSlippageQty)}T", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(mdsBuyCmd));
                    SetRect(_depthSlipSafeBuyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-164f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PL: Shipyard Hull Self-Smelt BOM Advisor & Workshop Recipe Throughput (cr/WU) Optimizer
                LatestHullSelfSmelt = TacSimEconomyParsers.BuildHullSelfSmeltAdvisor(tradeForIndustry);
                var hss = LatestHullSelfSmelt;
                var hssc = CreateCardRow(_industryOrderCardsRoot, "HullSelfSmeltCard", hss.Status == "smelt_saves" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f), 40f);
                string hssDetail = hss.BestProspectorRow != null
                    ? $"Prospector {TacSimEconomyParsers.FormatMinorCreditsCompact(hss.BestProspectorRow.BuyRawOreSmeltMinor)} raw vs {TacSimEconomyParsers.FormatMinorCreditsCompact(hss.BestProspectorRow.BuyFinishedBomMinor)} BOM ({hss.BestProspectorRow.ProspectorTripsToMine} trips)"
                    : hss.AdvisoryNote;
                var hssl = CreateText(hssc.transform, $"[SELF-SMELT: {hss.StatusLabel}] {hssDetail}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(hssl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-248f, -2f));
                if (hss.BestProspectorRow != null)
                {
                    string hYardCmd = hss.BestProspectorRow.YardQuoteCommand;
                    string hSmeltCmd = hss.BestProspectorRow.SmeltMetalsCommand;
                    _hullSmeltQuoteYardBtn = CreateButton(hssc.transform, "YARD", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hYardCmd));
                    SetRect(_hullSmeltQuoteYardBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-242f, 4f), new Vector2(-168f, -4f));
                    _hullSmeltMetalsBtn = CreateButton(hssc.transform, $"SMELT {hss.BestProspectorRow.MetalsBatches}X", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(hSmeltCmd));
                    SetRect(_hullSmeltMetalsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-162f, 4f), new Vector2(-6f, -4f));
                }

                LatestWorkshopThroughput = TacSimEconomyParsers.BuildWorkshopThroughputOptimizer(tradeForIndustry);
                var wto = LatestWorkshopThroughput;
                var wtoc = CreateCardRow(_industryOrderCardsRoot, "WorkshopThroughputCard", wto.Status == "profitable_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f), 40f);
                var wtol = CreateText(wtoc.transform, $"[WORKS CR/WU: {wto.StatusLabel}] {wto.ProfitableCount}/12 profitable · {wto.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(wtol.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-160f, -2f));
                var bestWtoRow = wto.TopCraftableNow ?? wto.TopRecipe;
                if (bestWtoRow != null)
                {
                    string wtoCmd = bestWtoRow.QuoteCommand;
                    _worksThroughputQuoteBtn = CreateButton(wtoc.transform, $"QUOTE {bestWtoRow.RecipeId.ToUpperInvariant()}", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(wtoCmd));
                    SetRect(_worksThroughputQuoteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-154f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PM: 16-Part Refit Module Craft-vs-Buy Advisor & Multi-Port Fuel Bunkering Economics
                LatestModuleCraftVsBuy = TacSimEconomyParsers.BuildModuleCraftVsBuyAdvisor(tradeForIndustry);
                var mcb = LatestModuleCraftVsBuy;
                var mcbc = CreateCardRow(_industryOrderCardsRoot, "ModuleCraftVsBuyCard", mcb.Status == "craft_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f), 40f);
                var mcbl = CreateText(mcbc.transform, $"[PART CRAFT: {mcb.StatusLabel}] {mcb.ProfitableCount}/16 · {mcb.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(mcbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-160f, -2f));
                var bestModRow = mcb.TopCraftableNow ?? mcb.TopBuybackModule;
                if (bestModRow != null)
                {
                    string modCmd = bestModRow.QuoteCommand;
                    _modCraftQuoteBtn = CreateButton(mcbc.transform, $"QUOTE {bestModRow.RecipeId.ToUpperInvariant()}", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(modCmd));
                    SetRect(_modCraftQuoteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-154f, 4f), new Vector2(-6f, -4f));
                }

                LatestFuelBunkering = TacSimEconomyParsers.BuildFuelBunkeringAdvisor(tradeForIndustry);
                var fbk = LatestFuelBunkering;
                var fbkc = CreateCardRow(_industryOrderCardsRoot, "FuelBunkeringCard", (fbk.Verdict == "tanks_full" || fbk.Verdict == "bunker_now") ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.18f, 0.14f, 0.96f), 40f);
                var fbkl = CreateText(fbkc.transform, $"[BUNKERING: {fbk.VerdictLabel}] Fuel {fbk.FuelCurrentT}/{fbk.FuelMaxT}t · Stores {fbk.StoresCurrentDays}/{fbk.StoresMaxDays}d", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(fbkl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                if (!string.IsNullOrEmpty(fbk.BuyFuelCommand))
                {
                    string bfCmd = fbk.BuyFuelCommand;
                    _fuelBunkerBuyFuelBtn = CreateButton(fbkc.transform, "FUEL", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(bfCmd));
                    SetRect(_fuelBunkerBuyFuelBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                }
                if (!string.IsNullOrEmpty(fbk.BuyStoresCommand))
                {
                    string bsCmd = fbk.BuyStoresCommand;
                    _fuelBunkerBuyStoresBtn = CreateButton(fbkc.transform, "STORES", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(bsCmd));
                    SetRect(_fuelBunkerBuyStoresBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-118f, -4f));
                }
                if (!string.IsNullOrEmpty(fbk.PlanCheapestFuelPortCommand))
                {
                    string bpCmd = fbk.PlanCheapestFuelPortCommand;
                    _fuelBunkerPlanCheapBtn = CreateButton(fbkc.transform, "CHEAP FUEL", new Color(0.20f, 0.36f, 0.50f), () => _emitCommand?.Invoke(bpCmd));
                    SetRect(_fuelBunkerPlanCheapBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-112f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PN: Prospector Battery Endurance & Pocket Richness ROI Planner + Relay Entanglement Manufacturing Advisor
                LatestRigBatteryEndurance = TacSimEconomyParsers.BuildRigBatteryEndurancePlanner(tradeForIndustry, 1);
                var rbe = LatestRigBatteryEndurance;
                var rbec = CreateCardRow(_industryOrderCardsRoot, "RigBatteryEnduranceCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var rbel = CreateText(rbec.transform, $"[RIG ENDURANCE: {rbe.StatusLabel}] Safe {(rbe.BestRichProfile != null ? rbe.BestRichProfile.MaxSafeOneWayKm : 0)} km · {rbe.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(rbel.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-248f, -2f));
                string rbeSoundCmd = rbe.QuietSoundPreviewCommand;
                string rbeMineCmd = rbe.BestMinePreviewCommand;
                _rigEnduranceSoundBtn = CreateButton(rbec.transform, "SOUND", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rbeSoundCmd));
                SetRect(_rigEnduranceSoundBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-242f, 4f), new Vector2(-160f, -4f));
                _rigEnduranceMineBtn = CreateButton(rbec.transform, "MINE PREV", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(rbeMineCmd));
                SetRect(_rigEnduranceMineBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-154f, 4f), new Vector2(-6f, -4f));

                LatestRelayManufacturing = TacSimEconomyParsers.BuildRelayManufacturingAdvisor(tradeForIndustry);
                var rmf = LatestRelayManufacturing;
                var rmfc = CreateCardRow(_industryOrderCardsRoot, "RelayManufacturingCard", rmf.Status == "ready_to_craft" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (rmf.Status == "buy_inputs" ? new Color(0.16f, 0.22f, 0.28f, 0.96f) : new Color(0.28f, 0.18f, 0.14f, 0.96f)), 40f);
                var rmfl = CreateText(rmfc.transform, $"[RELAY CHAIN: {rmf.StatusLabel}] Blank {TacSimEconomyParsers.FormatMinorCreditsCompact(rmf.BlankCraftInputMinor)} · Pair {TacSimEconomyParsers.FormatMinorCreditsCompact(rmf.PairTotalChainInputMinor)}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(rmfl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-296f, -2f));
                string rmfFacCmd = rmf.ListFacilitiesCommand;
                string rmfWoCmd = rmf.ListWorkOrdersCommand;
                string rmfDepCmd = rmf.RelayBlankDepthCommand;
                _relayMfgFacilitiesBtn = CreateButton(rmfc.transform, "FACILITY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rmfFacCmd));
                SetRect(_relayMfgFacilitiesBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-290f, 4f), new Vector2(-202f, -4f));
                _relayMfgWorkOrdersBtn = CreateButton(rmfc.transform, "ORDERS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rmfWoCmd));
                SetRect(_relayMfgWorkOrdersBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-196f, 4f), new Vector2(-112f, -4f));
                _relayMfgDepthBtn = CreateButton(rmfc.transform, "DEPTH", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(rmfDepCmd));
                SetRect(_relayMfgDepthBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-106f, 4f), new Vector2(-6f, -4f));

                // Wave PO: Rig Lease vs Shipyard Build Break-Even Advisor & Instant Bid vs Personal Ask Net Proceeds Calculator
                LatestRigLeaseVsBuild = TacSimEconomyParsers.BuildRigLeaseVsBuildAdvisor(tradeForIndustry);
                var rlb = LatestRigLeaseVsBuild;
                var rlbc = CreateCardRow(_industryOrderCardsRoot, "RigLeaseVsBuildCard", rlb.Status == "build_beats_lease" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f), 40f);
                var rlbl = CreateText(rlbc.transform, $"[LEASE VS BUILD: {rlb.StatusLabel}] {rlb.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(rlbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-236f, -2f));
                if (rlb.ProspectorRow != null)
                {
                    string rlLeaseCmd = rlb.ProspectorRow.LeasePreviewCommand;
                    string rlBuildCmd = rlb.ProspectorRow.YardQuoteCommand;
                    _rigLeasePreviewBtn = CreateButton(rlbc.transform, "LEASE PREV", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rlLeaseCmd));
                    SetRect(_rigLeasePreviewBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-230f, 4f), new Vector2(-120f, -4f));
                    _rigBuildQuoteBtn = CreateButton(rlbc.transform, "BUILD QUOTE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(rlBuildCmd));
                    SetRect(_rigBuildQuoteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));
                }

                LatestBidVsAskProceeds = TacSimEconomyParsers.BuildBidVsAskNetProceedsAdvisor(tradeForIndustry, parsedCoop);
                var bva = LatestBidVsAskProceeds;
                var bvac = CreateCardRow(_industryOrderCardsRoot, "BidVsAskProceedsCard", bva.Status == "post_ask_edge" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (bva.Status == "hit_bids" ? new Color(0.28f, 0.18f, 0.14f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f)), 40f);
                var bval = CreateText(bvac.transform, $"[BID VS ASK: {bva.StatusLabel}] {bva.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(bval.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-236f, -2f));
                string bvaMineCmd = bva.CheckMineCommand;
                _bidVsAskMineBtn = CreateButton(bvac.transform, "LISTINGS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(bvaMineCmd));
                SetRect(_bidVsAskMineBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-230f, 4f), new Vector2(-132f, -4f));
                if (bva.TopPostAskRow != null)
                {
                    string bvaDepCmd = bva.TopPostAskRow.DepthCommand;
                    _bidVsAskDepthBtn = CreateButton(bvac.transform, "DEPTH", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(bvaDepCmd));
                    SetRect(_bidVsAskDepthBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PP: Polity Customs & Duty Exposure Auditor + Emergency Stockout & Orbital Reach Premium Scanner
                LatestPolityCustomsDuty = TacSimEconomyParsers.BuildPolityCustomsDutyAdvisor(tradeForIndustry, extDesk?.LicenseStatus, parsedClaims);
                var pcd = LatestPolityCustomsDuty;
                var pcdc = CreateCardRow(_industryOrderCardsRoot, "PolityCustomsDutyCard", pcd.Status == "restricted_risk" ? new Color(0.36f, 0.14f, 0.14f, 0.96f) : (pcd.Status == "duty_exposure" ? new Color(0.28f, 0.22f, 0.12f, 0.96f) : new Color(0.08f, 0.26f, 0.24f, 0.96f)), 40f);
                var pcdl = CreateText(pcdc.transform, $"[CUSTOMS: {pcd.StatusLabel}] {pcd.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(pcdl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(pcd.StrategicOreQty > 0 ? -360f : -210f, -2f));
                string pcdTerrCmd = pcd.CheckTerritoryCommand;
                string pcdLawCmd = pcd.CheckLawCommand;
                _customsTerritoryBtn = CreateButton(pcdc.transform, "TERRITORY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pcdTerrCmd));
                SetRect(_customsTerritoryBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(pcd.StrategicOreQty > 0 ? -354f : -204f, 4f), new Vector2(pcd.StrategicOreQty > 0 ? -266f : -108f, -4f));
                _customsLawBtn = CreateButton(pcdc.transform, "LAW", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pcdLawCmd));
                SetRect(_customsLawBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(pcd.StrategicOreQty > 0 ? -260f : -102f, 4f), new Vector2(pcd.StrategicOreQty > 0 ? -188f : -6f, -4f));
                if (pcd.StrategicOreQty > 0)
                {
                    string pcdLicCmd = pcd.CheckLicenseCommand;
                    string pcdClmCmd = pcd.CheckClaimsCommand;
                    _customsLicenseBtn = CreateButton(pcdc.transform, "LICENSE", new Color(0.50f, 0.30f, 0.12f), () => _emitCommand?.Invoke(pcdLicCmd));
                    SetRect(_customsLicenseBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-182f, 4f), new Vector2(-96f, -4f));
                    _customsClaimsBtn = CreateButton(pcdc.transform, "CLAIMS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pcdClmCmd));
                    SetRect(_customsClaimsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-90f, 4f), new Vector2(-6f, -4f));
                }

                LatestEmergencyReachPremium = TacSimEconomyParsers.BuildEmergencyReachPremiumAdvisor(tradeForIndustry);
                var erp = LatestEmergencyReachPremium;
                var erpc = CreateCardRow(_industryOrderCardsRoot, "EmergencyReachPremiumCard", erp.Status == "emergency_spike" ? new Color(0.08f, 0.28f, 0.24f, 0.96f) : (erp.Status == "elevated_reach" ? new Color(0.26f, 0.22f, 0.12f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f)), 40f);
                var erpl = CreateText(erpc.transform, $"[REACH SPIKES: {erp.StatusLabel}] {erp.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(erpl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-304f, -2f));
                string erpChartCmd = erp.CheckChartCommand;
                string erpBullCmd = erp.RefreshBulletinCommand;
                _reachSpikeChartBtn = CreateButton(erpc.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(erpChartCmd));
                SetRect(_reachSpikeChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-298f, 4f), new Vector2(-214f, -4f));
                _reachSpikeBulletinBtn = CreateButton(erpc.transform, "BULLETIN", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(erpBullCmd));
                SetRect(_reachSpikeBulletinBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-114f, -4f));
                if (erp.TopOpportunity != null && !string.IsNullOrEmpty(erp.TopOpportunity.PlanRouteCommand))
                {
                    string erpPlanCmd = erp.TopOpportunity.PlanRouteCommand;
                    _reachSpikePlanBtn = CreateButton(erpc.transform, "PLAN", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(erpPlanCmd));
                    SetRect(_reachSpikePlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PQ: Vendor Mill Ore Intake Saturation Tracker + Space Hull Ordnance & Defensive Screen Readiness Planner
                LatestVendorOreIntake = TacSimEconomyParsers.BuildVendorOreIntakeSaturationAdvisor(tradeForIndustry);
                var voi = LatestVendorOreIntake;
                var voic = CreateCardRow(_industryOrderCardsRoot, "VendorOreIntakeCard", voi.Status == "overflow_blocked" ? new Color(0.36f, 0.14f, 0.14f, 0.96f) : (voi.Status == "intake_tight" ? new Color(0.28f, 0.22f, 0.12f, 0.96f) : new Color(0.08f, 0.26f, 0.24f, 0.96f)), 40f);
                var voil = CreateText(voic.transform, $"[ORE INTAKE: {voi.StatusLabel}] {voi.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(voil.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-304f, -2f));
                string voiVendCmd = voi.CheckVendorsCommand;
                _oreIntakeVendorsBtn = CreateButton(voic.transform, "VENDORS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(voiVendCmd));
                SetRect(_oreIntakeVendorsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-298f, 4f), new Vector2(-214f, -4f));
                if (voi.TopAttentionRow != null)
                {
                    string voiDepCmd = voi.TopAttentionRow.DepthCommand;
                    _oreIntakeDepthBtn = CreateButton(voic.transform, "DEPTH", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(voiDepCmd));
                    SetRect(_oreIntakeDepthBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-120f, -4f));
                    if (!string.IsNullOrEmpty(voi.TopAttentionRow.WorksQuoteCommand))
                    {
                        string voiRefCmd = voi.TopAttentionRow.WorksQuoteCommand;
                        _oreIntakeRefineBtn = CreateButton(voic.transform, "REFINE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(voiRefCmd));
                        SetRect(_oreIntakeRefineBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));
                    }
                }

                LatestSpaceOrdnanceReadiness = TacSimEconomyParsers.BuildSpaceOrdnanceReadinessAdvisor(tradeForIndustry);
                var sor = LatestSpaceOrdnanceReadiness;
                var sorc = CreateCardRow(_industryOrderCardsRoot, "SpaceOrdnanceReadinessCard", sor.Status == "reload_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var sorl = CreateText(sorc.transform, $"[SPACE ORDNANCE: {sor.StatusLabel}] {sor.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(sorl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-304f, -2f));
                string sorBayCmd = sor.InspectBayCommand;
                string sorCraftCmd = sor.TopCraftQuoteCommand;
                _spaceOrdBayBtn = CreateButton(sorc.transform, "BAY SHIP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sorBayCmd));
                SetRect(_spaceOrdBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-298f, 4f), new Vector2(-214f, -4f));
                if (!string.IsNullOrEmpty(sor.TopBuyPreviewCommand))
                {
                    string sorBuyCmd = sor.TopBuyPreviewCommand;
                    _spaceOrdBuyBtn = CreateButton(sorc.transform, "BUY PREV", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sorBuyCmd));
                    SetRect(_spaceOrdBuyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-118f, -4f));
                }
                _spaceOrdCraftBtn = CreateButton(sorc.transform, "WORKS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(sorCraftCmd));
                SetRect(_spaceOrdCraftBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-112f, 4f), new Vector2(-6f, -4f));

                // Wave PR: Orbital Asteroid Cluster Mining & Bloom-Heat Yield Planner + Refit Power-Plant & Mind Core Budget Matrix
                LatestOrbitalClusterMining = TacSimEconomyParsers.BuildOrbitalClusterMiningPlanner(tradeForIndustry);
                var ocm = LatestOrbitalClusterMining;
                var ocmc = CreateCardRow(_industryOrderCardsRoot, "OrbitalClusterMiningCard", ocm.Status == "prospector_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var ocml = CreateText(ocmc.transform, $"[ORBITAL MINE: {ocm.StatusLabel}] {ocm.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(ocml.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-304f, -2f));
                string ocmStatCmd = ocm.MineStatusCommand;
                string ocmPingCmd = ocm.MinePingCommand;
                string ocmAutoCmd = ocm.TopAutopilotCommand;
                _orbitalMineStatusBtn = CreateButton(ocmc.transform, "MINE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ocmStatCmd));
                SetRect(_orbitalMineStatusBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-298f, 4f), new Vector2(-214f, -4f));
                _orbitalMinePingBtn = CreateButton(ocmc.transform, "PING", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ocmPingCmd));
                SetRect(_orbitalMinePingBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-124f, -4f));
                _orbitalMineAutopilotBtn = CreateButton(ocmc.transform, "AUTOPILOT", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(ocmAutoCmd));
                SetRect(_orbitalMineAutopilotBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-118f, 4f), new Vector2(-6f, -4f));

                LatestRefitPlantAndCore = TacSimEconomyParsers.BuildRefitPlantAndCoreBudgetAdvisor(tradeForIndustry);
                var pcr = LatestRefitPlantAndCore;
                var pcrc = CreateCardRow(_industryOrderCardsRoot, "RefitPlantAndCoreCard", pcr.Status == "craft_ready_now" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f), 40f);
                var pcrl = CreateText(pcrc.transform, $"[PLANTS & CORES: {pcr.StatusLabel}] {pcr.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(pcrl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-304f, -2f));
                string pcrCoreCmd = pcr.CoreShopCommand;
                string pcrBayCmd = pcr.InspectBayCommand;
                string pcrQuoteCmd = pcr.TopPlantQuoteCommand;
                _plantCoreShopBtn = CreateButton(pcrc.transform, "CORE SHOP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pcrCoreCmd));
                SetRect(_plantCoreShopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-298f, 4f), new Vector2(-204f, -4f));
                _plantCoreBayBtn = CreateButton(pcrc.transform, "BAY SHIP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pcrBayCmd));
                SetRect(_plantCoreBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-198f, 4f), new Vector2(-112f, -4f));
                _plantCoreQuoteBtn = CreateButton(pcrc.transform, "QUOTE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(pcrQuoteCmd));
                SetRect(_plantCoreQuoteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-106f, 4f), new Vector2(-6f, -4f));

                // Wave PS: NPC Hauler Competition Radar + Facility Ownership Upkeep & Mothball Reserve Calculator
                LatestNpcHaulerCompetition = TacSimEconomyParsers.BuildNpcHaulerCompetitionAdvisor(tradeForIndustry);
                var nhc = LatestNpcHaulerCompetition;
                var nhcc = CreateCardRow(_industryOrderCardsRoot, "NpcHaulerCompetitionCard", nhc.Status == "player_niche_open" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (nhc.Status == "npc_front_run_alert" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f)), 40f);
                var nhcl = CreateText(nhcc.transform, $"[HAULER RADAR: {nhc.StatusLabel}] {nhc.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(nhcl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-304f, -2f));
                string nhcMktCmd = nhc.RefreshMarketCommand;
                string nhcChCmd = nhc.CheckChartCommand;
                _haulerRadarMarketBtn = CreateButton(nhcc.transform, "MARKET", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(nhcMktCmd));
                SetRect(_haulerRadarMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-298f, 4f), new Vector2(-214f, -4f));
                _haulerRadarChartBtn = CreateButton(nhcc.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(nhcChCmd));
                SetRect(_haulerRadarChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-124f, -4f));
                if (!string.IsNullOrEmpty(nhc.TopPlanCommand))
                {
                    string nhcPlanCmd = nhc.TopPlanCommand;
                    _haulerRadarPlanBtn = CreateButton(nhcc.transform, "PLAN", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(nhcPlanCmd));
                    SetRect(_haulerRadarPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-118f, 4f), new Vector2(-6f, -4f));
                }

                LatestFacilityUpkeepOwnership = TacSimEconomyParsers.BuildFacilityUpkeepOwnershipAdvisor(tradeForIndustry);
                var fuo = LatestFacilityUpkeepOwnership;
                var fuoc = CreateCardRow(_industryOrderCardsRoot, "FacilityUpkeepOwnershipCard", fuo.Status == "reserve_funded" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var fuol = CreateText(fuoc.transform, $"[FACILITY BURN: {fuo.StatusLabel}] {fuo.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(fuol.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-304f, -2f));
                string fuoFacCmd = fuo.ListFacilitiesCommand;
                string fuoWoCmd = fuo.ListWorkOrdersCommand;
                string fuoAccCmd = fuo.ListAccountsCommand;
                _facUpkeepListBtn = CreateButton(fuoc.transform, "FACILITY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(fuoFacCmd));
                SetRect(_facUpkeepListBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-298f, 4f), new Vector2(-208f, -4f));
                _facUpkeepOrdersBtn = CreateButton(fuoc.transform, "ORDERS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(fuoWoCmd));
                SetRect(_facUpkeepOrdersBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-202f, 4f), new Vector2(-114f, -4f));
                _facUpkeepAccountsBtn = CreateButton(fuoc.transform, "ACCOUNTS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(fuoAccCmd));
                SetRect(_facUpkeepAccountsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-108f, 4f), new Vector2(-6f, -4f));

                // Wave PT: Surface Mining Site Directory & Bonded Paper Planner + Hull Resale Admission Checklist
                LatestSurfaceMiningSites = TacSimEconomyParsers.BuildSurfaceMiningSiteDirectoryAdvisor(tradeForIndustry, extDesk?.LicenseStatus);
                var sms = LatestSurfaceMiningSites;
                var smsc = CreateCardRow(_industryOrderCardsRoot, "SurfaceMiningSitesCard", sms.Status == "bonded_tier_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (sms.Status == "open_claim_ready" ? new Color(0.26f, 0.22f, 0.12f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f)), 40f);
                var smsl = CreateText(smsc.transform, $"[SURFACE SITES: {sms.StatusLabel}] {sms.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(smsl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-304f, -2f));
                string smsClmCmd = sms.CheckClaimsCommand;
                string smsLicCmd = sms.CheckLicenseCommand;
                _surfSitesClaimsBtn = CreateButton(smsc.transform, "CLAIMS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(smsClmCmd));
                SetRect(_surfSitesClaimsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-298f, 4f), new Vector2(-214f, -4f));
                _surfSitesLicenseBtn = CreateButton(smsc.transform, "LICENSE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(smsLicCmd));
                SetRect(_surfSitesLicenseBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-120f, -4f));
                if (!string.IsNullOrEmpty(sms.RecommendedPlanCommand))
                {
                    string smsPlanCmd = sms.RecommendedPlanCommand;
                    _surfSitesPlanBtn = CreateButton(smsc.transform, "PLAN", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(smsPlanCmd));
                    SetRect(_surfSitesPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));
                }

                LatestHullResaleReadiness = TacSimEconomyParsers.BuildHullResaleReadinessAdvisor(tradeForIndustry, bay.HasReport ? bay : null, parsedCoop);
                var hrr = LatestHullResaleReadiness;
                var hrrc = CreateCardRow(_industryOrderCardsRoot, "HullResaleReadinessCard", hrr.Status == "ready_to_price" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.36f, 0.14f, 0.14f, 0.96f), 40f);
                var hrrl = CreateText(hrrc.transform, $"[HULL RESALE: {hrr.StatusLabel}] {hrr.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(hrrl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-304f, -2f));
                string hrrAstCmd = hrr.ListAssetsCommand;
                string hrrBayCmd = hrr.InspectBayCommand;
                string hrrCorCmd = hrr.CheckCoreCommand;
                _hullResaleAssetsBtn = CreateButton(hrrc.transform, "ASSETS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hrrAstCmd));
                SetRect(_hullResaleAssetsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-298f, 4f), new Vector2(-214f, -4f));
                _hullResaleBayBtn = CreateButton(hrrc.transform, "BAY SHIP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hrrBayCmd));
                SetRect(_hullResaleBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-118f, -4f));
                _hullResaleCoreBtn = CreateButton(hrrc.transform, "CORE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(hrrCorCmd));
                SetRect(_hullResaleCoreBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-112f, 4f), new Vector2(-6f, -4f));

                // Wave PU: System Export Faucet Demand Sinks + Surface Landing TWR & Brachistochrone Throttle Optimizer
                LatestExportFaucetSinks = TacSimEconomyParsers.BuildExportFaucetDemandSinkAdvisor(tradeForIndustry);
                var efs = LatestExportFaucetSinks;
                var efsc = CreateCardRow(_industryOrderCardsRoot, "ExportFaucetSinksCard", efs.Status == "stowed_sink_match" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f), 40f);
                var efsl = CreateText(efsc.transform, $"[FAUCET SINKS: {efs.StatusLabel}] {efs.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(efsl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-304f, -2f));
                string efsMktCmd = efs.RefreshMarketCommand;
                string efsChCmd = efs.CheckChartCommand;
                _faucetSinkMarketBtn = CreateButton(efsc.transform, "MARKET", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(efsMktCmd));
                SetRect(_faucetSinkMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-298f, 4f), new Vector2(-214f, -4f));
                _faucetSinkChartBtn = CreateButton(efsc.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(efsChCmd));
                SetRect(_faucetSinkChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-208f, 4f), new Vector2(-124f, -4f));
                if (!string.IsNullOrEmpty(efs.TopPlanCommand))
                {
                    string efsPlanCmd = efs.TopPlanCommand;
                    _faucetSinkPlanBtn = CreateButton(efsc.transform, "PLAN SINK", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(efsPlanCmd));
                    SetRect(_faucetSinkPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-118f, 4f), new Vector2(-6f, -4f));
                }

                LatestLandingTwrThrottle = TacSimEconomyParsers.BuildLandingTwrAndThrottleOptimizer(tradeForIndustry);
                var ltt = LatestLandingTwrThrottle;
                var lttc = CreateCardRow(_industryOrderCardsRoot, "LandingTwrThrottleCard", ltt.Status == "heavy_throttle_floor" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var lttl = CreateText(lttc.transform, $"[LANDING TWR: {ltt.StatusLabel}] {ltt.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(lttl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-316f, -2f));
                string lttChCmd = ltt.CheckChartCommand;
                string lttCerCmd = ltt.PlanCeresSafeCommand;
                string lttEcoCmd = ltt.PlanEcoOrbitalCommand;
                _landingTwrChartBtn = CreateButton(lttc.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(lttChCmd));
                SetRect(_landingTwrChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-310f, 4f), new Vector2(-232f, -4f));
                _landingTwrCeresBtn = CreateButton(lttc.transform, "CERES SAFE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(lttCerCmd));
                SetRect(_landingTwrCeresBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-226f, 4f), new Vector2(-120f, -4f));
                _landingTwrEcoBtn = CreateButton(lttc.transform, "ECO 250‰", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(lttEcoCmd));
                SetRect(_landingTwrEcoBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave PV: Entanglement Relay Service Tariff Economics + Passenger Cabin Berth & Provisions Margin Advisor
                LatestRelayServiceTariff = TacSimEconomyParsers.BuildRelayServiceTariffAdvisor(tradeForIndustry);
                var rst = LatestRelayServiceTariff;
                var rstc = CreateCardRow(_industryOrderCardsRoot, "RelayServiceTariffCard", rst.Status == "pair_bom_funded" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f), 40f);
                var rstl = CreateText(rstc.transform, $"[RELAY TARIFF: {rst.StatusLabel}] {rst.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(rstl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string rstPairCmd = rst.RelayPairCommand;
                string rstStockCmd = rst.RelayStockCommand;
                string rstFleetCmd = rst.RelayFleetCommand;
                _relayTariffPairBtn = CreateButton(rstc.transform, "PAIRS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rstPairCmd));
                SetRect(_relayTariffPairBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-218f, -4f));
                _relayTariffStockBtn = CreateButton(rstc.transform, "STOCK", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rstStockCmd));
                SetRect(_relayTariffStockBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-212f, 4f), new Vector2(-124f, -4f));
                _relayTariffFleetBtn = CreateButton(rstc.transform, "FLEET", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(rstFleetCmd));
                SetRect(_relayTariffFleetBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-118f, 4f), new Vector2(-6f, -4f));

                LatestPassengerBerthEconomics = TacSimEconomyParsers.BuildPassengerBerthEconomicsAdvisor(tradeForIndustry);
                var pbe = LatestPassengerBerthEconomics;
                var pbec = CreateCardRow(_industryOrderCardsRoot, "PassengerBerthEconomicsCard", pbe.Status == "local_traveler_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (pbe.Status == "top_up_provisions" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f)), 40f);
                var pbel = CreateText(pbec.transform, $"[PASSENGERS: {pbe.StatusLabel}] {pbe.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(pbel.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string pbePassCmd = pbe.CheckPassageCommand;
                string pbeShipCmd = pbe.CheckShipCommand;
                _paxBerthPassageBtn = CreateButton(pbec.transform, "PASSAGE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pbePassCmd));
                SetRect(_paxBerthPassageBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-212f, -4f));
                _paxBerthShipBtn = CreateButton(pbec.transform, "BERTHS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pbeShipCmd));
                SetRect(_paxBerthShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-206f, 4f), new Vector2(-120f, -4f));
                if (!string.IsNullOrEmpty(pbe.BuyProvisionsPreviewCommand))
                {
                    string pbeBuyCmd = pbe.BuyProvisionsPreviewCommand;
                    _paxBerthStoresBtn = CreateButton(pbec.transform, "STORES", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(pbeBuyCmd));
                    SetRect(_paxBerthStoresBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PW: Surface Sortie Crew & Tender Support Roster + Port Release Fee, Locker Arrears & Workshop Tariff Advisor
                LatestSortieCrewSupport = TacSimEconomyParsers.BuildSortieCrewAndSupportAdvisor(tradeForIndustry);
                var scs = LatestSortieCrewSupport;
                var scsc = CreateCardRow(_industryOrderCardsRoot, "SortieCrewSupportCard", scs.Status == "ceres_full_support_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (scs.Status == "ceres_crew_ready" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f)), 40f);
                var scsl = CreateText(scsc.transform, $"[SORTIE CREW: {scs.StatusLabel}] {scs.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(scsl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string scsCrewCmd = scs.CheckCrewCommand;
                string scsPlansCmd = scs.CheckPlansCommand;
                string scsTvCmd = scs.CheckTvCommand;
                _sortieCrewTermsBtn = CreateButton(scsc.transform, "CREW", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(scsCrewCmd));
                SetRect(_sortieCrewTermsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _sortieCrewPlansBtn = CreateButton(scsc.transform, "PLANS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(scsPlansCmd));
                SetRect(_sortieCrewPlansBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _sortieCrewTvBtn = CreateButton(scsc.transform, "RIGS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(scsTvCmd));
                SetRect(_sortieCrewTvBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestPortServicesRelease = TacSimEconomyParsers.BuildPortServicesAndReleaseFeeAdvisor(tradeForIndustry, bay.HasReport ? bay : null);
                var psr = LatestPortServicesRelease;
                var psrc = CreateCardRow(_industryOrderCardsRoot, "PortServicesReleaseCard", psr.Status == "services_covered" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (psr.Status == "arrears_or_reserve_short" ? new Color(0.36f, 0.14f, 0.14f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f)), 40f);
                var psrl = CreateText(psrc.transform, $"[PORT SERVICES: {psr.StatusLabel}] {psr.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(psrl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string psrBayCmd = psr.CheckBayCommand;
                string psrLockerCmd = psr.CheckLockerCommand;
                string psrPlanCmd = psr.PlanWorkshopPortCommand;
                _portSvcBayBtn = CreateButton(psrc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(psrBayCmd));
                SetRect(_portSvcBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-218f, -4f));
                _portSvcLockerBtn = CreateButton(psrc.transform, "LOCKER", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(psrLockerCmd));
                SetRect(_portSvcLockerBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-212f, 4f), new Vector2(-120f, -4f));
                _portSvcPlanBtn = CreateButton(psrc.transform, psr.LocalPortId == "stickney" ? "CERES" : "STICKNEY", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(psrPlanCmd));
                SetRect(_portSvcPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave PX: Ground Combat Munitions Refit Cost Estimator + Co-op Charter Dormancy & Release Forfeit Guard
                LatestGroundMunitionsRefit = TacSimEconomyParsers.BuildGroundMunitionsRefitAdvisor(tradeForIndustry);
                var gmr = LatestGroundMunitionsRefit;
                var gmrc = CreateCardRow(_industryOrderCardsRoot, "GroundMunitionsRefitCard", gmr.Status == "stowed_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var gmrl = CreateText(gmrc.transform, $"[GROUND AMMO: {gmr.StatusLabel}] {gmr.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(gmrl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string gmrQuoteCmd = gmr.QuoteWorksCommand;
                string gmrMktCmd = gmr.CheckMarketCommand;
                string gmrBayCmd = gmr.CheckBayCommand;
                _groundMunitionsQuoteBtn = CreateButton(gmrc.transform, "WORKS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(gmrQuoteCmd));
                SetRect(_groundMunitionsQuoteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _groundMunitionsMarketBtn = CreateButton(gmrc.transform, "MARKET", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gmrMktCmd));
                SetRect(_groundMunitionsMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _groundMunitionsBayBtn = CreateButton(gmrc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gmrBayCmd));
                SetRect(_groundMunitionsBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestCoopDormancyGuard = TacSimEconomyParsers.BuildCoopDormancyAndReleaseGuard(tradeForIndustry, parsedCoop, bay.HasReport ? bay : null);
                var cdg = LatestCoopDormancyGuard;
                var cdgc = CreateCardRow(_industryOrderCardsRoot, "CoopDormancyGuardCard", (cdg.Status == "graduated_or_owned" || cdg.Status == "release_ready_low_forfeit") ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (cdg.Status == "no_active_charter" ? new Color(0.16f, 0.22f, 0.28f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f)), 40f);
                var cdgl = CreateText(cdgc.transform, $"[RECALL GUARD: {cdg.StatusLabel}] {cdg.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cdgl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string cdgCoopCmd = cdg.CheckCoopCommand;
                string cdgOrdersCmd = cdg.CheckOrdersCommand;
                _coopDormancyDeskBtn = CreateButton(cdgc.transform, "CO-OP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cdgCoopCmd));
                SetRect(_coopDormancyDeskBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _coopDormancyOrdersBtn = CreateButton(cdgc.transform, "ORDERS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cdgOrdersCmd));
                SetRect(_coopDormancyOrdersBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                if (!string.IsNullOrEmpty(cdg.PlanCeresCommand))
                {
                    string cdgPlanCmd = cdg.PlanCeresCommand;
                    _coopDormancyPlanCeresBtn = CreateButton(cdgc.transform, "CERES", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(cdgPlanCmd));
                    SetRect(_coopDormancyPlanCeresBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));
                }

                // Wave PY: Multi-Port Process Mill Feedstock Arbitrage + Sensor & EW Refit Pod Comparison Advisor
                LatestProcessMillFeedstock = TacSimEconomyParsers.BuildProcessMillFeedstockAdvisor(tradeForIndustry);
                var pmf = LatestProcessMillFeedstock;
                var pmfc = CreateCardRow(_industryOrderCardsRoot, "ProcessMillFeedstockCard", pmf.Status == "stowed_mill_match" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f), 40f);
                var pmfl = CreateText(pmfc.transform, $"[MILL ARBITRAGE: {pmf.StatusLabel}] {pmf.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(pmfl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                if (!string.IsNullOrEmpty(pmf.PlanBestMillCommand))
                {
                    string pmfPlanCmd = pmf.PlanBestMillCommand;
                    _millFeedPlanBtn = CreateButton(pmfc.transform, "PLAN", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(pmfPlanCmd));
                    SetRect(_millFeedPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                }
                string pmfDepthCmd = pmf.CheckDepthCommand;
                string pmfMktCmd = pmf.CheckMarketCommand;
                _millFeedDepthBtn = CreateButton(pmfc.transform, "DEPTH", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pmfDepthCmd));
                SetRect(_millFeedDepthBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _millFeedMarketBtn = CreateButton(pmfc.transform, "MARKET", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pmfMktCmd));
                SetRect(_millFeedMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestSensorEwRefit = TacSimEconomyParsers.BuildSensorEwRefitAdvisor(tradeForIndustry);
                var sew = LatestSensorEwRefit;
                var sewc = CreateCardRow(_industryOrderCardsRoot, "SensorEwRefitCard", sew.Status == "stowed_pods_liquidate" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var sewl = CreateText(sewc.transform, $"[SENSORS/EW: {sew.StatusLabel}] {sew.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(sewl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string sewQuoteCmd = sew.QuoteTopPodCommand;
                string sewBayCmd = sew.CheckBayCommand;
                string sewVendorsCmd = sew.CheckVendorsCommand;
                _sensorEwQuoteBtn = CreateButton(sewc.transform, "POD BOM", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(sewQuoteCmd));
                SetRect(_sensorEwQuoteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _sensorEwBayBtn = CreateButton(sewc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sewBayCmd));
                SetRect(_sensorEwBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _sensorEwVendorsBtn = CreateButton(sewc.transform, "BUYBACK", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sewVendorsCmd));
                SetRect(_sensorEwVendorsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave PZ: Bulk Cargo Density Cube-Out vs Weigh-Out Optimizer + Heavy Recovery & Salvage Fleet Comparison Advisor
                LatestCargoDensityCubeOut = TacSimEconomyParsers.BuildCargoDensityCubeOutOptimizer(tradeForIndustry);
                var cdc = LatestCargoDensityCubeOut;
                var cdcc = CreateCardRow(_industryOrderCardsRoot, "CargoDensityCubeOutCard", (cdc.Status == "hold_balanced" || cdc.Status == "empty_pairing_ready") ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var cdcl = CreateText(cdcc.transform, $"[HOLD DENSITY: {cdc.StatusLabel}] {cdc.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cdcl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string cdcShipCmd = cdc.CheckShipCommand;
                string cdcMktCmd = cdc.CheckMarketCommand;
                string cdcChartCmd = cdc.CheckChartCommand;
                _cargoDensShipBtn = CreateButton(cdcc.transform, "HOLD", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cdcShipCmd));
                SetRect(_cargoDensShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _cargoDensMarketBtn = CreateButton(cdcc.transform, "MARKET", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(cdcMktCmd));
                SetRect(_cargoDensMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _cargoDensChartBtn = CreateButton(cdcc.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cdcChartCmd));
                SetRect(_cargoDensChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestHeavyRecoveryFleet = TacSimEconomyParsers.BuildHeavyRecoveryFleetAdvisor(tradeForIndustry);
                var hrf = LatestHeavyRecoveryFleet;
                var hrfc = CreateCardRow(_industryOrderCardsRoot, "HeavyRecoveryFleetCard", (hrf.Status == "tycho_pair_funded" || hrf.Status == "crawler_funded") ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (hrf.Status == "wrecker_lease_funded" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f)), 40f);
                var hrfl = CreateText(hrfc.transform, $"[RECOVERY FLEET: {hrf.StatusLabel}] {hrf.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(hrfl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string hrfSalvCmd = hrf.CheckSalvageCommand;
                string hrfCrawlCmd = hrf.QuoteCrawlerCommand;
                string hrfTvCmd = hrf.CheckTvCommand;
                _heavyRecSalvageBtn = CreateButton(hrfc.transform, "SALVAGE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hrfSalvCmd));
                SetRect(_heavyRecSalvageBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _heavyRecCrawlerBtn = CreateButton(hrfc.transform, "CRAWLER", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(hrfCrawlCmd));
                SetRect(_heavyRecCrawlerBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _heavyRecTvBtn = CreateButton(hrfc.transform, "RIGS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hrfTvCmd));
                SetRect(_heavyRecTvBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QA: Workshop Labor Tariff Schedule Estimator + Governed Hardware Core Integration & Monthly Die Quota Advisor
                LatestWorkshopLaborSchedule = TacSimEconomyParsers.BuildWorkshopLaborScheduleAdvisor(tradeForIndustry, bay.HasReport ? bay : null);
                var wls = LatestWorkshopLaborSchedule;
                var wlsc = CreateCardRow(_industryOrderCardsRoot, "WorkshopLaborScheduleCard", wls.Status == "active_damage_billed" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var wlsl = CreateText(wlsc.transform, $"[LABOR SCHEDULE: {wls.StatusLabel}] {wls.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(wlsl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string wlsBayCmd = wls.InspectBayCommand;
                string wlsQuoteCmd = wls.QuoteBayCommand;
                string wlsPlanCmd = wls.PlanWorkshopCommand;
                _laborSchedBayBtn = CreateButton(wlsc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wlsBayCmd));
                SetRect(_laborSchedBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _laborSchedQuoteBtn = CreateButton(wlsc.transform, "QUOTE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(wlsQuoteCmd));
                SetRect(_laborSchedQuoteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _laborSchedPlanBtn = CreateButton(wlsc.transform, wls.LocalPortId == "stickney" ? "CERES" : "STICKNEY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wlsPlanCmd));
                SetRect(_laborSchedPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestGovernedCoreDieChain = TacSimEconomyParsers.BuildGovernedCoreDieChainAdvisor(tradeForIndustry);
                var gcd = LatestGovernedCoreDieChain;
                var gcdc = CreateCardRow(_industryOrderCardsRoot, "GovernedCoreDieChainCard", (gcd.Status == "class_iii_funded" || gcd.Status == "class_ii_funded") ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (gcd.Status == "class_i_funded" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.16f, 0.22f, 0.28f, 0.96f)), 40f);
                var gcdl = CreateText(gcdc.transform, $"[CORE QUOTAS: {gcd.StatusLabel}] {gcd.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(gcdl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string gcdCoreCmd = gcd.CheckCoreCommand;
                string gcdModCmd = gcd.QuoteModuleCommand;
                string gcdMindsCmd = gcd.CheckMindsCommand;
                _govCoreShopBtn = CreateButton(gcdc.transform, "CORES", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gcdCoreCmd));
                SetRect(_govCoreShopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _govCoreModuleBtn = CreateButton(gcdc.transform, "MODULE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(gcdModCmd));
                SetRect(_govCoreModuleBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _govCoreMindsBtn = CreateButton(gcdc.transform, "MINDS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gcdMindsCmd));
                SetRect(_govCoreMindsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QB: Surface Raider Threat & Raid Director Advisor + Core Drill Richness & Survey Mast Energy Planner
                LatestSurfaceRaiderThreat = TacSimEconomyParsers.BuildSurfaceRaiderThreatAdvisor(tradeForIndustry);
                var srt = LatestSurfaceRaiderThreat;
                var srtc = CreateCardRow(_industryOrderCardsRoot, "SurfaceRaiderThreatCard", srt.Status == "at_raided_site" ? new Color(0.36f, 0.14f, 0.14f, 0.96f) : (srt.Status == "safe_mining_site" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f)), 40f);
                var srtl = CreateText(srtc.transform, $"[RAIDER INTEL: {srt.StatusLabel}] {srt.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(srtl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string srtChartCmd = srt.CheckGroundChartCommand;
                string srtTvCmd = srt.CheckTvCommand;
                string srtSafeCmd = srt.PlanSafeSiteCommand;
                _raiderThreatChartBtn = CreateButton(srtc.transform, "GROUND", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(srtChartCmd));
                SetRect(_raiderThreatChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _raiderThreatTvBtn = CreateButton(srtc.transform, "RIGS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(srtTvCmd));
                SetRect(_raiderThreatTvBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _raiderThreatSafeBtn = CreateButton(srtc.transform, "SAFE SITE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(srtSafeCmd));
                SetRect(_raiderThreatSafeBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestCoreDrillMastEnergy = TacSimEconomyParsers.BuildCoreDrillAndMastEnergyPlanner(tradeForIndustry);
                var cdm = LatestCoreDrillMastEnergy;
                var cdmc = CreateCardRow(_industryOrderCardsRoot, "CoreDrillMastEnergyCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var cdml = CreateText(cdmc.transform, $"[DRILL ENERGY: {cdm.StatusLabel}] {cdm.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cdml.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string cdmTvCmd = cdm.CheckTvCommand;
                string cdmSurvCmd = cdm.CheckSurveyCommand;
                string cdmChartCmd = cdm.CheckGroundChartCommand;
                _drillEnergyTvBtn = CreateButton(cdmc.transform, "RIGS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cdmTvCmd));
                SetRect(_drillEnergyTvBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _drillEnergySurveyBtn = CreateButton(cdmc.transform, "SURVEYS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(cdmSurvCmd));
                SetRect(_drillEnergySurveyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _drillEnergyChartBtn = CreateButton(cdmc.transform, "GROUND", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cdmChartCmd));
                SetRect(_drillEnergyChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QC: Space Interdiction Threat & Kirkwood Route Advisor + Shipyard Light vs Heavy Hull Commission Scheduler
                LatestSpaceInterdictionThreat = TacSimEconomyParsers.BuildSpaceInterdictionThreatAdvisor(tradeForIndustry);
                var sit = LatestSpaceInterdictionThreat;
                var sitc = CreateCardRow(_industryOrderCardsRoot, "SpaceInterdictionThreatCard", sit.Status == "kirkwood_exposure" ? new Color(0.36f, 0.14f, 0.14f, 0.96f) : (sit.Status == "direct_recommended" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f)), 40f);
                var sitl = CreateText(sitc.transform, $"[SPACE THREAT: {sit.StatusLabel}] {sit.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(sitl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string sitChartCmd = sit.CheckChartCommand;
                string sitShipCmd = sit.CheckShipCommand;
                string sitPlanCmd = sit.PlanDirectCommand;
                _spaceThreatChartBtn = CreateButton(sitc.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sitChartCmd));
                SetRect(_spaceThreatChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _spaceThreatShipBtn = CreateButton(sitc.transform, "SHIP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sitShipCmd));
                SetRect(_spaceThreatShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _spaceThreatPlanBtn = CreateButton(sitc.transform, "DIRECT", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(sitPlanCmd));
                SetRect(_spaceThreatPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestShipyardHullCommission = TacSimEconomyParsers.BuildShipyardHullCommissionScheduler(tradeForIndustry);
                var shc = LatestShipyardHullCommission;
                var shcc = CreateCardRow(_industryOrderCardsRoot, "ShipyardHullCommissionCard", shc.Status == "heavy_yard_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (shc.Status == "light_yard_only" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.36f, 0.14f, 0.14f, 0.96f)), 40f);
                var shcl = CreateText(shcc.transform, $"[YARD QUEUE: {shc.StatusLabel}] {shc.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(shcl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string shcQuoteCmd = shc.QuoteBestHullCommand;
                string shcAlloysCmd = shc.CheckAlloysDepthCommand;
                string shcPlanCmd = shc.PlanHeavyYardCommand;
                _yardSchedQuoteBtn = CreateButton(shcc.transform, "QUOTE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(shcQuoteCmd));
                SetRect(_yardSchedQuoteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _yardSchedAlloysBtn = CreateButton(shcc.transform, "ALLOYS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(shcAlloysCmd));
                SetRect(_yardSchedAlloysBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _yardSchedPlanBtn = CreateButton(shcc.transform, "YARD", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(shcPlanCmd));
                SetRect(_yardSchedPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QD: Ground Weapon Mount Craft-vs-Buyback & Beam Refit Advisor + House Mind & Proving Ground Certification Planner
                LatestGroundWeaponMountCraft = TacSimEconomyParsers.BuildGroundWeaponMountCraftAdvisor(tradeForIndustry);
                var gwm = LatestGroundWeaponMountCraft;
                var gwmc = CreateCardRow(_industryOrderCardsRoot, "GroundWeaponMountCraftCard", gwm.Status == "works_profit_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var gwml = CreateText(gwmc.transform, $"[MOUNTS: {gwm.StatusLabel}] {gwm.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(gwml.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string gwmTopCmd = gwm.QuoteTopMarginCommand;
                string gwmLaserCmd = gwm.QuoteLaserMountCommand;
                string gwmBayCmd = gwm.CheckBayCommand;
                _weaponMountTopBtn = CreateButton(gwmc.transform, "TOP MOUNT", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(gwmTopCmd));
                SetRect(_weaponMountTopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _weaponMountLaserBtn = CreateButton(gwmc.transform, "LASER", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gwmLaserCmd));
                SetRect(_weaponMountLaserBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _weaponMountBayBtn = CreateButton(gwmc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gwmBayCmd));
                SetRect(_weaponMountBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestHouseMindProving = TacSimEconomyParsers.BuildHouseMindProvingPlanner(tradeForIndustry);
                var hmp = LatestHouseMindProving;
                var hmpc = CreateCardRow(_industryOrderCardsRoot, "HouseMindProvingCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var hmpl = CreateText(hmpc.transform, $"[PROVING: {hmp.StatusLabel}] {hmp.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(hmpl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string hmpMindsCmd = hmp.CheckMindsCommand;
                string hmpCoreCmd = hmp.CheckCoreCommand;
                string hmpShipCmd = hmp.CheckShipCommand;
                _mindProvingCatalogBtn = CreateButton(hmpc.transform, "MINDS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(hmpMindsCmd));
                SetRect(_mindProvingCatalogBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _mindProvingCoreBtn = CreateButton(hmpc.transform, "CORES", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hmpCoreCmd));
                SetRect(_mindProvingCoreBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _mindProvingShipBtn = CreateButton(hmpc.transform, "SHIP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hmpShipCmd));
                SetRect(_mindProvingShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QE: Interplanetary Corridor Matrix & Provisions Endurance Planner + Two-Stage Entanglement Relay Chain & Coverage Planner
                LatestInterplanetaryCorridors = TacSimEconomyParsers.BuildInterplanetaryCorridorMatrixPlanner(tradeForIndustry);
                var icm = LatestInterplanetaryCorridors;
                var icmc = CreateCardRow(_industryOrderCardsRoot, "InterplanetaryCorridorsCard", icm.Status == "stores_deep_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : (icm.Status == "stores_core_ready" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.36f, 0.14f, 0.14f, 0.96f)), 40f);
                var icml = CreateText(icmc.transform, $"[CORRIDORS: {icm.StatusLabel}] {icm.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(icml.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string icmChartCmd = icm.CheckChartCommand;
                string icmPlanCmd = icm.PlanCoreLegCommand;
                string icmShipCmd = icm.CheckShipCommand;
                _corridorMatrixChartBtn = CreateButton(icmc.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(icmChartCmd));
                SetRect(_corridorMatrixChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _corridorMatrixPlanBtn = CreateButton(icmc.transform, "PLAN", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(icmPlanCmd));
                SetRect(_corridorMatrixPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _corridorMatrixShipBtn = CreateButton(icmc.transform, "STORES", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(icmShipCmd));
                SetRect(_corridorMatrixShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestTwoStageRelayChain = TacSimEconomyParsers.BuildTwoStageRelayChainPlanner(tradeForIndustry);
                var rlc = LatestTwoStageRelayChain;
                var rlcc = CreateCardRow(_industryOrderCardsRoot, "TwoStageRelayChainCard", rlc.AtLunaFoundry ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var rlcl = CreateText(rlcc.transform, $"[RELAY CHAIN: {rlc.StatusLabel}] {rlc.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(rlcl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string rlcPairCmd = rlc.CheckRelayPairCommand;
                string rlcStockCmd = rlc.CheckRelayStockCommand;
                string rlcFleetCmd = rlc.CheckRelayFleetCommand;
                _relayChainPairBtn = CreateButton(rlcc.transform, "PAIRS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(rlcPairCmd));
                SetRect(_relayChainPairBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _relayChainStockBtn = CreateButton(rlcc.transform, "STOCK", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rlcStockCmd));
                SetRect(_relayChainStockBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _relayChainFleetBtn = CreateButton(rlcc.transform, "FLEET", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rlcFleetCmd));
                SetRect(_relayChainFleetBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QF: Power Plant Works Production & Refit Economics Advisor + Armor/Walker Cab Endurance & Compute Core Spec Matrix
                LatestPowerPlantWorks = TacSimEconomyParsers.BuildPowerPlantWorksAdvisor(tradeForIndustry);
                var ppw = LatestPowerPlantWorks;
                var ppwc = CreateCardRow(_industryOrderCardsRoot, "PowerPlantWorksCard", ppw.Status == "works_plant_ready" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var ppwl = CreateText(ppwc.transform, $"[PLANTS: {ppw.StatusLabel}] {ppw.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(ppwl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string ppwTopCmd = ppw.QuoteTopPlantCommand;
                string ppwVehCmd = ppw.QuoteVehiclePlantCommand;
                string ppwBayCmd = ppw.CheckBayCommand;
                _powerPlantTopBtn = CreateButton(ppwc.transform, "TOP PLANT", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(ppwTopCmd));
                SetRect(_powerPlantTopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _powerPlantVehicleBtn = CreateButton(ppwc.transform, "VEHICLE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ppwVehCmd));
                SetRect(_powerPlantVehicleBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _powerPlantBayBtn = CreateButton(ppwc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ppwBayCmd));
                SetRect(_powerPlantBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestCabAndCoreMatrix = TacSimEconomyParsers.BuildCabAndCoreSpecMatrixAdvisor(tradeForIndustry);
                var ccm = LatestCabAndCoreMatrix;
                var ccmc = CreateCardRow(_industryOrderCardsRoot, "CabAndCoreMatrixCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var ccml = CreateText(ccmc.transform, $"[CAB/CORE: {ccm.StatusLabel}] {ccm.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(ccml.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string ccmCoreCmd = ccm.CheckCoreCommand;
                string ccmMindsCmd = ccm.CheckMindsCommand;
                string ccmBayCmd = ccm.CheckBayCommand;
                _cabCoreShopBtn = CreateButton(ccmc.transform, "CORES", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(ccmCoreCmd));
                SetRect(_cabCoreShopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _cabCoreMindsBtn = CreateButton(ccmc.transform, "MINDS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ccmMindsCmd));
                SetRect(_cabCoreMindsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _cabCoreBayBtn = CreateButton(ccmc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ccmBayCmd));
                SetRect(_cabCoreBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QG: Space Ordnance Works Production & Reload Estimator + Corridor Passenger Fare Negotiation & Follow-Up Directory
                LatestSpaceOrdnanceWorks = TacSimEconomyParsers.BuildSpaceOrdnanceWorksEstimator(tradeForIndustry);
                var sow = LatestSpaceOrdnanceWorks;
                var sowc = CreateCardRow(_industryOrderCardsRoot, "SpaceOrdnanceWorksCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var sowl = CreateText(sowc.transform, $"[SPACE ORD: {sow.StatusLabel}] {sow.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(sowl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string sowPdCmd = sow.QuotePdBoxCommand;
                string sowTorpCmd = sow.QuoteTorpedoCommand;
                string sowBayCmd = sow.CheckBayCommand;
                _spaceOrdWorksPdBtn = CreateButton(sowc.transform, "PD BOX", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(sowPdCmd));
                SetRect(_spaceOrdWorksPdBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _spaceOrdWorksTorpBtn = CreateButton(sowc.transform, "TORP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sowTorpCmd));
                SetRect(_spaceOrdWorksTorpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _spaceOrdWorksBayBtn = CreateButton(sowc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sowBayCmd));
                SetRect(_spaceOrdWorksBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestCorridorPassengers = TacSimEconomyParsers.BuildCorridorPassengerDirectoryAdvisor(tradeForIndustry);
                var cpd = LatestCorridorPassengers;
                var cpdc = CreateCardRow(_industryOrderCardsRoot, "CorridorPassengersCard", cpd.LocalTraveler != null ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var cpdl = CreateText(cpdc.transform, $"[PASSENGERS: {cpd.StatusLabel}] {cpd.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cpdl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string cpdDeskCmd = cpd.CheckPassageCommand;
                string cpdQuestCmd = cpd.CheckQuestCommand;
                string cpdPlanCmd = cpd.PlanPassageLegCommand;
                _passengerDirDeskBtn = CreateButton(cpdc.transform, "PASSAGE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(cpdDeskCmd));
                SetRect(_passengerDirDeskBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _passengerDirQuestBtn = CreateButton(cpdc.transform, "QUESTS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cpdQuestCmd));
                SetRect(_passengerDirQuestBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _passengerDirPlanBtn = CreateButton(cpdc.transform, "PLAN", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cpdPlanCmd));
                SetRect(_passengerDirPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QH: Dray-P Vehicle Bay Fit & Surface Sortie Pairing Planner + Combat Hull Armor & Section Consequence Triage
                LatestDrayPBayPairings = TacSimEconomyParsers.BuildDrayPBayPairingPlanner(tradeForIndustry);
                var dbp = LatestDrayPBayPairings;
                var dbpc = CreateCardRow(_industryOrderCardsRoot, "DrayPBayPairingsCard", dbp.IsDrayP ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var dbpl = CreateText(dbpc.transform, $"[BAY FIT: {dbp.StatusLabel}] {dbp.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(dbpl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string dbpTvCmd = dbp.CheckTvCommand;
                string dbpShipCmd = dbp.CheckShipCommand;
                string dbpCoopCmd = dbp.CheckCoopCommand;
                _bayPairTvBtn = CreateButton(dbpc.transform, "RIGS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(dbpTvCmd));
                SetRect(_bayPairTvBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _bayPairShipBtn = CreateButton(dbpc.transform, "SHIP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(dbpShipCmd));
                SetRect(_bayPairShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _bayPairCoopBtn = CreateButton(dbpc.transform, "CO-OP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(dbpCoopCmd));
                SetRect(_bayPairCoopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestHullArmorConsequence = TacSimEconomyParsers.BuildHullArmorConsequenceMatrix(tradeForIndustry);
                var hac = LatestHullArmorConsequence;
                var hacc = CreateCardRow(_industryOrderCardsRoot, "HullArmorConsequenceCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var hacl = CreateText(hacc.transform, $"[ARMOR TRIAGE: {hac.StatusLabel}] {hac.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(hacl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string hacBayCmd = hac.CheckBayCommand;
                string hacQuoteCmd = hac.QuoteBayCommand;
                string hacCoreCmd = hac.CheckCoreCommand;
                _armorMatrixBayBtn = CreateButton(hacc.transform, "BAY", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(hacBayCmd));
                SetRect(_armorMatrixBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _armorMatrixQuoteBtn = CreateButton(hacc.transform, "QUOTE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hacQuoteCmd));
                SetRect(_armorMatrixQuoteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _armorMatrixCoreBtn = CreateButton(hacc.transform, "CORES", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hacCoreCmd));
                SetRect(_armorMatrixCoreBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QI: Sensor Concealment & ECM/ECCM Detection Range Calculator + Direct-Fire Ballistics Hit-Probability Calculator
                LatestSensorEcmConcealment = TacSimEconomyParsers.BuildSensorEcmConcealmentCalculator(tradeForIndustry);
                var sec = LatestSensorEcmConcealment;
                var secc = CreateCardRow(_industryOrderCardsRoot, "SensorEcmConcealmentCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var secl = CreateText(secc.transform, $"[SENSORS/EW: {sec.StatusLabel}] {sec.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(secl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string secThmCmd = sec.QuoteThermalSightCommand;
                string secEccmCmd = sec.QuoteEccmPodCommand;
                string secBayCmd = sec.CheckBayCommand;
                _sensorEcmThermalBtn = CreateButton(secc.transform, "THERMAL", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(secThmCmd));
                SetRect(_sensorEcmThermalBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _sensorEcmFilterBtn = CreateButton(secc.transform, "ECCM", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(secEccmCmd));
                SetRect(_sensorEcmFilterBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _sensorEcmBayBtn = CreateButton(secc.transform, "BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(secBayCmd));
                SetRect(_sensorEcmBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestDirectFireBallistics = TacSimEconomyParsers.BuildDirectFireBallisticsCalculator(tradeForIndustry);
                var dfb = LatestDirectFireBallistics;
                var dfbc = CreateCardRow(_industryOrderCardsRoot, "DirectFireBallisticsCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var dfbl = CreateText(dfbc.transform, $"[BALLISTICS: {dfb.StatusLabel}] {dfb.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(dfbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string dfbBayCmd = dfb.CheckBayCommand;
                string dfbCannonCmd = dfb.QuoteCannonMountCommand;
                string dfbMissileCmd = dfb.QuoteMissileRackCommand;
                _ballisticsBayBtn = CreateButton(dfbc.transform, "BAY", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(dfbBayCmd));
                SetRect(_ballisticsBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _ballisticsCannonBtn = CreateButton(dfbc.transform, "105MM", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(dfbCannonCmd));
                SetRect(_ballisticsCannonBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _ballisticsMissileBtn = CreateButton(dfbc.transform, "LR RACK", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(dfbMissileCmd));
                SetRect(_ballisticsMissileBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QJ: Outer-System Grand Arbitrage & Concord Relief Planner + Five-Port Bunkering, Provisions & Emergency Scarcity Atlas
                LatestOuterSystemArbitrage = TacSimEconomyParsers.BuildOuterSystemArbitragePlanner(tradeForIndustry);
                var osa = LatestOuterSystemArbitrage;
                var osac = CreateCardRow(_industryOrderCardsRoot, "OuterSystemArbitrageCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var osal = CreateText(osac.transform, $"[OUTER ARB: {osa.StatusLabel}] {osa.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(osal.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string osaMarketCmd = osa.CheckMarketCommand;
                string osaPlanCmd = osa.PlanTopRunCommand;
                string osaBoardsCmd = osa.CheckDepthBoardsCommand;
                _outerArbMarketBtn = CreateButton(osac.transform, "MARKET", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(osaMarketCmd));
                SetRect(_outerArbMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _outerArbPlanBtn = CreateButton(osac.transform, "PLAN", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(osaPlanCmd));
                SetRect(_outerArbPlanBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _outerArbBoardsBtn = CreateButton(osac.transform, "BOARDS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(osaBoardsCmd));
                SetRect(_outerArbBoardsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestFivePortPriceAtlas = TacSimEconomyParsers.BuildFivePortPriceAtlas(tradeForIndustry);
                var fpa = LatestFivePortPriceAtlas;
                var fpac = CreateCardRow(_industryOrderCardsRoot, "FivePortPriceAtlasCard", fpa.Status == "titan_provisions_premium" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var fpal = CreateText(fpac.transform, $"[PORT ATLAS: {fpa.StatusLabel}] {fpa.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(fpal.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string fpaVendorsCmd = fpa.CheckMarketVendorsCommand;
                string fpaFuelCmd = fpa.CheckPropellantDepthCommand;
                string fpaStoresCmd = fpa.CheckProvisionsDepthCommand;
                _portAtlasVendorsBtn = CreateButton(fpac.transform, "VENDORS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(fpaVendorsCmd));
                SetRect(_portAtlasVendorsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _portAtlasFuelBtn = CreateButton(fpac.transform, "FUEL", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(fpaFuelCmd));
                SetRect(_portAtlasFuelBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _portAtlasStoresBtn = CreateButton(fpac.transform, "STORES", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(fpaStoresCmd));
                SetRect(_portAtlasStoresBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QK: Works Refining & Ground Munitions Batch Economics + Co-op First Captain Roster & Vesta Carriers Competition Advisor
                LatestWorksRefiningAndAmmo = TacSimEconomyParsers.BuildWorksRefiningAndAmmoMatrix(tradeForIndustry);
                var wra = LatestWorksRefiningAndAmmo;
                var wrac = CreateCardRow(_industryOrderCardsRoot, "WorksRefiningAndAmmoCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var wral = CreateText(wrac.transform, $"[WORKS BATCH: {wra.StatusLabel}] {wra.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(wral.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string wraMetalsCmd = wra.QuoteMetalsCommand;
                string wraAlloysCmd = wra.QuoteAlloysCommand;
                string wraHe105Cmd = wra.QuoteHe105Command;
                _worksRefiningMetalsBtn = CreateButton(wrac.transform, "METALS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(wraMetalsCmd));
                SetRect(_worksRefiningMetalsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _worksRefiningAlloysBtn = CreateButton(wrac.transform, "ALLOYS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wraAlloysCmd));
                SetRect(_worksRefiningAlloysBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _worksRefiningHe105Btn = CreateButton(wrac.transform, "105 HE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wraHe105Cmd));
                SetRect(_worksRefiningHe105Btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestCoopFleetAndVesta = TacSimEconomyParsers.BuildCoopFleetAndVestaCompetitionAdvisor(tradeForIndustry);
                var cfv = LatestCoopFleetAndVesta;
                var cfvc = CreateCardRow(_industryOrderCardsRoot, "CoopFleetAndVestaCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var cfvl = CreateText(cfvc.transform, $"[CO-OP/VESTA: {cfv.StatusLabel}] {cfv.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cfvl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string cfvCoopCmd = cfv.CheckCoopCommand;
                string cfvMarketCmd = cfv.CheckMarketCommand;
                string cfvChartCmd = cfv.CheckChartCommand;
                _vestaCoopDeskBtn = CreateButton(cfvc.transform, "CO-OP", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(cfvCoopCmd));
                SetRect(_vestaCoopDeskBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _vestaCoopMarketBtn = CreateButton(cfvc.transform, "MARKET", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cfvMarketCmd));
                SetRect(_vestaCoopMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _vestaCoopChartBtn = CreateButton(cfvc.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cfvChartCmd));
                SetRect(_vestaCoopChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QL: Surface Mining Site Tenure, Block Prospectivity & Customs Duty Atlas + Slack Line Persistent Crew Directory
                LatestMiningSiteTenure = TacSimEconomyParsers.BuildMiningSiteTenureAtlas(tradeForIndustry);
                var mst = LatestMiningSiteTenure;
                var mstc = CreateCardRow(_industryOrderCardsRoot, "MiningSiteTenureCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var mstl = CreateText(mstc.transform, $"[SITE TENURE: {mst.StatusLabel}] {mst.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(mstl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string mstChartCmd = mst.CheckGroundChartCommand;
                string mstCommonsCmd = mst.PlanCommonsCommand;
                string mstOccatorCmd = mst.PlanOccatorCommand;
                _siteTenureChartBtn = CreateButton(mstc.transform, "GROUND", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(mstChartCmd));
                SetRect(_siteTenureChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _siteTenureCommonsBtn = CreateButton(mstc.transform, "COMMONS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(mstCommonsCmd));
                SetRect(_siteTenureCommonsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _siteTenureOccatorBtn = CreateButton(mstc.transform, "OCCATOR", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(mstOccatorCmd));
                SetRect(_siteTenureOccatorBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestSlackLineCrew = TacSimEconomyParsers.BuildSlackLineCrewDirectory(tradeForIndustry);
                var slc = LatestSlackLineCrew;
                var slcc = CreateCardRow(_industryOrderCardsRoot, "SlackLineCrewCard", slc.AtCeresSlackLinePort ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var slcl = CreateText(slcc.transform, $"[CREW ROSTER: {slc.StatusLabel}] {slc.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(slcl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string slcOffersCmd = slc.CheckSortieCrewCommand;
                string slcPlansCmd = slc.CheckSortiePlansCommand;
                string slcTvCmd = slc.CheckTvCommand;
                _slackCrewOffersBtn = CreateButton(slcc.transform, "CREW", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(slcOffersCmd));
                SetRect(_slackCrewOffersBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _slackCrewPlansBtn = CreateButton(slcc.transform, "PLANS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(slcPlansCmd));
                SetRect(_slackCrewPlansBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _slackCrewTvBtn = CreateButton(slcc.transform, "RIGS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(slcTvCmd));
                SetRect(_slackCrewTvBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QM: Spacecraft Hull & Landing-Gravity Capability Matrix + Ground Ammunition Damage & Shots-to-Kill Matrix
                LatestSpacecraftHullComparison = TacSimEconomyParsers.BuildSpacecraftHullComparisonMatrix(tradeForIndustry);
                var shc2 = LatestSpacecraftHullComparison;
                var shc2c = CreateCardRow(_industryOrderCardsRoot, "SpacecraftHullComparisonCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var shc2l = CreateText(shc2c.transform, $"[SPACE HULLS: {shc2.StatusLabel}] {shc2.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(shc2l.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string shc2ShipCmd = shc2.CheckShipCommand;
                string shc2YardCmd = shc2.QuoteCorvetteCommand;
                string shc2ChartCmd = shc2.CheckChartCommand;
                _spaceHullShipBtn = CreateButton(shc2c.transform, "SHIP", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(shc2ShipCmd));
                SetRect(_spaceHullShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _spaceHullYardBtn = CreateButton(shc2c.transform, "CORVETTE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(shc2YardCmd));
                SetRect(_spaceHullYardBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _spaceHullChartBtn = CreateButton(shc2c.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(shc2ChartCmd));
                SetRect(_spaceHullChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestGroundAmmoKill = TacSimEconomyParsers.BuildGroundAmmoKillMatrix(tradeForIndustry);
                var gak = LatestGroundAmmoKill;
                var gakc = CreateCardRow(_industryOrderCardsRoot, "GroundAmmoKillCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var gakl = CreateText(gakc.transform, $"[AMMO STK: {gak.StatusLabel}] {gak.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(gakl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string gakBayCmd = gak.CheckBayCommand;
                string gak105Cmd = gak.QuoteHe105Command;
                string gakMisCmd = gak.QuoteMissileCommand;
                _ammoKillBayBtn = CreateButton(gakc.transform, "BAY", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(gakBayCmd));
                SetRect(_ammoKillBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _ammoKill105Btn = CreateButton(gakc.transform, "105 HE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gak105Cmd));
                SetRect(_ammoKill105Btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _ammoKillMissileBtn = CreateButton(gakc.transform, "MISSILE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gakMisCmd));
                SetRect(_ammoKillMissileBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QN: Line Tank Refit Variant Blueprint Advisor + Corridor Quest & Progression Roadmap Advisor
                LatestLineTankVariantRefit = TacSimEconomyParsers.BuildLineTankVariantRefitAdvisor(tradeForIndustry);
                var ltr = LatestLineTankVariantRefit;
                var ltrc = CreateCardRow(_industryOrderCardsRoot, "LineTankVariantRefitCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var ltrl = CreateText(ltrc.transform, $"[TANK REFITS: {ltr.StatusLabel}] {ltr.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(ltrl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string ltrBayCmd = ltr.CheckBayCommand;
                string ltrEcmCmd = ltr.QuoteEcmPodCommand;
                string ltrLaserCmd = ltr.QuoteLaserMountCommand;
                _tankRefitBayBtn = CreateButton(ltrc.transform, "BAY", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(ltrBayCmd));
                SetRect(_tankRefitBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _tankRefitEcmBtn = CreateButton(ltrc.transform, "ECM POD", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ltrEcmCmd));
                SetRect(_tankRefitEcmBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _tankRefitLaserBtn = CreateButton(ltrc.transform, "LASER", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ltrLaserCmd));
                SetRect(_tankRefitLaserBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestCorridorQuestRoadmap = TacSimEconomyParsers.BuildCorridorQuestRoadmapAdvisor(tradeForIndustry);
                var cqr = LatestCorridorQuestRoadmap;
                var cqrc = CreateCardRow(_industryOrderCardsRoot, "CorridorQuestRoadmapCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var cqrl = CreateText(cqrc.transform, $"[QUESTS: {cqr.StatusLabel}] {cqr.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(cqrl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string cqrQuestCmd = cqr.CheckQuestCommand;
                string cqrCoopCmd = cqr.CheckCoopCommand;
                string cqrPassCmd = cqr.CheckPassageCommand;
                _questRoadListBtn = CreateButton(cqrc.transform, "QUESTS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(cqrQuestCmd));
                SetRect(_questRoadListBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _questRoadCoopBtn = CreateButton(cqrc.transform, "CO-OP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cqrCoopCmd));
                SetRect(_questRoadCoopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _questRoadPassageBtn = CreateButton(cqrc.transform, "PASSAGE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(cqrPassCmd));
                SetRect(_questRoadPassageBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QO: Space Combat Mount & Point-Defense Screen Planner + Rig Battery, Core Drill & Survey Mast Sortie Budget
                LatestSpaceCombatScreen = TacSimEconomyParsers.BuildSpaceCombatMountAndScreenPlanner(tradeForIndustry);
                var scsQo = LatestSpaceCombatScreen;
                var scscQo = CreateCardRow(_industryOrderCardsRoot, "SpaceCombatScreenCard", scsQo.Status == "warship_screen_sealed" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var scslQo = CreateText(scscQo.transform, $"[PD SCREEN: {scsQo.StatusLabel}] {scsQo.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(scslQo.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string scsShipCmd = scsQo.CheckShipCommand;
                string scsPdCmd = scsQo.QuotePdBoxCommand;
                string scsTorpCmd = scsQo.QuoteTorpedoCommand;
                _spaceScreenShipBtn = CreateButton(scscQo.transform, "SHIP", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(scsShipCmd));
                SetRect(_spaceScreenShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _spaceScreenPdBtn = CreateButton(scscQo.transform, "PD BOX", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(scsPdCmd));
                SetRect(_spaceScreenPdBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _spaceScreenTorpBtn = CreateButton(scscQo.transform, "TORP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(scsTorpCmd));
                SetRect(_spaceScreenTorpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestRigBatteryBudget = TacSimEconomyParsers.BuildRigBatteryAndMastBudgetPlanner(tradeForIndustry);
                var rbb = LatestRigBatteryBudget;
                var rbbc = CreateCardRow(_industryOrderCardsRoot, "RigBatteryBudgetCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var rbbl = CreateText(rbbc.transform, $"[RIG ENERGY: {rbb.StatusLabel}] {rbb.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(rbbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string rbbTvCmd = rbb.CheckTvCommand;
                string rbbChartCmd = rbb.CheckGroundChartCommand;
                string rbbSurveyCmd = rbb.CheckSurveyCommand;
                _rigEnergyTvBtn = CreateButton(rbbc.transform, "RIGS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(rbbTvCmd));
                SetRect(_rigEnergyTvBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _rigEnergyChartBtn = CreateButton(rbbc.transform, "GROUND", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rbbChartCmd));
                SetRect(_rigEnergyChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _rigEnergySurveyBtn = CreateButton(rbbc.transform, "SURVEY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rbbSurveyCmd));
                SetRect(_rigEnergySurveyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QP: Tycho Heavy Recovery & Relay Destruction Risk Advisor + Ground Arena Mobility & Objective Tactical Atlas
                LatestTychoRecoveryRisk = TacSimEconomyParsers.BuildTychoRecoveryAndRelayRiskAdvisor(tradeForIndustry);
                var trrQp = LatestTychoRecoveryRisk;
                var trrcQp = CreateCardRow(_industryOrderCardsRoot, "TychoRecoveryRiskCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var trrlQp = CreateText(trrcQp.transform, $"[TYCHO/RELAY: {trrQp.StatusLabel}] {trrQp.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(trrlQp.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string trrSalvageCmd = trrQp.CheckSalvageCommand;
                string trrLifterCmd = trrQp.QuoteLifterCommand;
                string trrCrawlerCmd = trrQp.QuoteCrawlerCommand;
                _tychoSpecSalvageBtn = CreateButton(trrcQp.transform, "SALVAGE", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(trrSalvageCmd));
                SetRect(_tychoSpecSalvageBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _tychoSpecLifterBtn = CreateButton(trrcQp.transform, "LIFTER", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(trrLifterCmd));
                SetRect(_tychoSpecLifterBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _tychoSpecCrawlerBtn = CreateButton(trrcQp.transform, "CRAWLER", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(trrCrawlerCmd));
                SetRect(_tychoSpecCrawlerBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestArenaMobilityAtlas = TacSimEconomyParsers.BuildArenaMobilityAndObjectiveAtlas(tradeForIndustry);
                var amaQp = LatestArenaMobilityAtlas;
                var amacQp = CreateCardRow(_industryOrderCardsRoot, "ArenaMobilityAtlasCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var amalQp = CreateText(amacQp.transform, $"[ARENAS: {amaQp.StatusLabel}] {amaQp.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(amalQp.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string amaBayCmd = amaQp.CheckBayCommand;
                string amaMindsCmd = amaQp.CheckMindsCommand;
                string amaCoreCmd = amaQp.CheckCoreCommand;
                _arenaAtlasBayBtn = CreateButton(amacQp.transform, "BAY", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(amaBayCmd));
                SetRect(_arenaAtlasBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _arenaAtlasMindsBtn = CreateButton(amacQp.transform, "MINDS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(amaMindsCmd));
                SetRect(_arenaAtlasMindsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _arenaAtlasCoreBtn = CreateButton(amacQp.transform, "CORES", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(amaCoreCmd));
                SetRect(_arenaAtlasCoreBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QQ: Malapert Exchange Relay Service Tariff & SLA Analyzer + Occator Rig Lease Pool & Port Facility Capex Atlas
                LatestRelayServiceSla = TacSimEconomyParsers.BuildRelayServiceTariffAndSlaAdvisor(tradeForIndustry);
                var rstQq = LatestRelayServiceSla;
                var rstcQq = CreateCardRow(_industryOrderCardsRoot, "RelayServiceSlaCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var rstlQq = CreateText(rstcQq.transform, $"[RELAY SLA: {rstQq.StatusLabel}] {rstQq.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(rstlQq.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string rstPairCmdQq = rstQq.CheckRelayPairCommand;
                string rstFleetCmdQq = rstQq.CheckRelayFleetCommand;
                string rstChartCmdQq = rstQq.CheckChartCommand;
                _relaySlaPairBtn = CreateButton(rstcQq.transform, "PAIRS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(rstPairCmdQq));
                SetRect(_relaySlaPairBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _relaySlaFleetBtn = CreateButton(rstcQq.transform, "FLEET", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rstFleetCmdQq));
                SetRect(_relaySlaFleetBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _relaySlaChartBtn = CreateButton(rstcQq.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rstChartCmdQq));
                SetRect(_relaySlaChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestRigLeaseCapex = TacSimEconomyParsers.BuildRigLeasePoolAndFacilityCapexAdvisor(tradeForIndustry);
                var rlcQq = LatestRigLeaseCapex;
                var rlccQq = CreateCardRow(_industryOrderCardsRoot, "RigLeaseCapexCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var rlclQq = CreateText(rlccQq.transform, $"[RIG POOL: {rlcQq.StatusLabel}] {rlcQq.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(rlclQq.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string rlcTvCmdQq = rlcQq.CheckTvCommand;
                string rlcBayCmdQq = rlcQq.QuoteBayCommand;
                string rlcCoopCmdQq = rlcQq.CheckCoopCommand;
                _rigLeaseCapexTvBtn = CreateButton(rlccQq.transform, "RIGS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(rlcTvCmdQq));
                SetRect(_rigLeaseCapexTvBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _rigLeaseCapexBayBtn = CreateButton(rlccQq.transform, "BAY QUOTE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rlcBayCmdQq));
                SetRect(_rigLeaseCapexBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _rigLeaseCapexCoopBtn = CreateButton(rlccQq.transform, "CO-OP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rlcCoopCmdQq));
                SetRect(_rigLeaseCapexCoopBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QR: System-Wide Daily Export Demand Sinks Atlas + NPC Port Mill Throughput & Restock Floor Atlas
                LatestSystemExportSinks = TacSimEconomyParsers.BuildSystemExportSinksAtlas(tradeForIndustry);
                var sesQr = LatestSystemExportSinks;
                var sescQr = CreateCardRow(_industryOrderCardsRoot, "SystemExportSinksCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var seslQr = CreateText(sescQr.transform, $"[EXPORT SINKS: {sesQr.StatusLabel}] {sesQr.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(seslQr.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string sesMarketCmdQr = sesQr.CheckMarketCommand;
                string sesBoardsCmdQr = sesQr.CheckBoardsDepthCommand;
                string sesAlloysCmdQr = sesQr.CheckAlloysDepthCommand;
                _exportSinkMarketBtn = CreateButton(sescQr.transform, "MARKET", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(sesMarketCmdQr));
                SetRect(_exportSinkMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _exportSinkBoardsBtn = CreateButton(sescQr.transform, "BOARDS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sesBoardsCmdQr));
                SetRect(_exportSinkBoardsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _exportSinkAlloysBtn = CreateButton(sescQr.transform, "ALLOYS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sesAlloysCmdQr));
                SetRect(_exportSinkAlloysBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestPortMillThroughput = TacSimEconomyParsers.BuildPortMillThroughputAtlas(tradeForIndustry);
                var pmtQr = LatestPortMillThroughput;
                var pmtcQr = CreateCardRow(_industryOrderCardsRoot, "PortMillThroughputCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var pmtlQr = CreateText(pmtcQr.transform, $"[PORT MILLS: {pmtQr.StatusLabel}] {pmtQr.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(pmtlQr.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string pmtVendorsCmdQr = pmtQr.CheckVendorsCommand;
                string pmtMetalsCmdQr = pmtQr.QuoteMetalsCommand;
                string pmtAlloysCmdQr = pmtQr.QuoteAlloysCommand;
                _portMillVendorsBtn = CreateButton(pmtcQr.transform, "VENDORS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(pmtVendorsCmdQr));
                SetRect(_portMillVendorsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _portMillMetalsBtn = CreateButton(pmtcQr.transform, "METALS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pmtMetalsCmdQr));
                SetRect(_portMillMetalsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _portMillAlloysBtn = CreateButton(pmtcQr.transform, "ALLOYS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pmtAlloysCmdQr));
                SetRect(_portMillAlloysBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QS: Six-Port Institutional Liquidity & Buyer Solvency Atlas + Six-Port Signatory & Desk NPC Directory
                LatestPortOrgLiquidity = TacSimEconomyParsers.BuildPortOrgLiquidityAtlas(tradeForIndustry);
                var polQs = LatestPortOrgLiquidity;
                var polcQs = CreateCardRow(_industryOrderCardsRoot, "PortOrgLiquidityCard", polQs.Status == "shallow_buyer_warning" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var pollQs = CreateText(polcQs.transform, $"[LIQUIDITY: {polQs.StatusLabel}] {polQs.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(pollQs.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string polMarketCmdQs = polQs.CheckMarketCommand;
                string polVendorsCmdQs = polQs.CheckVendorsCommand;
                string polChartCmdQs = polQs.CheckChartCommand;
                _orgCapMarketBtn = CreateButton(polcQs.transform, "MARKET", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(polMarketCmdQs));
                SetRect(_orgCapMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _orgCapVendorsBtn = CreateButton(polcQs.transform, "VENDORS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(polVendorsCmdQs));
                SetRect(_orgCapVendorsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _orgCapChartBtn = CreateButton(polcQs.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(polChartCmdQs));
                SetRect(_orgCapChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestSixPortCast = TacSimEconomyParsers.BuildSixPortCastDirectory(tradeForIndustry);
                var spcQs = LatestSixPortCast;
                var spccQs = CreateCardRow(_industryOrderCardsRoot, "SixPortCastCard", new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var spclQs = CreateText(spccQs.transform, $"[PORT STAFF: {spcQs.StatusLabel}] {spcQs.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(spclQs.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string spcVendorsCmdQs = spcQs.CheckVendorsCommand;
                string spcQuestCmdQs = spcQs.CheckQuestCommand;
                string spcPassageCmdQs = spcQs.CheckPassageCommand;
                _portCastVendorsBtn = CreateButton(spccQs.transform, "DESKS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(spcVendorsCmdQs));
                SetRect(_portCastVendorsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _portCastQuestBtn = CreateButton(spccQs.transform, "QUESTS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(spcQuestCmdQs));
                SetRect(_portCastQuestBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _portCastPassageBtn = CreateButton(spccQs.transform, "PASSAGE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(spcPassageCmdQs));
                SetRect(_portCastPassageBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QT: Stock AI Doctrine & Field Pilot Mind Spec Matrix + Space Picket Cast & Proving Safe-Conduct Advisor
                LatestStockAiDoctrines = TacSimEconomyParsers.BuildStockAiDoctrineMatrix(tradeForIndustry);
                var aidQt = LatestStockAiDoctrines;
                var aidcQt = CreateCardRow(_industryOrderCardsRoot, "StockAiDoctrineCard", new Color(0.10f, 0.24f, 0.30f, 0.96f), 40f);
                var aidlQt = CreateText(aidcQt.transform, $"[AI DOCTRINES: {aidQt.StatusLabel}] {aidQt.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(aidlQt.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string aidMindsCmdQt = aidQt.CheckMindsCommand;
                string aidCoreCmdQt = aidQt.CheckCoreCommand;
                string aidBayCmdQt = aidQt.CheckBayCommand;
                _aiDoctrineMindsBtn = CreateButton(aidcQt.transform, "MINDS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(aidMindsCmdQt));
                SetRect(_aiDoctrineMindsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _aiDoctrineCoreBtn = CreateButton(aidcQt.transform, "CORE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(aidCoreCmdQt));
                SetRect(_aiDoctrineCoreBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _aiDoctrineBayBtn = CreateButton(aidcQt.transform, "SHIP BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(aidBayCmdQt));
                SetRect(_aiDoctrineBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestPicketAndProvingScenarios = TacSimEconomyParsers.BuildPicketAndProvingScenariosAdvisor(tradeForIndustry);
                var pckQt = LatestPicketAndProvingScenarios;
                var pckcQt = CreateCardRow(_industryOrderCardsRoot, "PicketProvingCard", new Color(0.24f, 0.16f, 0.28f, 0.96f), 40f);
                var pcklQt = CreateText(pckcQt.transform, $"[PICKETS & PROVING: {pckQt.StatusLabel}] {pckQt.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(pcklQt.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string pckChartCmdQt = pckQt.CheckChartCommand;
                string pckShipCmdQt = pckQt.CheckShipCommand;
                string pckMindsCmdQt = pckQt.CheckMindsCommand;
                _picketCastChartBtn = CreateButton(pckcQt.transform, "CHART", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(pckChartCmdQt));
                SetRect(_picketCastChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _picketCastShipBtn = CreateButton(pckcQt.transform, "SHIP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pckShipCmdQt));
                SetRect(_picketCastShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _picketCastMindsBtn = CreateButton(pckcQt.transform, "MINDS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(pckMindsCmdQt));
                SetRect(_picketCastMindsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QU: Outer Solar System Bodies & Frontier Belt Gravity Atlas + Ground Fleet Mobility & Stowage Matrix
                LatestOuterSystemBodies = TacSimEconomyParsers.BuildOuterSystemBodiesAtlas(tradeForIndustry);
                var osbQu = LatestOuterSystemBodies;
                var osbcQu = CreateCardRow(_industryOrderCardsRoot, "OuterSystemBodiesCard", osbQu.Status == "outer_moons_landable" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var osblQu = CreateText(osbcQu.transform, $"[OUTER SYSTEM: {osbQu.StatusLabel}] {osbQu.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(osblQu.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string osbChartCmdQu = osbQu.CheckChartCommand;
                string osbShipCmdQu = osbQu.CheckShipCommand;
                string osbSurveyCmdQu = osbQu.CheckSurveyCommand;
                _outerBodiesChartBtn = CreateButton(osbcQu.transform, "CHART", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(osbChartCmdQu));
                SetRect(_outerBodiesChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _outerBodiesShipBtn = CreateButton(osbcQu.transform, "SHIP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(osbShipCmdQu));
                SetRect(_outerBodiesShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _outerBodiesSurveyBtn = CreateButton(osbcQu.transform, "SURVEY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(osbSurveyCmdQu));
                SetRect(_outerBodiesSurveyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestGroundFleetMobility = TacSimEconomyParsers.BuildGroundFleetMobilityMatrix(tradeForIndustry);
                var gfmQu = LatestGroundFleetMobility;
                var gfmcQu = CreateCardRow(_industryOrderCardsRoot, "GroundFleetMobilityCard", new Color(0.12f, 0.24f, 0.28f, 0.96f), 40f);
                var gfmlQu = CreateText(gfmcQu.transform, $"[GROUND FLEET: {gfmQu.StatusLabel}] {gfmQu.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(gfmlQu.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string gfmTvCmdQu = gfmQu.CheckTvCommand;
                string gfmChartCmdQu = gfmQu.CheckGroundChartCommand;
                string gfmBayCmdQu = gfmQu.CheckBayCommand;
                _groundMobTvBtn = CreateButton(gfmcQu.transform, "RIGS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(gfmTvCmdQu));
                SetRect(_groundMobTvBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _groundMobChartBtn = CreateButton(gfmcQu.transform, "GROUND", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gfmChartCmdQu));
                SetRect(_groundMobChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _groundMobBayBtn = CreateButton(gfmcQu.transform, "SHIP BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gfmBayCmdQu));
                SetRect(_groundMobBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QV: Ship Interior Compartments & Stowage Layout Atlas + Master Goods Density & Cube-Out Reference Table
                LatestShipInteriorAndStowage = TacSimEconomyParsers.BuildShipInteriorAndStowageAtlas(tradeForIndustry);
                var sisQv = LatestShipInteriorAndStowage;
                var siscQv = CreateCardRow(_industryOrderCardsRoot, "ShipInteriorLayoutCard", new Color(0.10f, 0.24f, 0.30f, 0.96f), 40f);
                var sislQv = CreateText(siscQv.transform, $"[SHIP LAYOUT: {sisQv.StatusLabel}] {sisQv.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(sislQv.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string sisShipCmdQv = sisQv.CheckShipCommand;
                string sisBayCmdQv = sisQv.CheckBayCommand;
                string sisPassageCmdQv = sisQv.CheckPassageCommand;
                _shipInteriorShipBtn = CreateButton(siscQv.transform, "SHIP", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(sisShipCmdQv));
                SetRect(_shipInteriorShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _shipInteriorBayBtn = CreateButton(siscQv.transform, "SHIP BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sisBayCmdQv));
                SetRect(_shipInteriorBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _shipInteriorPassageBtn = CreateButton(siscQv.transform, "PASSAGE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sisPassageCmdQv));
                SetRect(_shipInteriorPassageBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestMasterGoodsDensity = TacSimEconomyParsers.BuildMasterGoodsDensityAndStowageTable(tradeForIndustry);
                var mgdQv = LatestMasterGoodsDensity;
                var mgdcQv = CreateCardRow(_industryOrderCardsRoot, "MasterGoodsDensityCard", new Color(0.14f, 0.24f, 0.22f, 0.96f), 40f);
                var mgdlQv = CreateText(mgdcQv.transform, $"[GOODS DENSITY: {mgdQv.StatusLabel}] {mgdQv.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(mgdlQv.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string mgdMarketCmdQv = mgdQv.CheckMarketCommand;
                string mgdBoardsCmdQv = mgdQv.CheckBoardsDepthCommand;
                string mgdAlloysCmdQv = mgdQv.CheckAlloysDepthCommand;
                _goodsDensityMarketBtn = CreateButton(mgdcQv.transform, "MARKET", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(mgdMarketCmdQv));
                SetRect(_goodsDensityMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _goodsDensityBoardsBtn = CreateButton(mgdcQv.transform, "BOARDS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(mgdBoardsCmdQv));
                SetRect(_goodsDensityBoardsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _goodsDensityAlloysBtn = CreateButton(mgdcQv.transform, "ALLOYS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(mgdAlloysCmdQv));
                SetRect(_goodsDensityAlloysBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QW: Bay Workshop Labor Tariff Schedule + House Mind Envelopes & Commercial Doctrine Profiles Catalog
                LatestWorkshopLaborTariff = TacSimEconomyParsers.BuildWorkshopLaborTariffSchedule(tradeForIndustry);
                var wltQw = LatestWorkshopLaborTariff;
                var wltcQw = CreateCardRow(_industryOrderCardsRoot, "WorkshopLaborTariffCard", wltQw.Status == "base_rate_workshop" ? new Color(0.08f, 0.26f, 0.24f, 0.96f) : new Color(0.28f, 0.20f, 0.12f, 0.96f), 40f);
                var wltlQw = CreateText(wltcQw.transform, $"[WORKSHOP TARIFF: {wltQw.StatusLabel}] {wltQw.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(wltlQw.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string wltBayCmdQw = wltQw.CheckBayCommand;
                string wltQuoteCmdQw = wltQw.QuoteBayCommand;
                string wltMarketCmdQw = wltQw.CheckMarketCommand;
                _laborTariffBayBtn = CreateButton(wltcQw.transform, "SHIP BAY", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(wltBayCmdQw));
                SetRect(_laborTariffBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _laborTariffQuoteBtn = CreateButton(wltcQw.transform, "BAY QUOTE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wltQuoteCmdQw));
                SetRect(_laborTariffQuoteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _laborTariffMarketBtn = CreateButton(wltcQw.transform, "MARKET", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wltMarketCmdQw));
                SetRect(_laborTariffMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestHouseMindEnvelopes = TacSimEconomyParsers.BuildHouseMindEnvelopesCatalog(tradeForIndustry);
                var hmeQw = LatestHouseMindEnvelopes;
                var hmecQw = CreateCardRow(_industryOrderCardsRoot, "HouseMindEnvelopesCard", new Color(0.18f, 0.20f, 0.30f, 0.96f), 40f);
                var hmelQw = CreateText(hmecQw.transform, $"[HOUSE MINDS: {hmeQw.StatusLabel}] {hmeQw.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(hmelQw.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string hmeMindsCmdQw = hmeQw.CheckMindsCommand;
                string hmeCoreCmdQw = hmeQw.CheckCoreCommand;
                string hmeBayCmdQw = hmeQw.CheckBayCommand;
                _houseMindMindsBtn = CreateButton(hmecQw.transform, "MINDS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(hmeMindsCmdQw));
                SetRect(_houseMindMindsBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _houseMindCoreBtn = CreateButton(hmecQw.transform, "CORE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hmeCoreCmdQw));
                SetRect(_houseMindCoreBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _houseMindBayBtn = CreateButton(hmecQw.transform, "SHIP BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hmeBayCmdQw));
                SetRect(_houseMindBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QX: Ground Weapons Cycle-Floor & Heat Lockout Matrix + Malapert Relay Trunk Network Coverage Atlas
                LatestGroundWeaponCycle = TacSimEconomyParsers.BuildGroundWeaponCycleAndHeatMatrix(tradeForIndustry);
                var gwcQx = LatestGroundWeaponCycle;
                var gwccQx = CreateCardRow(_industryOrderCardsRoot, "GroundWeaponCycleCard", new Color(0.24f, 0.16f, 0.22f, 0.96f), 40f);
                var gwclQx = CreateText(gwccQx.transform, $"[GROUND WEAPONS: {gwcQx.StatusLabel}] {gwcQx.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(gwclQx.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string gwcBayCmdQx = gwcQx.CheckBayCommand;
                string gwcMarketCmdQx = gwcQx.CheckMarketCommand;
                string gwcHe105CmdQx = gwcQx.QuoteHe105Command;
                _groundWeaponBayBtn = CreateButton(gwccQx.transform, "SHIP BAY", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(gwcBayCmdQx));
                SetRect(_groundWeaponBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _groundWeaponMarketBtn = CreateButton(gwccQx.transform, "MARKET", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gwcMarketCmdQx));
                SetRect(_groundWeaponMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _groundWeaponHe105Btn = CreateButton(gwccQx.transform, "HE 105", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gwcHe105CmdQx));
                SetRect(_groundWeaponHe105Btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestRelayTrunkCoverage = TacSimEconomyParsers.BuildRelayTrunkCoverageAtlas(tradeForIndustry);
                var rntQx = LatestRelayTrunkCoverage;
                var rntcQx = CreateCardRow(_industryOrderCardsRoot, "RelayTrunkCoverageCard", rntQx.Status == "dark_port_private_relay_needed" ? new Color(0.28f, 0.20f, 0.12f, 0.96f) : new Color(0.08f, 0.26f, 0.24f, 0.96f), 40f);
                var rntlQx = CreateText(rntcQx.transform, $"[RELAY TRUNKS: {rntQx.StatusLabel}] {rntQx.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(rntlQx.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string rntPairCmdQx = rntQx.CheckRelayPairCommand;
                string rntFleetCmdQx = rntQx.CheckRelayFleetCommand;
                string rntChartCmdQx = rntQx.CheckChartCommand;
                _relayTrunkPairBtn = CreateButton(rntcQx.transform, "RELAY PAIR", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(rntPairCmdQx));
                SetRect(_relayTrunkPairBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _relayTrunkFleetBtn = CreateButton(rntcQx.transform, "FLEET", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rntFleetCmdQx));
                SetRect(_relayTrunkFleetBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _relayTrunkChartBtn = CreateButton(rntcQx.transform, "CHART", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rntChartCmdQx));
                SetRect(_relayTrunkChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QY: Surface Extraction Field Terrain & Raid Director Atlas + Governed Core Tiers & Heavy Slipway Gate Atlas
                LatestSurfaceFieldTerrain = TacSimEconomyParsers.BuildSurfaceFieldTerrainAndRaidAtlas(tradeForIndustry);
                var sftQy = LatestSurfaceFieldTerrain;
                var sftcQy = CreateCardRow(_industryOrderCardsRoot, "SurfaceFieldTerrainCard", new Color(0.20f, 0.22f, 0.14f, 0.96f), 40f);
                var sftlQy = CreateText(sftcQy.transform, $"[EXTRACTION FIELDS: {sftQy.StatusLabel}] {sftQy.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(sftlQy.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string sftChartCmdQy = sftQy.CheckGroundChartCommand;
                string sftTvCmdQy = sftQy.CheckTvCommand;
                string sftCrewCmdQy = sftQy.CheckSortieCrewCommand;
                _fieldTerrainChartBtn = CreateButton(sftcQy.transform, "GROUND", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(sftChartCmdQy));
                SetRect(_fieldTerrainChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _fieldTerrainTvBtn = CreateButton(sftcQy.transform, "RIGS", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sftTvCmdQy));
                SetRect(_fieldTerrainTvBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _fieldTerrainCrewBtn = CreateButton(sftcQy.transform, "CREW", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(sftCrewCmdQy));
                SetRect(_fieldTerrainCrewBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestGovernedCoresAndSlipway = TacSimEconomyParsers.BuildGovernedCoresAndHeavySlipwayAtlas(tradeForIndustry);
                var gctQy = LatestGovernedCoresAndSlipway;
                var gctcQy = CreateCardRow(_industryOrderCardsRoot, "GovernedCoresSlipwayCard", new Color(0.14f, 0.22f, 0.30f, 0.96f), 40f);
                var gctlQy = CreateText(gctcQy.transform, $"[CORES & YARDS: {gctQy.StatusLabel}] {gctQy.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(gctlQy.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string gctCoreCmdQy = gctQy.CheckCoreCommand;
                string gctTankCmdQy = gctQy.QuoteLineTankCommand;
                string gctDrayCmdQy = gctQy.QuoteDrayCommand;
                _coreGovCoreBtn = CreateButton(gctcQy.transform, "CORES", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(gctCoreCmdQy));
                SetRect(_coreGovCoreBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _coreGovTankBtn = CreateButton(gctcQy.transform, "TANK", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gctTankCmdQy));
                SetRect(_coreGovTankBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _coreGovDrayBtn = CreateButton(gctcQy.transform, "DRAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(gctDrayCmdQy));
                SetRect(_coreGovDrayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave QZ: 6-DOF Space RCS & Ordnance Magazine Budget Atlas + Works 28-Recipe Complete Manufacturing Catalog
                LatestSpaceRcsAndMagazines = TacSimEconomyParsers.BuildSpaceRcsAndMagazineAtlas(tradeForIndustry);
                var rcsQz = LatestSpaceRcsAndMagazines;
                var rcscQz = CreateCardRow(_industryOrderCardsRoot, "SpaceRcsMagazinesCard", new Color(0.12f, 0.22f, 0.32f, 0.96f), 40f);
                var rcslQz = CreateText(rcscQz.transform, $"[SPACE RCS: {rcsQz.StatusLabel}] {rcsQz.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(rcslQz.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string rcsShipCmdQz = rcsQz.CheckShipCommand;
                string rcsBayCmdQz = rcsQz.CheckBayCommand;
                string rcsMarketCmdQz = rcsQz.CheckMarketCommand;
                _spaceRcsShipBtn = CreateButton(rcscQz.transform, "SHIP", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(rcsShipCmdQz));
                SetRect(_spaceRcsShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _spaceRcsBayBtn = CreateButton(rcscQz.transform, "SHIP BAY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rcsBayCmdQz));
                SetRect(_spaceRcsBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _spaceRcsMarketBtn = CreateButton(rcscQz.transform, "MARKET", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(rcsMarketCmdQz));
                SetRect(_spaceRcsMarketBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestWorks28Recipes = TacSimEconomyParsers.BuildWorks28RecipeCatalog(tradeForIndustry);
                var wctQz = LatestWorks28Recipes;
                var wctcQz = CreateCardRow(_industryOrderCardsRoot, "Works28RecipeCatalogCard", new Color(0.16f, 0.24f, 0.20f, 0.96f), 40f);
                var wctlQz = CreateText(wctcQz.transform, $"[WORKS 28: {wctQz.StatusLabel}] {wctQz.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(wctlQz.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string wctAlloysCmdQz = wctQz.QuoteAlloysCommand;
                string wctTorpCmdQz = wctQz.QuoteTorpedoCommand;
                string wctPlantCmdQz = wctQz.QuoteHaulerPlantCommand;
                _worksCatalogAlloysBtn = CreateButton(wctcQz.transform, "ALLOYS", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(wctAlloysCmdQz));
                SetRect(_worksCatalogAlloysBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _worksCatalogTorpedoBtn = CreateButton(wctcQz.transform, "TORPEDO", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wctTorpCmdQz));
                SetRect(_worksCatalogTorpedoBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _worksCatalogPlantBtn = CreateButton(wctcQz.transform, "PLANT", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(wctPlantCmdQz));
                SetRect(_worksCatalogPlantBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                // Wave RA: Hull Scrap & Part Strip Recovery Calculator + Orbital Cluster Velocity-Match & Claim-Jump Envelope
                LatestHullScrapAndStrip = TacSimEconomyParsers.BuildHullScrapAndStripRecoveryAdvisor(tradeForIndustry);
                var hsrRa = LatestHullScrapAndStrip;
                var hsrcRa = CreateCardRow(_industryOrderCardsRoot, "HullScrapStripCard", new Color(0.24f, 0.20f, 0.14f, 0.96f), 40f);
                var hsrlRa = CreateText(hsrcRa.transform, $"[SCRAP & STRIP: {hsrRa.StatusLabel}] {hsrRa.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(hsrlRa.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string hsrBayCmdRa = hsrRa.CheckBayCommand;
                string hsrQuoteCmdRa = hsrRa.QuoteBayCommand;
                string hsrSalvageCmdRa = hsrRa.CheckSalvageCommand;
                _scrapYieldBayBtn = CreateButton(hsrcRa.transform, "SHIP BAY", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(hsrBayCmdRa));
                SetRect(_scrapYieldBayBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _scrapYieldQuoteBtn = CreateButton(hsrcRa.transform, "BAY QUOTE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hsrQuoteCmdRa));
                SetRect(_scrapYieldQuoteBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _scrapYieldSalvageBtn = CreateButton(hsrcRa.transform, "SALVAGE", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(hsrSalvageCmdRa));
                SetRect(_scrapYieldSalvageBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));

                LatestOrbitalClusterMatch = TacSimEconomyParsers.BuildOrbitalClusterMatchAndClaimAdvisor(tradeForIndustry);
                var ocmRa = LatestOrbitalClusterMatch;
                var ocmcRa = CreateCardRow(_industryOrderCardsRoot, "OrbitalClusterMatchCard", new Color(0.10f, 0.24f, 0.28f, 0.96f), 40f);
                var ocmlRa = CreateText(ocmcRa.transform, $"[ORBITAL MINING: {ocmRa.StatusLabel}] {ocmRa.AdvisoryNote}", 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                SetRect(ocmlRa.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-310f, -2f));
                string ocmChartCmdRa = ocmRa.CheckChartCommand;
                string ocmShipCmdRa = ocmRa.CheckShipCommand;
                string ocmSurveyCmdRa = ocmRa.CheckSurveyCommand;
                _clusterMatchChartBtn = CreateButton(ocmcRa.transform, "CHART", new Color(0.14f, 0.48f, 0.34f), () => _emitCommand?.Invoke(ocmChartCmdRa));
                SetRect(_clusterMatchChartBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-304f, 4f), new Vector2(-216f, -4f));
                _clusterMatchShipBtn = CreateButton(ocmcRa.transform, "SHIP", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ocmShipCmdRa));
                SetRect(_clusterMatchShipBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-210f, 4f), new Vector2(-120f, -4f));
                _clusterMatchSurveyBtn = CreateButton(ocmcRa.transform, "SURVEY", new Color(0.18f, 0.36f, 0.50f), () => _emitCommand?.Invoke(ocmSurveyCmdRa));
                SetRect(_clusterMatchSurveyBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-114f, 4f), new Vector2(-6f, -4f));
            }

            IndustryOrdersSummarySnapshot = string.Join(" | ", summaryParts);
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
            vp.AddComponent<RectMask2D>();
            var sr = vp.AddComponent<ScrollRect>();

            var txt = CreateText(vp.transform, "Ready.", 13, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 1f));
            txt.supportRichText = true;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
            var csf = txt.gameObject.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            txt.rectTransform.anchorMin = new Vector2(0f, 1f);
            txt.rectTransform.anchorMax = new Vector2(1f, 1f);
            txt.rectTransform.pivot = new Vector2(0.5f, 1f);
            txt.rectTransform.offsetMin = new Vector2(12f, 0f);
            txt.rectTransform.offsetMax = new Vector2(-12f, 0f);

            sr.viewport = vp.GetComponent<RectTransform>();
            sr.content = txt.rectTransform;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
            return txt;
        }

        /// <summary>
        /// Builds `+survey/accept &lt;id&gt;` (the preview) or `+survey/accept &lt;id&gt; go` (the
        /// confirm). Returns null when the id is empty, so the caller sends nothing.
        /// </summary>
        public static string BuildSurveyAcceptCommand(string rawId, bool confirm)
        {
            return BuildJobCommand("+survey/accept", rawId, confirm);
        }

        /// <summary>
        /// Builds `verb &lt;id&gt;` or `verb &lt;id&gt; go` on the typed job id; null when the id is empty,
        /// so a button never sends a placeholder id the server does not know.
        /// </summary>
        public static string BuildJobCommand(string verb, string rawId, bool go)
        {
            if (string.IsNullOrWhiteSpace(rawId)) return null;
            string id = rawId.Trim();
            return go ? $"{verb} {id} go" : $"{verb} {id}";
        }

        private void EmitJobCommand(string verb, bool go)
        {
            string cmd = BuildJobCommand(verb, _jobIdInput != null ? _jobIdInput.text : null, go);
            if (cmd == null)
            {
                DisarmConfirm();
                if (_jobsOutputText != null)
                    _jobsOutputText.text = "Type a job number in the Job # box first (list them with the job filters).";
                return;
            }
            _emitCommand?.Invoke(cmd);
        }

        private void EmitSurveyAccept(bool confirm)
        {
            string cmd = BuildSurveyAcceptCommand(ResolveSurveyId(), confirm);
            if (cmd == null)
            {
                DisarmConfirm();
                if (_jobsOutputText != null)
                    _jobsOutputText.text = "Type a survey ID in the Survey ID box first (list them with the Survey filter).";
                return;
            }
            _emitCommand?.Invoke(cmd);
        }

        private InputField CreateMiniInput(Transform parent, string placeholder, string defaultVal)
        {
            var go = CreatePanel(parent, "Input_" + placeholder, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.08f, 0.13f, 0.20f, 0.95f));
            var le = go.AddComponent<LayoutElement>();
            le.preferredWidth = 76f;
            le.flexibleWidth = 0.35f;

            var input = go.AddComponent<InputField>();
            var ph = CreateText(go.transform, placeholder, 12, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.5f, 0.62f, 0.72f));
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
            var val = CreateText(go.transform, defaultVal, 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(val.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 2f), new Vector2(-4f, -2f));
            input.placeholder = ph;
            input.textComponent = val;
            input.text = defaultVal;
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
