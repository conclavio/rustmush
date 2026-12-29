using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public enum InventoryCategoryFilter
    {
        All = 0,
        Cargo = 1,
        Supplies = 2,
        Ores = 3,
        PartsAmmo = 4
    }

    public enum InventorySortMode
    {
        Default = 0,
        Value = 1,
        Profit = 2,
        Mass = 3,
        Name = 4
    }

    /// <summary>
    /// Dedicated split-pane Visual Cargo Hold &amp; Inventory Inspector (`[I]` hotkey / HUD bag button).
    /// Styled with imported `Space Gui Pack` / `Space Steel GUI` frames and `Kalamona Sci-Fi Icons`.
    /// Left pane: filterable visual list of stowed cargo &amp; ship supplies with live capacity bars.
    /// Right pane: selected item's unit/total weight &amp; volume, weighted-average purchase cost basis
    /// ("what you paid"), and the Daily Published System Port Offers table with P/L comparison and
    /// 1-click Plot Course / Sell Here actions.
    /// </summary>
    public sealed class TacSimInventoryModal : MonoBehaviour
    {
        public event Action OnRefreshRequested;
        public event Action<string> OnPlotCourseRequested;
        public event Action<string> OnSellAtCurrentPortRequested;
        public event Action OnOpenExchangeRequested;
        public event Action<IReadOnlyList<string>> OnTurnaroundCommandsRequested;
        public event Action<string> OnOpenShipSystemRequested;
        public event Action<string> OnTransferCommandRequested;
        /// <summary>A sale from the hold into the best bid of this port: the bid, how many units it takes, and that it is all of them.</summary>
        public event Action<MarketListingRow, int, bool> OnSellRequested;

        private Font _font;
        private GameObject _modalRoot;
        private Text _titleText;
        private Text _creditsText;
        private Text _bulletinMetaText;

        private Image _massFill;
        private Text _massLabel;
        private Image _volFill;
        private Text _volLabel;
        private Image _tankFill;
        private Text _tankLabel;
        private Image _storesFill;
        private Text _storesLabel;

        // Wave C (P2): Visual Hold Bay Crate Bar + 1-Click Docked Turnaround & Ship Systems Strip
        private Transform _crateTrackRoot;
        private Text _crateBarSummaryText;
        private GameObject _crateEmptyTextGo;
        private Text _turnaroundStatusText;
        private Button _turnaroundFuelBtn;
        private Text _turnaroundFuelBtnLbl;
        private Button _turnaroundStoresBtn;
        private Text _turnaroundStoresBtnLbl;
        private Button _turnaroundAllBtn;
        private Text _turnaroundAllBtnLbl;
        private DockedTurnaroundPlan _lastTurnaroundPlan;
        private bool _hasTurnaroundPlan;

        private sealed class PooledCrateSegment
        {
            public GameObject Root;
            public RectTransform Rect;
            public Image Background;
            public Button Button;
            public Text Label;
            public string GoodId;
            public Action OnClick;
        }

        private readonly List<PooledCrateSegment> _cratePool = new List<PooledCrateSegment>();

        private readonly List<Image> _filterBtnImages = new List<Image>();
        private InventoryCategoryFilter _activeFilter = InventoryCategoryFilter.All;
        private InventorySortMode _sortMode = InventorySortMode.Default;
        private string _searchQuery = string.Empty;
        private InputField _searchInput;
        private Button _searchClearBtn;
        private Button _sortModeBtn;
        private Text _sortModeBtnLbl;
        private bool _sellHereOnly;
        private Button _sellHereBtn;
        private Image _sellHereBtnImg;
        private Text _sellHereBtnLbl;
        private Button _inspectorOpenWorksBtn;
        private Text _inspectorOpenWorksBtnLbl;

        // Wave LX: Portfolio Valuation Banner, and what each port pays for the cargo or the locker
        private GameObject _portfolioBarGo;
        private Text _portfolioSummaryText;
        /// <summary>One for each port, and a press plots the course there.</summary>
        private readonly List<Button> _payoutBtns = new List<Button>();
        private Text _lockerPayoutText;
        private List<TacSimTradeAndShipState.PortPayout> _payouts = new List<TacSimTradeAndShipState.PortPayout>();
        private RectTransform _splitBodyRt;
        private RectTransform _lockerBodyRt;

        private Transform _itemsContentRoot;
        private ScrollRect _itemsScrollRect;
        private GameObject _emptyItemsRow;
        private Text _emptyItemsText;

        private Image _inspectorIconBg;
        private Image _inspectorIconImg;
        private Text _inspectorTitleText;
        private Text _inspectorSubtitleText;
        private Text _inspectorNoteText;
        private Text _inspectorWeightSpaceText;
        private Text _inspectorCostBasisText;
        private Text _offersHeaderText;

        private Transform _offersContentRoot;
        private GameObject _emptyOffersRow;
        private Text _emptyOffersText;

        // Wave H: Dual-Pane Ship Hold <-> Port Locker Transfer View
        private GameObject _splitBodyGo;
        private GameObject _lockerBodyGo;
        private Button _lockerModeToggleBtn;
        private Text _lockerModeToggleLbl;
        private Text _lockerStatusText;
        private Button _openLockerBtn;
        private Button _lockerDebtsBtn;
        private InputField _lockerSearchInput;
        private string _lockerSearchQuery = string.Empty;
        private Transform _lockerHoldListRoot;
        private Transform _lockerVaultListRoot;
        private bool _lockerViewOpen;
        /// <summary>The run that moves all that fits between the hold and the locker.</summary>
        public TacSimBatchCommandQueue BatchQueue { get; } = new TacSimBatchCommandQueue();

        private readonly List<string> _lockerBulkStowCmds = new List<string>();
        private readonly List<string> _lockerBulkLoadCmds = new List<string>();
        // Wave NX: Direct sell from port locker (`+market/sell <bid>=all from=<lockerVaultId>`)
        private readonly Dictionary<string, Button> _lockerDirectSellBtns = new Dictionary<string, Button>(StringComparer.OrdinalIgnoreCase);

        public bool TriggerLockerDirectSellForTests(string goodId)
        {
            if (string.IsNullOrWhiteSpace(goodId) || !_lockerDirectSellBtns.TryGetValue(goodId.Trim(), out var btn) || btn == null || !btn.interactable)
                return false;
            btn.onClick.Invoke();
            return true;
        }

        private MarketListingRow FindLocalFundedBidForLockerGood(string goodId, string label)
        {
            if (_trade == null || _trade.Listings == null) return null;
            string wantG = (goodId ?? string.Empty).Trim().ToLowerInvariant();
            if (wantG.StartsWith("tacsim:", StringComparison.Ordinal)) wantG = wantG.Substring("tacsim:".Length);
            string wantL = (label ?? string.Empty).Trim().ToLowerInvariant();
            MarketListingRow best = null;
            for (int i = 0; i < _trade.Listings.Count; i++)
            {
                var row = _trade.Listings[i];
                if (row == null || !row.IsWantedBid || !row.IsFunded || row.Quantity <= 0) continue;
                string rg = (row.GoodCode ?? string.Empty).Trim().ToLowerInvariant();
                if (rg.StartsWith("tacsim:", StringComparison.Ordinal)) rg = rg.Substring("tacsim:".Length);
                string rn = (row.ItemName ?? string.Empty).Trim().ToLowerInvariant();
                bool matches = (!string.IsNullOrEmpty(wantG) && (rg == wantG || rn == wantG)) ||
                               (!string.IsNullOrEmpty(wantL) && (rg == wantL || rn == wantL));
                if (!matches) continue;
                if (best == null || row.UnitPriceMinor > best.UnitPriceMinor) best = row;
            }
            return best;
        }
        private Button _lockerStowAllBtn;
        private Text _lockerStowAllBtnLbl;
        private Button _lockerLoadAllBtn;
        private Text _lockerLoadAllBtnLbl;

        private TacSimTradeAndShipState _trade;
        private SpaceFlightController _space;
        private string _selectedGoodId = string.Empty;

        public void BindSpaceStage(SpaceFlightController space)
        {
            _space = space;
            if (_modalRoot != null && _trade != null)
            {
                RefreshTurnaroundBar();
                if (_lockerViewOpen) RefreshLockerTransferView();
            }
        }

        private bool IsHullWrecked => _space != null && _space.IsHullWrecked;
        private bool IsDockingActive => _space != null && _space.IsDockingActive;
        private bool IsUnderWay => _trade != null && _trade.HasActiveVoyage;
        private bool IsTurnaroundBlocked => IsHullWrecked || IsDockingActive || IsUnderWay;

        private sealed class PooledInventoryCard
        {
            public GameObject Root;
            public Image Background;
            public Button SelectButton;
            public Image IconFrame;
            public Image IconImage;
            public Text TitleText;
            public Text MetaText;
            public Text QtyBadgeText;
            public Button SellButton;
            public Action OnClick;
            public Action OnSell;
        }

        private sealed class PooledPortOfferRow
        {
            public GameObject Root;
            public Image Background;
            public Text PortInfoText;
            public Button ActionButton;
            public Text ActionLabel;
            public Action OnClick;
        }

        private readonly List<PooledInventoryCard> _itemPool = new List<PooledInventoryCard>();
        private readonly List<PooledPortOfferRow> _offerPool = new List<PooledPortOfferRow>();

        public bool IsOpen => _modalRoot != null && _modalRoot.activeSelf;
        public InventoryCategoryFilter ActiveFilter => _activeFilter;
        public InventorySortMode ActiveSortMode => _sortMode;
        public string ActiveSearchQuery => _searchQuery;
        public bool IsSellHereOnlyActive => _sellHereOnly;
        public int SellableHereCountForTests { get; private set; }
        public string InspectorRefiningSummarySnapshot { get; private set; } = string.Empty;
        public bool IsInspectorOpenWorksVisible => _inspectorOpenWorksBtn != null && _inspectorOpenWorksBtn.gameObject.activeSelf;
        public string InspectorOpenWorksLabelSnapshot => _inspectorOpenWorksBtnLbl != null ? _inspectorOpenWorksBtnLbl.text : string.Empty;
        public bool TriggerInspectorOpenWorksForTests()
        {
            if (!IsInspectorOpenWorksVisible) return false;
            SetOpen(false);
            OnOpenShipSystemRequested?.Invoke("industry");
            return true;
        }
        public string SelectedGoodId => _selectedGoodId;
        public string FirstVisibleGoodIdForTests { get; private set; } = string.Empty;
        public string PortfolioSummarySnapshot => _portfolioSummaryText != null ? _portfolioSummaryText.text : string.Empty;
        /// <summary>What each port pays, as it stands on the screen: for the cargo, or for the locker while that is open.</summary>
        public string PayoutsSnapshot => !_portfolioBarGo.activeSelf ? string.Empty : _lockerPayoutText.gameObject.activeSelf ? _lockerPayoutText.text
            : string.Join("\n", _payoutBtns.FindAll(btn => btn.gameObject.activeSelf).ConvertAll(btn => btn.GetComponentInChildren<Text>().text));
        internal Button PayoutButtonForTests(string portId) => _payoutBtns[_payouts.FindIndex(port => port.PortId == portId)];
        public int VisibleItemCount { get; private set; }
        public int VisiblePortOfferCount { get; private set; }
        public int HoldCrateSegmentCount { get; private set; }
        public string HoldCrateBarSnapshot => _crateBarSummaryText != null ? _crateBarSummaryText.text : string.Empty;
        public string TurnaroundStatusSnapshot => _turnaroundStatusText != null ? _turnaroundStatusText.text : string.Empty;
        public bool IsTurnaroundFuelButtonVisible => _turnaroundFuelBtn != null && _turnaroundFuelBtn.gameObject.activeSelf;
        public bool IsTurnaroundStoresButtonVisible => _turnaroundStoresBtn != null && _turnaroundStoresBtn.gameObject.activeSelf;
        public bool IsTurnaroundAllButtonVisible => _turnaroundAllBtn != null && _turnaroundAllBtn.gameObject.activeSelf;
        public string InspectorSummarySnapshot =>
            $"{(_inspectorTitleText != null ? _inspectorTitleText.text : string.Empty)}\n" +
            $"{(_inspectorWeightSpaceText != null ? _inspectorWeightSpaceText.text : string.Empty)}\n" +
            $"{(_inspectorCostBasisText != null ? _inspectorCostBasisText.text : string.Empty)}";
        public string BulletinHeaderSnapshot => _bulletinMetaText != null ? _bulletinMetaText.text : string.Empty;
        public bool IsLockerViewOpen => _lockerViewOpen;
        public string LockerSummarySnapshot => _lockerStatusText != null ? _lockerStatusText.text : string.Empty;
        public int VisibleLockerItemCount => _trade != null ? _trade.PortLockerItems.Count : 0;
        public string LockerSearchQuery => _lockerSearchQuery;
        public int VisibleLockerFilteredHoldCount { get; private set; }
        public int VisibleLockerFilteredVaultCount { get; private set; }
        public bool HasLockerArrearsWarning { get; private set; }
        public string LockerVaultRowsSnapshot { get; private set; } = string.Empty;
        public string LockerWeeklyRentSummarySnapshot { get; private set; } = string.Empty;
        public bool IsLockerStowAllVisible => _lockerStowAllBtn != null && _lockerStowAllBtn.gameObject.activeSelf;
        public bool IsLockerStowAllInteractable => _lockerStowAllBtn != null && _lockerStowAllBtn.gameObject.activeSelf && _lockerStowAllBtn.interactable;
        public string LockerStowAllLabelSnapshot => _lockerStowAllBtnLbl != null ? _lockerStowAllBtnLbl.text : string.Empty;
        public bool IsLockerLoadAllVisible => _lockerLoadAllBtn != null && _lockerLoadAllBtn.gameObject.activeSelf;
        public bool IsLockerLoadAllInteractable => _lockerLoadAllBtn != null && _lockerLoadAllBtn.gameObject.activeSelf && _lockerLoadAllBtn.interactable;
        public string LockerLoadAllLabelSnapshot => _lockerLoadAllBtnLbl != null ? _lockerLoadAllBtnLbl.text : string.Empty;
        public bool TriggerLockerStowAllForTests()
        {
            return IsLockerStowAllInteractable && MoveInTurn(_lockerBulkStowCmds);
        }
        public bool TriggerLockerLoadAllForTests()
        {
            return IsLockerLoadAllInteractable && MoveInTurn(_lockerBulkLoadCmds);
        }

        /// <summary>
        /// Each command waits until the one before it is done, and the board is read again when the run is over
        /// (B-86, B-155). Meanwhile no other button of the locker is on.
        /// </summary>
        private bool MoveInTurn(List<string> commands)
        {
            if (commands.Count == 0 || _trade.IsRunOut) return false;
            void Over()
            {
                OnRefreshRequested?.Invoke();
                RefreshLockerTransferView();
            }
            BatchQueue.Enqueue(commands, cmd => OnTransferCommandRequested?.Invoke(cmd), _ => Over());
            RefreshLockerTransferView();
            return true;
        }

        /// <summary>One transfer or one sale out of the locker. None goes out beside a run.</summary>
        private bool Transfer(string command)
        {
            if (_trade.IsRunOut) return false;
            OnTransferCommandRequested?.Invoke(command);
            return true;
        }

        /// <summary>
        /// The button that sells from the hold all that the best bid of this port takes. It is on the screen when the server has
        /// named such a bid. What it does, or null when it is off.
        /// </summary>
        private Action DrawSell(Button button, HoldCargoLot lot)
        {
            int units = Math.Min(lot.SellableQuantity, lot.BidHere?.Quantity ?? 0);
            button.gameObject.SetActive(units > 0);
            if (units <= 0) return null;
            var bid = lot.BidHere;
            bool isOut = _trade.IsTradeOut(TacSimTradeAndShipState.SellCommandFor(bid, units, true));
            button.interactable = !isOut && !IsTurnaroundBlocked;
            var label = button.GetComponentInChildren<Text>(true);
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 8;
            label.resizeTextMaxSize = 10;
            label.text = isOut ? TacSimHudController.SentLabel : $"SELL {units} (+{bid.UnitPriceMinor * units / 100.0:0}cr)";
            if (!button.interactable) return null;
            return () =>
            {
                OnSellRequested?.Invoke(bid, units, true);
                RefreshContents();
            };
        }

        private static string SellsHere(HoldCargoLot lot, string unit) =>
            $"<color=#FFCC66>Sells here: {MushProtocol.EscapeUnityRichText(TacSimFeedWords.Rate(lot.BidHere.UnitPriceText, unit))}</color>";

        public void SetLockerSearchQuery(string query)
        {
            string normalized = (query ?? string.Empty).Trim();
            if (string.Equals(_lockerSearchQuery, normalized, StringComparison.Ordinal))
                return;
            _lockerSearchQuery = normalized;
            if (_lockerSearchInput != null && _lockerSearchInput.text != normalized)
                _lockerSearchInput.SetTextWithoutNotify(normalized);
            if (_lockerViewOpen) RefreshLockerTransferView();
        }

        public bool TriggerLockerCheckDebtsForTests()
        {
            if (!HasLockerArrearsWarning || _lockerDebtsBtn == null || !_lockerDebtsBtn.gameObject.activeSelf)
                return false;
            OnTransferCommandRequested?.Invoke("+debts");
            return true;
        }

        public void SetLockerViewOpen(bool open)
        {
            _lockerViewOpen = open;
            if (_splitBodyGo != null) _splitBodyGo.SetActive(!open);
            if (_lockerBodyGo != null) _lockerBodyGo.SetActive(open);
            if (_lockerModeToggleLbl != null)
                _lockerModeToggleLbl.text = open ? "HOLD & OFFERS" : "PORT LOCKER";
            RefreshPortfolioSummaryBar();
            if (open) RefreshLockerTransferView();
        }

        public bool TriggerTransferToLockerForTests(string goodId, int qty)
        {
            if (_trade == null || IsTurnaroundBlocked || !_trade.PortLockerOpen || _trade.ShipHoldCharterLocked) return false;
            string cmd = TacSimTradeAndShipState.FormatVaultMoveCommand(_trade.ShipHoldVaultId, _trade.PortLockerVaultId, goodId, qty);
            return !string.IsNullOrEmpty(cmd) && Transfer(cmd);
        }

        public bool TriggerTransferToHoldForTests(string goodId, int qty)
        {
            if (_trade == null || IsTurnaroundBlocked || !_trade.PortLockerOpen) return false;
            string cmd = TacSimTradeAndShipState.FormatVaultMoveCommand(_trade.PortLockerVaultId, _trade.ShipHoldVaultId, goodId, qty);
            return !string.IsNullOrEmpty(cmd) && Transfer(cmd);
        }

        public void BuildModal(Transform parent, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _filterBtnImages.Clear();

            _modalRoot = CreatePanel(
                parent,
                "InventoryManifestModal",
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(-490f, -342f),
                new Vector2(490f, 342f),
                new Color(0.03f, 0.06f, 0.11f, 0.99f));

            // Top accent rim
            CreatePanel(
                _modalRoot.transform,
                "TopAccent",
                new Vector2(0f, 1f),
                new Vector2(1f, 1f),
                new Vector2(0f, -3f),
                Vector2.zero,
                new Color(0.28f, 0.86f, 0.98f, 0.95f));

            _titleText = CreateText(_modalRoot.transform, "CARGO HOLD & INVENTORY MANIFEST [I]", 18, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.93f, 1f));
            SetRect(_titleText.rectTransform, new Vector2(0f, 1f), new Vector2(0.52f, 1f), new Vector2(18f, -42f), new Vector2(0f, -8f));

            _creditsText = CreateText(_modalRoot.transform, "CREDITS: — cr", 15, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.45f, 1.0f, 0.72f));
            SetRect(_creditsText.rectTransform, new Vector2(0.50f, 1f), new Vector2(1f, 1f), new Vector2(0f, -42f), new Vector2(-286f, -8f));

            var exchBtn = CreateButton(_modalRoot.transform, "EXCHANGE", new Color(0.16f, 0.44f, 0.50f), () =>
            {
                SetOpen(false);
                OnOpenExchangeRequested?.Invoke();
            });
            SetRect(exchBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-276f, -40f), new Vector2(-190f, -10f));

            var refreshBtn = CreateButton(_modalRoot.transform, "REFRESH", new Color(0.14f, 0.36f, 0.48f), () => OnRefreshRequested?.Invoke());
            SetRect(refreshBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-184f, -40f), new Vector2(-114f, -10f));

            var closeBtn = CreateButton(_modalRoot.transform, "CLOSE [ESC]", new Color(0.46f, 0.16f, 0.18f), () => SetOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-108f, -40f), new Vector2(-14f, -10f));

            // Subheader: hull + daily bulletin timestamp
            _bulletinMetaText = CreateText(_modalRoot.transform, "Daily Port Bulletin: awaiting feed", 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.72f, 0.86f, 0.95f));
            _bulletinMetaText.supportRichText = true;
            SetRect(_bulletinMetaText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(18f, -62f), new Vector2(-18f, -42f));

            // 4 Stowage Gauges Strip
            var gaugesStrip = CreatePanel(_modalRoot.transform, "InventoryGaugesStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -118f), new Vector2(-16f, -64f), new Color(0.05f, 0.10f, 0.16f, 0.96f));
            BuildGaugeCell(gaugesStrip.transform, 0, "HOLD MASS", "0 / 100 t", new Color(0.22f, 0.72f, 0.95f), out _massFill, out _massLabel);
            BuildGaugeCell(gaugesStrip.transform, 1, "PACKED VOL", "0.0 / 120 m³", new Color(0.32f, 0.85f, 0.65f), out _volFill, out _volLabel);
            BuildGaugeCell(gaugesStrip.transform, 2, "REACTION TANK", "0 / 80 t", new Color(0.92f, 0.58f, 0.18f), out _tankFill, out _tankLabel);
            BuildGaugeCell(gaugesStrip.transform, 3, "CREW STORES", "0 / 120 d", new Color(0.68f, 0.55f, 0.95f), out _storesFill, out _storesLabel);

            // Wave C (P2): Visual Hold Bay Crate Occupancy Bar
            var crateStrip = CreatePanel(_modalRoot.transform, "HoldBayCrateBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -152f), new Vector2(-16f, -122f), new Color(0.04f, 0.08f, 0.13f, 0.96f));
            _crateBarSummaryText = CreateText(crateStrip.transform, "HOLD BAY: 0 / 100 t (Empty)", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.72f, 0.88f, 0.96f));
            _crateBarSummaryText.supportRichText = true;
            SetRect(_crateBarSummaryText.rectTransform, new Vector2(0f, 0f), new Vector2(0.28f, 1f), new Vector2(10f, 2f), new Vector2(-4f, -2f));

            var crateTrack = CreatePanel(crateStrip.transform, "HoldCrateTrack", new Vector2(0.28f, 0.14f), new Vector2(1f, 0.86f), new Vector2(4f, 0f), new Vector2(-10f, 0f), new Color(0.02f, 0.05f, 0.09f, 0.96f));
            _crateTrackRoot = crateTrack.transform;
            var crateEmptyTxt = CreateText(_crateTrackRoot, "Empty Hold Bay — buy goods or mine ore to fill crates", 10, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.48f, 0.62f, 0.72f));
            SetRect(crateEmptyTxt.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, 0f));
            _crateEmptyTextGo = crateEmptyTxt.gameObject;

            // Wave C (P2): 1-Click Docked Turnaround Bar & Ship Systems Quick Strip
            var turnaroundBar = CreatePanel(_modalRoot.transform, "TurnaroundAndSystemsBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -190f), new Vector2(-16f, -156f), new Color(0.04f, 0.09f, 0.14f, 0.96f));

            _turnaroundStatusText = CreateText(turnaroundBar.transform, "DOCKED TURNAROUND", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.96f, 0.72f));
            _turnaroundStatusText.supportRichText = true;
            SetRect(_turnaroundStatusText.rectTransform, new Vector2(0f, 0f), new Vector2(0.24f, 1f), new Vector2(10f, 2f), new Vector2(-4f, -2f));

            var turnActions = CreatePanel(turnaroundBar.transform, "TurnaroundActionButtons", new Vector2(0.24f, 0.10f), new Vector2(0.67f, 0.90f), new Vector2(2f, 0f), new Vector2(-4f, 0f), Color.clear);
            var tHlg = turnActions.AddComponent<HorizontalLayoutGroup>();
            tHlg.spacing = 5f;
            tHlg.childControlWidth = true;
            tHlg.childControlHeight = true;
            tHlg.childForceExpandWidth = true;

            _turnaroundFuelBtn = CreateButton(turnActions.transform, "TOP UP FUEL", new Color(0.60f, 0.36f, 0.10f), () => TriggerTurnaroundFuel());
            _turnaroundFuelBtnLbl = _turnaroundFuelBtn.GetComponentInChildren<Text>();
            if (_turnaroundFuelBtnLbl != null) _turnaroundFuelBtnLbl.fontSize = 10;

            _turnaroundStoresBtn = CreateButton(turnActions.transform, "TOP UP STORES", new Color(0.40f, 0.28f, 0.58f), () => TriggerTurnaroundStores());
            _turnaroundStoresBtnLbl = _turnaroundStoresBtn.GetComponentInChildren<Text>();
            if (_turnaroundStoresBtnLbl != null) _turnaroundStoresBtnLbl.fontSize = 10;

            _turnaroundAllBtn = CreateButton(turnActions.transform, "TURNAROUND ALL", new Color(0.14f, 0.52f, 0.36f), () => TriggerTurnaroundAll());
            _turnaroundAllBtnLbl = _turnaroundAllBtn.GetComponentInChildren<Text>();
            if (_turnaroundAllBtnLbl != null) _turnaroundAllBtnLbl.fontSize = 10;

            var sysActions = CreatePanel(turnaroundBar.transform, "ShipSystemsQuickButtons", new Vector2(0.68f, 0.10f), new Vector2(1f, 0.90f), new Vector2(4f, 0f), new Vector2(-8f, 0f), Color.clear);
            var sHlg = sysActions.AddComponent<HorizontalLayoutGroup>();
            sHlg.spacing = 4f;
            sHlg.childControlWidth = true;
            sHlg.childControlHeight = true;
            sHlg.childForceExpandWidth = true;

            var coopSysBtn = CreateButton(sysActions.transform, "CO-OP / REFIT", new Color(0.14f, 0.30f, 0.44f), () =>
            {
                SetOpen(false);
                OnOpenShipSystemRequested?.Invoke("coop");
            });
            var coopTxt = coopSysBtn.GetComponentInChildren<Text>();
            if (coopTxt != null) coopTxt.fontSize = 10;

            var worksSysBtn = CreateButton(sysActions.transform, "WORKS / YARD", new Color(0.14f, 0.30f, 0.44f), () =>
            {
                SetOpen(false);
                OnOpenShipSystemRequested?.Invoke("industry");
            });
            var worksTxt = worksSysBtn.GetComponentInChildren<Text>();
            if (worksTxt != null) worksTxt.fontSize = 10;

            var crewSysBtn = CreateButton(sysActions.transform, "CREW & JOBS", new Color(0.14f, 0.30f, 0.44f), () =>
            {
                SetOpen(false);
                OnOpenShipSystemRequested?.Invoke("jobs");
            });
            var crewTxt = crewSysBtn.GetComponentInChildren<Text>();
            if (crewTxt != null) crewTxt.fontSize = 10;

            _lockerModeToggleBtn = CreateButton(sysActions.transform, "PORT LOCKER", new Color(0.16f, 0.44f, 0.38f), () => SetLockerViewOpen(!_lockerViewOpen));
            _lockerModeToggleLbl = _lockerModeToggleBtn.GetComponentInChildren<Text>();
            if (_lockerModeToggleLbl != null) _lockerModeToggleLbl.fontSize = 10;

            // Wave LX: Cargo Portfolio Valuation Banner, and under it what each port pays
            _portfolioBarGo = CreatePanel(_modalRoot.transform, "PortfolioValuationBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -252f), new Vector2(-16f, -194f), new Color(0.04f, 0.11f, 0.14f, 0.96f));
            _portfolioSummaryText = CreateText(_portfolioBarGo.transform, "CARGO PORTFOLIO", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.84f, 0.96f, 0.92f));
            _portfolioSummaryText.supportRichText = true;
            SetRect(_portfolioSummaryText.rectTransform, new Vector2(0f, 0.5f), Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, -2f));
            _lockerPayoutText = CreateText(_portfolioBarGo.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.84f, 0.96f, 0.92f));
            SetRect(_lockerPayoutText.rectTransform, Vector2.zero, new Vector2(1f, 0.5f), new Vector2(10f, 2f), new Vector2(-10f, 0f));
            int markets = TacSimReference.MarketPortIds.Count;
            for (int i = 0; i < markets; i++)
            {
                int at = i;
                var btn = CreateButton(_portfolioBarGo.transform, string.Empty, new Color(0.14f, 0.50f, 0.36f), () =>
                {
                    if (IsHullWrecked || IsDockingActive) return;
                    string port = _payouts[at].PortId;
                    SetOpen(false);
                    OnPlotCourseRequested?.Invoke(port);
                });
                btn.name = $"PortfolioPayout_{i}";
                var lbl = btn.GetComponentInChildren<Text>();
                lbl.resizeTextForBestFit = true;
                lbl.resizeTextMinSize = 8;
                lbl.resizeTextMaxSize = 10;
                SetRect(btn.GetComponent<RectTransform>(), new Vector2(i / (float)markets, 0f), new Vector2((i + 1) / (float)markets, 0.5f), new Vector2(6f, 3f), new Vector2(-6f, 0f));
                _payoutBtns.Add(btn);
            }
            _portfolioBarGo.SetActive(false);

            // Split-Pane Body
            var body = CreatePanel(_modalRoot.transform, "InventorySplitBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -196f), Color.clear);
            _splitBodyGo = body;
            _splitBodyRt = body.GetComponent<RectTransform>();

            // Wave H: Dual-Pane Port Locker Transfer Body
            _lockerBodyGo = CreatePanel(_modalRoot.transform, "PortLockerTransferBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -196f), new Color(0.03f, 0.07f, 0.12f, 0.94f));
            _lockerBodyRt = _lockerBodyGo.GetComponent<RectTransform>();
            _lockerStatusText = CreateText(_lockerBodyGo.transform, "PORT STORAGE LOCKER", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.94f, 1f));
            _lockerStatusText.supportRichText = true;
            SetRect(_lockerStatusText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -38f), new Vector2(-180f, -6f));

            _openLockerBtn = CreateButton(_lockerBodyGo.transform, "OPEN LOCKER", new Color(0.14f, 0.52f, 0.36f), () => OnTransferCommandRequested?.Invoke("+locker/open"));
            SetRect(_openLockerBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-172f, -36f), new Vector2(-10f, -8f));

            _lockerDebtsBtn = CreateButton(_lockerBodyGo.transform, "CHECK DEBTS", new Color(0.56f, 0.22f, 0.16f), () => OnTransferCommandRequested?.Invoke("+debts"));
            SetRect(_lockerDebtsBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-172f, -36f), new Vector2(-10f, -8f));
            _lockerDebtsBtn.gameObject.SetActive(false);

            _lockerSearchInput = CreateInputField(_lockerBodyGo.transform, "Filter hold & locker...", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -68f), new Vector2(-10f, -42f));
            _lockerSearchInput.name = "LockerSearchInput";
            _lockerSearchInput.onValueChanged.AddListener(SetLockerSearchQuery);

            var lkLeft = CreatePanel(_lockerBodyGo.transform, "LockerShipHoldPane", new Vector2(0f, 0f), new Vector2(0.492f, 1f), new Vector2(8f, 8f), new Vector2(0f, -74f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var lkLeftVlg = lkLeft.AddComponent<VerticalLayoutGroup>();
            lkLeftVlg.spacing = 4f;
            lkLeftVlg.padding = new RectOffset(6, 6, 6, 6);
            lkLeftVlg.childControlWidth = true;
            lkLeftVlg.childControlHeight = true;
            lkLeftVlg.childForceExpandWidth = true;
            lkLeftVlg.childForceExpandHeight = false;
            _lockerHoldListRoot = lkLeft.transform;

            var lkRight = CreatePanel(_lockerBodyGo.transform, "LockerVaultPane", new Vector2(0.508f, 0f), new Vector2(1f, 1f), new Vector2(0f, 8f), new Vector2(-8f, -74f), new Color(0.02f, 0.05f, 0.09f, 0.92f));
            var lkRightVlg = lkRight.AddComponent<VerticalLayoutGroup>();
            lkRightVlg.spacing = 4f;
            lkRightVlg.padding = new RectOffset(6, 6, 6, 6);
            lkRightVlg.childControlWidth = true;
            lkRightVlg.childControlHeight = true;
            lkRightVlg.childForceExpandWidth = true;
            lkRightVlg.childForceExpandHeight = false;
            _lockerVaultListRoot = lkRight.transform;
            _lockerBodyGo.SetActive(false);

            // LEFT PANE: Category Filters + Stowed Items List
            var leftPane = CreatePanel(body.transform, "CargoListPane", new Vector2(0f, 0f), new Vector2(0.445f, 1f), Vector2.zero, Vector2.zero, new Color(0.03f, 0.07f, 0.12f, 0.92f));

            var filterBar = CreatePanel(leftPane.transform, "CategoryFilterBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -38f), new Vector2(-8f, -8f), Color.clear);
            var fHlg = filterBar.AddComponent<HorizontalLayoutGroup>();
            fHlg.spacing = 4f;
            fHlg.childControlWidth = true;
            fHlg.childControlHeight = true;
            fHlg.childForceExpandWidth = true;

            string[] filterLabels = { "ALL", "CARGO", "SUPPLIES", "ORES", "PARTS" };
            for (int i = 0; i < filterLabels.Length; i++)
            {
                var captured = (InventoryCategoryFilter)i;
                var fb = CreateButton(filterBar.transform, filterLabels[i], new Color(0.12f, 0.24f, 0.36f), () => SelectCategoryFilter(captured));
                var fbTxt = fb.GetComponentInChildren<Text>();
                if (fbTxt != null) fbTxt.fontSize = 11;
                _filterBtnImages.Add(fb.GetComponent<Image>());
            }

            var searchSortRow = CreatePanel(leftPane.transform, "InventorySearchSortRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -68f), new Vector2(-8f, -42f), Color.clear);
            _searchInput = CreateInputField(searchSortRow.transform, "Filter hold...", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(-218f, 0f));
            _searchInput.name = "InventorySearchInput";
            _searchInput.onValueChanged.AddListener(SetSearchQuery);

            _searchClearBtn = CreateButton(searchSortRow.transform, "X", new Color(0.32f, 0.18f, 0.20f), () => SetSearchQuery(string.Empty));
            SetRect(_searchClearBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-214f, 0f), new Vector2(-192f, 0f));
            var scLbl = _searchClearBtn.GetComponentInChildren<Text>();
            if (scLbl != null) scLbl.fontSize = 10;
            _searchClearBtn.gameObject.SetActive(false);

            _sellHereBtn = CreateButton(searchSortRow.transform, "SELL HERE", new Color(0.14f, 0.26f, 0.36f), () => SetSellHereOnlyFilter(!_sellHereOnly));
            _sellHereBtn.name = "InventorySellHereBtn";
            _sellHereBtnImg = _sellHereBtn.GetComponent<Image>();
            _sellHereBtnLbl = _sellHereBtn.GetComponentInChildren<Text>();
            if (_sellHereBtnLbl != null) _sellHereBtnLbl.fontSize = 9;
            SetRect(_sellHereBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-188f, 0f), new Vector2(-104f, 0f));

            _sortModeBtn = CreateButton(searchSortRow.transform, "SORT: DEFAULT", new Color(0.14f, 0.28f, 0.40f), () =>
            {
                SelectSortMode((InventorySortMode)(((int)_sortMode + 1) % 5));
            });
            _sortModeBtn.name = "InventorySortModeBtn";
            _sortModeBtnLbl = _sortModeBtn.GetComponentInChildren<Text>();
            if (_sortModeBtnLbl != null) _sortModeBtnLbl.fontSize = 10;
            SetRect(_sortModeBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-100f, 0f), Vector2.zero);

            var itemsViewport = CreatePanel(leftPane.transform, "CargoItemsViewport", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(6f, 6f), new Vector2(-6f, -74f), new Color(0.02f, 0.05f, 0.09f, 0.88f));
            itemsViewport.AddComponent<RectMask2D>();
            _itemsScrollRect = itemsViewport.AddComponent<ScrollRect>();

            var itemsContent = new GameObject("CargoItemsContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            itemsContent.transform.SetParent(itemsViewport.transform, false);
            var itemsRt = itemsContent.GetComponent<RectTransform>();
            itemsRt.anchorMin = new Vector2(0f, 1f);
            itemsRt.anchorMax = new Vector2(1f, 1f);
            itemsRt.pivot = new Vector2(0.5f, 1f);
            itemsRt.offsetMin = Vector2.zero;
            itemsRt.offsetMax = Vector2.zero;
            var itemsVlg = itemsContent.GetComponent<VerticalLayoutGroup>();
            itemsVlg.spacing = 6f;
            itemsVlg.padding = new RectOffset(6, 6, 6, 6);
            itemsVlg.childControlWidth = true;
            itemsVlg.childControlHeight = true;
            itemsVlg.childForceExpandWidth = true;
            itemsVlg.childForceExpandHeight = false;
            var itemsCsf = itemsContent.GetComponent<ContentSizeFitter>();
            itemsCsf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            itemsCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _itemsScrollRect.viewport = itemsViewport.GetComponent<RectTransform>();
            _itemsScrollRect.content = itemsRt;
            _itemsScrollRect.horizontal = false;
            _itemsScrollRect.vertical = true;
            _itemsScrollRect.movementType = ScrollRect.MovementType.Clamped;
            _itemsScrollRect.scrollSensitivity = 32f;
            _itemsContentRoot = itemsContent.transform;

            _emptyItemsRow = CreatePanel(_itemsContentRoot, "EmptyCargoNotice", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.9f));
            var eLe = _emptyItemsRow.AddComponent<LayoutElement>();
            eLe.minHeight = 68f;
            eLe.preferredHeight = 68f;
            _emptyItemsText = CreateText(_emptyItemsRow.transform, "Your hold is currently empty.\nBuy goods at a port vendor or mine ore to fill your hold.", 12, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.74f, 0.86f, 0.95f));
            SetRect(_emptyItemsText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 4f), new Vector2(-10f, -4f));
            _emptyItemsRow.SetActive(false);

            // RIGHT PANE: Item Detail Inspector + Daily Published Port Offers Table
            var rightPane = CreatePanel(body.transform, "ItemInspectorPane", new Vector2(0.455f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.03f, 0.07f, 0.12f, 0.94f));

            // Top dossier card (item icon, title, note)
            var dossierCard = CreatePanel(rightPane.transform, "ItemDossierCard", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -112f), new Vector2(-10f, -10f), new Color(0.05f, 0.10f, 0.16f, 0.95f));

            var iconFrameGo = CreatePanel(dossierCard.transform, "InspectorIconFrame", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(10f, -66f), new Vector2(66f, -10f), new Color(0.10f, 0.18f, 0.28f, 0.96f));
            _inspectorIconBg = iconFrameGo.GetComponent<Image>();
            TacSimUiTheme.ApplyItemFrameChrome(_inspectorIconBg, _inspectorIconBg.color);
            var iconGo = new GameObject("InspectorIcon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(iconFrameGo.transform, false);
            _inspectorIconImg = iconGo.GetComponent<Image>();
            _inspectorIconImg.raycastTarget = false;
            SetRect(_inspectorIconImg.rectTransform, Vector2.zero, Vector2.one, new Vector2(7f, 7f), new Vector2(-7f, -7f));

            _inspectorTitleText = CreateText(dossierCard.transform, "SELECT AN ITEM TO INSPECT", 16, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.92f, 0.97f, 1f));
            _inspectorTitleText.supportRichText = true;
            SetRect(_inspectorTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(76f, -34f), new Vector2(-10f, -8f));

            _inspectorSubtitleText = CreateText(dossierCard.transform, "Click any cargo or supply row on the left to inspect mass, space, cost basis, and port offers.", 11, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.56f, 0.86f, 0.98f));
            _inspectorSubtitleText.supportRichText = true;
            SetRect(_inspectorSubtitleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(76f, -54f), new Vector2(-10f, -32f));

            _inspectorNoteText = CreateText(dossierCard.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.76f, 0.86f, 0.93f));
            _inspectorNoteText.supportRichText = true;
            SetRect(_inspectorNoteText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 6f), new Vector2(-10f, -68f));

            // Middle dual metrics strip: Weight & Space (left) + Acquisition Cost Basis (right)
            var metricsRow = CreatePanel(rightPane.transform, "MetricsRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -206f), new Vector2(-10f, -118f), Color.clear);

            var weightCard = CreatePanel(metricsRow.transform, "WeightSpaceCard", new Vector2(0f, 0f), new Vector2(0.49f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.11f, 0.17f, 0.95f));
            _inspectorWeightSpaceText = CreateText(weightCard.transform, "<color=#66DDFF><b>WEIGHT & SPACE</b></color>\n—", 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.88f, 0.95f, 0.99f));
            _inspectorWeightSpaceText.supportRichText = true;
            SetRect(_inspectorWeightSpaceText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 6f), new Vector2(-10f, -6f));

            var costCard = CreatePanel(metricsRow.transform, "CostBasisCard", new Vector2(0.51f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.11f, 0.17f, 0.95f));
            _inspectorCostBasisText = CreateText(costCard.transform, "<color=#77FFBB><b>WHAT YOU PAID</b></color>\n—", 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.88f, 0.95f, 0.99f));
            _inspectorCostBasisText.supportRichText = true;
            _inspectorCostBasisText.resizeTextForBestFit = true;
            _inspectorCostBasisText.resizeTextMinSize = 8;
            _inspectorCostBasisText.resizeTextMaxSize = 12;
            SetRect(_inspectorCostBasisText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 6f), new Vector2(-10f, -6f));

            // Bottom section: Daily Published Port Offers Table
            _offersHeaderText = CreateText(rightPane.transform, "PORT OFFERS (DAILY PUBLISHED BULLETIN)", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.85f, 0.44f));
            _offersHeaderText.supportRichText = true;
            SetRect(_offersHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -232f), new Vector2(-168f, -210f));

            _inspectorOpenWorksBtn = CreateButton(rightPane.transform, "REFINE AT WORKS", new Color(0.14f, 0.48f, 0.36f), () =>
            {
                SetOpen(false);
                OnOpenShipSystemRequested?.Invoke("industry");
            });
            _inspectorOpenWorksBtn.name = "InspectorOpenWorksBtn";
            _inspectorOpenWorksBtnLbl = _inspectorOpenWorksBtn.GetComponentInChildren<Text>();
            if (_inspectorOpenWorksBtnLbl != null) _inspectorOpenWorksBtnLbl.fontSize = 10;
            SetRect(_inspectorOpenWorksBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-162f, -232f), new Vector2(-10f, -210f));
            _inspectorOpenWorksBtn.gameObject.SetActive(false);

            var offersViewport = CreatePanel(rightPane.transform, "PortOffersViewport", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 10f), new Vector2(-10f, -234f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            offersViewport.AddComponent<RectMask2D>();
            var offersScroll = offersViewport.AddComponent<ScrollRect>();

            var offersContent = new GameObject("PortOffersContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            offersContent.transform.SetParent(offersViewport.transform, false);
            var offersRt = offersContent.GetComponent<RectTransform>();
            offersRt.anchorMin = new Vector2(0f, 1f);
            offersRt.anchorMax = new Vector2(1f, 1f);
            offersRt.pivot = new Vector2(0.5f, 1f);
            offersRt.offsetMin = Vector2.zero;
            offersRt.offsetMax = Vector2.zero;
            var offersVlg = offersContent.GetComponent<VerticalLayoutGroup>();
            offersVlg.spacing = 5f;
            offersVlg.padding = new RectOffset(6, 6, 6, 6);
            offersVlg.childControlWidth = true;
            offersVlg.childControlHeight = true;
            offersVlg.childForceExpandWidth = true;
            offersVlg.childForceExpandHeight = false;
            var offersCsf = offersContent.GetComponent<ContentSizeFitter>();
            offersCsf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            offersCsf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            offersScroll.viewport = offersViewport.GetComponent<RectTransform>();
            offersScroll.content = offersRt;
            offersScroll.horizontal = false;
            offersScroll.vertical = true;
            offersScroll.movementType = ScrollRect.MovementType.Clamped;
            offersScroll.scrollSensitivity = 32f;
            _offersContentRoot = offersContent.transform;

            _emptyOffersRow = CreatePanel(_offersContentRoot, "EmptyOffersNotice", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.9f));
            var eoLe = _emptyOffersRow.AddComponent<LayoutElement>();
            eoLe.minHeight = 56f;
            eoLe.preferredHeight = 56f;
            _emptyOffersText = CreateText(_emptyOffersRow.transform, "No published port offers for this item yet.", 12, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.74f, 0.86f, 0.95f));
            SetRect(_emptyOffersText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 4f), new Vector2(-10f, -4f));
            _emptyOffersRow.SetActive(false);

            RefreshFilterVisuals();
            _modalRoot.SetActive(false);
        }

        public void BindTradeState(TacSimTradeAndShipState trade)
        {
            if (_trade == trade) return;
            if (_trade != null)
                _trade.OnStateChanged -= HandleTradeStateChanged;
            _trade = trade;
            if (_trade != null)
                _trade.OnStateChanged += HandleTradeStateChanged;
            if (IsOpen)
                RefreshContents();
        }

        private void OnDestroy()
        {
            if (_trade != null)
                _trade.OnStateChanged -= HandleTradeStateChanged;
        }

        private void HandleTradeStateChanged()
        {
            if (IsOpen)
                RefreshContents();
        }

        public void SetOpen(bool open)
        {
            if (_modalRoot == null) return;
            _modalRoot.SetActive(open);
            if (!open)
            {
                BatchQueue.Stop("The window closed.");
                _twice.Disarm();
                return;
            }
            _modalRoot.transform.SetAsLastSibling();
            RefreshContents();
            OnRefreshRequested?.Invoke();
        }

        public void ToggleOpen() => SetOpen(!IsOpen);

        public void OpenInspectingGood(string goodId)
        {
            if (!string.IsNullOrWhiteSpace(goodId))
                _selectedGoodId = goodId.Trim();
            SetOpen(true);
        }

        public void ResetSessionState()
        {
            BatchQueue.Stop(null);
            _selectedGoodId = string.Empty;
            _activeFilter = InventoryCategoryFilter.All;
            _sortMode = InventorySortMode.Default;
            _searchQuery = string.Empty;
            _sellHereOnly = false;
            if (_searchInput != null) _searchInput.SetTextWithoutNotify(string.Empty);
            if (_searchClearBtn != null) _searchClearBtn.gameObject.SetActive(false);
            RefreshSortButtonLabel();
            SetOpen(false);
        }

        public void SelectCategoryFilter(InventoryCategoryFilter filter)
        {
            _activeFilter = filter;
            RefreshFilterVisuals();
            RefreshContents();
        }

        public void SelectSortMode(InventorySortMode mode)
        {
            _sortMode = mode;
            RefreshSortButtonLabel();
            RefreshContents();
        }

        public void SetSellHereOnlyFilter(bool sellHereOnly)
        {
            _sellHereOnly = sellHereOnly;
            RefreshContents();
        }

        public void SetSearchQuery(string query)
        {
            _searchQuery = (query ?? string.Empty).Trim();
            if (_searchInput != null && _searchInput.text != (query ?? string.Empty))
                _searchInput.SetTextWithoutNotify(query ?? string.Empty);
            if (_searchClearBtn != null)
                _searchClearBtn.gameObject.SetActive(!string.IsNullOrEmpty(_searchQuery));
            RefreshContents();
        }

        private void RefreshSortButtonLabel()
        {
            if (_sortModeBtnLbl == null) return;
            switch (_sortMode)
            {
                case InventorySortMode.Value: _sortModeBtnLbl.text = "SORT: VALUE"; break;
                case InventorySortMode.Profit: _sortModeBtnLbl.text = "SORT: PROFIT"; break;
                case InventorySortMode.Mass: _sortModeBtnLbl.text = "SORT: MASS"; break;
                case InventorySortMode.Name: _sortModeBtnLbl.text = "SORT: NAME"; break;
                default: _sortModeBtnLbl.text = "SORT: DEFAULT"; break;
            }
        }

        public void SelectItemByGoodId(string goodId)
        {
            _selectedGoodId = goodId ?? string.Empty;
            RefreshContents();
        }

        private void RefreshFilterVisuals()
        {
            for (int i = 0; i < _filterBtnImages.Count; i++)
            {
                if (_filterBtnImages[i] == null) continue;
                _filterBtnImages[i].color = (i == (int)_activeFilter)
                    ? new Color(0.20f, 0.58f, 0.78f, 1f)
                    : new Color(0.11f, 0.21f, 0.31f, 0.92f);
            }
        }

        public void RefreshContents()
        {
            if (_modalRoot == null || _trade == null) return;

            if (_creditsText != null)
                _creditsText.text = $"CREDITS: {_trade.CreditsText}";

            string hullLabel = !string.IsNullOrEmpty(_trade.ShipHullName)
                ? _trade.ShipHullName
                : (!string.IsNullOrEmpty(_trade.ShipHullId) ? $"Hull {_trade.ShipHullId}" : "No Active Hull");
            string portPart = !string.IsNullOrEmpty(_trade.ActiveVenue)
                ? TacSimTradeAndShipState.FormatArrivalPortDisplayName(_trade.ActiveVenue)
                : (!string.IsNullOrEmpty(_trade.ShipDockedPort)
                    ? TacSimTradeAndShipState.FormatArrivalPortDisplayName(_trade.ShipDockedPort)
                    : _trade.VoyageLine);
            if (_bulletinMetaText != null)
            {
                _bulletinMetaText.text =
                    $"<color=#88EEFF><b>{MushProtocol.EscapeUnityRichText(hullLabel)}</b></color>  ·  {MushProtocol.EscapeUnityRichText(portPart)}   |   <color=#FFDD77>{MushProtocol.EscapeUnityRichText(_trade.FormatBulletinAgeSummary())}</color>";
            }

            SetGauge(_massFill, _massLabel, _trade.HoldMassTonnes, _trade.HoldMassLimitTonnes, _trade.HoldMassText);
            SetGauge(_volFill, _volLabel, _trade.HoldVolumeM3, _trade.HoldVolumeLimitM3, _trade.HoldVolumeText);
            SetGauge(_tankFill, _tankLabel, _trade.TankTonnes, _trade.TankLimitTonnes, _trade.TankText);
            SetGauge(_storesFill, _storesLabel, _trade.StoresCrewDays, _trade.StoresLimitCrewDays, _trade.StoresText);

            RefreshHoldBayCrateBar();
            RefreshTurnaroundBar();
            RefreshPortfolioSummaryBar();
            if (_lockerViewOpen)
            {
                RefreshLockerTransferView();
            }

            var allItems = _trade.GetAllStowedItems();
            int sellableHereCount = 0;
            for (int i = 0; i < allItems.Count; i++)
            {
                if (!allItems[i].IsSupply && _trade.HasLocalFundedBidForGood(allItems[i].GoodId))
                    sellableHereCount++;
            }
            SellableHereCountForTests = sellableHereCount;
            if (_sellHereBtnLbl != null)
                _sellHereBtnLbl.text = sellableHereCount > 0 ? $"SELL HERE ({sellableHereCount})" : "SELL HERE";
            if (_sellHereBtnImg != null)
                _sellHereBtnImg.color = _sellHereOnly
                    ? new Color(0.16f, 0.54f, 0.36f, 1f)
                    : new Color(0.14f, 0.26f, 0.36f, 0.94f);

            var visible = new List<HoldCargoLot>(allItems.Count);
            for (int i = 0; i < allItems.Count; i++)
            {
                var item = allItems[i];
                if (!MatchesCategoryFilter(item, _activeFilter)) continue;
                if (_sellHereOnly && (item.IsSupply || !_trade.HasLocalFundedBidForGood(item.GoodId))) continue;
                if (!string.IsNullOrEmpty(_searchQuery))
                {
                    bool hit =
                        (!string.IsNullOrEmpty(item.Label) && item.Label.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(item.GoodId) && item.GoodId.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(item.Category) && item.Category.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0) ||
                        (!string.IsNullOrEmpty(item.Note) && item.Note.IndexOf(_searchQuery, StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hit) continue;
                }
                visible.Add(item);
            }

            if (_sortMode != InventorySortMode.Default && visible.Count > 1)
            {
                visible.Sort((a, b) => CompareInventoryLots(a, b, _sortMode));
            }

            VisibleItemCount = visible.Count;
            FirstVisibleGoodIdForTests = visible.Count > 0 ? (visible[0].GoodId ?? string.Empty) : string.Empty;

            // Preserve selected item if still present, otherwise pick the first visible item.
            HoldCargoLot selected = null;
            for (int i = 0; i < visible.Count; i++)
            {
                if (!string.IsNullOrEmpty(_selectedGoodId) &&
                    string.Equals(visible[i].GoodId, _selectedGoodId, StringComparison.OrdinalIgnoreCase))
                {
                    selected = visible[i];
                    break;
                }
            }
            if (selected == null && visible.Count > 0)
            {
                selected = visible[0];
                _selectedGoodId = selected.GoodId;
            }
            else if (visible.Count == 0)
            {
                _selectedGoodId = string.Empty;
            }

            if (visible.Count == 0)
            {
                for (int i = 0; i < _itemPool.Count; i++)
                    _itemPool[i].Root.SetActive(false);
                if (_emptyItemsRow != null)
                {
                    _emptyItemsRow.SetActive(true);
                    if (_emptyItemsText != null)
                    {
                        _emptyItemsText.text = allItems.Count == 0
                            ? "Your hold & lockers are currently empty.\nBuy commodities from a port vendor or mine ore to fill your hold."
                            : "No stowed items match this category filter.\nClick ALL to view your full cargo & supplies.";
                    }
                }
            }
            else
            {
                if (_emptyItemsRow != null) _emptyItemsRow.SetActive(false);
                for (int i = 0; i < visible.Count; i++)
                {
                    var lot = visible[i];
                    var slot = GetOrCreateItemCard(i);
                    bool isSelected = selected != null && string.Equals(lot.GoodId, selected.GoodId, StringComparison.OrdinalIgnoreCase);

                    slot.Root.name = $"InventoryItem_{lot.GoodId}";
                    slot.Background.color = isSelected
                        ? new Color(0.12f, 0.28f, 0.42f, 0.98f)
                        : (lot.IsSupply ? new Color(0.08f, 0.11f, 0.18f, 0.95f) : new Color(0.05f, 0.11f, 0.17f, 0.95f));

                    var iconSprite = TacSimUiTheme.GetCommodityIcon(lot.GoodId, out var iconTint);
                    slot.IconImage.sprite = iconSprite;
                    slot.IconImage.color = iconTint;

                    string safeName = MushProtocol.EscapeUnityRichText((lot.Label ?? lot.GoodId).ToUpperInvariant());
                    string tag = lot.IsSupply ? " <color=#DDA8FF>[SUPPLY]</color>" : (lot.Stowage == "stow.ore" ? " <color=#FFBB77>[ORE]</color>" : string.Empty);
                    slot.TitleText.text = $"<b>{safeName}</b>{tag}";

                    string massTxt = FormatMass(lot.TotalMassKg);
                    string volTxt = FormatVolume(lot.TotalVolumeL);
                    string paidPart = FormatCompactCost(lot);
                    string bestSpread = FormatCompactBestSpread(lot);
                    slot.MetaText.text = $"<color=#99C6DC>{massTxt} · {volTxt}</color>  ·  {paidPart}{bestSpread}";
                    slot.QtyBadgeText.text = $"<b>×{lot.Quantity}</b>\n<color=#88CCEE>{MushProtocol.EscapeUnityRichText(ShortUnit(lot.Unit))}</color>";

                    string capturedId = lot.GoodId;
                    slot.OnClick = () => SelectItemByGoodId(capturedId);
                    slot.OnSell = DrawSell(slot.SellButton, lot);
                    float textEnds = slot.SellButton.gameObject.activeSelf ? -166f : -74f;
                    slot.TitleText.rectTransform.offsetMax = new Vector2(textEnds, slot.TitleText.rectTransform.offsetMax.y);
                    slot.MetaText.rectTransform.offsetMax = new Vector2(textEnds, slot.MetaText.rectTransform.offsetMax.y);
                    if (!slot.Root.activeSelf) slot.Root.SetActive(true);
                }
                for (int i = visible.Count; i < _itemPool.Count; i++)
                {
                    if (_itemPool[i].Root.activeSelf) _itemPool[i].Root.SetActive(false);
                }
            }

            RefreshInspectorPane(selected);
        }

        private void RefreshLockerTransferView()
        {
            if (_lockerBodyGo == null || _trade == null) return;
            var lkVal = _trade.EvaluatePortLockerValuation();
            HasLockerArrearsWarning = _trade.PortLockerOpen && lkVal.HasArrears;
            LockerWeeklyRentSummarySnapshot = string.Empty;
            long dailyRentMinor = _trade.PortLockerRateMinor > 0L
                ? _trade.PortLockerRateMinor
                : (_trade.PortLockerMassKg > 0L ? (long)Math.Ceiling(_trade.PortLockerMassKg / 1000.0) * 100L : 0L);
            long weeklyRentMinor = dailyRentMinor * 7L;
            if (_trade.PortLockerOpen && weeklyRentMinor > 0L)
                LockerWeeklyRentSummarySnapshot = $"7d Rent: ~{weeklyRentMinor / 100.0:0.00}cr";
            // Cargo that stays aboard needs no locker, so a new one is not the first thing to press. What is bought at a port
            // without the ship does.
            bool staysAboard = _trade.StaysAboardText.Length > 0;
            if (_openLockerBtn != null)
                _openLockerBtn.gameObject.SetActive(!_trade.PortLockerOpen && !_trade.PortLockerUnread && (!staysAboard || _trade.IsShipElsewhere));
            if (_lockerDebtsBtn != null)
                _lockerDebtsBtn.gameObject.SetActive(HasLockerArrearsWarning);
            if (_lockerSearchInput != null)
                _lockerSearchInput.gameObject.SetActive(_trade.PortLockerOpen);

            if (_lockerStatusText != null)
            {
                if (_trade.PortLockerOpen)
                {
                    string venueLbl = string.IsNullOrEmpty(_trade.PortLockerVenue)
                        ? "PORT"
                        : _trade.PortLockerVenue.ToUpperInvariant();
                    string lockTag = _trade.ShipHoldCharterLocked && !staysAboard ? "  <color=#FFCC66>[CHARTER HOLD: SELL ONLY]</color>" : string.Empty;
                    string valTag = lkVal.TotalEstValueMinor > 0
                        ? $"  ·  <color=#66EECC><b>Est. Value ~{Math.Round(lkVal.TotalEstValueMinor / 100.0):0}cr</b></color>"
                        : string.Empty;
                    string rent7Tag = weeklyRentMinor > 0L
                        ? $" · <color=#AADDFF>7d Rent ~{weeklyRentMinor / 100.0:0.00}cr</color>"
                        : string.Empty;
                    string arrearsTag = lkVal.HasArrears
                        ? $"  <color=#FF7777><b>[ARREARS DUE: {MushProtocol.EscapeUnityRichText(lkVal.ArrearsText)}]</b></color>"
                        : $" · Arrears {MushProtocol.EscapeUnityRichText(_trade.PortLockerArrearsText)}";
                    _lockerStatusText.text =
                        $"<color=#55FFAA><b>PORT LOCKER ({MushProtocol.EscapeUnityRichText(venueLbl)})</b></color>  ·  " +
                        $"{_trade.PortLockerMassKg / 1000f:0.0}/{_trade.PortLockerMassLimitKg / 1000f:0} t  ·  " +
                        $"Rent {_trade.PortLockerRateText}/d{rent7Tag}{arrearsTag}{valTag}{lockTag}";
                }
                else if (_trade.PortLockerUnread)
                {
                    _lockerStatusText.text = $"<color=#FFDD66>{TacSimTradeAndShipState.LockerUnreadText}</color>";
                }
                else
                {
                    _lockerStatusText.text = $"<color=#FFDD66><b>PORT LOCKER NOT OPEN</b></color> — {TacSimReference.Constant("locker_kg") / 1000} t / {TacSimReference.Constant("locker_l") / 1000} m³ port vault ({(TacSimReference.Constant("locker_minor_per_t_day") / 100.0).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture)}cr/t per IC day)";
                }
            }

            ClearChildren(_lockerHoldListRoot);
            ClearChildren(_lockerVaultListRoot);
            _lockerBulkStowCmds.Clear();
            _lockerBulkLoadCmds.Clear();
            _lockerStowAllBtn = null;
            _lockerStowAllBtnLbl = null;
            _lockerLoadAllBtn = null;
            _lockerLoadAllBtnLbl = null;
            VisibleLockerFilteredHoldCount = 0;
            VisibleLockerFilteredVaultCount = 0;
            var vaultSb = new System.Text.StringBuilder();
            string q = (_lockerSearchQuery ?? string.Empty).Trim();

            if (_lockerHoldListRoot != null)
            {
                var holdHeaderRow = CreatePanel(_lockerHoldListRoot, "HoldTransferHeaderRow", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
                holdHeaderRow.AddComponent<LayoutElement>().preferredHeight = 24f;
                var hTitle = CreateText(holdHeaderRow.transform, $"SHIP HOLD ({_trade.CargoLots.Count} lots)", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.92f, 1f));
                SetRect(hTitle.rectTransform, Vector2.zero, Vector2.one, new Vector2(2f, 0f), new Vector2(-170f, 0f));
                if (staysAboard)
                {
                    var why = CreateText(_lockerHoldListRoot, _trade.StaysAboardText, 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(1f, 0.80f, 0.40f));
                    why.name = "StaysAboard";
                    why.supportRichText = false;
                    why.gameObject.AddComponent<LayoutElement>().preferredHeight = 44f;
                }

                long remLockerMassKg = _trade.PortLockerMassLimitKg > 0 ? Math.Max(0L, _trade.PortLockerMassLimitKg - _trade.PortLockerMassKg) : long.MaxValue;
                long remLockerVolL = _trade.PortLockerVolumeLimitL > 0 ? Math.Max(0L, _trade.PortLockerVolumeLimitL - _trade.PortLockerVolumeL) : long.MaxValue;
                int stowFitTonnes = 0;

                int totalHoldLots = _trade.CargoLots.Count + _trade.SupplyLots.Count;
                for (int i = 0; i < totalHoldLots; i++)
                {
                    var lot = i < _trade.CargoLots.Count ? _trade.CargoLots[i] : _trade.SupplyLots[i - _trade.CargoLots.Count];
                    if (!string.IsNullOrEmpty(q) &&
                        (lot.Label == null || lot.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) &&
                        (lot.GoodId == null || lot.GoodId.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0))
                    {
                        continue;
                    }
                    VisibleLockerFilteredHoldCount++;
                    string moveCmd = TacSimTradeAndShipState.FormatVaultMoveCommand(_trade.ShipHoldVaultId, _trade.PortLockerVaultId, lot.GoodId, lot.MovableQuantity);
                    bool canMove = !_trade.IsRunOut && !IsTurnaroundBlocked && _trade.PortLockerOpen && !_trade.ShipHoldCharterLocked && !staysAboard && !string.IsNullOrEmpty(moveCmd);

                    if (!lot.IsSupply && lot.Quantity > 0 && !staysAboard && _trade.PortLockerOpen && _trade.ShipHoldVaultId > 0 && _trade.PortLockerVaultId > 0)
                    {
                        long unitMassKg = lot.TotalMassKg > 0 ? Math.Max(1L, lot.TotalMassKg / lot.Quantity) : 1000L;
                        long unitVolL = lot.TotalVolumeL > 0 ? Math.Max(0L, lot.TotalVolumeL / lot.Quantity) : 0L;
                        int fitByMass = remLockerMassKg == long.MaxValue ? lot.MovableQuantity : (int)Math.Min(lot.MovableQuantity, remLockerMassKg / unitMassKg);
                        int fitByVol = (remLockerVolL == long.MaxValue || unitVolL <= 0) ? lot.MovableQuantity : (int)Math.Min(lot.MovableQuantity, remLockerVolL / unitVolL);
                        int fitQty = Math.Max(0, Math.Min(fitByMass, fitByVol));
                        if (fitQty > 0)
                        {
                            string bulkCmd = TacSimTradeAndShipState.FormatVaultMoveCommand(_trade.ShipHoldVaultId, _trade.PortLockerVaultId, lot.GoodId, fitQty);
                            if (!string.IsNullOrEmpty(bulkCmd))
                            {
                                _lockerBulkStowCmds.Add(bulkCmd);
                                if (remLockerMassKg != long.MaxValue) remLockerMassKg = Math.Max(0L, remLockerMassKg - unitMassKg * fitQty);
                                if (remLockerVolL != long.MaxValue && unitVolL > 0) remLockerVolL = Math.Max(0L, remLockerVolL - unitVolL * fitQty);
                                stowFitTonnes += (int)Math.Round((unitMassKg * fitQty) / 1000.0);
                            }
                        }
                    }

                    var row = CreatePanel(_lockerHoldListRoot, $"HoldTransfer_{lot.GoodId}", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.06f, 0.13f, 0.21f, 0.94f));
                    row.AddComponent<LayoutElement>().preferredHeight = 32f;
                    string unitWord = TacSimFeedWords.UnitWord(lot.Unit);
                    string bidPart = lot.BidHere != null ? $" · {SellsHere(lot, unitWord)}" : string.Empty;
                    var lbl = CreateText(row.transform, $"{MushProtocol.EscapeUnityRichText(lot.Label)} · {TacSimFeedWords.Amount(lot.Quantity, lot.Unit)}{bidPart}", 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    // The sale stands where the stash button would be, or beside it.
                    float right = staysAboard ? -6f : -116f;
                    Action sell = null;
                    var sellBtn = CreateButton(row.transform, "SELL", new Color(0.66f, 0.42f, 0.10f), () => sell?.Invoke());
                    sell = DrawSell(sellBtn, lot);
                    SetRect(sellBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(right - 106f, 3f), new Vector2(right, -3f));
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2((sellBtn.gameObject.activeSelf ? right - 106f : right) - 2f, 0f));
                    if (staysAboard) continue;
                    string stashLabel = lot.MovableQuantity <= 0 ? "SEALED" : lot.MovableQuantity < lot.Quantity ? $"STASH {lot.MovableQuantity} ->" : "STASH ->";
                    var btn = CreateButton(row.transform, stashLabel, canMove ? new Color(0.14f, 0.50f, 0.36f) : new Color(0.22f, 0.26f, 0.30f), () =>
                    {
                        if (canMove) Transfer(moveCmd);
                    });
                    btn.interactable = canMove;
                    SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-112f, 3f), new Vector2(-6f, -3f));
                }

                bool canBulkStow = !_trade.IsRunOut && !IsTurnaroundBlocked && _trade.PortLockerOpen && !_trade.ShipHoldCharterLocked && !staysAboard && _lockerBulkStowCmds.Count > 0;
                string stowAllLabel = _trade.ShipHoldCharterLocked
                    ? "CHARTER LOCKED"
                    : (_lockerBulkStowCmds.Count > 0 ? $"STOW ALL ({_lockerBulkStowCmds.Count} · {stowFitTonnes}t) ->" : "NOTHING TO STOW");
                _lockerStowAllBtn = CreateButton(holdHeaderRow.transform, stowAllLabel, canBulkStow ? new Color(0.14f, 0.52f, 0.38f) : new Color(0.24f, 0.26f, 0.30f), () =>
                {
                    TriggerLockerStowAllForTests();
                });
                _lockerStowAllBtn.interactable = canBulkStow;
                _lockerStowAllBtnLbl = _lockerStowAllBtn.GetComponentInChildren<Text>();
                if (_lockerStowAllBtnLbl != null) _lockerStowAllBtnLbl.fontSize = 9;
                SetRect(_lockerStowAllBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-166f, 1f), new Vector2(-2f, -1f));
                _lockerStowAllBtn.gameObject.SetActive(_trade.PortLockerOpen && VisibleLockerFilteredHoldCount > 0 && !staysAboard);
            }

            if (_lockerVaultListRoot != null)
            {
                var vaultHeaderRow = CreatePanel(_lockerVaultListRoot, "LockerTransferHeaderRow", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
                vaultHeaderRow.AddComponent<LayoutElement>().preferredHeight = 24f;
                string lotsText = _trade.PortLockerUnread ? "not known" : $"{_trade.PortLockerItems.Count} lots";
                var lTitle = CreateText(vaultHeaderRow.transform, $"PORT LOCKER ({lotsText})", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.96f, 0.78f));
                SetRect(lTitle.rectTransform, Vector2.zero, Vector2.one, new Vector2(2f, 0f), new Vector2(-170f, 0f));

                long holdMaxKg = _trade.HoldMassLimitTonnes > 0 ? _trade.HoldMassLimitTonnes * 1000L : 0L;
                long holdUsedKg = _trade.HoldMassTonnes * 1000L;
                long remHoldMassKg = holdMaxKg > 0 ? Math.Max(0L, holdMaxKg - holdUsedKg) : long.MaxValue;
                int loadFitTonnes = 0;

                _lockerDirectSellBtns.Clear();
                for (int i = 0; i < _trade.PortLockerItems.Count; i++)
                {
                    var lot = _trade.PortLockerItems[i];
                    if (!string.IsNullOrEmpty(q) &&
                        (lot.Label == null || lot.Label.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) &&
                        (lot.GoodId == null || lot.GoodId.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0))
                    {
                        continue;
                    }
                    VisibleLockerFilteredVaultCount++;
                    string valSuffix = string.Empty;
                    if (lkVal.ByGoodId != null && lkVal.ByGoodId.TryGetValue(lot.GoodId, out var lotVal) && lotVal.EstValueMinor > 0)
                    {
                        string portBit = !string.IsNullOrEmpty(lotVal.BestPortName) ? $" @ {lotVal.BestPortName}" : string.Empty;
                        valSuffix = $" · ~{Math.Round(lotVal.EstValueMinor / 100.0):0}cr{portBit}";
                    }
                    string rowText = $"{lot.Label} · {TacSimFeedWords.Amount(lot.Quantity, lot.Unit)}{valSuffix}";
                    if (vaultSb.Length > 0) vaultSb.Append("\n");
                    vaultSb.Append(rowText);

                    string moveCmd = TacSimTradeAndShipState.FormatVaultMoveCommand(_trade.PortLockerVaultId, _trade.ShipHoldVaultId, lot.GoodId, lot.MovableQuantity);
                    bool canMove = !_trade.IsRunOut && !IsTurnaroundBlocked && _trade.PortLockerOpen && !string.IsNullOrEmpty(moveCmd);

                    if (lot.Quantity > 0 && _trade.PortLockerOpen && _trade.ShipHoldVaultId > 0 && _trade.PortLockerVaultId > 0)
                    {
                        long unitMassKg = lot.TotalMassKg > 0 ? Math.Max(1L, lot.TotalMassKg / lot.Quantity) : 1000L;
                        int fitQty = remHoldMassKg == long.MaxValue ? lot.MovableQuantity : (int)Math.Min(lot.MovableQuantity, remHoldMassKg / unitMassKg);
                        if (fitQty > 0)
                        {
                            string bulkCmd = TacSimTradeAndShipState.FormatVaultMoveCommand(_trade.PortLockerVaultId, _trade.ShipHoldVaultId, lot.GoodId, fitQty);
                            if (!string.IsNullOrEmpty(bulkCmd))
                            {
                                _lockerBulkLoadCmds.Add(bulkCmd);
                                if (remHoldMassKg != long.MaxValue) remHoldMassKg = Math.Max(0L, remHoldMassKg - unitMassKg * fitQty);
                                loadFitTonnes += (int)Math.Round((unitMassKg * fitQty) / 1000.0);
                            }
                        }
                    }

                    var row = CreatePanel(_lockerVaultListRoot, $"LockerTransfer_{lot.GoodId}", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.06f, 0.16f, 0.19f, 0.94f));
                    row.AddComponent<LayoutElement>().preferredHeight = 32f;
                    var localBid = FindLocalFundedBidForLockerGood(lot.GoodId, lot.Label);
                    // A port house buys only from a docked hold: only a player's own bid takes goods from the locker.
                    bool canDirectSell = !IsTurnaroundBlocked && _trade.PortLockerOpen && _trade.PortLockerVaultId > 0UL &&
                        localBid != null && localBid.IsPersonal && lot.SellableQuantity > 0;
                    var lbl = CreateText(row.transform, rowText, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                    SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(canDirectSell ? -224f : -118f, 0f));
                    if (canDirectSell)
                    {
                        string sellCmd = TacSimTradeAndShipState.FormatOneClickSellCommand(localBid.ListingId, lot.SellableQuantity, sellAll: !TacSimTradeAndShipState.IsPartGood(lot.GoodId), fromVaultId: _trade.PortLockerVaultId);
                        var sellBtn = CreateButton(row.transform, "SELL LOCKER", new Color(0.56f, 0.34f, 0.14f), () =>
                        {
                            Transfer(sellCmd);
                        });
                        sellBtn.interactable = !_trade.IsRunOut;
                        SetRect(sellBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-218f, 3f), new Vector2(-116f, -3f));
                        if (!string.IsNullOrEmpty(lot.GoodId)) _lockerDirectSellBtns[lot.GoodId] = sellBtn;
                    }
                    string loadLabel = lot.MovableQuantity <= 0 ? "SEALED" : lot.MovableQuantity < lot.Quantity ? $"<- LOAD {lot.MovableQuantity}" : "<- LOAD";
                    var btn = CreateButton(row.transform, loadLabel, canMove ? new Color(0.14f, 0.48f, 0.58f) : new Color(0.22f, 0.26f, 0.30f), () =>
                    {
                        if (canMove) Transfer(moveCmd);
                    });
                    btn.interactable = canMove;
                    SetRect(btn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-112f, 3f), new Vector2(-6f, -3f));
                }

                bool canBulkLoad = !_trade.IsRunOut && !IsTurnaroundBlocked && _trade.PortLockerOpen && _lockerBulkLoadCmds.Count > 0;
                string loadAllLabel = _lockerBulkLoadCmds.Count > 0 ? $"<- LOAD ALL ({_lockerBulkLoadCmds.Count} · {loadFitTonnes}t)" : "NOTHING TO LOAD";
                _lockerLoadAllBtn = CreateButton(vaultHeaderRow.transform, loadAllLabel, canBulkLoad ? new Color(0.14f, 0.48f, 0.60f) : new Color(0.24f, 0.26f, 0.30f), () =>
                {
                    TriggerLockerLoadAllForTests();
                });
                _lockerLoadAllBtn.interactable = canBulkLoad;
                _lockerLoadAllBtnLbl = _lockerLoadAllBtn.GetComponentInChildren<Text>();
                if (_lockerLoadAllBtnLbl != null) _lockerLoadAllBtnLbl.fontSize = 9;
                SetRect(_lockerLoadAllBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-166f, 1f), new Vector2(-2f, -1f));
                _lockerLoadAllBtn.gameObject.SetActive(_trade.PortLockerOpen && VisibleLockerFilteredVaultCount > 0);
            }
            LockerVaultRowsSnapshot = vaultSb.ToString();
        }

        private static void ClearChildren(Transform root)
        {
            if (root == null) return;
            for (int i = root.childCount - 1; i >= 0; i--)
                UnityEngine.Object.DestroyImmediate(root.GetChild(i).gameObject);
        }

        public bool ClickHoldCrateSegment(int index)
        {
            if (index < 0 || index >= HoldCrateSegmentCount || index >= _cratePool.Count)
                return false;
            var seg = _cratePool[index];
            if (seg == null || !seg.Root.activeSelf || string.IsNullOrEmpty(seg.GoodId))
                return false;
            seg.OnClick?.Invoke();
            return true;
        }

        private readonly TacSimSecondPress _twice = new TacSimSecondPress();

        private static List<string> Buys(params string[] commands) => new List<string>(Array.FindAll(commands, command => !string.IsNullOrEmpty(command)));
        private List<string> FuelBuys => Buys(_lastTurnaroundPlan.HasFuelBuy ? _lastTurnaroundPlan.FuelBuyCommand : null);
        private List<string> StoresBuys => Buys(_lastTurnaroundPlan.HasStoresBuy ? _lastTurnaroundPlan.StoresBuyCommand : null);
        private List<string> AllBuys => Buys(
            _lastTurnaroundPlan.HasFuelBuy ? _lastTurnaroundPlan.FuelBuyCommand : null,
            _lastTurnaroundPlan.HasStoresBuy ? _lastTurnaroundPlan.StoresBuyCommand : null);

        /// <summary>The first press shows the total, and the second one buys (Q-53-7).</summary>
        private bool BuySupplies(List<string> buys, long totalMinor, Text label)
        {
            string sends = string.Join("\n", buys);
            if (_trade.AreSuppliesOut(sends)) return false;
            if (!_twice.PressToPay(sends, FormatCredits(totalMinor), label)) return true;
            OnTurnaroundCommandsRequested?.Invoke(buys);
            _trade.NoteTradeSent(sends);
            RefreshTurnaroundBar();
            return true;
        }

        private void DrawSupplies(List<string> buys, long totalMinor, Button button, Text label)
        {
            string sends = string.Join("\n", buys);
            button.interactable = !_trade.AreSuppliesOut(sends);
            if (button.interactable) _twice.RedrawnToPay(sends, FormatCredits(totalMinor), label);
            else label.text = TacSimHudController.SentLabel;
        }

        public bool TriggerTurnaroundFuel()
        {
            if (IsTurnaroundBlocked || !_hasTurnaroundPlan) return false;
            if (_lastTurnaroundPlan.HasFuelBuy && !string.IsNullOrEmpty(_lastTurnaroundPlan.FuelBuyCommand))
                return BuySupplies(FuelBuys, _lastTurnaroundPlan.FuelBuy.CostMinor, _turnaroundFuelBtnLbl);
            if (_lastTurnaroundPlan.FuelMissingTonnes > 0)
            {
                SetOpen(false);
                OnOpenExchangeRequested?.Invoke();
                return true;
            }
            return false;
        }

        public bool TriggerTurnaroundStores()
        {
            if (IsTurnaroundBlocked || !_hasTurnaroundPlan) return false;
            if (_lastTurnaroundPlan.HasStoresBuy && !string.IsNullOrEmpty(_lastTurnaroundPlan.StoresBuyCommand))
                return BuySupplies(StoresBuys, _lastTurnaroundPlan.StoresBuy.CostMinor, _turnaroundStoresBtnLbl);
            if (_lastTurnaroundPlan.StoresMissingDays > 0)
            {
                SetOpen(false);
                OnOpenExchangeRequested?.Invoke();
                return true;
            }
            return false;
        }

        public bool TriggerTurnaroundAll()
        {
            if (IsTurnaroundBlocked || !_hasTurnaroundPlan) return false;
            if (AllBuys.Count > 0) return BuySupplies(AllBuys, _lastTurnaroundPlan.TotalCostMinor, _turnaroundAllBtnLbl);
            if (!_lastTurnaroundPlan.BothSuppliesReady)
            {
                SetOpen(false);
                OnOpenExchangeRequested?.Invoke();
                return true;
            }
            return false;
        }

        private void RefreshHoldBayCrateBar()
        {
            HoldCrateSegmentCount = 0;
            if (_trade == null || _crateTrackRoot == null) return;

            var cargoLots = _trade.CargoLots;
            int lotCount = cargoLots != null ? cargoLots.Count : 0;
            long maxKg = Math.Max(1000L, _trade.HoldMassLimitTonnes * 1000L);
            long usedKg = _trade.HoldMassKg;
            int pct = Mathf.Clamp(Mathf.RoundToInt((float)usedKg / maxKg * 100f), 0, 100);

            if (_crateBarSummaryText != null)
            {
                _crateBarSummaryText.text = lotCount > 0
                    ? $"<color=#66DDFF><b>HOLD BAY:</b></color> {usedKg / 1000.0:0.0}/{_trade.HoldMassLimitTonnes}t ({pct}% · {lotCount} {(lotCount == 1 ? "lot" : "lots")})"
                    : $"<color=#66DDFF><b>HOLD BAY:</b></color> 0/{_trade.HoldMassLimitTonnes}t (Empty)";
            }

            if (lotCount == 0)
            {
                for (int i = 0; i < _cratePool.Count; i++)
                    _cratePool[i].Root.SetActive(false);
                if (_crateEmptyTextGo != null) _crateEmptyTextGo.SetActive(true);
                return;
            }

            if (_crateEmptyTextGo != null) _crateEmptyTextGo.SetActive(false);

            float cursor = 0f;
            int activeIdx = 0;
            for (int i = 0; i < cargoLots.Count && cursor < 0.995f; i++)
            {
                var lot = cargoLots[i];
                if (lot == null || lot.Quantity <= 0) continue;
                long lotKg = lot.TotalMassKg > 0 ? lot.TotalMassKg : Math.Max(1000L, (long)lot.Quantity * 1000L);
                float frac = Mathf.Clamp((float)lotKg / maxKg, 0.06f, 1f - cursor);
                float x0 = cursor;
                float x1 = Mathf.Min(1f, cursor + frac);
                cursor = x1;

                var seg = GetOrCreateCrateSegment(activeIdx++);
                seg.GoodId = lot.GoodId;
                seg.Root.name = $"HoldCrate_{lot.GoodId}";
                SetRect(seg.Rect, new Vector2(x0, 0f), new Vector2(x1, 1f), new Vector2(1f, 1f), new Vector2(-1f, -1f));

                // Not the tint of the icon: a bought icon has none, and the crate would be white under white words.
                TacSimUiTheme.NormalizeCommodityIconFamily(lot.GoodId, out var tint);
                bool isSel = !string.IsNullOrEmpty(_selectedGoodId) &&
                    string.Equals(lot.GoodId, _selectedGoodId, StringComparison.OrdinalIgnoreCase);
                seg.Background.color = isSel
                    ? new Color(tint.r * 0.68f, tint.g * 0.68f, tint.b * 0.68f, 0.95f)
                    : new Color(tint.r * 0.45f, tint.g * 0.45f, tint.b * 0.45f, 0.88f);

                string shortLbl = !string.IsNullOrEmpty(lot.Label) ? lot.Label : lot.GoodId;
                if (shortLbl.Length > 14) shortLbl = shortLbl.Substring(0, 12) + "…";
                seg.Label.text = frac >= 0.14f ? $"{shortLbl} ×{lot.Quantity}" : $"×{lot.Quantity}";

                string capturedId = lot.GoodId;
                seg.OnClick = () =>
                {
                    if (_activeFilter != InventoryCategoryFilter.All && _activeFilter != InventoryCategoryFilter.Cargo)
                        SelectCategoryFilter(InventoryCategoryFilter.All);
                    SelectItemByGoodId(capturedId);
                };
                if (!seg.Root.activeSelf) seg.Root.SetActive(true);
            }

            HoldCrateSegmentCount = activeIdx;
            for (int i = activeIdx; i < _cratePool.Count; i++)
                _cratePool[i].Root.SetActive(false);
        }

        private PooledCrateSegment GetOrCreateCrateSegment(int index)
        {
            while (_cratePool.Count <= index)
            {
                var go = new GameObject($"PooledHoldCrate_{_cratePool.Count}", typeof(RectTransform), typeof(Image), typeof(Button));
                go.transform.SetParent(_crateTrackRoot, false);
                var img = go.GetComponent<Image>();
                var btn = go.GetComponent<Button>();
                btn.targetGraphic = img;
                var seg = new PooledCrateSegment
                {
                    Root = go,
                    Rect = go.GetComponent<RectTransform>(),
                    Background = img,
                    Button = btn
                };
                btn.onClick.AddListener(() => seg.OnClick?.Invoke());
                seg.Label = CreateText(go.transform, string.Empty, 10, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
                seg.Label.raycastTarget = false;
                seg.Label.horizontalOverflow = HorizontalWrapMode.Overflow;
                SetRect(seg.Label.rectTransform, Vector2.zero, Vector2.one, new Vector2(3f, 0f), new Vector2(-3f, 0f));
                go.SetActive(false);
                _cratePool.Add(seg);
            }
            return _cratePool[index];
        }

        private void RefreshTurnaroundBar()
        {
            if (_trade == null)
            {
                _hasTurnaroundPlan = false;
                return;
            }
            if (IsTurnaroundBlocked)
            {
                _hasTurnaroundPlan = false;
                if (_turnaroundStatusText != null)
                {
                    _turnaroundStatusText.text = IsHullWrecked
                        ? "<color=#FF6655><b>[HULL WRECKED]</b></color> Turnaround offline"
                        : (IsDockingActive
                            ? "<color=#66DDFF><b>[DOCKING]</b></color> Turnaround unavailable"
                            : "<color=#FFCC66><b>[UNDER WAY]</b></color> Turnaround unavailable");
                }
                if (_turnaroundFuelBtn != null) _turnaroundFuelBtn.gameObject.SetActive(false);
                if (_turnaroundStoresBtn != null) _turnaroundStoresBtn.gameObject.SetActive(false);
                if (_turnaroundAllBtn != null) _turnaroundAllBtn.gameObject.SetActive(false);
                return;
            }
            _lastTurnaroundPlan = _trade.ComputeDockedTurnaroundPlan();
            _hasTurnaroundPlan = true;
            var p = _lastTurnaroundPlan;

            if (_turnaroundStatusText != null)
            {
                if (p.BothSuppliesReady)
                {
                    _turnaroundStatusText.text = "<color=#55EE99><b>✓ FUEL & STORES READY</b></color>";
                }
                else
                {
                    var parts = new List<string>(2);
                    if (p.FuelMissingTonnes > 0) parts.Add($"Fuel -{p.FuelMissingTonnes}t");
                    if (p.StoresMissingDays > 0) parts.Add($"Stores -{p.StoresMissingDays}d");
                    _turnaroundStatusText.text = $"<color=#FFCC66><b>TURNAROUND:</b></color> {string.Join(" · ", parts)}";
                }
            }

            if (_turnaroundFuelBtn != null)
            {
                bool showFuel = p.FuelMissingTonnes > 0;
                _turnaroundFuelBtn.gameObject.SetActive(showFuel);
                if (showFuel && _turnaroundFuelBtnLbl != null)
                {
                    _turnaroundFuelBtnLbl.text = p.HasFuelBuy
                        ? $"FUEL +{p.FuelBuy.BuyQuantity}t ({FormatCredits(p.FuelBuy.CostMinor)})"
                        : $"FUEL (-{p.FuelMissingTonnes}t · EXCHANGE)";
                    DrawSupplies(FuelBuys, p.FuelBuy.CostMinor, _turnaroundFuelBtn, _turnaroundFuelBtnLbl);
                }
            }

            if (_turnaroundStoresBtn != null)
            {
                bool showStores = p.StoresMissingDays > 0;
                _turnaroundStoresBtn.gameObject.SetActive(showStores);
                if (showStores && _turnaroundStoresBtnLbl != null)
                {
                    _turnaroundStoresBtnLbl.text = p.HasStoresBuy
                        ? $"STORES +{p.StoresBuy.BuyQuantity}d ({FormatCredits(p.StoresBuy.CostMinor)})"
                        : $"STORES (-{p.StoresMissingDays}d · EXCHANGE)";
                    DrawSupplies(StoresBuys, p.StoresBuy.CostMinor, _turnaroundStoresBtn, _turnaroundStoresBtnLbl);
                }
            }

            if (_turnaroundAllBtn != null)
            {
                bool showAll = p.CanBuyAll;
                _turnaroundAllBtn.gameObject.SetActive(showAll);
                if (showAll && _turnaroundAllBtnLbl != null)
                {
                    _turnaroundAllBtnLbl.text = $"TURNAROUND ALL ({FormatCredits(p.TotalCostMinor)})";
                    DrawSupplies(AllBuys, p.TotalCostMinor, _turnaroundAllBtn, _turnaroundAllBtnLbl);
                }
            }
        }

        private void RefreshInspectorPane(HoldCargoLot lot)
        {
            InspectorRefiningSummarySnapshot = string.Empty;
            if (_inspectorOpenWorksBtn != null) _inspectorOpenWorksBtn.gameObject.SetActive(false);
            if (lot == null)
            {
                if (_inspectorTitleText != null) _inspectorTitleText.text = "NO ITEM SELECTED";
                if (_inspectorSubtitleText != null) _inspectorSubtitleText.text = "Stow cargo or supplies to inspect weight, volume, cost paid, and cross-port offers.";
                if (_inspectorNoteText != null) _inspectorNoteText.text = string.Empty;
                if (_inspectorWeightSpaceText != null) _inspectorWeightSpaceText.text = "<color=#66DDFF><b>WEIGHT & SPACE</b></color>\n—";
                if (_inspectorCostBasisText != null) _inspectorCostBasisText.text = "<color=#77FFBB><b>WHAT YOU PAID</b></color>\n—";
                if (_inspectorIconImg != null) _inspectorIconImg.sprite = null;
                HideAllOfferRows("Select an item on the left to view daily published port offers.");
                return;
            }

            var iconSprite = TacSimUiTheme.GetCommodityIcon(lot.GoodId, out var iconTint);
            if (_inspectorIconImg != null)
            {
                _inspectorIconImg.sprite = iconSprite;
                _inspectorIconImg.color = iconTint;
            }

            string safeTitle = MushProtocol.EscapeUnityRichText((lot.Label ?? lot.GoodId).ToUpperInvariant());
            string unitWord = ShortUnit(lot.Unit);
            if (_inspectorTitleText != null)
                _inspectorTitleText.text = $"{safeTitle}   <color=#77FFBB>×{(unitWord == "d" ? $"{lot.Quantity} d" : MushProtocol.EscapeUnityRichText(TacSimFeedWords.Amount(lot.Quantity, lot.Unit)))}</color>";

            if (_inspectorSubtitleText != null)
            {
                string stowLabel = FormatStowageLabel(lot.Stowage);
                _inspectorSubtitleText.text = $"Category: <b>{MushProtocol.EscapeUnityRichText(lot.Category ?? "trade")}</b>  ·  Compartment: <b>{stowLabel}</b>  ·  Code: <color=#99B8CC>{MushProtocol.EscapeUnityRichText(lot.GoodId)}</color>";
            }

            if (_inspectorNoteText != null)
            {
                _inspectorNoteText.text = string.IsNullOrWhiteSpace(lot.Note)
                    ? "<color=#88A8BC>Standard belt trade commodity.</color>"
                    : MushProtocol.EscapeUnityRichText(lot.Note);
            }

            // Weight & Space breakdown
            if (_inspectorWeightSpaceText != null)
            {
                float holdMassPct = (!lot.IsSupply && _trade.HoldMassLimitTonnes > 0)
                    ? Mathf.Clamp((lot.TotalMassKg / 1000f) / _trade.HoldMassLimitTonnes * 100f, 0f, 100f)
                    : 0f;
                float holdVolPct = (!lot.IsSupply && _trade.HoldVolumeLimitM3 > 0f)
                    ? Mathf.Clamp((lot.TotalVolumeL / 1000f) / _trade.HoldVolumeLimitM3 * 100f, 0f, 100f)
                    : 0f;
                string shareLine = lot.IsSupply
                    ? (lot.Stowage == "stow.propellant"
                        ? $"Tank Share: <b>{(_trade.TankLimitTonnes > 0 ? (lot.Quantity * 100f / _trade.TankLimitTonnes) : 0f):0.0}%</b> of {_trade.TankLimitTonnes}t"
                        : $"Locker Share: <b>{(_trade.StoresLimitCrewDays > 0 ? (lot.Quantity * 100f / _trade.StoresLimitCrewDays) : 0f):0.0}%</b> of {_trade.StoresLimitCrewDays}d")
                    : $"Hold Share: <b>{holdMassPct:0.0}%</b> mass · <b>{holdVolPct:0.0}%</b> vol";

                _inspectorWeightSpaceText.text =
                    "<color=#66DDFF><b>WEIGHT & SPACE</b></color>\n" +
                    $"Per {MushProtocol.EscapeUnityRichText(unitWord)}: <b>{FormatMass(lot.UnitMassKg)}</b> · <b>{FormatVolume(lot.UnitVolumeL)}</b>\n" +
                    $"Stack ({lot.Quantity}): <b>{FormatMass(lot.TotalMassKg)}</b> · <b>{FormatVolume(lot.TotalVolumeL)}</b>\n" +
                    shareLine;
            }

            // Cost basis ("what you paid") + best port P/L summary
            if (_inspectorCostBasisText != null)
            {
                var csb = new StringBuilder(220);
                csb.Append("<color=#77FFBB><b>WHAT YOU PAID (COST BASIS)</b></color>\n");
                if (lot.UnitCostMinor.HasValue && lot.AvgCostMinor.HasValue)
                {
                    string srcTag = lot.CostSource == "mined"
                        ? "<color=#FFCC66>[MINED]</color>"
                        : (lot.CostSource == "mixed" ? "<color=#88CCFF>[MIXED]</color>" : "<color=#77FFBB>[PURCHASED]</color>");
                    string avgStr = !string.IsNullOrEmpty(lot.AvgCostText) ? lot.AvgCostText : FormatCredits(lot.AvgCostMinor.Value);
                    long totVal = lot.TotalCostMinor ?? (lot.AvgCostMinor.Value * lot.Quantity);
                    string totStr = !string.IsNullOrEmpty(lot.TotalCostText) ? lot.TotalCostText : FormatCredits(totVal);
                    csb.AppendFormat("Avg Paid: <b>{0}/{1}</b>  {2}\n", MushProtocol.EscapeUnityRichText(avgStr), MushProtocol.EscapeUnityRichText(unitWord), srcTag);
                    csb.AppendFormat("Total Paid: <b>{0}</b>\n", MushProtocol.EscapeUnityRichText(totStr));
                }
                else
                {
                    csb.Append($"Avg Paid: <color=#AABBCC>Cost {_trade.NoCostWords(lot)}</color>\n");
                    if (lot.ReferenceMinor > 0)
                        csb.AppendFormat("Ref Value: <color=#AABBCC>~{0}/{1}</color>\n", FormatCredits(lot.ReferenceMinor), MushProtocol.EscapeUnityRichText(unitWord));
                }

                if (_trade.TryGetBestBulletinBid(lot.GoodId, out var bestBid, qty: lot.Quantity) && bestBid.BestBidMinor.HasValue)
                {
                    int wanted = Math.Min(lot.Quantity, bestBid.BidQuantity);
                    long estRev = bestBid.BestBidMinor.Value * wanted;
                    if (lot.UnitCostMinor.HasValue)
                    {
                        long plTotal = (bestBid.BestBidMinor.Value - lot.UnitCostMinor.Value) * wanted;
                        string plCol = plTotal >= 0 ? "#66FF99" : "#FF8877";
                        string sign = plTotal >= 0 ? "+" : "";
                        csb.AppendFormat("Best Offer: <b>{0}</b> (<color={1}><b>{2}{3}</b></color>)",
                            MushProtocol.EscapeUnityRichText(bestBid.PortName),
                            plCol,
                            sign,
                            FormatCredits(plTotal));
                    }
                    else
                    {
                        csb.AppendFormat("Best Offer: <b>{0}</b> ({1} est.)",
                            MushProtocol.EscapeUnityRichText(bestBid.PortName),
                            FormatCredits(estRev));
                    }
                }
                if (_trade.TryEvaluateCargoRefiningOpportunity(lot.GoodId, lot.Quantity, out var refOpp))
                {
                    InspectorRefiningSummarySnapshot = refOpp.SummaryText;
                    csb.Append("\n");
                    csb.AppendFormat("<color=#FFCC66><b>{0}</b></color>", MushProtocol.EscapeUnityRichText(refOpp.SummaryText));
                    if (_inspectorOpenWorksBtn != null && refOpp.ValueAddMinor > 0)
                    {
                        _inspectorOpenWorksBtn.gameObject.SetActive(true);
                        if (_inspectorOpenWorksBtnLbl != null)
                            _inspectorOpenWorksBtnLbl.text = "WORKS";
                    }
                }
                _inspectorCostBasisText.text = csb.ToString();
            }

            // Daily Published Port Offers Table
            if (_offersHeaderText != null)
            {
                _offersHeaderText.text = $"PORT OFFERS FOR {safeTitle}  <color=#AABBCC>— {MushProtocol.EscapeUnityRichText(_trade.FormatBulletinAgeSummary())}</color>";
            }

            var quotes = _trade.GetBulletinQuotesForGood(lot.GoodId);
            if (quotes == null || quotes.Count == 0)
            {
                HideAllOfferRows($"No public port bids or asks published for {lot.Label ?? lot.GoodId} in the latest daily bulletin.");
                return;
            }

            if (_emptyOffersRow != null) _emptyOffersRow.SetActive(false);
            VisiblePortOfferCount = quotes.Count;
            for (int i = 0; i < quotes.Count; i++)
            {
                var q = quotes[i];
                var row = GetOrCreateOfferRow(i);
                row.Root.name = $"PortOffer_{q.Venue}";
                row.Background.color = q.IsCurrentPort
                    ? new Color(0.10f, 0.22f, 0.30f, 0.96f)
                    : (q.BestBidMinor.HasValue ? new Color(0.06f, 0.14f, 0.18f, 0.94f) : new Color(0.05f, 0.09f, 0.15f, 0.92f));

                string hereBadge = q.IsCurrentPort ? " <color=#55EEFF><b>[HERE]</b></color>" : string.Empty;
                string bidPart = q.BestBidMinor.HasValue && q.BidQuantity > 0
                    ? $"<color=#77FFBB><b>BID {MushProtocol.EscapeUnityRichText(q.BestBidText)}</b></color> <color=#99B8CC>({q.BidQuantity} wanted)</color>"
                    : "<color=#6E8394>No public bid</color>";
                string askPart = q.BestAskMinor.HasValue && q.AskQuantity > 0
                    ? $"  |  <color=#88CCFF>ASK {MushProtocol.EscapeUnityRichText(q.BestAskText)}</color> <color=#99B8CC>({q.AskQuantity})</color>"
                    : string.Empty;

                string plPart = string.Empty;
                if (q.BestBidMinor.HasValue && q.BidQuantity > 0 && lot.UnitCostMinor.HasValue)
                {
                    long deltaUnit = q.BestBidMinor.Value - lot.UnitCostMinor.Value;
                    int sellable = Mathf.Min(lot.Quantity, q.BidQuantity);
                    long deltaTotal = deltaUnit * sellable;
                    string col = deltaUnit >= 0 ? "#66FF99" : "#FF8877";
                    string sign = deltaUnit >= 0 ? "+" : "";
                    plPart = $"  ·  <color={col}><b>{sign}{FormatCredits(deltaUnit)}/{MushProtocol.EscapeUnityRichText(unitWord)} ({sign}{FormatCredits(deltaTotal)})</b></color>";
                }

                row.PortInfoText.text = $"<b>{MushProtocol.EscapeUnityRichText(q.PortName)}</b>{hereBadge}\n{bidPart}{plPart}{askPart}";

                bool canSellHere = q.IsCurrentPort && q.BestBidMinor.HasValue && q.BidQuantity > 0;
                if (canSellHere)
                {
                    row.ActionLabel.text = "SELL HERE";
                    TacSimUiTheme.ApplyButtonChrome(row.ActionButton.GetComponent<Image>(), row.ActionButton, new Color(0.58f, 0.38f, 0.10f));
                    string capturedGood = lot.GoodId;
                    row.OnClick = () =>
                    {
                        SetOpen(false);
                        OnSellAtCurrentPortRequested?.Invoke(capturedGood);
                    };
                }
                else
                {
                    row.ActionLabel.text = q.IsCurrentPort ? "EXCHANGE" : "PLOT COURSE";
                    TacSimUiTheme.ApplyButtonChrome(row.ActionButton.GetComponent<Image>(), row.ActionButton, new Color(0.14f, 0.42f, 0.56f));
                    string capturedPort = !string.IsNullOrEmpty(q.PortId) ? q.PortId : q.Venue;
                    bool isCur = q.IsCurrentPort;
                    row.OnClick = () =>
                    {
                        SetOpen(false);
                        if (isCur) OnOpenExchangeRequested?.Invoke();
                        else OnPlotCourseRequested?.Invoke(capturedPort);
                    };
                }

                if (!row.Root.activeSelf) row.Root.SetActive(true);
            }
            for (int i = quotes.Count; i < _offerPool.Count; i++)
            {
                if (_offerPool[i].Root.activeSelf) _offerPool[i].Root.SetActive(false);
            }
        }

        private void HideAllOfferRows(string message)
        {
            VisiblePortOfferCount = 0;
            for (int i = 0; i < _offerPool.Count; i++)
                _offerPool[i].Root.SetActive(false);
            if (_emptyOffersRow != null)
            {
                _emptyOffersRow.SetActive(true);
                if (_emptyOffersText != null) _emptyOffersText.text = message;
            }
        }

        private PooledInventoryCard GetOrCreateItemCard(int index)
        {
            while (_itemPool.Count <= index)
            {
                var card = CreatePanel(_itemsContentRoot, $"PooledInvItem_{_itemPool.Count}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.05f, 0.11f, 0.17f, 0.95f));
                var le = card.AddComponent<LayoutElement>();
                le.minHeight = 62f;
                le.preferredHeight = 62f;
                le.flexibleHeight = 0f;

                var slot = new PooledInventoryCard
                {
                    Root = card,
                    Background = card.GetComponent<Image>()
                };
                var btn = card.AddComponent<Button>();
                btn.targetGraphic = slot.Background;
                btn.onClick.AddListener(() => slot.OnClick?.Invoke());
                slot.SelectButton = btn;

                var iconFrameGo = CreatePanel(card.transform, "IconFrame", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(8f, -22f), new Vector2(52f, 22f), new Color(0.09f, 0.17f, 0.26f, 0.96f));
                slot.IconFrame = iconFrameGo.GetComponent<Image>();
                TacSimUiTheme.ApplyItemFrameChrome(slot.IconFrame, slot.IconFrame.color);
                slot.IconFrame.raycastTarget = false;

                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(iconFrameGo.transform, false);
                slot.IconImage = iconGo.GetComponent<Image>();
                slot.IconImage.raycastTarget = false;
                SetRect(slot.IconImage.rectTransform, Vector2.zero, Vector2.one, new Vector2(5f, 5f), new Vector2(-5f, -5f));

                slot.TitleText = CreateText(card.transform, string.Empty, 13, FontStyle.Bold, TextAnchor.UpperLeft, Color.white);
                slot.TitleText.supportRichText = true;
                slot.TitleText.resizeTextForBestFit = true;
                slot.TitleText.resizeTextMinSize = 9;
                slot.TitleText.resizeTextMaxSize = 13;
                slot.TitleText.raycastTarget = false;
                SetRect(slot.TitleText.rectTransform, new Vector2(0f, 0.52f), new Vector2(1f, 1f), new Vector2(60f, 0f), new Vector2(-74f, -6f));

                slot.MetaText = CreateText(card.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.LowerLeft, new Color(0.76f, 0.88f, 0.96f));
                slot.MetaText.supportRichText = true;
                slot.MetaText.raycastTarget = false;
                SetRect(slot.MetaText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.54f), new Vector2(60f, 6f), new Vector2(-74f, 0f));

                slot.QtyBadgeText = CreateText(card.transform, string.Empty, 12, FontStyle.Bold, TextAnchor.MiddleRight, new Color(0.55f, 0.98f, 0.80f));
                slot.QtyBadgeText.supportRichText = true;
                slot.QtyBadgeText.raycastTarget = false;
                SetRect(slot.QtyBadgeText.rectTransform, new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-70f, 4f), new Vector2(-10f, -4f));

                slot.SellButton = CreateButton(card.transform, "SELL", new Color(0.66f, 0.42f, 0.10f), () => slot.OnSell?.Invoke());
                SetRect(slot.SellButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-162f, 12f), new Vector2(-68f, -12f));
                slot.SellButton.gameObject.SetActive(false);

                card.SetActive(false);
                _itemPool.Add(slot);
            }
            return _itemPool[index];
        }

        private PooledPortOfferRow GetOrCreateOfferRow(int index)
        {
            while (_offerPool.Count <= index)
            {
                var row = CreatePanel(_offersContentRoot, $"PooledOffer_{_offerPool.Count}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.06f, 0.13f, 0.18f, 0.94f));
                var le = row.AddComponent<LayoutElement>();
                le.minHeight = 46f;
                le.preferredHeight = 46f;
                le.flexibleHeight = 0f;

                var slot = new PooledPortOfferRow
                {
                    Root = row,
                    Background = row.GetComponent<Image>()
                };

                slot.PortInfoText = CreateText(row.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                slot.PortInfoText.supportRichText = true;
                SetRect(slot.PortInfoText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 2f), new Vector2(-118f, -2f));

                slot.ActionButton = CreateButton(row.transform, "PLOT COURSE", new Color(0.14f, 0.42f, 0.56f), () => slot.OnClick?.Invoke());
                SetRect(slot.ActionButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-110f, 6f), new Vector2(-8f, -6f));
                slot.ActionLabel = slot.ActionButton.GetComponentInChildren<Text>();
                if (slot.ActionLabel != null) slot.ActionLabel.fontSize = 11;

                row.SetActive(false);
                _offerPool.Add(slot);
            }
            return _offerPool[index];
        }

        private static bool MatchesCategoryFilter(HoldCargoLot item, InventoryCategoryFilter filter)
        {
            if (item == null || item.Quantity <= 0) return false;
            switch (filter)
            {
                case InventoryCategoryFilter.All:
                    return true;
                case InventoryCategoryFilter.Supplies:
                    return item.IsSupply || item.Stowage == "stow.propellant" || item.Stowage == "stow.provisions";
                case InventoryCategoryFilter.Ores:
                    return item.Stowage == "stow.ore" || (item.GoodId != null && item.GoodId.EndsWith("_ore", StringComparison.OrdinalIgnoreCase));
                case InventoryCategoryFilter.PartsAmmo:
                    return string.Equals(item.Category, "part", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(item.Category, "munitions", StringComparison.OrdinalIgnoreCase) ||
                           (item.GoodId != null && (item.GoodId.StartsWith("ammo_", StringComparison.OrdinalIgnoreCase) || item.GoodId.Contains(".part.")));
                case InventoryCategoryFilter.Cargo:
                    return !item.IsSupply && item.Stowage != "stow.propellant" && item.Stowage != "stow.provisions";
                default:
                    return true;
            }
        }

        private string FormatCompactCost(HoldCargoLot lot)
        {
            if (lot.CostSource == "mined")
                return "<color=#FFCC66>Mined (0cr)</color>";
            if (lot.UnitCostMinor.HasValue)
            {
                string avgStr = !string.IsNullOrEmpty(lot.AvgCostText) ? lot.AvgCostText : FormatCredits(lot.AvgCostMinor.Value);
                return $"<color=#A8E8C8>Paid {MushProtocol.EscapeUnityRichText(avgStr)}/{MushProtocol.EscapeUnityRichText(ShortUnit(lot.Unit))}</color>";
            }
            return $"<color=#8096A8>Cost {_trade.NoCostWords(lot)}</color>";
        }

        private string FormatCompactBestSpread(HoldCargoLot lot)
        {
            if (lot.BidHere != null) return $"  ·  {SellsHere(lot, ShortUnit(lot.Unit))}";
            if (_trade == null || !_trade.TryGetBestBulletinBid(lot.GoodId, out var bestBid, qty: lot.Quantity) || !bestBid.BestBidMinor.HasValue)
                return string.Empty;
            if (lot.UnitCostMinor.HasValue)
            {
                long delta = bestBid.BestBidMinor.Value - lot.UnitCostMinor.Value;
                string col = delta >= 0 ? "#66FF99" : "#FF8877";
                string sign = delta >= 0 ? "+" : "";
                return $"  ·  <color={col}>{sign}{FormatCredits(delta)} @ {MushProtocol.EscapeUnityRichText(bestBid.PortName)}</color>";
            }
            return $"  ·  <color=#77FFBB>{MushProtocol.EscapeUnityRichText(bestBid.BestBidText)} @ {MushProtocol.EscapeUnityRichText(bestBid.PortName)}</color>";
        }

        private static string ShortUnit(string unit)
        {
            if (string.IsNullOrWhiteSpace(unit)) return "u";
            if (string.Equals(unit, "crew_day", StringComparison.OrdinalIgnoreCase)) return "d";
            return unit;
        }

        private static string FormatMass(long kg)
        {
            if (kg >= 1000) return $"{kg / 1000.0:0.0} t";
            return $"{kg} kg";
        }

        private static string FormatVolume(long liters)
        {
            if (liters >= 100) return $"{liters / 1000.0:0.0} m³";
            return $"{liters} L";
        }

        private static string FormatCredits(long minor)
        {
            return $"{minor / 100.0:0.00}cr";
        }

        private static string FormatStowageLabel(string stowage)
        {
            if (stowage == "stow.ore") return "Ore Hopper / Bulk";
            if (stowage == "stow.propellant") return "Reaction Tank";
            if (stowage == "stow.provisions") return "Provisions Locker";
            return "Cargo Hold";
        }

        private void BuildGaugeCell(Transform parent, int index, string title, string initialVal, Color barColor, out Image fillImg, out Text labelText)
        {
            float w = 0.25f;
            var cell = CreatePanel(parent, $"InvGauge_{index}", new Vector2(index * w, 0f), new Vector2((index + 1) * w, 1f), new Vector2(6f, 6f), new Vector2(-6f, -6f), new Color(0.03f, 0.06f, 0.10f, 0.94f));
            var t = CreateText(cell.transform, title, 10, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.68f, 0.84f, 0.94f));
            SetRect(t.rectTransform, new Vector2(0f, 0.56f), new Vector2(0.55f, 1f), new Vector2(8f, 0f), new Vector2(0f, -3f));

            labelText = CreateText(cell.transform, initialVal, 11, FontStyle.Bold, TextAnchor.UpperRight, Color.white);
            SetRect(labelText.rectTransform, new Vector2(0.45f, 0.56f), new Vector2(1f, 1f), new Vector2(0f, 0f), new Vector2(-8f, -3f));

            var track = CreatePanel(cell.transform, "Track", new Vector2(0f, 0.12f), new Vector2(1f, 0.44f), new Vector2(8f, 0f), new Vector2(-8f, 0f), new Color(0.08f, 0.13f, 0.19f, 0.96f));
            var fillGo = new GameObject("Fill", typeof(RectTransform), typeof(Image));
            fillGo.transform.SetParent(track.transform, false);
            fillImg = fillGo.GetComponent<Image>();
            TacSimUiTheme.ApplyBarFillChrome(fillImg, barColor);
            SetRect(fillImg.rectTransform, Vector2.zero, new Vector2(0f, 1f), Vector2.zero, Vector2.zero);
        }

        private static void SetGauge(Image fill, Text label, float current, float limit, string text)
        {
            if (label != null) label.text = text;
            if (fill != null)
            {
                float frac = limit > 0f ? Mathf.Clamp01(current / limit) : 0f;
                fill.rectTransform.anchorMax = new Vector2(frac, 1f);
            }
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
            TacSimUiTheme.ApplyPanelChrome(go.GetComponent<Image>(), bg);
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
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject($"Btn_{label}", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg);
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 1f), new Vector2(-4f, -1f));
            return btn;
        }

        private long EstimateLotBestValueMinor(HoldCargoLot lot) =>
            _trade == null ? 0L : _trade.EstimateCargoLotBestSaleMinor(lot, out _);

        private long EstimateLotNetProfitMinor(HoldCargoLot lot) =>
            _trade?.EstimateCargoLotNetProfitMinor(lot) ?? long.MinValue;

        private int CompareInventoryLots(HoldCargoLot a, HoldCargoLot b, InventorySortMode mode)
        {
            switch (mode)
            {
                case InventorySortMode.Value:
                {
                    int cmp = EstimateLotBestValueMinor(b).CompareTo(EstimateLotBestValueMinor(a));
                    if (cmp != 0) return cmp;
                    break;
                }
                case InventorySortMode.Profit:
                {
                    int cmp = EstimateLotNetProfitMinor(b).CompareTo(EstimateLotNetProfitMinor(a));
                    if (cmp != 0) return cmp;
                    break;
                }
                case InventorySortMode.Mass:
                {
                    int cmp = b.TotalMassKg.CompareTo(a.TotalMassKg);
                    if (cmp != 0) return cmp;
                    break;
                }
            }
            return string.Compare(a.Label ?? a.GoodId, b.Label ?? b.GoodId, StringComparison.OrdinalIgnoreCase);
        }

        private void RefreshPortfolioSummaryBar()
        {
            if (_portfolioBarGo == null || _trade == null) return;
            var p = _trade.ComputeCargoPortfolioSummary();
            bool ofLocker = _lockerViewOpen && _trade.PortLockerOpen;
            _payouts = _trade.PortPayouts(ofLocker ? _trade.PortLockerItems : _trade.CargoLots);
            bool show = p.LotCount > 0 || (ofLocker && _payouts.Count > 0);
            _portfolioBarGo.SetActive(show);
            float bodyTop = show ? -258f : -196f;
            if (_splitBodyRt != null) _splitBodyRt.offsetMax = new Vector2(-16f, bodyTop);
            if (_lockerBodyRt != null) _lockerBodyRt.offsetMax = new Vector2(-16f, bodyTop);
            if (!show) return;

            // A plain list, the nearest first: the pilot weighs the way and the fuel.
            _lockerPayoutText.gameObject.SetActive(ofLocker);
            _lockerPayoutText.text = string.Join("  ·  ", _payouts.ConvertAll(port => port.Words));
            for (int i = 0; i < _payoutBtns.Count; i++)
            {
                bool any = !ofLocker && i < _payouts.Count;
                _payoutBtns[i].gameObject.SetActive(any);
                if (!any) continue;
                _payoutBtns[i].interactable = !IsHullWrecked && !IsDockingActive && _payouts[i].FlightSecs != 0.0;
                _payoutBtns[i].GetComponentInChildren<Text>().text = _payouts[i].Words;
            }
            string payouts = _payouts.Count > 0
                ? $" · What the ports pay for {(ofLocker ? "this locker" : "this cargo")}, before fuel. The flight is with a full hold{(ofLocker ? string.Empty : ". Press one to plot the course")}:"
                : string.Empty;

            var sb = new StringBuilder(160);
            sb.Append("<color=#66DDFF><b>PORTFOLIO:</b></color> ");
            if (p.LotCount == 0)
                sb.Append("no cargo aboard");
            else if (p.HasCostBasis)
                sb.Append($"Paid <b>{FormatCredits(p.TotalCostBasisMinor)}</b>");
            else
                sb.Append($"{p.TotalTonnes}t cargo");
            if (p.EstimatedBestMarketValueMinor > 0)
                sb.Append($" · Est. Best Value <b>{FormatCredits(p.EstimatedBestMarketValueMinor)}</b>");
            if (p.HasNetPnl)
            {
                string col = p.EstimatedNetPnlMinor >= 0 ? "#66FF99" : "#FF8877";
                string sign = p.EstimatedNetPnlMinor >= 0 ? "+" : "";
                sb.Append($" · Net <color={col}><b>{sign}{FormatCredits(p.EstimatedNetPnlMinor)}</b></color>");
            }
            if (p.UnknownCostLotCount > 0)
                sb.Append($" · <color=#AABBCC>Cost unknown for {p.UnknownCostLotCount} of {p.LotCount}</color>");
            sb.Append(payouts);
            _portfolioSummaryText.text = sb.ToString();
        }

        private InputField CreateInputField(Transform parent, string placeholder, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var go = CreatePanel(parent, "InputField", aMin, aMax, oMin, oMax, new Color(0.06f, 0.11f, 0.17f, 0.96f));
            TacSimUiTheme.ApplyInputChrome(go.GetComponent<Image>(), new Color(0.06f, 0.11f, 0.17f, 0.96f));
            var field = TacSimTextFields.AddTo(go);
            var ph = CreateText(go.transform, placeholder, 11, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.55f, 0.68f, 0.78f));
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 1f), new Vector2(-6f, -1f));
            var txt = CreateText(go.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            txt.supportRichText = false;
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 1f), new Vector2(-6f, -1f));
            field.placeholder = ph;
            field.textComponent = txt;
            return field;
        }

        private static void SetRect(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = oMin;
            rt.offsetMax = oMax;
        }
    }
}
