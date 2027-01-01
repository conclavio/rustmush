using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The old half of the tab Sailing plan about the departure: the quest, the ports, the route, the arrivals, the undock and the text under them.</summary>
    public sealed partial class TacSimHudController
    {
        private readonly List<Image> _destPortImages = new List<Image>();
        private readonly List<Text> _destPortTexts = new List<Text>();

        /// <summary>The most ports that the strip of the sailing desk has room for.</summary>
        private const int MostPortButtons = 16;
        /// <summary>How many ports stand beside each other when each shows what it is under its name.</summary>
        private const int PortsInRow = 5;
        /// <summary>The ports on the strip, from the left. None while nobody has said which she can clear for.</summary>
        public IReadOnlyList<TacSimDestination> SailingPorts { get; private set; } = new List<TacSimDestination>();

        private Text _sailingPlanOutputText;
        private const float PortStripHeight = 40f;
        private RectTransform _oldDeparture, _sailingPortStripRect, _sailingOrderRow1Rect, _sailingOrderRow2Rect, _sailingTextScrollViewportRect;
        private string _oldDepartureOf;

        partial void PutDeparture()
        {
            _destPortImages.Clear();
            _destPortTexts.Clear();
            _oldDeparture = TacSimKitChoices.Root(Sailing.Into, "SailingOldDeparture");
            BuildOldPorts();
            _sailingOrderRow1Rect = OldRow(_oldDeparture, "OrderRow1");
            BuildOldUndock(_sailingOrderRow1Rect.gameObject);
            _sailingOrderRow2Rect = OldRow(_oldDeparture, "OrderRow2");
            BuildOldRoute(_sailingOrderRow2Rect.gameObject);
            BuildOldArrivals(_sailingOrderRow2Rect.gameObject);
            BuildOldText(_oldDeparture.gameObject);
            Sailing.Put(TacSimSailingPage.Departure, new OldDeparture(this));
        }

        private RectTransform OldRow(RectTransform on, string name)
        {
            var row = CreatePanel(on, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -42f), Vector2.zero, Color.clear);
            var side = row.AddComponent<HorizontalLayoutGroup>();
            side.spacing = 8f; side.childControlWidth = true; side.childControlHeight = true; side.childForceExpandWidth = true;
            return row.GetComponent<RectTransform>();
        }

        /// <summary>The old half as a page, until the new one comes.</summary>
        private sealed class OldDeparture : ITacSimSailingView
        {
            private readonly TacSimHudController _hud;
            internal OldDeparture(TacSimHudController hud) => _hud = hud;
            public void Draw(Vector2 size)
            {
                TacSimKitChoices.Place(_hud._oldDeparture, 0f, 0f, size.x, size.y);
                _hud.RefreshSailingQuestGuidance();
                _hud.DrawOldDeparturePage();
            }
            public void SetShown(bool on) => TacSimKitWords.Switch(_hud._oldDeparture, on);
            public void Reset() => _hud.ResetOldDeparture();
            public bool Leaves() => false;
            public void Follow() => _hud.SyncSailingUndockLabel();
            public string Words => _hud.SailingOutputSnapshot;
        }

        private void DrawOldDeparturePage()
        {
            if (_oldDepartureOf != SailTo)
            {
                // The text begins with what the port is, so it shows from its first line.
                _oldDepartureOf = SailTo;
                _sailingPlanOutputText.rectTransform.anchoredPosition = Vector2.zero;
            }
            var sb = new StringBuilder(640);
            DrawOldDeparture(sb);
            DrawOldText(sb);
            LayoutRebuilder.ForceRebuildLayoutImmediate(_sailingPlanOutputText.rectTransform);
        }

        /// <summary>The rows lie under the strip of ports, which is higher when it has more rows of them, and under the quest.</summary>
        private void LayOutSailingRows(float portStripHeight)
        {
            void Lay(RectTransform row, float top, float high)
            {
                row.offsetMin = new Vector2(0f, -top - high);
                row.offsetMax = new Vector2(0f, -top);
            }
            Lay(_sailingPortStripRect, 0f, portStripHeight);
            Lay(_sailingQuestBanner.GetComponent<RectTransform>(), portStripHeight + 4f, 28f);
            float y = portStripHeight + 6f + (IsSailingQuestBannerVisible ? 32f : 0f);
            Lay(_sailingOrderRow1Rect, y, 42f);
            Lay(_sailingOrderRow2Rect, y + 48f, 42f);
            _sailingTextScrollViewportRect.offsetMax = new Vector2(0f, -y - 96f);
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

        private Button _sailingThrottleBtn;
        private Text _sailingThrottleLbl;
        private Button _sailingArriveBtn;
        private Text _sailingArriveLbl;
        private InputField _sailingHourInput;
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

        /// <summary>The next place on the way that a route to the port can take, and after the last one the fastest route again.</summary>
        private void NextSailingWay()
        {
            var ways = _boundTradeState?.Passages.Ports?.Find(port => port.Venue == SailTo)?.Via;
            if (ways == null) return;
            int now = ways.FindIndex(way => way.Id == SailVia);
            _boundTradeState.PreferredVia = now + 1 < ways.Count ? ways[now + 1].Id : null;
            DrawSailing();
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
            DrawSailing();
        }

        /// <summary>One press asks for one passage.</summary>
        private void NextSailingArrival()
        {
            if (_boundTradeState == null) return;
            var passages = _boundTradeState.Passages;
            passages.Arrive = NextArrival(_sailingArrivals.Where(row => row.Arrive != null).Select(row => row.Arrive).ToList(), passages.Arrive);
            if (IsHour(passages.Arrive)) passages.Arrive = TypedHour(_sailingHourInput);
            DrawSailing();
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

        public void JumpFromSailingToExchange()
        {
            OpenTerminal(TradeTerminalTab.Exchange, PickShop());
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
                CloseTradeTerminal();
                OnCommandSubmitted?.Invoke(TacSimRecoverRig.Command);
                return;
            }
            if (_sailingExchangeJumpIsStepAshore)
            {
                if (IsAshoreBlocked(out _)) return;
                CloseTradeTerminal();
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
                    CloseTradeTerminal();
                    OnCommandSubmitted?.Invoke("+ship/leave");
                    return true;
                case SailingQuestActionMode.OpenExchange:
                    JumpFromSailingToExchange();
                    return true;
                case SailingQuestActionMode.TurnInNow:
                    if (string.IsNullOrEmpty(_sailingTurnInCmd)) return false;
                    string finishCmd = _sailingTurnInCmd;
                    CloseTradeTerminal();
                    OnCommandSubmitted?.Invoke(finishCmd);
                    return true;
                case SailingQuestActionMode.Wayfinder:
                    CloseTradeTerminal();
                    return QuestJournal != null && QuestJournal.TriggerTrackerWayfinder();
                case SailingQuestActionMode.RecoverRig:
                    CloseTradeTerminal();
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
                    else if (QuestJournal != null && QuestJournal.TryResolveContextualTradeNeed(_boundTradeState, out var need, out _) && need.IsTradedHere(_boundTradeState))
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

        public bool TriggerSailingQuickTopUp()
        {
            if (_sailingQuickTopUpIsStepAshore)
            {
                if (IsAshoreBlocked(out _)) return false;
                CloseTradeTerminal();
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

        private void DrawOldDeparture(StringBuilder sb)
        {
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
            int throttle = _boundTradeState.Passages.Throttle;
            _sailingThrottleBtn.gameObject.SetActive(passage.ThrottleThatFits.HasValue || throttle < 1000);
            _sailingThrottleLbl.text = passage.ThrottleThatFits is int fits ? $"Throttle {fits}" : $"Full Throttle (now {throttle})";

            bool onVoyage = _boundTradeState.HasPassage;
            if (onVoyage)
            {
                sb.AppendLine($"<color=#55EE99>{MushProtocol.EscapeUnityRichText(_boundTradeState.VoyageLine)}. {TacSimPassages.FuelIsSpent}</color>");
            }
            else if (destCode == null)
            {
                sb.AppendLine(_boundTradeState.Passages.Ports == null ? "The ports that she can clear for are unknown." : _boundTradeState.Passages.Ports.Count == 0 ? "She can clear for no port from here." : "Pick a place to see its flights.");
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
        }

        private void DrawOldText(StringBuilder sb)
        {
            var sailingLines = _tabEchoLines[TradeTerminalTab.Sailing];
            if (sailingLines.Count > 0)
            {
                sb.AppendLine("\n<color=#AADDFF><b>PORT / HELM TELEMETRY:</b></color>");
                for (int i = 0; i < sailingLines.Count; i++)
                    sb.AppendLine(sailingLines[i]);
            }
            _sailingPlanOutputText.text = sb.ToString();
        }

        private void BuildOldPorts()
        {
            var portStrip = CreatePanel(_oldDeparture, "CorridorPortBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -PortStripHeight), Vector2.zero, new Color(0.05f, 0.10f, 0.16f, 0.9f));
            _sailingPortStripRect = portStrip.GetComponent<RectTransform>();
            var pLbl = CreateText(portStrip.transform, "CORRIDOR PORT:", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.75f, 0.88f, 0.96f));
            SetRect(pLbl.rectTransform, new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(12f, 0f), new Vector2(142f, 0f));

            // The ports that she can clear for share the strip right of the label, and a text shrinks to fit (best fit)
            // instead of overflowing.
            var portButtons = CreatePanel(portStrip.transform, "CorridorPortButtons", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(148f, 4f), new Vector2(-4f, -4f), Color.clear);
            for (int i = 0; i < MostPortButtons; i++)
            {
                int idx = i;
                var pb = CreateButton(portButtons.transform, string.Empty, new Color(0.14f, 0.26f, 0.38f), () => PickTripTo(SailingPorts[idx].Venue));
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
            _sailingQuestBanner = CreatePanel(_oldDeparture, "SailingQuestBanner", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -72f), new Vector2(0f, -44f), new Color(0.24f, 0.18f, 0.05f, 0.96f));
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
        }

        private void BuildOldUndock(GameObject row1)
        {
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
        }

        private void BuildOldRoute(GameObject row2)
        {
            _sailingViaToggleBtn = CreateButton(row2.transform, "Route: The fastest", new Color(0.16f, 0.36f, 0.52f), () => NextSailingWay());
            _sailingViaToggleLbl = _sailingViaToggleBtn.GetComponentInChildren<Text>();
            _sailingViaToggleBtn.gameObject.SetActive(false);
        }

        private void BuildOldArrivals(GameObject row2)
        {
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
                DrawSailing();
            });
            _sailingHourInput.gameObject.SetActive(false);
            _sailingDepartBtn = CreateButton(row2.transform, "File Sailing Plan", new Color(0.16f, 0.50f, 0.42f), () =>
            {
                if (SailTo == null || IsSailingPlanBlocked(out _)) return;
                AddDeparture(SailingCommand("+ship/order depart"), SailTo);
            });
            _sailingDepartBtnLbl = _sailingDepartBtn.GetComponentInChildren<Text>();
        }

        private void BuildOldText(GameObject sailViewport)
        {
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

        private void ResetOldDeparture()
        {
            if (_sailingPlanOutputText != null)
                _sailingPlanOutputText.text = "Select a corridor destination above to dry-run burn/stores (+ship/plan) or queue automated captain's orders (+ship/order).";
            if (_sailingHourInput != null) _sailingHourInput.text = string.Empty;
        }
    }
}
