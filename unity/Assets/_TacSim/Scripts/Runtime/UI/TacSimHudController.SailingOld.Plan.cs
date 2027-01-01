using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The old half of the tab Sailing plan about the orders: the leg builder, the run to file, the filed plan, and the runs that the client finds.</summary>
    public sealed partial class TacSimHudController
    {
        private GameObject _sailingOrdersCardsPanel;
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
        private RectTransform _oldPlan, _sailingOrderRow3Rect, _sailingLegPreviewRect, _sailingOutputViewportRect;

        private List<(string Venue, string Name)> LegPorts => PlanAhead.PlacesFor(PlanDraft.Orders.Count).ToList();
        /// <summary>Where the departure of the leg builder goes: the port of the desk, until the player picks another one.</summary>
        private string LegDest => LegPorts.Exists(port => port.Venue == _sailingLegDest) ? _sailingLegDest : SailTo;

        /// <summary>Adds one more order, or says why it cannot be added now.</summary>
        private bool FileStep(string command) => AddToPlan("Order", new[] { command });

        partial void PutPlan()
        {
            _oldPlan = TacSimKitChoices.Root(Sailing.Into, "SailingOldPlan");
            RectTransform Row(string name, float top)
            {
                var row = CreatePanel(_oldPlan, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -top - 42f), new Vector2(0f, -top), Color.clear);
                var side = row.AddComponent<HorizontalLayoutGroup>();
                side.spacing = 8f; side.childControlWidth = true; side.childControlHeight = true; side.childForceExpandWidth = true;
                return row.GetComponent<RectTransform>();
            }
            BuildOldOrders(Row("PlanRow1", 0f).gameObject);
            var second = Row("PlanRow2", 48f).gameObject;
            BuildOldSales(second);
            BuildOldLoops(second);
            BuildOldLeg();
            var cards = CreatePanel(_oldPlan, "SailingOutputViewport", Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, -172f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            _sailingOutputViewportRect = cards.GetComponent<RectTransform>();
            cards.AddComponent<RectMask2D>();
            BuildOldCards(cards);
            Sailing.Put(TacSimSailingPage.Plan, new OldPlan(this));
        }

        /// <summary>The old half as a page, until the new one comes.</summary>
        private sealed class OldPlan : ITacSimSailingView
        {
            private readonly TacSimHudController _hud;
            internal OldPlan(TacSimHudController hud) => _hud = hud;
            public void Draw(Vector2 size)
            {
                TacSimKitChoices.Place(_hud._oldPlan, 0f, 0f, size.x, size.y);
                _hud.DrawOldBackhaul(_hud.SailTo);
                _hud.RefreshSailingOrderCards();
            }
            public void SetShown(bool on) => TacSimKitWords.Switch(_hud._oldPlan, on);
            public void Reset() => _hud.ResetSailingLegBuilder();
            public bool Leaves() => false;
            public void Follow() { }
            public string Words => string.Join("\n", _hud._oldPlan.GetComponentsInChildren<Text>().Select(text => text.text));
        }

        private void LayOutOldPlan()
        {
            if (_sailingOutputViewportRect != null) _sailingOutputViewportRect.offsetMax = new Vector2(0f, IsSailingLegPreviewVisible ? -172f : -136f);
        }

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

        public bool IsSailingLegPreviewVisible => _sailingLegPreviewStrip != null && _sailingLegPreviewStrip.activeSelf;
        public string SailingLegPreviewSummarySnapshot => _sailingLegPreviewLabel != null ? _sailingLegPreviewLabel.text : string.Empty;
        public string SailingLegPreviewCommandSnapshot => _sailingLegPreviewCmd;
        public int SailingLegClampQtySnapshot => _sailingLegClampQty;
        public bool IsSailingLegClampVisible => _sailingLegClampBtn != null && _sailingLegClampBtn.gameObject.activeSelf;
        public string SailingLegClampLabelSnapshot => _sailingLegClampBtnLbl != null ? _sailingLegClampBtnLbl.text : string.Empty;
        public bool IsSailingLegQueueInteractable => _sailingLegQueueBtn != null && _sailingLegQueueBtn.interactable;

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

        private int GetOrderTradeQty()
        {
            if (_boundTradeState == null) return 25;
            return _boundTradeState.SelectedSellAll ? 50 : Mathf.Max(5, _boundTradeState.SelectedTradeQuantity);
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
            string why = WhyNotAdd(1);
            if (_sailingLegQueueBtn != null) _sailingLegQueueBtn.interactable = why == null && !string.IsNullOrEmpty(_sailingLegPreviewCmd);
            if (why != null && _sailingLegPreviewStrip != null && _sailingLegPreviewLabel != null)
            {
                _sailingLegPreviewLabel.text = $"<color=#FFAA55><b>[NOT NOW]</b></color> {MushProtocol.EscapeUnityRichText(why)}";
                if (_sailingLegPreviewBg != null) _sailingLegPreviewBg.color = new Color(0.24f, 0.13f, 0.08f, 0.96f);
                if (_sailingLegClampBtn != null) _sailingLegClampBtn.gameObject.SetActive(false);
                _sailingLegPreviewStrip.SetActive(true);
            }
            LayOutOldPlan();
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

        private void DrawOldBackhaul(string destCode)
        {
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
                    bhSb.Append($"TOP BIDS ({destBrief.DestPortName}): {destBrief.TopBidsSummary}");
                }
                if (_hasDestBackhaul)
                {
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
                preDepartPortId: TacSimEconomyParsers.DepartureToBuyPort(PlanAhead, s.BuyPortId, s.BuyPortId));
            return AddToPlan($"{s.GoodLabel} → {s.SellPortName}", cmds);
        }

        private bool TriggerQueueDestinationBackhaul()
        {
            if (!_hasDestBackhaul || _boundTradeState == null || IsSailingUndockBlocked(out _))
                return false;
            var b = _cachedDestBackhaul;
            if (b.LoadableQty <= 0 || string.IsNullOrEmpty(b.GoodSlug) || string.IsNullOrEmpty(b.SellPortId))
                return false;
            return AddToPlan($"{b.GoodLabel} → {b.SellPortName}", BackhaulCommands());
        }

        private bool BackhaulNeedsDeparture => TacSimEconomyParsers.DepartureToBuyPort(
            PlanAhead, ResolveCurrentOriginPortForSailing(), _cachedDestBackhaul.DestPortId) != null;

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

            if (_sailingTopLoopBtn != null && _hasTopSailingLoop && WhyNoRun(3) != null)
                _sailingTopLoopBtn.interactable = false;
            if (_sailingBackhaulBtn != null && _hasDestBackhaul && WhyNoRun(BackhaulNeedsDeparture ? 4 : 3) != null)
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
            cards.InsertRange(0, PlanDraft.Cards(_boundTradeState.Passages.Leaving(PlanDraft.Leaves, SailingPlan.LeavesAtOnce)));
            _sailingPlanRows.Draw(cards, _hullsView.Notice);
            _sailingOrdersCardsPanel.SetActive(true);
        }

        private void BuildOldOrders(GameObject row1)
        {
            CreateButton(row1.transform, "+ Bunker Fuel (fill)", new Color(0.48f, 0.32f, 0.12f), () => FileStep("+ship/order buy propellant fill"));
            CreateButton(row1.transform, "+ Provisions (fill)", new Color(0.32f, 0.26f, 0.48f), () => FileStep("+ship/order buy provisions fill"));
            CreateButton(row1.transform, "+ Buy Metals", new Color(0.14f, 0.44f, 0.36f), () => FileStep($"+ship/order buy metals {GetOrderTradeQty()}"));
        }

        private void BuildOldSales(GameObject row2)
        {
            CreateButton(row2.transform, "+ Sell Volatiles (all)", new Color(0.46f, 0.34f, 0.14f), () => FileStep("+ship/order sell volatiles all"));
            CreateButton(row2.transform, "+ Sell Alloys (all)", new Color(0.46f, 0.34f, 0.14f), () => FileStep("+ship/order sell structural_alloys all"));
        }

        private void BuildOldLoops(GameObject row2)
        {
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
        }

        private void BuildOldLeg()
        {
            // Wave NO / NT: Custom Sailing Order Leg Builder row (Buy / Sell / Await Rigs) + live Preview strip
            var row3 = CreatePanel(_oldPlan, "OrderRow3", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -130f), new Vector2(0f, -94f), Color.clear);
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

            _sailingLegPreviewStrip = CreatePanel(_oldPlan, "OrderLegPreviewStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -166f), new Vector2(0f, -134f), new Color(0.05f, 0.14f, 0.22f, 0.96f));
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
        }

        private void BuildOldCards(GameObject sailViewport)
        {
            // Wave E: Interactive Filed Sailing Plan Order Cards panel docked at top of SailingOutputViewport
            _sailingOrdersCardsPanel = CreatePanel(sailViewport.transform, "SailingOrdersCardsPanel", Vector2.zero, Vector2.one, new Vector2(8f, 6f), new Vector2(-8f, -6f), new Color(0.04f, 0.09f, 0.14f, 0.96f));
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
        }
    }
}
