using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The Sailing tab of the trade terminal.</summary>
    public sealed partial class TacSimHudController
    {
        private readonly List<Image> _destPortImages = new List<Image>();
        private readonly List<Text> _destPortTexts = new List<Text>();

        /// <summary>The most ports that the strip of the sailing desk has room for.</summary>
        private const int MostPortButtons = 16;
        private const float PortStripHeight = 40f;
        /// <summary>How many ports stand beside each other when each shows what it is under its name.</summary>
        private const int PortsInRow = 5;
        private RectTransform _sailingPortStripRect;
        /// <summary>How far the rows under the ports lie below their usual place: for more rows of ports, and for the quest.</summary>
        private float _sailingRowsShift;
        /// <summary>The ports on the strip, from the left. None while nobody has said which she can clear for.</summary>
        public IReadOnlyList<TacSimDestination> SailingPorts { get; private set; } = new List<TacSimDestination>();

        private Text _sailingPlanOutputText;
        private GameObject _sailingOrdersCardsPanel;
        private RectTransform _sailingOrdersCardsRt;
        /// <summary>The filed plan: a row for it, and one for each step.</summary>
        private TacSimActRows _sailingPlanRows;
        private Button _sailingTopLoopBtn;
        private Text _sailingTopLoopBtnLbl;
        private TacSimTradeAndShipState.BulletinCommoditySpreadRow _cachedTopSailingLoop;
        private bool _hasTopSailingLoop;
        private Button _sailingBackhaulBtn;
        private Text _sailingBackhaulBtnLbl;
        private TacSimTradeAndShipState.DestinationBackhaulBrief _cachedDestBackhaul;
        private bool _hasDestBackhaul;
        private RectTransform _sailingOrderCardsContent;

        public Button SailingLegActionButtonForTests => _sailingLegActionBtn;
        internal TacSimActRows SailingPlanRowsForTests => _sailingPlanRows;
        public string TopBulletinLoopLabelSnapshot => _sailingTopLoopBtnLbl != null ? _sailingTopLoopBtnLbl.text : string.Empty;
        public bool IsTopBulletinLoopInteractable => _sailingTopLoopBtn != null && _sailingTopLoopBtn.gameObject.activeSelf && _sailingTopLoopBtn.interactable;
        public bool TriggerQueueTopBulletinLoopForTests() => TriggerQueueTopBulletinLoop();
        public string SailingBackhaulSummarySnapshot { get; private set; } = string.Empty;
        public bool IsSailingBackhaulButtonVisible => _sailingBackhaulBtn != null && _sailingBackhaulBtn.gameObject.activeSelf;
        public bool IsSailingBackhaulButtonInteractable => _sailingBackhaulBtn != null && _sailingBackhaulBtn.gameObject.activeSelf && _sailingBackhaulBtn.interactable;
        public string SailingBackhaulButtonLabelSnapshot => _sailingBackhaulBtnLbl != null ? _sailingBackhaulBtnLbl.text : string.Empty;
        public bool TriggerQueueDestinationBackhaulForTests() => TriggerQueueDestinationBackhaul();
        public bool TriggerQueueSailingOrderLegForTests(
            string action,
            string goodSlug = null,
            int qty = 1,
            string qtyMode = "count",
            int priceLimitMajor = 0,
            string shortPolicy = "partial",
            string destPortId = null,
            string via = null,
            int awaitRigSlot = 0,
            int awaitUntilIcHours = 0)
        {
            string cmd = TacSimEconomyParsers.FormatSailingOrderLegCommand(
                action, goodSlug, qty, qtyMode, priceLimitMajor, shortPolicy, destPortId, via, awaitRigSlot, awaitUntilIcHours);
            return !string.IsNullOrEmpty(cmd) && FileStep(cmd);
        }
        private GameObject _sailingQuestBanner;
        private Image _sailingQuestBannerImg;
        private Image _sailingQuestAccentImg;
        private Text _sailingQuestBannerText;
        private Button _sailingExchangeJumpBtn;
        private Text _sailingExchangeJumpBtnLbl;
        private bool _sailingExchangeJumpIsStepAshore;
        private bool _sailingExchangeJumpIsRecoverRig;
        private Button _sailingQuestActionBtn;
        private Text _sailingQuestActionBtnLbl;
        private enum SailingQuestActionMode { SelectPort, StepAshore, OpenExchange, TurnInNow, Wayfinder, RecoverRig }
        private SailingQuestActionMode _sailingActionMode;
        private string _sailingTurnInCmd = string.Empty;
        private RectTransform _sailingOrderRow1Rect;
        private RectTransform _sailingOrderRow2Rect;
        private RectTransform _sailingOrderRow3Rect;
        private RectTransform _sailingLegPreviewRect;
        private GameObject _sailingLegPreviewStrip;
        private Image _sailingLegPreviewBg;
        private Text _sailingLegPreviewLabel;
        private Button _sailingLegClampBtn;
        private Text _sailingLegClampBtnLbl;
        private Button _sailingLegActionBtn;
        private Text _sailingLegActionBtnLbl;
        private Button _sailingLegGoodBtn;
        private Text _sailingLegGoodBtnLbl;
        private Button _sailingLegQtyModeBtn;
        private Text _sailingLegQtyModeBtnLbl;
        private InputField _sailingLegQtyInput;
        private InputField _sailingLegLimitInput;
        private Button _sailingLegQueueBtn;
        private Text _sailingLegQueueBtnLbl;
        private bool _sailingLegIsBuy = true;
        private string _sailingLegAction = "buy";
        private string _sailingLegSavedQtyText = "10";
        private string _sailingLegSavedAwaitHoursText = string.Empty;
        private int _sailingAwaitRigSlot;
        private int _sailingAwaitUntilHours;
        private int _sailingDepartAtIndex;
        /// <summary>When the departure of the leg builder is to be there: null for the soonest, a span, or an empty text for the hour that is typed.</summary>
        private string _sailingLegArrive;
        private InputField _sailingLegHourInput;
        private string _sailingDepartAtCustom = string.Empty;
        private string _sailingDepartUntilCustom = string.Empty;
        /// <summary>The port that was picked for the departure of the leg builder, and nothing for the one of the desk.</summary>
        private string _sailingLegDest = string.Empty;
        private Button _sailingLegDestBtn;
        private Text _sailingLegDestBtnLbl;
        private string _sailingDepartViaOverride;
        private Button _sailingThrottleBtn;
        private Text _sailingThrottleLbl;
        private Button _sailingArriveBtn;
        private Text _sailingArriveLbl;
        private InputField _sailingHourInput;
        private int _sailingLegGoodIndex;
        private string _sailingLegQtyMode = "count";
        private int _sailingLegClampQty;
        private string _sailingLegPreviewCmd = string.Empty;
        private static readonly int[] SailingAwaitHourPresets = { 0, 12, 24, 48, 72 };
        // Review B-90: Only real shipped goods from `crates/tacsim/content/market/goods.json`.
        private static readonly string[] SailingLegGoods =
        {
            "metals", "volatiles", "structural_alloys", "industrial_parts",
            "carbon_feedstock", "instrument_boards", "propellant", "provisions",
            "carbon_ore", "metal_ore", "ice_ore"
        };
        private RectTransform _sailingOutputViewportRect;
        private RectTransform _sailingTextScrollViewportRect;
        private Button _sailingViaToggleBtn;
        private Text _sailingViaToggleLbl;
        private Button _sailingPlanBtn;
        private Button _sailingUndockBtn;
        private Text _sailingUndockBtnLbl;
        private string _sailingUndockRest;
        private Button _sailingDepartBtn;
        private Text _sailingDepartBtnLbl;
        private Button _sailingQuickTopUpBtn;
        private Text _sailingQuickTopUpLbl;
        private bool _sailingQuickTopUpIsStepAshore;
        private bool _hasSailingQuickTopUpPlan;
        private RouteSupplyTopUpPlan _sailingQuickTopUpPlan;
        public bool IsSailingQuestBannerVisible => _sailingQuestBanner != null && _sailingQuestBanner.activeSelf;
        public string SailingQuestBannerText => _sailingQuestBannerText != null ? _sailingQuestBannerText.text : string.Empty;
        public string SailingOutputSnapshot => _sailingPlanOutputText != null ? _sailingPlanOutputText.text : string.Empty;
        public bool IsSailingViaToggleVisible => _sailingViaToggleBtn != null && _sailingViaToggleBtn.gameObject.activeSelf;
        public string SailingViaToggleLabelSnapshot => _sailingViaToggleLbl != null ? _sailingViaToggleLbl.text : string.Empty;
        public void ToggleSailingViaModeForTests() => NextSailingWay();
        public bool IsSailingThrottleShown => _sailingThrottleBtn != null && _sailingThrottleBtn.gameObject.activeSelf;
        public string SailingThrottleLabelSnapshot => _sailingThrottleLbl != null ? _sailingThrottleLbl.text : string.Empty;
        public void TriggerSailingThrottleForTests() => _sailingThrottleBtn.onClick.Invoke();
        public void TriggerSailingArrivalForTests() => _sailingArriveBtn.onClick.Invoke();
        public void TypeSailingHourForTests(string hour) => _sailingHourInput.text = hour;
        public bool IsSailingArrivalShown => _sailingArriveBtn != null && _sailingArriveBtn.gameObject.activeSelf;
        public bool IsSailingHourShown => _sailingHourInput != null && _sailingHourInput.gameObject.activeSelf;
        public string SailingArrivalLabelSnapshot => _sailingArriveLbl != null ? _sailingArriveLbl.text : string.Empty;
        public void TriggerSailingUndockForTests() => _sailingUndockBtn.onClick.Invoke();
        public void TriggerSailingQueueDepartForTests() => _sailingDepartBtn.onClick.Invoke();
        public bool IsSailingUndockShown => _sailingUndockBtn != null && _sailingUndockBtn.gameObject.activeSelf;
        public bool IsSailingUndockInteractable => _sailingUndockBtn != null && _sailingUndockBtn.interactable;
        public string SailingUndockLabelSnapshot => _sailingUndockBtnLbl != null ? _sailingUndockBtnLbl.text : string.Empty;
        public bool IsSailingQueueDepartInteractable => _sailingDepartBtn != null && _sailingDepartBtn.interactable;
        public string SailingQueueDepartLabelSnapshot => _sailingDepartBtnLbl != null ? _sailingDepartBtnLbl.text : string.Empty;
        public bool IsSailingLegPreviewVisible => _sailingLegPreviewStrip != null && _sailingLegPreviewStrip.activeSelf;
        public string SailingLegPreviewSummarySnapshot => _sailingLegPreviewLabel != null ? _sailingLegPreviewLabel.text : string.Empty;
        public string SailingLegPreviewCommandSnapshot => _sailingLegPreviewCmd;
        public int SailingLegClampQtySnapshot => _sailingLegClampQty;
        public bool IsSailingLegClampVisible => _sailingLegClampBtn != null && _sailingLegClampBtn.gameObject.activeSelf;
        public string SailingLegClampLabelSnapshot => _sailingLegClampBtnLbl != null ? _sailingLegClampBtnLbl.text : string.Empty;
        public bool IsSailingLegQueueInteractable => _sailingLegQueueBtn != null && _sailingLegQueueBtn.interactable;
        public string SailingLegQueueButtonLabelSnapshot => _sailingLegQueueBtnLbl != null ? _sailingLegQueueBtnLbl.text : string.Empty;
        public void SetSailingAwaitLegForTests(int rigSlot = 0, int untilIcHours = 0)
        {
            _sailingLegAction = "await";
            _sailingLegIsBuy = false;
            _sailingAwaitRigSlot = Mathf.Clamp(rigSlot, 0, TacSimEconomyParsers.MaxBayRigSlots);
            _sailingAwaitUntilHours = untilIcHours > 0
                ? Mathf.Clamp(untilIcHours, 1, TacSimEconomyParsers.MaxAwaitRigIcHours)
                : 0;
            if (_sailingLegQtyInput != null)
                _sailingLegQtyInput.text = _sailingAwaitUntilHours > 0
                    ? _sailingAwaitUntilHours.ToString(CultureInfo.InvariantCulture)
                    : string.Empty;
            RefreshSailingLegPreview();
        }
        public void SetSailingDepartLegForTests(
            string destPort,
            string departAt = "",
            string departUntil = "",
            string arrive = null,
            string via = null)
        {
            _sailingLegAction = "depart";
            _sailingLegIsBuy = false;
            _sailingLegDest = (destPort ?? string.Empty).Trim().ToLowerInvariant();
            _sailingDepartAtCustom = (departAt ?? string.Empty).Trim();
            _sailingDepartUntilCustom = (departUntil ?? string.Empty).Trim();
            _sailingDepartViaOverride = via;
            bool byTheClock = arrive?.IndexOf(':') > 0;
            _sailingLegArrive = byTheClock ? string.Empty : arrive;
            if (byTheClock) _sailingLegHourInput.text = arrive;
            if (_sailingLegQtyInput != null) _sailingLegQtyInput.text = _sailingDepartAtCustom;
            if (_sailingLegLimitInput != null) _sailingLegLimitInput.text = _sailingDepartUntilCustom;
            RefreshSailingLegPreview();
        }
        public void SetSailingLegDraftForTests(bool isBuy, string goodSlug, int qty, string qtyMode = "count", int priceLimitMajor = 0)
        {
            _sailingLegIsBuy = isBuy;
            _sailingLegAction = isBuy ? "buy" : "sell";
            if (!string.IsNullOrWhiteSpace(goodSlug))
            {
                string want = goodSlug.Trim().ToLowerInvariant();
                for (int i = 0; i < SailingLegGoods.Length; i++)
                {
                    if (string.Equals(SailingLegGoods[i], want, StringComparison.OrdinalIgnoreCase))
                    {
                        _sailingLegGoodIndex = i;
                        break;
                    }
                }
            }
            _sailingLegQtyMode = string.IsNullOrWhiteSpace(qtyMode) ? "count" : qtyMode.Trim().ToLowerInvariant();
            if (_sailingLegQtyInput != null && qty > 0)
                _sailingLegQtyInput.text = qty.ToString(CultureInfo.InvariantCulture);
            if (_sailingLegLimitInput != null)
                _sailingLegLimitInput.text = priceLimitMajor > 0 ? priceLimitMajor.ToString(CultureInfo.InvariantCulture) : string.Empty;
            RefreshSailingLegPreview();
        }
        public bool TriggerClampSailingLegQtyForTests()
        {
            if (_sailingLegClampQty <= 0) return false;
            _sailingLegQtyMode = "count";
            if (_sailingLegQtyInput != null)
                _sailingLegQtyInput.text = _sailingLegClampQty.ToString(CultureInfo.InvariantCulture);
            RefreshSailingLegPreview();
            return true;
        }
        public bool TriggerQueueCustomSailingLegForTests()
        {
            string command = _sailingLegPreviewCmd;
            if (string.IsNullOrEmpty(command) || !FileStep(command)) return false;
            // The next departure begins with the soonest arrival again. One that waits for its second press keeps its own.
            if (_sailingLegAction == "depart" && !TacSimSecondPress.Asks(command)) _sailingLegArrive = null;
            RefreshSailingLegPreview();
            return true;
        }
        public Color SailingUndockColorSnapshot =>
            _sailingUndockBtn != null && _sailingUndockBtn.GetComponent<Image>() != null
                ? _sailingUndockBtn.GetComponent<Image>().color
                : Color.clear;
        public bool IsSailingQuickTopUpVisible => _sailingQuickTopUpBtn != null && _sailingQuickTopUpBtn.gameObject.activeSelf;
        public string SailingQuickTopUpLabelSnapshot => _sailingQuickTopUpLbl != null ? _sailingQuickTopUpLbl.text : string.Empty;
        public bool TriggerSailingQuickTopUpForTests() => TriggerSailingQuickTopUp();
        public string SailingPreflightSummarySnapshot { get; private set; } = string.Empty;
        public bool IsSailingExchangeJumpVisible => _sailingExchangeJumpBtn != null && _sailingExchangeJumpBtn.gameObject.activeSelf;
        public string SailingExchangeJumpLabelForTests => _sailingExchangeJumpBtnLbl != null ? _sailingExchangeJumpBtnLbl.text : string.Empty;
        public string SailingQuestActionLabelSnapshot => _sailingQuestActionBtnLbl != null ? _sailingQuestActionBtnLbl.text : string.Empty;
        public Color SailingQuestBannerAccentColorSnapshot => _sailingQuestAccentImg != null ? _sailingQuestAccentImg.color : Color.clear;
        public Color SailingQuestActionColorSnapshot =>
            _sailingQuestActionBtn != null && _sailingQuestActionBtn.GetComponent<Image>() != null
                ? _sailingQuestActionBtn.GetComponent<Image>().color
                : Color.clear;
        public int HighlightedQuestPortIndex { get; private set; } = -1;
        public string QuestHighlightedPortLabelSnapshot =>
            HighlightedQuestPortIndex >= 0 && HighlightedQuestPortIndex < _destPortTexts.Count && _destPortTexts[HighlightedQuestPortIndex] != null
                ? _destPortTexts[HighlightedQuestPortIndex].text
                : string.Empty;

        /// <summary>The place of a port on the strip, or -1.</summary>
        public int SailingPortIndex(string port)
        {
            for (int i = 0; i < SailingPorts.Count; i++)
                if (string.Equals(SailingPorts[i].Venue, port, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private string ResolveCurrentOriginPortForSailing()
        {
            if (!string.IsNullOrEmpty(_boundTradeState?.ActiveVenue))
                return _boundTradeState.ActiveVenue;
            if (!string.IsNullOrEmpty(_boundTradeState?.AboardDockedPortHint))
                return _boundTradeState.AboardDockedPortHint;
            return SolarMap?.CurrentFrame?.Vantage?.Port ?? string.Empty;
        }

        /// <summary>The next place on the way that a route to the port can take, and after the last one the fastest route again.</summary>
        private void NextSailingWay()
        {
            var ways = _boundTradeState?.Passages.Ports?.Find(port => port.Venue == SailTo)?.Via;
            if (ways == null) return;
            int now = ways.FindIndex(way => way.Id == SailVia);
            _boundTradeState.PreferredVia = now + 1 < ways.Count ? ways[now + 1].Id : null;
            RefreshSailingOutputBox();
        }

        /// <summary>An hour of the clock, or an empty text for one that is not typed yet. The other arrivals are spans, and null is the soonest.</summary>
        private static bool IsHour(string arrive) => arrive != null && !arrive.StartsWith("+", StringComparison.Ordinal);

        private static string TypedHour(InputField input) => TacSimOwnTime.TypedAsUtc(input.text, TacSimOwnTime.Now) ?? string.Empty;

        /// <summary>After the soonest come <paramref name="later"/>, then an hour that is typed, and then the soonest again.</summary>
        private static string NextArrival(IReadOnlyList<string> later, string now)
        {
            if (IsHour(now)) return null;
            int next = now == null ? 0 : later.ToList().IndexOf(now) + 1;
            return next < later.Count ? later[next] : string.Empty;
        }

        /// <summary>The arrivals of the voyage on the desk. They stand while the figures for another one of them are asked for.</summary>
        private List<TacSimArrival> _sailingArrivals = new List<TacSimArrival>();
        private string _sailingArrivalsOf;

        /// <summary>
        /// For a mining site whose leg home does not fit: the throttle that the server names, and then full thrust again. Any other
        /// throttle is typed.
        /// </summary>
        private void NextSailingThrottle()
        {
            if (_boundTradeState == null) return;
            _boundTradeState.Passages.Throttle = SailPassage.ThrottleThatFits ?? 1000;
            RefreshSailingOutputBox();
        }

        /// <summary>One press asks for one passage.</summary>
        private void NextSailingArrival()
        {
            if (_boundTradeState == null) return;
            var passages = _boundTradeState.Passages;
            passages.Arrive = NextArrival(_sailingArrivals.Where(row => row.Arrive != null).Select(row => row.Arrive).ToList(), passages.Arrive);
            if (IsHour(passages.Arrive)) passages.Arrive = TypedHour(_sailingHourInput);
            RefreshSailingOutputBox();
        }

        /// <summary>
        /// The arrivals to choose from, each with its fuel, its stores and its hour, and what a later one saves. Nothing when there is
        /// one alone, and then the soonest is the one. Plain text.
        /// </summary>
        private string DrawSailingArrivals(TacSimPassage passage)
        {
            var passages = _boundTradeState.Passages;
            string voyage = $"{SailTo} {SailVia}";
            if (passage.Tag != "[UNKNOWN]" || _sailingArrivalsOf != voyage) (_sailingArrivals, _sailingArrivalsOf) = (passage.Arrivals, voyage);
            bool any = _sailingArrivals.Count > 1 && !_boundTradeState.HasPassage;
            if (_sailingArrivals.Count == 1) passages.Arrive = null;
            string arrive = passages.Arrive;
            bool byTheClock = any && IsHour(arrive);
            _sailingArriveBtn.gameObject.SetActive(any);
            _sailingHourInput.gameObject.SetActive(byTheClock);
            _sailingArriveLbl.text = $"Arrive: {(byTheClock ? "At an hour" : TacSimArrival.SpanName(arrive))}";
            if (!any) return string.Empty;
            long now = TacSimOwnTime.Now;
            var lines = _sailingArrivals.Select(row => $"{(row.Arrive == arrive ? "* " : "   ")}{row.Words(now)}").ToList();
            string typed = _sailingHourInput.text.Trim();
            if (byTheClock) lines.Add(arrive.Length > 0 ? $"* At {typed} {(typed == arrive ? "UTC" : $"({arrive} UTC)")}" : "* At an hour: type it in your own time, such as 07:10. Until then she is there as soon as she can be.");
            var picked = _sailingArrivals.Find(row => row.Arrive == arrive);
            string saves = TacSimArrival.SavesWords(_sailingArrivals, picked?.IcSecs ?? passage.IcSecs, picked?.BurnT ?? passage.BurnT);
            if (saves.Length > 0) lines.Add(saves);
            return string.Join("\n", lines);
        }

        /// <summary>The button says itself that it waits for its second press: its question stands at the foot of the screen.</summary>
        private void SyncSailingUndockLabel()
        {
            if (_sailingUndockBtnLbl == null || _sailingUndockRest == null) return;
            bool asks = _boundTradeState != null && SailTo != null && TacSimSecondPress.Asks(SailingCommand("+ship/undock"));
            _sailingUndockBtnLbl.text = asks ? "Press Again to Leave" : _sailingUndockRest;
        }

        private string SailingCommand(string verb) => _boundTradeState.Passages.Command(verb, SailTo);

        private void SelectDestinationPort(string portCode)
        {
            if (_boundTradeState != null)
            {
                _boundTradeState.SelectedDestinationPort = portCode;
                _boundTradeState.PreferredVia = null;
            }
            RefreshDestinationPortButtons();
            // The text begins with what the port is, so it shows from its first line.
            if (_sailingPlanOutputText != null) _sailingPlanOutputText.rectTransform.anchoredPosition = Vector2.zero;
            RefreshSailingOutputBox();
            EconomyPanels?.RefreshJobsHaulReadiness(_boundTradeState);
        }

        private void RefreshDestinationPortButtons()
        {
            SailingPorts = _boundTradeState?.Passages.Ports ?? new List<TacSimDestination>();
            int selected = SailingPortIndex(SailTo);
            HighlightedQuestPortIndex = TryResolveSailingQuestDestination(out var quest) ? SailingPortIndex(quest.PortId) : -1;
            int count = Math.Min(SailingPorts.Count, _destPortImages.Count);
            int rows = SailingPorts.Any(port => port.About != null) ? (count + PortsInRow - 1) / PortsInRow : 1;
            int columns = rows > 1 ? PortsInRow : Math.Max(1, count);
            const float Gap = 4f;
            float height = rows > 1 ? 36f : PortStripHeight - 2f * Gap;
            for (int i = 0; i < _destPortImages.Count; i++)
            {
                bool shown = i < SailingPorts.Count;
                _destPortImages[i].gameObject.SetActive(shown);
                if (!shown) continue;
                _destPortImages[i].color = i == selected ? new Color(0.22f, 0.66f, 0.88f, 1f)
                    : i == HighlightedQuestPortIndex ? new Color(0.58f, 0.42f, 0.12f, 1f)
                    : new Color(0.13f, 0.24f, 0.35f, 0.92f);
                _destPortTexts[i].text = (i == HighlightedQuestPortIndex ? "[Q] " : string.Empty) + SailingPorts[i].Name
                    + (SailingPorts[i].About != null ? $"\n{SailingPorts[i].About.Kind}" : string.Empty);
                int column = i % columns;
                float top = -(i / columns) * (height + Gap);
                SetRect(_destPortImages[i].rectTransform, new Vector2(column / (float)columns, 1f), new Vector2((column + 1f) / columns, 1f),
                    new Vector2(column * Gap / columns, top - height), new Vector2((column + 1f) * Gap / columns - Gap, top));
            }
            LayOutSailingRows(rows * (height + Gap) + Gap);
        }

        /// <summary>The rows of the sailing desk lie under the strip of ports, which is higher when it has more rows of them.</summary>
        private void LayOutSailingRows(float portStripHeight)
        {
            if (_sailingPortStripRect == null) return;
            float grown = portStripHeight - PortStripHeight;
            void Lay(RectTransform row, float top, float bottom, float shift)
            {
                row.offsetMin = new Vector2(0f, bottom + shift);
                row.offsetMax = new Vector2(0f, top + shift);
            }
            Lay(_sailingPortStripRect, 0f, -portStripHeight, 0f);
            Lay(_sailingQuestBanner.GetComponent<RectTransform>(), -44f, -72f, -grown);
            _sailingRowsShift = -grown + (IsSailingQuestBannerVisible ? -32f : 0f);
            Lay(_sailingOrderRow1Rect, -46f, -88f, _sailingRowsShift);
            Lay(_sailingOrderRow2Rect, -94f, -136f, _sailingRowsShift);
            Lay(_sailingOrderRow3Rect, -140f, -176f, _sailingRowsShift);
            Lay(_sailingLegPreviewRect, -180f, -212f, _sailingRowsShift);
            LayOutSailingOutput();
        }

        private bool TryResolveSailingQuestDestination(out QuestDestinationHint hint)
        {
            hint = default;
            if (QuestJournal == null) return false;
            if (QuestJournal.TryGetActiveDestinationPort(out hint))
                return true;
            string curPort = !string.IsNullOrEmpty(_boundTradeState?.ActiveVenue)
                ? _boundTradeState.ActiveVenue
                : (!string.IsNullOrEmpty(_boundTradeState?.AboardDockedPortHint)
                    ? _boundTradeState.AboardDockedPortHint
                    : SolarMap?.CurrentFrame?.Vantage?.Port);
            if (QuestJournal.TryGetNextGuidedOfferDestination(curPort, out hint))
                return true;
            if (QuestJournal.TryGetActiveSurfaceMiningStatus(out var mining))
            {
                if (!mining.MineDone) return false;
                var tracked = QuestJournal.GetTrackedActiveQuest();
                string retSlug = TacSimQuestJournal.InferStationPortFromRoomEntry(tracked?.NextRoomEntry);
                if (string.IsNullOrEmpty(retSlug)) retSlug = "ceres";
                string retLabel = string.Equals(retSlug, "stickney", StringComparison.OrdinalIgnoreCase)
                    ? "Stickney Yards"
                    : "Ceres Freeport";
                hint = new QuestDestinationHint(mining.QuestTitle, retSlug, retLabel);
                return true;
            }
            return false;
        }

        public bool ApplyQuestDestinationPort()
        {
            if (!TryResolveSailingQuestDestination(out var hint))
                return false;
            SelectDestinationPort(hint.PortId);
            RefreshSailingQuestGuidance();
            return true;
        }

        public void JumpFromSailingToExchange()
        {
            if (_boundTradeState != null && _boundTradeState.Shops.Count > 0) ShowShop(PickShop());
            SwitchTradeTerminalTab(TradeTerminalTab.Exchange, autoQuery: false);
        }

        public bool TriggerSailingExchangeJumpForTests()
        {
            if (!IsSailingExchangeJumpVisible) return false;
            HandleSailingExchangeJumpClicked();
            return true;
        }

        private void HandleSailingExchangeJumpClicked()
        {
            if (_sailingExchangeJumpIsRecoverRig)
            {
                if (_tradePanel != null) _tradePanel.SetActive(false);
                OnCommandSubmitted?.Invoke(TacSimRecoverRig.Command);
                return;
            }
            if (_sailingExchangeJumpIsStepAshore)
            {
                if (IsAshoreBlocked(out _)) return;
                if (_tradePanel != null) _tradePanel.SetActive(false);
                OnCommandSubmitted?.Invoke("+ship/leave");
                return;
            }
            JumpFromSailingToExchange();
        }

        public bool TriggerSailingQuestAction()
        {
            switch (_sailingActionMode)
            {
                case SailingQuestActionMode.StepAshore:
                    if (IsAshoreBlocked(out _)) return false;
                    if (_tradePanel != null) _tradePanel.SetActive(false);
                    OnCommandSubmitted?.Invoke("+ship/leave");
                    return true;
                case SailingQuestActionMode.OpenExchange:
                    JumpFromSailingToExchange();
                    return true;
                case SailingQuestActionMode.TurnInNow:
                    if (string.IsNullOrEmpty(_sailingTurnInCmd)) return false;
                    string finishCmd = _sailingTurnInCmd;
                    if (_tradePanel != null) _tradePanel.SetActive(false);
                    OnCommandSubmitted?.Invoke(finishCmd);
                    return true;
                case SailingQuestActionMode.Wayfinder:
                    if (_tradePanel != null) _tradePanel.SetActive(false);
                    return QuestJournal != null && QuestJournal.TriggerTrackerWayfinder();
                case SailingQuestActionMode.RecoverRig:
                    if (_tradePanel != null) _tradePanel.SetActive(false);
                    OnCommandSubmitted?.Invoke(TacSimRecoverRig.Command);
                    return true;
                default:
                    return ApplyQuestDestinationPort();
            }
        }

        private void RefreshSailingQuestGuidance()
        {
            QuestDestinationHint hint = default;
            bool hasDest = TryResolveSailingQuestDestination(out hint);
            HighlightedQuestPortIndex = hasDest ? SailingPortIndex(hint.PortId) : -1;

            string curPort = _boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.ActiveVenue)
                ? _boundTradeState.ActiveVenue
                : (_boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint)
                    ? _boundTradeState.AboardDockedPortHint
                    : _activePortHint);
            bool isAboardDocked = _boundTradeState != null && !string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint);
            string aboardAshoreBlockedLabel = string.Empty;
            bool aboardAshoreBlocked = isAboardDocked && IsAshoreBlocked(out aboardAshoreBlockedLabel);
            var tracked = QuestJournal?.GetTrackedActiveQuest();
            bool miningPending = QuestJournal != null &&
                QuestJournal.TryGetActiveSurfaceMiningStatus(out var qMine) && !qMine.MineDone;
            string holdSummary = string.Empty;
            bool hasHoldSummary = QuestJournal != null && tracked != null &&
                QuestJournal.TryGetQuestHoldReadinessSummary(tracked, out holdSummary, out _);
            bool needsRigRecovery = hasHoldSummary && holdSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
            bool oreHoldReady = hasHoldSummary && holdSummary.StartsWith("[ORE HOLD READY]", StringComparison.Ordinal);
            bool arrivedAtDest = hasDest && TacSimTradeAndShipState.ResolveCanonicalVenuePortId(curPort) == hint.PortId && !miningPending && !needsRigRecovery && !aboardAshoreBlocked;

            _sailingActionMode = SailingQuestActionMode.SelectPort;
            _sailingTurnInCmd = string.Empty;
            QuestSailingPreflightReadiness preflight = default;
            bool hasPreflight = !arrivedAtDest && !needsRigRecovery && hasDest && _boundTradeState != null &&
                QuestJournal.TryGetSailingPreflightReadiness(_boundTradeState, out preflight);
            SailingPreflightSummarySnapshot = hasPreflight ? preflight.FormatInlineSummary() : string.Empty;

            bool isSurfacePad = TacSimQuestJournal.IsSurfaceLandingPadPort(curPort);
            bool preflightBlocked = !arrivedAtDest && !needsRigRecovery && hasPreflight && !preflight.Stocked;
            bool missingMinedOreOnly = preflightBlocked &&
                !preflight.CargoOk &&
                !preflight.CargoNeedsBuy &&
                preflight.PropellantOk &&
                preflight.ProvisionsOk;
            bool showExchangeJump = preflightBlocked && (!isSurfacePad || (!preflight.CargoOk && !preflight.CargoNeedsBuy)) && !(isAboardDocked && !missingMinedOreOnly && aboardAshoreBlocked);
            _sailingExchangeJumpIsRecoverRig = showExchangeJump && missingMinedOreOnly;
            _sailingExchangeJumpIsStepAshore = showExchangeJump && !missingMinedOreOnly && isAboardDocked;
            if (_sailingExchangeJumpBtn != null)
                _sailingExchangeJumpBtn.gameObject.SetActive(showExchangeJump);
            if (_sailingExchangeJumpBtnLbl != null)
                _sailingExchangeJumpBtnLbl.text = _sailingExchangeJumpIsRecoverRig
                    ? "RECOVER RIG"
                    : (_sailingExchangeJumpIsStepAshore ? "STEP ASHORE" : "EXCHANGE");

            if (_sailingQuestBanner != null)
                _sailingQuestBanner.SetActive(hasDest);
            if (hasDest)
            {
                Color panelBg;
                Color accentCol;
                Color textCol;
                Color btnCol;
                if (needsRigRecovery)
                {
                    panelBg = new Color(0.34f, 0.10f, 0.10f, 0.96f);
                    accentCol = new Color(1.0f, 0.47f, 0.40f, 1f);
                    textCol = new Color(1.0f, 0.72f, 0.68f);
                    btnCol = new Color(0.68f, 0.22f, 0.20f);
                }
                else if (arrivedAtDest || oreHoldReady)
                {
                    panelBg = new Color(0.06f, 0.24f, 0.16f, 0.96f);
                    accentCol = new Color(0.33f, 0.93f, 0.60f, 1f);
                    textCol = new Color(0.72f, 0.98f, 0.84f);
                    btnCol = new Color(0.14f, 0.52f, 0.34f);
                }
                else
                {
                    panelBg = new Color(0.24f, 0.18f, 0.05f, 0.96f);
                    accentCol = new Color(1f, 0.84f, 0.24f, 1f);
                    textCol = new Color(1f, 0.90f, 0.45f);
                    btnCol = new Color(0.56f, 0.40f, 0.10f);
                }
                if (_sailingQuestBannerImg != null) _sailingQuestBannerImg.color = panelBg;
                if (_sailingQuestAccentImg != null) _sailingQuestAccentImg.color = accentCol;
                if (_sailingQuestBannerText != null) _sailingQuestBannerText.color = textCol;
                if (_sailingQuestActionBtn != null)
                {
                    var actImg = _sailingQuestActionBtn.GetComponent<Image>();
                    if (actImg != null) actImg.color = btnCol;
                }
            }
            if (hasDest && _sailingQuestBannerText != null)
            {
                SetRect(_sailingQuestBannerText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f),
                    new Vector2(10f, 0f), new Vector2(showExchangeJump ? -270f : -180f, 0f));
                string stepTag = ResolveActiveQuestStepTag();
                string stepSuffix = string.IsNullOrEmpty(stepTag) ? string.Empty : $" {stepTag}";
                if (needsRigRecovery)
                {
                    _sailingActionMode = SailingQuestActionMode.RecoverRig;
                    if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "RECOVER RIG";
                    _sailingQuestBannerText.text = $"[RECOVER RIG FIRST] Stow mined ore ({TacSimRecoverRig.Command}) before returning to {hint.PortLabel.ToUpperInvariant()}{stepSuffix}";
                }
                else if (arrivedAtDest)
                {
                    if (isAboardDocked)
                    {
                        _sailingActionMode = SailingQuestActionMode.StepAshore;
                        if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "STEP ASHORE";
                        _sailingQuestBannerText.text = $"[QUEST ARRIVED] DOCKED AT {hint.PortLabel.ToUpperInvariant()} — Step ashore (+ship/leave){stepSuffix}";
                    }
                    else if (tracked != null && tracked.CanFinishNow && !string.IsNullOrEmpty(tracked.FinishCmd))
                    {
                        _sailingActionMode = SailingQuestActionMode.TurnInNow;
                        _sailingTurnInCmd = tracked.FinishCmd;
                        string npc = string.IsNullOrEmpty(tracked.TurnInName) ? "quest contact" : tracked.TurnInName;
                        if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "TURN IN (?)";
                        _sailingQuestBannerText.text = $"[QUEST ARRIVED] AT {hint.PortLabel.ToUpperInvariant()} — Turn in to {npc} here{stepSuffix}";
                    }
                    else if (tracked != null && tracked.ReadyToFinish)
                    {
                        _sailingActionMode = SailingQuestActionMode.Wayfinder;
                        string npc = string.IsNullOrEmpty(tracked.TurnInName) ? "quest contact" : tracked.TurnInName;
                        string roomPart = string.IsNullOrEmpty(tracked.NextRoomName) ? string.Empty : $" ({tracked.NextRoomName})";
                        if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "WAYFINDER";
                        _sailingQuestBannerText.text = $"[QUEST ARRIVED] AT {hint.PortLabel.ToUpperInvariant()} — Return to {npc}{roomPart}{stepSuffix}";
                    }
                    else if (QuestJournal != null && QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out var need, out _) && !need.IsBoughtFirst(_boundTradeState))
                    {
                        _sailingActionMode = SailingQuestActionMode.OpenExchange;
                        string verb = need.WantsSell ? "Sell" : "Buy";
                        string itemLabel = need.CommoditySlug.Replace('_', ' ').ToUpperInvariant();
                        if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "OPEN EXCHANGE";
                        _sailingQuestBannerText.text = $"[QUEST ARRIVED] AT {hint.PortLabel.ToUpperInvariant()} — {verb} {need.TargetQuantity} × {itemLabel} at Exchange{stepSuffix}";
                    }
                    else
                    {
                        _sailingActionMode = SailingQuestActionMode.Wayfinder;
                        if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "WAYFINDER";
                        _sailingQuestBannerText.text = $"[QUEST ARRIVED] AT {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}";
                    }
                }
                else
                {
                    if (_sailingQuestActionBtnLbl != null) _sailingQuestActionBtnLbl.text = "SELECT QUEST PORT";
                    string leadTag = oreHoldReady ? "[ORE HOLD READY] Return" : "[QUEST] Dest";
                    string restockSuffix = string.Empty;
                    if (preflightBlocked)
                    {
                        QuestTradeNeed originRestock = default;
                        bool hasOriginRestock = QuestJournal != null &&
                            QuestJournal.TryGetOriginPortRestockNeed(tracked, out originRestock, curPort);
                        if (!preflight.CargoOk && !preflight.CargoNeedsBuy && !hasOriginRestock)
                        {
                            restockSuffix = $"  |  Stow/mine {preflight.CargoLabel} ({TacSimRecoverRig.Command} or +chart/ground)";
                        }
                        else if (isSurfacePad)
                        {
                            restockSuffix = $"  |  Surface pad (no market) — return to {hint.PortLabel} to restock";
                        }
                        else if (isAboardDocked)
                        {
                            if (aboardAshoreBlocked)
                            {
                                restockSuffix = $"  |  {aboardAshoreBlockedLabel} — restock unavailable";
                            }
                            else
                            {
                                restockSuffix = hasOriginRestock && !string.IsNullOrEmpty(originRestock.RoomName)
                                    ? $"  |  Step ashore (+ship/leave) -> {originRestock.RoomName}"
                                    : (!preflight.CargoOk
                                        ? $"  |  Step ashore (+ship/leave) -> buy {preflight.CargoLabel}"
                                        : "  |  Step ashore (+ship/leave) to restock");
                            }
                        }
                        else if (hasOriginRestock && !string.IsNullOrEmpty(originRestock.RoomName))
                        {
                            restockSuffix = $"  |  Restock {originRestock.CommoditySlug} at {originRestock.RoomName}";
                        }
                        else if (!preflight.CargoOk)
                        {
                            restockSuffix = $"  |  Buy {preflight.CargoLabel} before undocking";
                        }
                    }
                    _sailingQuestBannerText.text = hasPreflight
                        ? $"{leadTag}: {hint.PortLabel.ToUpperInvariant()}  |  {SailingPreflightSummarySnapshot}{restockSuffix}{stepSuffix}"
                        : (oreHoldReady
                            ? $"[ORE HOLD READY] Return: {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}"
                            : $"[QUEST] Destination: {hint.PortLabel.ToUpperInvariant()} — {hint.QuestTitle}{stepSuffix}");
                }
            }

            RefreshDestinationPortButtons();
        }

        private int GetOrderTradeQty()
        {
            if (_boundTradeState == null) return 25;
            return _boundTradeState.SelectedSellAll ? 50 : Mathf.Max(5, _boundTradeState.SelectedTradeQuantity);
        }

        public bool TriggerSailingQuickTopUp()
        {
            if (_sailingQuickTopUpIsStepAshore)
            {
                if (IsAshoreBlocked(out _)) return false;
                if (_tradePanel != null) _tradePanel.SetActive(false);
                OnCommandSubmitted?.Invoke("+ship/leave");
                return true;
            }
            if (!_hasSailingQuickTopUpPlan || _boundTradeState == null)
                return false;
            return Spend(_sailingQuickTopUpLbl, SailingTopUpBuys(out long totalMinor), totalMinor);
        }

        /// <summary>Both supplies when the money is there for both, else the first that is short.</summary>
        private List<string> SailingTopUpBuys(out long totalMinor)
        {
            var plan = _sailingQuickTopUpPlan;
            bool fuel = plan.HasFuel, both = plan.CanBuyAll;
            totalMinor = both ? plan.TotalCostMinor : fuel ? plan.Fuel.CostMinor : plan.Stores.CostMinor;
            return TopUpBuys(plan, fuel, both || !fuel);
        }

        /// <summary>Puts the leg builder back to what it opens with.</summary>
        private void ResetSailingLegBuilder()
        {
            _sailingLegAction = "buy";
            _sailingLegIsBuy = true;
            _sailingLegGoodIndex = 0;
            _sailingLegQtyMode = "count";
            _sailingLegSavedQtyText = "10";
            _sailingLegSavedAwaitHoursText = string.Empty;
            _sailingAwaitRigSlot = 0;
            _sailingAwaitUntilHours = 0;
            _sailingDepartAtIndex = 0;
            _sailingLegArrive = null;
            if (_sailingLegHourInput != null) _sailingLegHourInput.text = string.Empty;
            if (_sailingHourInput != null) _sailingHourInput.text = string.Empty;
            _sailingDepartAtCustom = string.Empty;
            _sailingDepartUntilCustom = string.Empty;
            _sailingLegDest = string.Empty;
            if (_sailingLegQtyInput != null) _sailingLegQtyInput.text = _sailingLegSavedQtyText;
            if (_sailingLegLimitInput != null) _sailingLegLimitInput.text = string.Empty;
            RefreshSailingLegPreview();
        }

        /// <summary>The step that the builder would file, or why none can be filed now.</summary>
        private void RefreshSailingLegPreview()
        {
            DrawSailingLeg();
            string why = SailingPlan.WhyNotFiled(1);
            if (_sailingLegQueueBtn != null) _sailingLegQueueBtn.interactable = why == null && !string.IsNullOrEmpty(_sailingLegPreviewCmd);
            if (why != null && _sailingLegPreviewStrip != null && _sailingLegPreviewLabel != null)
            {
                _sailingLegPreviewLabel.text = $"<color=#FFAA55><b>[NOT NOW]</b></color> {MushProtocol.EscapeUnityRichText(why)}";
                if (_sailingLegPreviewBg != null) _sailingLegPreviewBg.color = new Color(0.24f, 0.13f, 0.08f, 0.96f);
                if (_sailingLegClampBtn != null) _sailingLegClampBtn.gameObject.SetActive(false);
                _sailingLegPreviewStrip.SetActive(true);
            }
            LayOutSailingOutput();
        }

        private void DrawSailingLeg()
        {
            if (_sailingLegDestBtn != null) _sailingLegDestBtn.gameObject.SetActive(_sailingLegAction == "depart");
            if (_sailingLegHourInput != null) _sailingLegHourInput.gameObject.SetActive(_sailingLegAction == "depart" && IsHour(_sailingLegArrive));
            if (_sailingLegAction == "depart")
            {
                string destPort = LegDest;
                if (_sailingLegDestBtnLbl != null)
                    _sailingLegDestBtnLbl.text = $"To: {LegPorts.Find(port => port.Venue == destPort).Name ?? "pick a port"}";
                string atTok = _sailingLegQtyInput != null && !string.IsNullOrWhiteSpace(_sailingLegQtyInput.text)
                    ? _sailingLegQtyInput.text.Trim()
                    : _sailingDepartAtCustom;
                string untilTok = _sailingLegLimitInput != null && !string.IsNullOrWhiteSpace(_sailingLegLimitInput.text)
                    ? _sailingLegLimitInput.text.Trim()
                    : _sailingDepartUntilCustom;
                // Nobody knows the load of a later leg, so its arrivals have no figures.
                string arrive = IsHour(_sailingLegArrive) ? TypedHour(_sailingLegHourInput) : _sailingLegArrive;
                string way = _sailingDepartViaOverride ?? (destPort == SailTo ? SailVia : null);
                if (_sailingLegActionBtnLbl != null)
                    _sailingLegActionBtnLbl.text = "LEG: DEPART";
                if (_sailingLegGoodBtnLbl != null)
                    _sailingLegGoodBtnLbl.text = string.IsNullOrEmpty(atTok) ? "At: Now" : $"At: {atTok}";
                if (_sailingLegQtyModeBtnLbl != null)
                    _sailingLegQtyModeBtnLbl.text = $"There: {(IsHour(_sailingLegArrive) ? "At an hour" : TacSimArrival.SpanName(_sailingLegArrive))}";
                bool wantsHour = arrive?.Length == 0;
                _sailingLegPreviewCmd = wantsHour ? string.Empty : TacSimEconomyParsers.FormatSailingOrderLegCommand(
                    "depart",
                    destPortId: destPort,
                    via: way,
                    departAt: TacSimOwnTime.TokenAsUtc(atTok, TacSimOwnTime.Now),
                    departUntil: untilTok,
                    arrive: arrive);
                _sailingLegClampQty = 0;
                if (_sailingLegPreviewStrip != null && _sailingLegPreviewLabel != null)
                {
                    bool invalid = string.IsNullOrEmpty(_sailingLegPreviewCmd);
                    string departTag = invalid ? "<color=#FF7766><b>[INVALID SCHEDULE]</b></color>" : "<color=#55EECC><b>[SCHEDULED DEPART]</b></color>";
                    // The order has its hours in UTC, and the player typed them in their own time.
                    string hours = string.Join(", ", new[] { ("leaves at", atTok), ("there by", IsHour(_sailingLegArrive) ? _sailingLegHourInput.text.Trim() : string.Empty) }
                        .Where(hour => hour.Item2.IndexOf(':') > 0).Select(hour => $"{hour.Item1} {hour.Item2}"));
                    _sailingLegPreviewLabel.text = wantsHour
                        ? $"{departTag} Type the hour of the arrival in your own time, such as 07:10"
                        : invalid
                        ? $"{departTag} Check at= (now|HH:MM|daily HH:MM|+Nh|+Nm) and until= (+Nh|+Nm <= 24h). Hours are in your own time. A daily departure takes no hour of arrival."
                        : $"{departTag} {MushProtocol.EscapeUnityRichText($"{_sailingLegPreviewCmd}{(hours.Length > 0 ? $" (UTC). In your own time: {hours}" : string.Empty)}")}";
                    SetRect(_sailingLegPreviewLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-12f, -2f));
                    if (_sailingLegPreviewBg != null)
                        _sailingLegPreviewBg.color = invalid ? new Color(0.24f, 0.13f, 0.08f, 0.96f) : new Color(0.05f, 0.16f, 0.22f, 0.96f);
                    if (_sailingLegClampBtn != null) _sailingLegClampBtn.gameObject.SetActive(false);
                    _sailingLegPreviewStrip.SetActive(true);
                }
                return;
            }
            if (_sailingLegAction == "await")
            {
                int untilH = _sailingAwaitUntilHours;
                if (_sailingLegQtyInput != null && !string.IsNullOrWhiteSpace(_sailingLegQtyInput.text))
                {
                    if (int.TryParse(_sailingLegQtyInput.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedH) && parsedH > 0)
                        untilH = Mathf.Clamp(parsedH, 1, TacSimEconomyParsers.MaxAwaitRigIcHours);
                }
                if (_sailingLegActionBtnLbl != null)
                    _sailingLegActionBtnLbl.text = "LEG: AWAIT TV";
                if (_sailingLegGoodBtnLbl != null)
                    _sailingLegGoodBtnLbl.text = _sailingAwaitRigSlot > 0 ? $"Rig #{_sailingAwaitRigSlot}" : "All Rigs";
                if (_sailingLegQtyModeBtnLbl != null)
                    _sailingLegQtyModeBtnLbl.text = untilH > 0 ? $"Cap: {untilH}h" : $"Cap: {TacSimEconomyParsers.MaxAwaitRigIcHours}h";
                _sailingLegPreviewCmd = TacSimEconomyParsers.FormatSailingOrderLegCommand(
                    "await",
                    awaitRigSlot: _sailingAwaitRigSlot,
                    awaitUntilIcHours: untilH);
                _sailingLegClampQty = 0;
                if (_sailingLegPreviewStrip != null && _sailingLegPreviewLabel != null)
                {
                    string targetLabel = _sailingAwaitRigSlot > 0 ? $"Rig #{_sailingAwaitRigSlot}" : "all surface rigs";
                    int capH = untilH > 0 ? untilH : TacSimEconomyParsers.MaxAwaitRigIcHours;
                    _sailingLegPreviewLabel.text = $"<color=#55EEAA><b>[MINING BRIDGE]</b></color> Await {targetLabel} parked in bay (cap {capH} IC h) before next leg";
                    SetRect(_sailingLegPreviewLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-12f, -2f));
                    if (_sailingLegPreviewBg != null)
                        _sailingLegPreviewBg.color = new Color(0.05f, 0.18f, 0.20f, 0.96f);
                    if (_sailingLegClampBtn != null) _sailingLegClampBtn.gameObject.SetActive(false);
                    _sailingLegPreviewStrip.SetActive(true);
                }
                return;
            }

            string good = SailingLegGoods[Mathf.Clamp(_sailingLegGoodIndex, 0, SailingLegGoods.Length - 1)];
            bool isCons = good == "propellant" || good == "provisions";
            if (_sailingLegIsBuy && _sailingLegQtyMode == "all") _sailingLegQtyMode = "count";
            if (_sailingLegIsBuy && _sailingLegQtyMode == "fill" && !isCons) _sailingLegQtyMode = "count";
            if (!_sailingLegIsBuy && _sailingLegQtyMode == "fill") _sailingLegQtyMode = "all";

            if (_sailingLegActionBtnLbl != null)
                _sailingLegActionBtnLbl.text = _sailingLegIsBuy ? "LEG: BUY" : "LEG: SELL";
            if (_sailingLegGoodBtnLbl != null)
                _sailingLegGoodBtnLbl.text = $"Good: {good}";
            if (_sailingLegQtyModeBtnLbl != null)
                _sailingLegQtyModeBtnLbl.text = _sailingLegQtyMode == "fill"
                    ? "Mode: Fill"
                    : (_sailingLegQtyMode == "all" ? "Mode: All" : "Mode: Qty");

            int qty = 10;
            if (_sailingLegQtyInput != null && int.TryParse(_sailingLegQtyInput.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedQty) && parsedQty > 0)
                qty = parsedQty;
            int limitCr = 0;
            if (_sailingLegLimitInput != null && int.TryParse(_sailingLegLimitInput.text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int parsedLim) && parsedLim > 0)
                limitCr = parsedLim;

            string qtyTok = _sailingLegQtyMode == "fill" ? "fill" : (_sailingLegQtyMode == "all" ? "all" : qty.ToString(CultureInfo.InvariantCulture));
            string actTok = _sailingLegIsBuy ? "buy" : "sell";
            string limTok = limitCr > 0 ? (_sailingLegIsBuy ? $" max={limitCr}" : $" min={limitCr}") : string.Empty;
            _sailingLegPreviewCmd = $"+ship/order {actTok} {good} {qtyTok}{limTok} short=partial";

            if (_sailingLegPreviewStrip == null || _sailingLegPreviewLabel == null || _boundTradeState == null)
            {
                _sailingLegClampQty = 0;
                if (_sailingLegPreviewStrip != null) _sailingLegPreviewStrip.SetActive(false);
                return;
            }

            string destCode = SailTo ?? _boundTradeState.SelectedDestinationPort;
            if (!_boundTradeState.TryEvaluateSailingOrderLegPreview(_sailingLegIsBuy, good, _sailingLegQtyMode, qty, limitCr, destCode, out var p))
            {
                _sailingLegClampQty = 0;
                _sailingLegPreviewStrip.SetActive(false);
                return;
            }

            _sailingLegClampQty = p.RecommendedClampQty;
            bool warn = p.ExceedsCapacity || p.ShortCredits || p.NotHeld || p.ExceedsHold || p.CapMismatch || (p.IsBuy && p.DestBidMinor > 0L && p.UnitMarginMinor < 0L);
            string tag = warn
                ? "<color=#FFAA55><b>[LEG CHECK]</b></color>"
                : "<color=#55EEAA><b>[LEG FIT]</b></color>";
            _sailingLegPreviewLabel.text = $"{tag} {MushProtocol.EscapeUnityRichText(p.SummaryText)}";
            bool hasClamp = _sailingLegClampQty > 0;
            SetRect(_sailingLegPreviewLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(hasClamp ? -146f : -12f, -2f));
            if (_sailingLegPreviewBg != null)
            {
                _sailingLegPreviewBg.color = warn
                    ? new Color(0.24f, 0.13f, 0.08f, 0.96f)
                    : new Color(0.05f, 0.16f, 0.22f, 0.96f);
            }
            if (_sailingLegClampBtn != null)
            {
                _sailingLegClampBtn.gameObject.SetActive(hasClamp);
                if (hasClamp && _sailingLegClampBtnLbl != null)
                    _sailingLegClampBtnLbl.text = $"CLAMP {_sailingLegClampQty}";
            }
            _sailingLegPreviewStrip.SetActive(true);
        }

        private void RefreshSailingOutputBox()
        {
            RefreshSailingLegPreview();
            if (_sailingPlanOutputText == null || _boundTradeState == null) return;
            RefreshDestinationPortButtons();
            string destCode = SailTo;
            var passage = SailPassage;
            var port = _boundTradeState.Passages.Ports?.Find(at => at.Venue == destCode);
            if (_sailingViaToggleBtn != null)
            {
                _sailingViaToggleBtn.gameObject.SetActive(port != null && port.Via.Count > 0);
                if (_sailingViaToggleLbl != null)
                    _sailingViaToggleLbl.text = $"Route: {port?.Via.Find(way => way.Id == SailVia).Label ?? "The fastest"}";
            }
            string arrivals = DrawSailingArrivals(passage);
            LayOutSailingOutput();
            int throttle = _boundTradeState.Passages.Throttle;
            _sailingThrottleBtn.gameObject.SetActive(passage.ThrottleThatFits.HasValue || throttle < 1000);
            _sailingThrottleLbl.text = passage.ThrottleThatFits is int fits ? $"Throttle {fits}" : $"Full Throttle (now {throttle})";

            var sb = new StringBuilder(640);
            bool onVoyage = _boundTradeState.HasPassage;
            if (onVoyage)
            {
                sb.AppendLine($"<color=#55EE99>{MushProtocol.EscapeUnityRichText(_boundTradeState.VoyageLine)}. {TacSimPassages.FuelIsSpent}</color>");
            }
            else if (destCode == null)
            {
                sb.AppendLine(_boundTradeState.Passages.Ports == null ? "The ports that she can clear for are unknown." : "She can clear for no port from here.");
            }
            else
            {
                // The arrivals are what the captain chooses from, so they stand first, and the text of the place last.
                if (arrivals.Length > 0) sb.AppendLine($"<size=12>{MushProtocol.EscapeUnityRichText(arrivals)}</size>");
                string about = SailAbout is TacSimPlaceAbout place ? $"<size=12>{place.Markup}</size>" : string.Empty;
                if (arrivals.Length == 0) sb.Append(about);
                sb.AppendLine(TacSimQuestJournal.DepartureMarkup(_boundTradeState, destCode, passage));
                if (arrivals.Length > 0) sb.Append(about);
                if (passage.DutyText.Length > 0) sb.AppendLine($"Duty about {MushProtocol.EscapeUnityRichText(passage.DutyText)}");
            }

            // Wave 180: Guard Clear & Undock when route fuel/stores are short & surface 1-click inline top-up / step-ashore button
            bool sailingLowSupplies = passage.IsShort;
            bool sailingPlanBlocked = IsSailingPlanBlocked(out string sailingPlanBlockedLabel);
            bool sailingUndockBlocked = IsSailingUndockBlocked(out string sailingUndockBlockedLabel);
            if (_sailingPlanBtn != null)
            {
                _sailingPlanBtn.gameObject.SetActive(!onVoyage);
                _sailingPlanBtn.interactable = destCode != null;
            }
            if (_sailingDepartBtn != null)
                _sailingDepartBtn.interactable = !sailingPlanBlocked && destCode != null;
            if (_sailingDepartBtnLbl != null)
                _sailingDepartBtnLbl.text = sailingPlanBlocked ? sailingPlanBlockedLabel : "File Sailing Plan";
            if (_sailingUndockBtn != null)
            {
                _sailingUndockBtn.gameObject.SetActive(!onVoyage);
                // Off until the server says that she can leave. Its reason stands in the text below.
                _sailingUndockBtn.interactable = !sailingUndockBlocked && passage.CanDepart == true;
                var uImg = _sailingUndockBtn.GetComponent<Image>();
                if (uImg != null)
                {
                    uImg.color = sailingUndockBlocked
                        ? new Color(0.38f, 0.16f, 0.16f)
                        : (sailingLowSupplies
                            ? new Color(0.58f, 0.34f, 0.08f)
                            : new Color(0.14f, 0.54f, 0.34f));
                }
            }
            if (_sailingUndockBtnLbl != null)
            {
                _sailingUndockRest = sailingUndockBlocked
                    ? sailingUndockBlockedLabel
                    : (sailingLowSupplies ? $"{passage.Tag} Undock" : "Clear & Undock");
                SyncSailingUndockLabel();
            }

            _sailingQuickTopUpIsStepAshore = false;
            _hasSailingQuickTopUpPlan = false;
            _sailingQuickTopUpPlan = default;
            bool showQuickTopUp = false;
            bool isRefitHoldClear = QuestJournal != null && QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out _);
            if (sailingLowSupplies && !isRefitHoldClear)
            {
                bool isAboardDocked = !string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint);
                if (_boundTradeState.IsOnPad)
                {
                    sb.AppendLine("<color=#FFAA44><b>Resupply:</b></color> A pad has no market.");
                }
                else if (isAboardDocked)
                {
                    if (!sailingUndockBlocked)
                    {
                        _sailingQuickTopUpIsStepAshore = true;
                        showQuickTopUp = true;
                        if (_sailingQuickTopUpLbl != null)
                            _sailingQuickTopUpLbl.text = "Step Ashore (Refuel)";
                        sb.AppendLine("<color=#FFAA44><b>Resupply:</b></color> Step ashore (+ship/leave) to top up supplies before undocking.");
                    }
                    else
                    {
                        sb.AppendFormat("<color=#FF7766><b>Resupply:</b></color> {0} — restock unavailable.\n",
                            MushProtocol.EscapeUnityRichText(sailingUndockBlockedLabel));
                    }
                }
                else if (_boundTradeState.TryComputeRouteSupplyTopUps(_boundTradeState.FuelForVoyage(passage) ?? 0, passage.StoresNeededDays ?? 0, destCode, out var sailTopUp))
                {
                    _hasSailingQuickTopUpPlan = true;
                    _sailingQuickTopUpPlan = sailTopUp;
                    showQuickTopUp = true;
                    if (_sailingQuickTopUpLbl != null)
                    {
                        if (sailTopUp.CanBuyAll)
                            _sailingQuickTopUpLbl.text = $"Top Up All ({sailTopUp.TotalCostMinor / 100.0:0.00}cr)";
                        else if (sailTopUp.HasFuel)
                            _sailingQuickTopUpLbl.text = $"Top Up +{sailTopUp.Fuel.BuyQuantity}t Fuel ({sailTopUp.Fuel.CostMinor / 100.0:0.00}cr)";
                        else
                            _sailingQuickTopUpLbl.text = $"Top Up +{sailTopUp.Stores.BuyQuantity}d Stores ({sailTopUp.Stores.CostMinor / 100.0:0.00}cr)";
                        DrawSpending(_sailingQuickTopUpLbl, SailingTopUpBuys(out long topUpMinor), topUpMinor);
                    }
                    var tParts = new List<string>(2);
                    if (sailTopUp.HasFuel)
                        tParts.Add($"Fuel +{sailTopUp.Fuel.BuyQuantity}t ({sailTopUp.Fuel.CostMinor / 100.0:0.00}cr)");
                    if (sailTopUp.HasStores)
                        tParts.Add($"Stores +{sailTopUp.Stores.BuyQuantity}d ({sailTopUp.Stores.CostMinor / 100.0:0.00}cr)");
                    sb.AppendFormat("<color=#4CE0FF><b>1-click top-up ready:</b></color> {0}\n", string.Join(" · ", tParts));
                }
            }
            if (_sailingQuickTopUpBtn != null)
                _sailingQuickTopUpBtn.gameObject.SetActive(showQuickTopUp);

            // Wave MB: Fuel/stores burn-adjusted trip margin, and empty-hold outbound trade tip
            var tripEcon = _boundTradeState.EvaluateSailingTripEconomics(destCode, passage.BurnT ?? 0, passage.CrewDays ?? 0);

            if (tripEcon.HasCargoPayout)
            {
                var destCargoPayout = tripEcon.CargoNetPnl.Payout;
                long netCr = tripEcon.CargoNetPnl.NetPnlMinor / 100;
                string nCol = netCr > 0 ? "#66EEAA" : (netCr < 0 ? "#FF8877" : "#AABBCC");
                string netTag = $" <color={nCol}>({tripEcon.CargoNetPnl.Label})</color>";
                sb.AppendFormat("<color=#66EEAA><b>CARGO PAYOUT:</b></color> {0} → Est. ~{1}cr{2} at {3}\n",
                    MushProtocol.EscapeUnityRichText(destCargoPayout.ItemSummary),
                    destCargoPayout.EstimatedGrossMinor / 100,
                    netTag,
                    MushProtocol.EscapeUnityRichText(destCargoPayout.DestinationLabel));
                if (tripEcon.TotalBurnCostMinor > 0)
                {
                    long burnCr = tripEcon.TotalBurnCostMinor / 100;
                    long tripNetCr = tripEcon.NetTripProfitMinor / 100;
                    string marginCol = tripNetCr > 0 ? "#66EEAA" : (tripNetCr < 0 ? "#FF8877" : "#FFCC66");
                    string marginLabel = tripEcon.CargoNetPnl.HasCostBasis ? "Net Trip" : "Gross − Burn";
                    sb.AppendFormat("<color=#FFEE88><b>TRIP MARGIN:</b></color> Burn ~{0}cr ({1}t fuel + {2}d stores) → <color={3}><b>{4} {5}{6}cr</b></color>\n",
                        burnCr,
                        tripEcon.NeedFuelTonnes,
                        tripEcon.NeedStoresDays,
                        marginCol,
                        marginLabel,
                        tripNetCr > 0 ? "+" : string.Empty,
                        tripNetCr);
                }
            }
            else if (_boundTradeState.HoldMassTonnes <= 0 &&
                     (_boundTradeState.CargoLots == null || _boundTradeState.CargoLots.Count == 0) &&
                     !(QuestJournal != null && QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out _)))
            {
                bool blockedForLoad = sailingUndockBlocked || !string.IsNullOrEmpty(_boundTradeState.AboardDockedPortHint);
                if (!blockedForLoad && _boundTradeState.TryFindBestOutboundArbitrageForPort(destCode, out var emptyArb))
                {
                    string qtyHint = emptyArb.LoadableQty > 0
                        ? $", est. +{emptyArb.EstTotalProfitMinor / 100}cr for {emptyArb.LoadableQty}t, before fuel"
                        : string.Empty;
                    sb.AppendFormat("<color=#66EEAA><b>EMPTY HOLD TIP:</b></color> Load {0} @ {1}cr → Sell {2} @ {3}cr (+{4}cr/t{5}) before departing.\n",
                        MushProtocol.EscapeUnityRichText(emptyArb.ItemLabel),
                        emptyArb.AskUnitMinor / 100,
                        MushProtocol.EscapeUnityRichText(emptyArb.DestLabel),
                        emptyArb.DestBidMinor / 100,
                        emptyArb.UnitSpreadMinor / 100,
                        qtyHint);
                }
                else if (destCode != null && !onVoyage)
                {
                    sb.AppendFormat("<color=#AABBCC><b>CARGO HOLD:</b></color> Empty (0/{0}t) — consider loading corridor cargo at Exchange before departing.\n",
                        _boundTradeState.HoldMassLimitTonnes);
                }
            }
            // Wave MV: Destination Market Top Bids & Best Backhaul Brief (prevents empty return deadheading)
            SailingBackhaulSummarySnapshot = string.Empty;
            _hasDestBackhaul = false;
            _cachedDestBackhaul = default;
            if (_boundTradeState.TryEvaluateDestinationBackhaulBrief(destCode, out var destBrief))
            {
                _cachedDestBackhaul = destBrief;
                _hasDestBackhaul = destBrief.HasBackhaul;
                var bhSb = new System.Text.StringBuilder(192);
                if (!string.IsNullOrEmpty(destBrief.TopBidsSummary))
                {
                    sb.AppendFormat("<color=#66DDFF><b>DEST TOP BIDS ({0}):</b></color> {1}\n",
                        MushProtocol.EscapeUnityRichText(destBrief.DestPortName),
                        MushProtocol.EscapeUnityRichText(destBrief.TopBidsSummary));
                    bhSb.Append($"TOP BIDS ({destBrief.DestPortName}): {destBrief.TopBidsSummary}");
                }
                if (_hasDestBackhaul)
                {
                    sb.AppendFormat("<color=#77FFBB><b>BACKHAUL FROM {0}:</b></color> {1}\n",
                        MushProtocol.EscapeUnityRichText(destBrief.DestPortName.ToUpperInvariant()),
                        MushProtocol.EscapeUnityRichText(destBrief.BackhaulSummary));
                    if (bhSb.Length > 0) bhSb.Append(" | ");
                    bhSb.Append($"BACKHAUL: {destBrief.BackhaulSummary}");
                }
                SailingBackhaulSummarySnapshot = bhSb.ToString();
            }
            if (_sailingBackhaulBtn != null)
            {
                _sailingBackhaulBtn.gameObject.SetActive(_hasDestBackhaul);
                if (_hasDestBackhaul)
                {
                    bool blocked = IsSailingUndockBlocked(out string blockedLbl);
                    _sailingBackhaulBtn.interactable = !blocked;
                    if (_sailingBackhaulBtnLbl != null)
                    {
                        _sailingBackhaulBtnLbl.text = blocked
                            ? blockedLbl
                            : $"Queue Backhaul (+{Math.Round(_cachedDestBackhaul.EstProfitMinor / 100.0, MidpointRounding.AwayFromZero):0}cr, before fuel)";
                    }
                }
            }
            var sailingLines = _tabEchoLines[TradeTerminalTab.Sailing];
            if (sailingLines.Count > 0)
            {
                sb.AppendLine("\n<color=#AADDFF><b>PORT / HELM TELEMETRY:</b></color>");
                for (int i = 0; i < sailingLines.Count; i++)
                    sb.AppendLine(sailingLines[i]);
            }
            _sailingPlanOutputText.text = sb.ToString();
            RefreshSailingOrderCards();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_sailingPlanOutputText.rectTransform);
        }

        private bool TriggerQueueTopBulletinLoop()
        {
            if (!_hasTopSailingLoop || _boundTradeState == null || IsSailingUndockBlocked(out _))
                return false;
            var s = _cachedTopSailingLoop;
            if (s.HoldLoadQty <= 0 || string.IsNullOrEmpty(s.GoodSlug) || string.IsNullOrEmpty(s.SellPortId))
                return false;
            var cmds = TacSimEconomyParsers.BuildArbitrageLoopCommands(
                s.GoodSlug,
                s.HoldLoadQty,
                s.BuyAskMinor,
                s.SellPortId,
                s.SellBidMinor,
                includeConsumableFill: false,
                preDepartPortId: TacSimEconomyParsers.DepartureToBuyPort(SailingPlan, s.BuyPortId, s.BuyPortId));
            return DraftRun($"{s.GoodLabel} → {s.SellPortName}", cmds);
        }

        private bool TriggerQueueDestinationBackhaul()
        {
            if (!_hasDestBackhaul || _boundTradeState == null || IsSailingUndockBlocked(out _))
                return false;
            var b = _cachedDestBackhaul;
            if (b.LoadableQty <= 0 || string.IsNullOrEmpty(b.GoodSlug) || string.IsNullOrEmpty(b.SellPortId))
                return false;
            return DraftRun($"{b.GoodLabel} → {b.SellPortName}", BackhaulCommands());
        }

        private bool BackhaulNeedsDeparture => TacSimEconomyParsers.DepartureToBuyPort(
            SailingPlan, ResolveCurrentOriginPortForSailing(), _cachedDestBackhaul.DestPortId) != null;

        private List<string> BackhaulCommands()
        {
            var b = _cachedDestBackhaul;
            var commands = TacSimEconomyParsers.BuildArbitrageLoopCommands(
                b.GoodSlug,
                b.LoadableQty,
                b.BuyAskMinor,
                b.SellPortId,
                b.SellBidMinor);
            // The departure of the desk, with the arrival, the throttle and the way that are picked there.
            if (commands.Count > 0 && BackhaulNeedsDeparture) commands.Insert(0, _boundTradeState.Passages.Command("+ship/order depart", b.DestPortId));
            return commands;
        }

        private void RefreshSailingOrderCards()
        {
            if (_sailingOrdersCardsPanel == null || _boundTradeState == null) return;
            _hasTopSailingLoop = false;
            if (_sailingTopLoopBtn != null)
            {
                var spreads = _boundTradeState.ComputeBulletinSpreadMatrix(onlyFromCurrentPort: true)
                    .FindAll(run => run.HoldLoadQty > 0 && run.EstLoadProfitMinor > 0 && _boundTradeState.Passages.CanClearFor(run.SellPortId));
                if (TacSimTradeAndShipState.BestRun(spreads) is TacSimTradeAndShipState.BulletinCommoditySpreadRow top)
                {
                    _cachedTopSailingLoop = top;
                    _hasTopSailingLoop = true;
                }
                _sailingTopLoopBtn.gameObject.SetActive(_hasTopSailingLoop);
                if (_hasTopSailingLoop)
                {
                    bool blocked = IsSailingUndockBlocked(out string blockedLbl);
                    _sailingTopLoopBtn.interactable = !blocked;
                    if (_sailingTopLoopBtnLbl != null)
                    {
                        _sailingTopLoopBtnLbl.text = blocked
                            ? blockedLbl
                            : $"Queue Top Loop: {_cachedTopSailingLoop.HoldLoadQty}t {_cachedTopSailingLoop.GoodLabel} -> {_cachedTopSailingLoop.SellPortName} (+{Math.Round(_cachedTopSailingLoop.EstLoadProfitMinor / 100.0):0}cr, before fuel)";
                    }
                }
            }

            if (_sailingTopLoopBtn != null && _hasTopSailingLoop && SailingPlan.WhyNotFiled(3) != null)
                _sailingTopLoopBtn.interactable = false;
            if (_sailingBackhaulBtn != null && _hasDestBackhaul && SailingPlan.WhyNotFiled(BackhaulNeedsDeparture ? 4 : 3) != null)
                _sailingBackhaulBtn.interactable = false;
            DrawSailingPlan();
            RefreshSailingLegPreview();
        }

        private void DrawSailingPlan()
        {
            if (_sailingOrdersCardsPanel == null || _boundTradeState == null) return;
            _boundTradeState.TryPlanProfit(SailingPlan.Steps, out _, out _, out string profit);
            var cards = _hullsView.State == PortSectionState.Data ? SailingPlan.Cards(profit) : new List<TacSimActCard> { new TacSimActCard("Filed sailing plan") };
            cards[0].Acts.Add(new TacSimAct { Label = "Refresh", Local = _hullsFeed.Refresh });
            if (_hullsView.Data != null)
                cards.InsertRange(0, TacSimVoyageLegs.Cards(_hullsView.Data, _hullsView.Frame, TacSimTravelFeeds.SecondsSince(_hullsView.Frame, Time.unscaledTime)));
            if (_drawLegsAt < float.MaxValue) _drawLegsAt = Time.unscaledTime + 1f;
            cards.InsertRange(0, PlanDraft.Cards(_boundTradeState.Passages.Leaving(PlanDraft.Leaves, SailingPlan.LeavesAtOnce)));
            _sailingPlanRows.Draw(cards, _hullsView.Notice);
            _sailingOrdersCardsPanel.SetActive(true);
        }

        /// <summary>
        /// The plan and the answers of the game share what the leg builder leaves free. The plan is as high as its rows, as
        /// long as some lines of the answers show under it, and scrolls from there on.
        /// </summary>
        private void LayOutSailingOutput()
        {
            if (_sailingTextScrollViewportRect == null) return;
            // All arrivals show, or the text of the place. Under them three lines: the departure with why she cannot leave, and one more.
            float answersHeight = _sailingArrivals.Count > 1 && !_boundTradeState.HasPassage ? 14f * (_sailingArrivals.Count + 1) + 48f
                : SailAbout is TacSimPlaceAbout about ? Math.Max(80f, 14f * (TacSimSocialAndMailModal.LinesOf(about.About, 160) + TacSimSocialAndMailModal.LinesOf(about.Why, 160)) + 48f)
                : 80f;
            _sailingOutputViewportRect.offsetMax = new Vector2(0f, (IsSailingLegPreviewVisible ? -218f : -182f) + _sailingRowsShift);
            // The window has a fixed size, and the other two are stretched in it.
            float Span(RectTransform rect) => rect.offsetMax.y - rect.offsetMin.y;
            float room = Span(_tradePanel.GetComponent<RectTransform>()) + Span(_sailingTabBody.GetComponent<RectTransform>()) + Span(_sailingOutputViewportRect);
            float height = 8f;
            foreach (RectTransform row in _sailingOrderCardsContent)
                if (row.gameObject.activeSelf) height += row.sizeDelta.y + 4f;
            // One row of the plan with its buttons always shows; what then has no room is a turn of the wheel away.
            height = Math.Min(height, Math.Max(room - 12f - answersHeight, 50f));
            _sailingOrdersCardsRt.offsetMin = new Vector2(8f, -(height + 6f));
            _sailingTextScrollViewportRect.offsetMax = new Vector2(0f, -(height + 12f));
        }

        private void BuildSailingTab()
        {
            // ---- TAB 2: SAILING PLAN & CORRIDOR ROUTE BUILDER ----
            _sailingTabBody = CreatePanel(_tradePanel.transform, "SailingTabBody", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(16f, 14f), new Vector2(-16f, -154f), Color.clear);

            var portStrip = CreatePanel(_sailingTabBody.transform, "CorridorPortBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -PortStripHeight), Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.9f));
            _sailingPortStripRect = portStrip.GetComponent<RectTransform>();
            var pLbl = CreateText(portStrip.transform, "CORRIDOR PORT:", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.75f, 0.88f, 0.96f));
            SetRect(pLbl.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(12f, 0f), new Vector2(142f, 0f));

            // The ports that she can clear for share the strip right of the label, and a text shrinks to fit (best fit)
            // instead of overflowing.
            var portButtons = CreatePanel(portStrip.transform, "CorridorPortButtons", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(148f, 4f), new Vector2(-4f, -4f), Color.clear);
            for (int i = 0; i < MostPortButtons; i++)
            {
                int idx = i;
                var pb = CreateButton(portButtons.transform, string.Empty, new Color(0.14f, 0.26f, 0.38f), () => SelectDestinationPort(SailingPorts[idx].Venue));
                var pbText = pb.GetComponentInChildren<Text>();
                if (pbText != null)
                {
                    pbText.horizontalOverflow = HorizontalWrapMode.Wrap;
                    pbText.resizeTextForBestFit = true;
                    pbText.resizeTextMinSize = 8;
                    pbText.resizeTextMaxSize = 13;
                }
                _destPortImages.Add(pb.GetComponent<Image>());
                _destPortTexts.Add(pbText);
                pb.gameObject.SetActive(false);
            }

            // Golden active quest corridor destination banner (shown only when a quest targets a corridor port)
            _sailingQuestBanner = CreatePanel(_sailingTabBody.transform, "SailingQuestBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -72f), new Vector2(0f, -44f), new Color(0.24f, 0.18f, 0.05f, 0.96f));
            _sailingQuestBannerImg = _sailingQuestBanner.GetComponent<Image>();
            _sailingQuestAccentImg = CreatePanel(_sailingQuestBanner.transform, "QuestAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(1f, 0.84f, 0.24f, 1f)).GetComponent<Image>();
            _sailingQuestBannerText = CreateText(_sailingQuestBanner.transform, "[QUEST] Destination", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.90f, 0.45f));
            _sailingQuestBannerText.resizeTextForBestFit = true;
            _sailingQuestBannerText.resizeTextMinSize = 9;
            _sailingQuestBannerText.resizeTextMaxSize = 12;
            SetRect(_sailingQuestBannerText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 0f), new Vector2(-180f, 0f));
            _sailingExchangeJumpBtn = CreateButton(_sailingQuestBanner.transform, "EXCHANGE", new Color(0.20f, 0.44f, 0.56f), () => HandleSailingExchangeJumpClicked());
            SetRect(_sailingExchangeJumpBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-264f, 3f), new Vector2(-178f, -3f));
            _sailingExchangeJumpBtnLbl = _sailingExchangeJumpBtn.GetComponentInChildren<Text>();
            _sailingExchangeJumpBtn.gameObject.SetActive(false);
            _sailingQuestActionBtn = CreateButton(_sailingQuestBanner.transform, "SELECT QUEST PORT", new Color(0.56f, 0.40f, 0.10f), () => TriggerSailingQuestAction());
            SetRect(_sailingQuestActionBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-172f, 3f), new Vector2(-6f, -3f));
            _sailingQuestActionBtnLbl = _sailingQuestActionBtn.GetComponentInChildren<Text>();
            _sailingQuestBanner.SetActive(false);

            // 2 rows of 1-click Captain's Standing Order & Passage Actions (exact crates/tacsim/src/port/orders.rs syntax)
            var row1 = CreatePanel(_sailingTabBody.transform, "OrderRow1", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -88f), new Vector2(0f, -46f), Color.clear);
            _sailingOrderRow1Rect = row1.GetComponent<RectTransform>();
            var r1Hlg = row1.AddComponent<HorizontalLayoutGroup>();
            r1Hlg.spacing = 8f; r1Hlg.childControlWidth = true; r1Hlg.childControlHeight = true; r1Hlg.childForceExpandWidth = true;

            _sailingPlanBtn = CreateButton(row1.transform, "Check Again", new Color(0.14f, 0.42f, 0.54f), () => _boundTradeState?.Passages.Refresh());
            _sailingUndockBtn = CreateButton(row1.transform, "Clear & Undock", new Color(0.14f, 0.54f, 0.34f), () =>
            {
                if (SailTo != null && !IsSailingUndockBlocked(out _) && SailPassage.CanDepart == true) OnCommandSubmitted?.Invoke(SailingCommand("+ship/undock"));
            });
            _sailingUndockBtnLbl = _sailingUndockBtn.GetComponentInChildren<Text>();
            _sailingQuickTopUpBtn = CreateButton(row1.transform, "Top Up Supplies", new Color(0.14f, 0.48f, 0.64f), () =>
                TriggerSailingQuickTopUp());
            _sailingQuickTopUpLbl = _sailingQuickTopUpBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_sailingQuickTopUpBtn);
            _sailingQuickTopUpBtn.gameObject.SetActive(false);
            CreateButton(row1.transform, "+ Bunker Fuel (fill)", new Color(0.48f, 0.32f, 0.12f), () => FileStep("+ship/order buy propellant fill"));
            CreateButton(row1.transform, "+ Provisions (fill)", new Color(0.32f, 0.26f, 0.48f), () => FileStep("+ship/order buy provisions fill"));
            CreateButton(row1.transform, "+ Buy Metals", new Color(0.14f, 0.44f, 0.36f), () => FileStep($"+ship/order buy metals {GetOrderTradeQty()}"));

            var row2 = CreatePanel(_sailingTabBody.transform, "OrderRow2", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -136f), new Vector2(0f, -94f), Color.clear);
            _sailingOrderRow2Rect = row2.GetComponent<RectTransform>();
            var r2Hlg = row2.AddComponent<HorizontalLayoutGroup>();
            r2Hlg.spacing = 8f; r2Hlg.childControlWidth = true; r2Hlg.childControlHeight = true; r2Hlg.childForceExpandWidth = true;

            _sailingViaToggleBtn = CreateButton(row2.transform, "Route: The fastest", new Color(0.16f, 0.36f, 0.52f), () => NextSailingWay());
            _sailingViaToggleLbl = _sailingViaToggleBtn.GetComponentInChildren<Text>();
            _sailingViaToggleBtn.gameObject.SetActive(false);
            CreateButton(row2.transform, "+ Sell Volatiles (all)", new Color(0.46f, 0.34f, 0.14f), () => FileStep("+ship/order sell volatiles all"));
            CreateButton(row2.transform, "+ Sell Alloys (all)", new Color(0.46f, 0.34f, 0.14f), () => FileStep("+ship/order sell structural_alloys all"));
            _sailingThrottleBtn = CreateButton(row2.transform, "Full Throttle", new Color(0.16f, 0.36f, 0.52f), () => NextSailingThrottle());
            _sailingThrottleLbl = _sailingThrottleBtn.GetComponentInChildren<Text>();
            _sailingThrottleBtn.gameObject.SetActive(false);
            _sailingArriveBtn = CreateButton(row2.transform, "Arrive: Soonest", new Color(0.16f, 0.36f, 0.52f), () => NextSailingArrival());
            _sailingArriveLbl = _sailingArriveBtn.GetComponentInChildren<Text>();
            _sailingHourInput = CreateInputField(row2.transform, "07:10, your time", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _sailingHourInput.onValueChanged.AddListener(_ =>
            {
                if (_boundTradeState == null || !IsHour(_boundTradeState.Passages.Arrive)) return;
                _boundTradeState.Passages.Arrive = TypedHour(_sailingHourInput);
                RefreshSailingOutputBox();
            });
            _sailingHourInput.gameObject.SetActive(false);
            _sailingDepartBtn = CreateButton(row2.transform, "File Sailing Plan", new Color(0.16f, 0.50f, 0.42f), () =>
            {
                if (SailTo == null || IsSailingPlanBlocked(out _)) return;
                DraftRun($"Depart for {TacSimTradeAndShipState.FormatArrivalPortDisplayName(SailTo)}", new List<string> { SailingCommand("+ship/order depart") });
            });
            _sailingDepartBtnLbl = _sailingDepartBtn.GetComponentInChildren<Text>();
            _sailingTopLoopBtn = CreateButton(row2.transform, "Queue Top Loop", new Color(0.14f, 0.54f, 0.36f), () => TriggerQueueTopBulletinLoop());
            _sailingTopLoopBtnLbl = _sailingTopLoopBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_sailingTopLoopBtn);
            _sailingTopLoopBtn.gameObject.SetActive(false);
            _sailingBackhaulBtn = CreateButton(row2.transform, "Queue Backhaul", new Color(0.16f, 0.46f, 0.56f), () => TriggerQueueDestinationBackhaul());
            _sailingBackhaulBtnLbl = _sailingBackhaulBtn.GetComponentInChildren<Text>();
            ConfigureTopStripButtonLabel(_sailingBackhaulBtn);
            _sailingBackhaulBtn.gameObject.SetActive(false);
            CreateButton(row2.transform, "Standing Orders", new Color(0.16f, 0.32f, 0.44f), () =>
            {
                _twice.Disarm();
                OnCommandSubmitted?.Invoke("+ship/orders");
            });

            // Wave NO / NT: Custom Sailing Order Leg Builder row (Buy / Sell / Await Rigs) + live Preview strip
            var row3 = CreatePanel(_sailingTabBody.transform, "OrderRow3", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -176f), new Vector2(0f, -140f), Color.clear);
            _sailingOrderRow3Rect = row3.GetComponent<RectTransform>();
            var r3Hlg = row3.AddComponent<HorizontalLayoutGroup>();
            r3Hlg.spacing = 6f; r3Hlg.childControlWidth = true; r3Hlg.childControlHeight = true; r3Hlg.childForceExpandWidth = true;

            _sailingLegActionBtn = CreateButton(row3.transform, "LEG: BUY", new Color(0.14f, 0.44f, 0.56f), () =>
            {
                if (_sailingLegAction == "buy")
                {
                    _sailingLegAction = "sell";
                    _sailingLegIsBuy = false;
                    if (_sailingLegQtyMode == "fill") _sailingLegQtyMode = "all";
                }
                else if (_sailingLegAction == "sell")
                {
                    // Review B-177: Preserve buy/sell qty separately so default "10" never leaks into `until=10h`.
                    if (_sailingLegQtyInput != null)
                    {
                        _sailingLegSavedQtyText = _sailingLegQtyInput.text;
                        _sailingLegQtyInput.text = _sailingLegSavedAwaitHoursText;
                    }
                    _sailingLegAction = "await";
                    _sailingLegIsBuy = false;
                }
                else
                {
                    if (_sailingLegQtyInput != null)
                    {
                        if (_sailingLegAction == "await")
                            _sailingLegSavedAwaitHoursText = _sailingLegQtyInput.text;
                        else if (_sailingLegAction == "depart")
                            _sailingDepartAtCustom = _sailingLegQtyInput.text;
                        _sailingLegQtyInput.text = string.IsNullOrWhiteSpace(_sailingLegSavedQtyText)
                            ? "10"
                            : _sailingLegSavedQtyText;
                    }
                    if (_sailingLegLimitInput != null && _sailingLegAction == "depart")
                    {
                        _sailingDepartUntilCustom = _sailingLegLimitInput.text;
                        _sailingLegLimitInput.text = string.Empty;
                    }
                    _sailingLegAction = "buy";
                    _sailingLegIsBuy = true;
                    if (_sailingLegQtyMode == "all") _sailingLegQtyMode = "count";
                }
                RefreshSailingLegPreview();
            });
            _sailingLegActionBtnLbl = _sailingLegActionBtn.GetComponentInChildren<Text>();
            _sailingLegGoodBtn = CreateButton(row3.transform, "Good: metals", new Color(0.16f, 0.34f, 0.44f), () =>
            {
                if (_sailingLegAction == "await")
                {
                    _sailingAwaitRigSlot = (_sailingAwaitRigSlot + 1) % (TacSimEconomyParsers.MaxBayRigSlots + 1);
                }
                else if (_sailingLegAction == "depart")
                {
                    _sailingDepartAtIndex = (_sailingDepartAtIndex + 1) % TacSimEconomyParsers.DepartAtPresets.Length;
                    _sailingDepartAtCustom = TacSimEconomyParsers.DepartAtPresets[_sailingDepartAtIndex];
                    if (_sailingLegQtyInput != null) _sailingLegQtyInput.text = _sailingDepartAtCustom;
                }
                else
                {
                    _sailingLegGoodIndex = (_sailingLegGoodIndex + 1) % SailingLegGoods.Length;
                    string g = SailingLegGoods[_sailingLegGoodIndex];
                    if (_sailingLegQtyMode == "fill" && g != "propellant" && g != "provisions")
                        _sailingLegQtyMode = "count";
                }
                RefreshSailingLegPreview();
            });
            _sailingLegGoodBtnLbl = _sailingLegGoodBtn.GetComponentInChildren<Text>();
            _sailingLegDestBtn = CreateButton(row3.transform, "To", new Color(0.16f, 0.34f, 0.44f), () =>
            {
                var ports = LegPorts;
                if (ports.Count == 0) return;
                string now = LegDest;
                _sailingLegDest = ports[(ports.FindIndex(port => port.Venue == now) + 1) % ports.Count].Venue;
                _sailingLegArrive = null;
                RefreshSailingLegPreview();
            });
            _sailingLegDestBtnLbl = _sailingLegDestBtn.GetComponentInChildren<Text>();
            _sailingLegQtyModeBtn = CreateButton(row3.transform, "Mode: Qty", new Color(0.18f, 0.30f, 0.40f), () =>
            {
                if (_sailingLegAction == "await")
                {
                    int curIdx = Array.IndexOf(SailingAwaitHourPresets, _sailingAwaitUntilHours);
                    int nextIdx = (curIdx + 1) % SailingAwaitHourPresets.Length;
                    _sailingAwaitUntilHours = SailingAwaitHourPresets[nextIdx];
                    if (_sailingLegQtyInput != null)
                    {
                        _sailingLegSavedAwaitHoursText = _sailingAwaitUntilHours > 0
                            ? _sailingAwaitUntilHours.ToString(CultureInfo.InvariantCulture)
                            : string.Empty;
                        _sailingLegQtyInput.text = _sailingLegSavedAwaitHoursText;
                    }
                }
                else if (_sailingLegAction == "depart")
                {
                    _sailingLegArrive = NextArrival(TacSimArrival.Later, _sailingLegArrive);
                }
                else
                {
                    string g = SailingLegGoods[_sailingLegGoodIndex];
                    bool isCons = g == "propellant" || g == "provisions";
                    if (_sailingLegIsBuy)
                        _sailingLegQtyMode = (_sailingLegQtyMode == "count" && isCons) ? "fill" : "count";
                    else
                        _sailingLegQtyMode = _sailingLegQtyMode == "count" ? "all" : "count";
                }
                RefreshSailingLegPreview();
            });
            _sailingLegQtyModeBtnLbl = _sailingLegQtyModeBtn.GetComponentInChildren<Text>();
            _sailingLegQtyInput = CreateInputField(row3.transform, "Qty", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _sailingLegQtyInput.text = "10";
            _sailingLegQtyInput.onValueChanged.AddListener(_ => RefreshSailingLegPreview());
            _sailingLegLimitInput = CreateInputField(row3.transform, "Max/Min cr", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _sailingLegLimitInput.onValueChanged.AddListener(_ => RefreshSailingLegPreview());
            _sailingLegHourInput = CreateInputField(row3.transform, "07:10, your time", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _sailingLegHourInput.onValueChanged.AddListener(_ => RefreshSailingLegPreview());
            _sailingLegHourInput.gameObject.SetActive(false);
            _sailingLegQueueBtn = CreateButton(row3.transform, "+ Queue Leg", new Color(0.14f, 0.54f, 0.38f), () => TriggerQueueCustomSailingLegForTests());
            _sailingLegQueueBtnLbl = _sailingLegQueueBtn.GetComponentInChildren<Text>();
            CreateButton(row3.transform, "Sched Depart", new Color(0.16f, 0.42f, 0.48f), () =>
            {
                if (_sailingLegAction != "depart")
                {
                    if (_sailingLegQtyInput != null)
                    {
                        if (_sailingLegAction == "await")
                            _sailingLegSavedAwaitHoursText = _sailingLegQtyInput.text;
                        else
                            _sailingLegSavedQtyText = _sailingLegQtyInput.text;
                    }
                    _sailingLegAction = "depart";
                    _sailingLegIsBuy = false;
                    if (_sailingLegQtyInput != null) _sailingLegQtyInput.text = _sailingDepartAtCustom;
                    if (_sailingLegLimitInput != null) _sailingLegLimitInput.text = _sailingDepartUntilCustom;
                }
                else
                {
                    if (_sailingLegQtyInput != null)
                    {
                        _sailingDepartAtCustom = _sailingLegQtyInput.text;
                        _sailingLegQtyInput.text = string.IsNullOrWhiteSpace(_sailingLegSavedQtyText) ? "10" : _sailingLegSavedQtyText;
                    }
                    if (_sailingLegLimitInput != null)
                    {
                        _sailingDepartUntilCustom = _sailingLegLimitInput.text;
                        _sailingLegLimitInput.text = string.Empty;
                    }
                    _sailingLegAction = "buy";
                    _sailingLegIsBuy = true;
                }
                RefreshSailingLegPreview();
            });

            _sailingLegPreviewStrip = CreatePanel(_sailingTabBody.transform, "OrderLegPreviewStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -212f), new Vector2(0f, -180f), new Color(0.05f, 0.14f, 0.22f, 0.96f));
            _sailingLegPreviewRect = _sailingLegPreviewStrip.GetComponent<RectTransform>();
            _sailingLegPreviewBg = _sailingLegPreviewStrip.GetComponent<Image>();
            CreatePanel(_sailingLegPreviewStrip.transform, "OrderLegPreviewAccent", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(3f, 0f), new Color(0.32f, 0.86f, 0.96f, 1f));
            _sailingLegPreviewLabel = CreateText(_sailingLegPreviewStrip.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
            _sailingLegPreviewLabel.supportRichText = true;
            _sailingLegPreviewLabel.resizeTextForBestFit = true;
            _sailingLegPreviewLabel.resizeTextMinSize = 9;
            _sailingLegPreviewLabel.resizeTextMaxSize = 11;
            SetRect(_sailingLegPreviewLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 2f), new Vector2(-146f, -2f));
            _sailingLegClampBtn = CreateButton(_sailingLegPreviewStrip.transform, "CLAMP QTY", new Color(0.56f, 0.36f, 0.12f), () => TriggerClampSailingLegQtyForTests());
            _sailingLegClampBtnLbl = _sailingLegClampBtn.GetComponentInChildren<Text>();
            if (_sailingLegClampBtnLbl != null) _sailingLegClampBtnLbl.fontSize = 10;
            SetRect(_sailingLegClampBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-138f, 3f), new Vector2(-8f, -3f));
            _sailingLegClampBtn.gameObject.SetActive(false);
            _sailingLegPreviewStrip.SetActive(false);

            var sailViewport = CreatePanel(_sailingTabBody.transform, "SailingOutputViewport", new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, -218f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            _sailingOutputViewportRect = sailViewport.GetComponent<RectTransform>();
            sailViewport.AddComponent<RectMask2D>();

            // Wave E: Interactive Filed Sailing Plan Order Cards panel docked at top of SailingOutputViewport
            _sailingOrdersCardsPanel = CreatePanel(sailViewport.transform, "SailingOrdersCardsPanel", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -124f), new Vector2(-8f, -6f), new Color(0.04f, 0.09f, 0.14f, 0.96f));
            _sailingOrdersCardsRt = _sailingOrdersCardsPanel.GetComponent<RectTransform>();
            var planViewport = CreatePanel(_sailingOrdersCardsPanel.transform, "SailingOrderCardsViewport", Vector2.zero, Vector2.one, new Vector2(6f, 4f), new Vector2(-6f, -4f), Color.clear);
            _sailingOrderCardsContent = TacSimReadingPane.AddColumn(planViewport, 4f, rowsHaveOwnHeight: true);
            var planLine = CreateText(_sailingOrderCardsContent, "Loading...", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            planLine.horizontalOverflow = HorizontalWrapMode.Wrap;
            planLine.rectTransform.sizeDelta = new Vector2(0f, 30f);
            _sailingPlanRows = new TacSimActRows(_sailingOrderCardsContent, planLine, 110,
                at => CreatePanel(at, "SailingOrderCard", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.05f, 0.11f, 0.18f, 0.94f)),
                at => CreateText(at, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, Color.white),
                (at, press) => CreateButton(at, string.Empty, new Color(0.14f, 0.38f, 0.48f), press),
                _twice, ActOnPlan, () => _hullsView,
                at => CreateInputField(at, string.Empty, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero), card => PlanDraft.BoxOf(card));
            _sailingOrdersCardsPanel.SetActive(false);

            var sailTextViewport = CreatePanel(sailViewport.transform, "SailingTextScrollViewport", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
            _sailingTextScrollViewportRect = sailTextViewport.GetComponent<RectTransform>();
            sailTextViewport.AddComponent<RectMask2D>();
            var sailScroll = TacSimScroll.AddTo(sailTextViewport);
            _sailingPlanOutputText = CreateText(sailTextViewport.transform, "Select a corridor destination above to preview burn & stores or queue captain's standing orders.", 14, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.86f, 0.94f, 1f));
            _sailingPlanOutputText.supportRichText = true;
            _sailingPlanOutputText.horizontalOverflow = HorizontalWrapMode.Wrap;
            _sailingPlanOutputText.verticalOverflow = VerticalWrapMode.Overflow;
            var sFitter = _sailingPlanOutputText.gameObject.AddComponent<ContentSizeFitter>();
            sFitter.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            sFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _sailingPlanOutputText.rectTransform.anchorMin = new Vector2(0f, 1f);
            _sailingPlanOutputText.rectTransform.anchorMax = new Vector2(1f, 1f);
            _sailingPlanOutputText.rectTransform.pivot = new Vector2(0.5f, 1f);
            _sailingPlanOutputText.rectTransform.offsetMin = new Vector2(12f, 0f);
            _sailingPlanOutputText.rectTransform.offsetMax = new Vector2(-12f, 0f);
            sailScroll.viewport = _sailingTextScrollViewportRect;
            sailScroll.content = _sailingPlanOutputText.rectTransform;
            sailScroll.horizontal = false;
            sailScroll.vertical = true;
            sailScroll.movementType = ScrollRect.MovementType.Clamped;
            sailScroll.scrollSensitivity = TacSimEconomyPanels.ScrollSpeed;
        }

        private void ResetSailing()
        {
            if (_sailingPlanOutputText != null)
                _sailingPlanOutputText.text = "Select a corridor destination above to dry-run burn/stores (+ship/plan) or queue automated captain's orders (+ship/order).";
            ResetSailingLegBuilder();
        }
    }
}
