using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The solar chart: what holds its window (<see cref="TacSimChart"/>), its frame, what is picked and its three parts together. It asks for the
    /// chart, says how that stands, and is the one way out of the window. Each part draws itself (<see cref="ITacSimChartView"/>) and is put here
    /// by a file of its own: `.PutSky.cs`, `.PutPlaces.cs` and `.PutBelts.cs`.
    /// </summary>
    public sealed partial class TacSimSolarSystemMap : MonoBehaviour
    {
        public event Action OnRefreshChartRequested;
        public event Action<string> OnCommandRequested;
        public event Action<string> OnOpenSailingPlanRequested;
        /// <summary>The player adds a departure: the line `+ship/order depart ...` and the place. The chart closes, and the page with the orders under "To file" opens. Nothing is sent.</summary>
        public event Action<string, string> OnAddToPlanRequested;
        internal void AddToPlan(string order, string venue) => OnAddToPlanRequested?.Invoke(order, venue);
        /// <summary>The body and the site, or two nulls for the ground where the ship lies.</summary>
        public event Action<string, string> OnOpenGroundChartRequested;
        public event Action<IReadOnlyList<string>> OnTurnaroundCommandsRequested;
        public event Action OnOpenExchangeRequested;

        public enum OrbitalClusterZoneFilter
        {
            All = 0,
            Core = 1,
            Frontier = 2
        }

        /// <summary>`tools/tacsim-shot` and the exporter of the screens read this one and <see cref="_overlay"/> by their names.</summary>
        public OrbitalClusterZoneFilter ClusterZoneFilter { get; private set; } = OrbitalClusterZoneFilter.All;
        private GameObject _overlay;

        /// <summary>How long an answer can take before the chart says that none came.</summary>
        internal const float NoAnswerAfter = 5f;
        /// <summary>After a real hour the sky has moved by a day of the game, and an open chart is asked for again.</summary>
        internal const float OldAfter = 3_600f;
        /// <summary>Between two questions that the chart asks by itself.</summary>
        private const float BetweenQuestions = 5f;
        /// <summary>An open chart is drawn so often also without news: the passage that a card reads is dropped after two minutes, and a flight goes on.</summary>
        internal const float DrawsEach = 60f;
        internal const string NoAnswer = "No answer from the game.", NoFeed = "This server has no solar chart.";

        private Font _font;
        private TacSimQuestJournal _questJournal;
        private TacSimTradeAndShipState _boundTradeState;
        private SpaceFlightController _boundSpaceStage;

        /// <summary>The state that <see cref="Tell"/> has told, the words with it, and since when the chart is waited for.</summary>
        private PortSectionState _told = PortSectionState.Loading;
        private string _trouble;
        private float? _askedAt;
        private float _readAt, _drawnAt, _askedLastAt = float.MinValue;
        /// <summary>What the ship weighed at the last question: the hold and the tank.</summary>
        private (long, long)? _weighed;
        private PortSectionView _licenseRead;
        // The pick ends with the trip, so it goes when a voyage starts and when it is over.
        private bool _underWay;
        /// <summary>Something has changed since the last draw. A closed chart is drawn once, when it opens.</summary>
        private bool _isStale;
        private bool _isDrawing;

        internal TacSimChart Chart { get; private set; }
        /// <summary>What is picked. A view changes it with <see cref="Pick"/>.</summary>
        internal TacSimChartPick Picked { get; } = new TacSimChartPick();
        /// <summary>The surveys of the ground, by body.</summary>
        internal TacSimSurveys Surveys { get; } = new TacSimSurveys();
        /// <summary>The desk of all acts in the window. A first press does not live on under another window.</summary>
        internal TacSimKitDesk Desk { get; private set; }
        internal TacSimChartTab Tab { get; private set; }
        /// <summary>The three parts. Each is put here once, when the window is built.</summary>
        internal ITacSimChartView SkyView { get; private set; }
        internal ITacSimChartView PlacesView { get; private set; }
        internal ITacSimChartView BeltsView { get; private set; }

        private TacSimHudController _hud;
        internal TacSimHudController Hud => _hud != null ? _hud : _hud = GetComponent<TacSimHudController>();
        internal TacSimTradeAndShipState Trade => _boundTradeState;
        internal SpaceFlightController Space => _boundSpaceStage;
        internal TacSimQuestJournal Journal => _questJournal;
        internal Font Font => _font;

        /// <summary>News while the chart is open waits for the end of the frame, so that ten changes are one draw. A test sees no frames, and there it is drawn at once.</summary>
        internal bool DrawsLater { get; set; }
        /// <summary>How many times it was drawn.</summary>
        internal int Drawings { get; private set; }

        public bool IsOpen => _overlay != null && _overlay.activeSelf;
        public TacSimSolarChartFrame CurrentFrame { get; private set; }
        /// <summary>The picked port or site, or null.</summary>
        public string SelectedPortId => Picked.Port;
        /// <summary>The body of what is picked, and without a pick the one where the chart is of.</summary>
        public string SelectedBodyId => Picked.Kind == TacSimChartPicks.Here ? CurrentFrame?.FindHereBody()?.Id : Picked.Body ?? Picked.RingBody;
        /// <summary>All words of the side that is open, a line each.</summary>
        public string DossierSnapshot
        {
            get
            {
                Settle();
                return Shown?.Words ?? string.Empty;
            }
        }

        private ITacSimChartView Shown => Tab == TacSimChartTab.Belts ? BeltsView : PlacesView;
        private IEnumerable<ITacSimChartView> Views => new[] { SkyView, PlacesView, BeltsView }.Where(view => view != null);

        // One in the file of each part. It sets the view of that part.
        partial void PutSky();
        partial void PutPlaces();
        partial void PutBelts();

        public void BuildModal(Transform canvasRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : TacSimFonts.Base;
            if (_overlay != null)
            {
                if (Application.isPlaying) Destroy(_overlay);
                else DestroyImmediate(_overlay);
                _overlay = null;
            }
            DrawsLater = Application.isPlaying;
            Chart = new TacSimChart(canvasRoot, _font, Show, () => SetOpen(false));
            _overlay = Chart.Root;
            Desk = new TacSimKitDesk(Send, () => Hud != null ? Hud.WhyNothingGoes : null, () => Chart.IsSeen);
            Desk.OnChanged += AskToDraw;
            Chart.OnSized += AskToDraw;
            Surveys.OnChanged -= AskToDraw;
            Surveys.OnChanged += AskToDraw;
            (SkyView, PlacesView, BeltsView) = (null, null, null);
            PutSky();
            PutPlaces();
            PutBelts();
            foreach (var view in Views) view.SetShown(false);
            _isStale = true;
        }

        public void BindQuestJournal(TacSimQuestJournal journal)
        {
            if (_questJournal == journal) return;
            if (_questJournal != null) _questJournal.OnQuestsPanelUpdated -= RefreshQuestGuidance;
            _questJournal = journal;
            if (_questJournal != null) _questJournal.OnQuestsPanelUpdated += RefreshQuestGuidance;
            AskToDraw();
        }

        public void BindTradeState(TacSimTradeAndShipState trade)
        {
            if (_boundTradeState == trade) return;
            if (_boundTradeState != null) _boundTradeState.OnStateChanged -= HandleTradeStateChanged;
            _boundTradeState = trade;
            if (_boundTradeState != null) _boundTradeState.OnStateChanged += HandleTradeStateChanged;
            AskToDraw();
        }

        public void BindSpaceStage(SpaceFlightController space)
        {
            _boundSpaceStage = space;
            AskToDraw();
        }

        private void OnDestroy()
        {
            if (_questJournal != null) _questJournal.OnQuestsPanelUpdated -= RefreshQuestGuidance;
            if (_boundTradeState == null) return;
            _boundTradeState.OnStateChanged -= HandleTradeStateChanged;
            _boundTradeState = null;
        }

        private void HandleTradeStateChanged()
        {
            if (_underWay != _boundTradeState.HasActiveVoyage)
            {
                _underWay = !_underWay;
                Picked.VoyageChanged(_underWay);
            }
            AskToDraw();
        }

        /// <summary>The quest, the ship or the space around it says something new.</summary>
        public void RefreshQuestGuidance() => AskToDraw();

        /// <summary>The feeds have brought something: the license among it changes the cards of the belts.</summary>
        public void ReadLicense()
        {
            var license = _boundTradeState?.Charter.License;
            if (ReferenceEquals(license, _licenseRead)) return;
            _licenseRead = license;
            AskToDraw();
        }

        public void ResetSessionState()
        {
            CurrentFrame = null;
            Picked.Forget();
            Surveys.Forget();
            Desk?.Forget();
            (_told, _trouble, _askedAt, _weighed, _licenseRead) = (PortSectionState.Loading, null, null, null, null);
            Tab = TacSimChartTab.Places;
            foreach (var view in Views)
            {
                view.SetShown(false);
                view.Reset();
            }
            Chart?.SetOpen(false);
            _isStale = true;
        }

        // ---- Open, closed, and which side -----------------------------------------------------------------------

        public void SetOpen(bool open)
        {
            if (_overlay == null) return;
            if (!open)
            {
                Chart.SetOpen(false);
                Desk.Disarm();
                foreach (var view in Views) view.SetShown(false);
                return;
            }
            LayOut();
            Chart.SetOpen(true);
            ShowSide();
            AskForChart();
            Settle();
        }

        /// <summary>Esc: what lies open in the window goes first, and then the window.</summary>
        internal void Leave()
        {
            if (SkyView?.Leaves() == true || Shown?.Leaves() == true) return;
            SetOpen(false);
        }

        /// <summary>Opens this side. What is picked stays, also while the other side is open.</summary>
        internal void Show(TacSimChartTab tab)
        {
            if (Tab == tab) return;
            Tab = tab;
            Desk.Disarm();
            ShowSide();
            Draw();
        }

        private void ShowSide()
        {
            SkyView?.SetShown(IsOpen);
            PlacesView?.SetShown(IsOpen && Tab == TacSimChartTab.Places);
            BeltsView?.SetShown(IsOpen && Tab == TacSimChartTab.Belts);
        }

        private void LayOut()
        {
            if (_overlay.transform.parent is RectTransform screen) Chart.LayOut(screen.rect.size);
        }

        /// <summary>In each frame, before the windows are arranged: it asks again when something is old, says when no answer came, and draws once when there was news.</summary>
        internal void Follow()
        {
            if (!IsOpen) return;
            LayOut();
            Surveys.Tick();
            float now = Time.unscaledTime;
            if (_askedAt is { } asked && now - asked >= NoAnswerAfter) Tell(PortSectionState.NoAnswer, NoAnswer);
            if (Chart.IsSeen)
            {
                bool isOld = CurrentFrame != null && now - _readAt >= OldAfter, isOther = _weighed != null && Weighs is { } weighs && !weighs.Equals(_weighed);
                if ((isOld || isOther) && now - _askedLastAt >= (isOld ? DrawsEach : BetweenQuestions)) AskForChart();
                if (now - _drawnAt >= DrawsEach) _isStale = true;
            }
            Settle();
        }

        // ---- The chart: asked for, here, or not -----------------------------------------------------------------

        private (long, long)? Weighs => _boundTradeState == null || string.IsNullOrEmpty(_boundTradeState.ShipHullId) ? ((long, long)?)null : (_boundTradeState.HoldMassKg, _boundTradeState.TankKg);

        /// <summary>Asks the server for the sky, as `Refresh` does. The surveys count as old then too.</summary>
        internal void AskForChart()
        {
            _askedLastAt = Time.unscaledTime;
            _weighed = Weighs;
            Surveys.AskAgain();
            OnRefreshChartRequested?.Invoke();
        }

        /// <summary>How the question for the chart stands. An older chart stays in view, and says then that it may be out of date.</summary>
        /// <param name="plain">Why there is none, whole and in plain text. Null while it is waited for.</param>
        internal void Tell(PortSectionState state, string plain)
        {
            var was = View;
            _askedAt = state == PortSectionState.Loading ? _askedAt ?? Time.unscaledTime : (float?)null;
            (_told, _trouble) = (state, plain);
            var now = View;
            if (was.State != now.State || was.Trouble != now.Trouble) AskToDraw();
        }

        private PortSectionView View
        {
            get
            {
                bool waits = _told == PortSectionState.Loading || _told == PortSectionState.Data;
                if (CurrentFrame == null) return waits ? PortSectionView.Loading : new PortSectionView(_told, trouble: _trouble);
                var data = JsonNode.NewObject();
                return waits ? new PortSectionView(PortSectionState.Data, data, data) : new PortSectionView(PortSectionState.Data, data, data, old: true, trouble: _trouble);
            }
        }

        public void ApplyChartFrame(TacSimSolarChartFrame frame)
        {
            if (frame == null) return;
            CurrentFrame = frame;
            (_told, _trouble, _askedAt, _readAt) = (PortSectionState.Data, null, null, Time.unscaledTime);
            Picked.Frame(frame);
            AskToDraw();
        }

        // ---- The pick -------------------------------------------------------------------------------------------

        /// <summary>
        /// The way back from a view: it changes what is picked, and all is drawn once. A belt opens the side of the belts, and anything else that of
        /// the ports.
        /// </summary>
        internal void Pick(Action<TacSimChartPick> how)
        {
            how(Picked);
            var tab = Picked.Kind == TacSimChartPicks.Belt ? TacSimChartTab.Belts : TacSimChartTab.Places;
            if (Tab != tab)
            {
                Tab = tab;
                Desk?.Disarm();
                ShowSide();
            }
            Draw();
        }

        public void SelectBody(string bodyId, string explicitPortId = null)
        {
            if (CurrentFrame == null) return;
            Pick(pick =>
            {
                if (string.IsNullOrEmpty(explicitPortId)) pick.PickBody(bodyId);
                else pick.PickPort(explicitPortId);
            });
        }

        /// <summary>Opens the chart with this port, site or body picked. Without one it opens as it was.</summary>
        public void FocusPort(string portSlug)
        {
            if (!string.IsNullOrWhiteSpace(portSlug)) Pick(pick => pick.PickPort(portSlug, waits: true));
            SetOpen(true);
        }

        // ---- The ways out ---------------------------------------------------------------------------------------

        /// <summary>
        /// Sends the line or the lines of an act. Supplies go out together, one after another, and count as on their way. An act that walks or that
        /// opens a room closes the chart first: a character walks nowhere while a window is open.
        /// </summary>
        internal void Send(string lines)
        {
            var each = (lines ?? string.Empty).Split('\n').Select(line => line.Trim()).Where(line => line.Length > 0).ToList();
            if (each.Exists(line => line.StartsWith("+market/buy", StringComparison.Ordinal)))
            {
                OnTurnaroundCommandsRequested?.Invoke(each);
                _boundTradeState?.NoteTradeSent(lines);
                return;
            }
            foreach (string line in each)
            {
                if (line == "+ship/leave" || line == TacSimRecoverRig.Command) SetOpen(false);
                OnCommandRequested?.Invoke(line);
            }
        }

        /// <summary>Closes the chart and opens the sailing plan, with this place as the picked trip, or with the one that is picked there for null.</summary>
        internal void OpenSailingPlan(string venue)
        {
            SetOpen(false);
            OnOpenSailingPlanRequested?.Invoke(venue ?? string.Empty);
        }

        internal void OpenExchange()
        {
            SetOpen(false);
            OnOpenExchangeRequested?.Invoke();
        }

        /// <summary>Closes the chart and opens the ground of this body with this site picked, or the ground where the ship lies for two nulls.</summary>
        internal void OpenGroundChart(string body, string venue)
        {
            SetOpen(false);
            OnOpenGroundChartRequested?.Invoke(body, venue);
        }

        // ---- Drawing --------------------------------------------------------------------------------------------

        /// <summary>There is news. An open chart is drawn once in this frame, and a closed one when it opens.</summary>
        internal void AskToDraw()
        {
            // The words of a picked act come and go while it is drawn.
            if (_isDrawing) return;
            _isStale = true;
            if (IsOpen && !DrawsLater) Settle();
        }

        /// <summary>Draws it when there was news since the last draw. What reads words from it calls this first.</summary>
        internal void Settle()
        {
            if (_isStale && Chart != null && !_isDrawing) Draw();
        }

        /// <summary>
        /// A side with all news drawn, also while the other one is open: for the ways in of older tests, which read a side without opening it.
        /// </summary>
        internal ITacSimChartView Read(TacSimChartTab side)
        {
            var view = side == TacSimChartTab.Belts ? BeltsView : PlacesView;
            if (_isDrawing) return view;
            Settle();
            if (side != Tab && Chart != null) view?.Draw(StateNow(), new Vector2(Chart.RightWidth, Chart.RightHeight));
            return view;
        }

        private TacSimChartState StateNow()
        {
            var goal = TacSimChartGoal.Of(Hud, _questJournal, CurrentFrame);
            return new TacSimChartState
            {
                View = View, Frame = CurrentFrame, Pick = Picked, Surveys = Surveys, Desk = Desk, Trade = _boundTradeState, Space = _boundSpaceStage, Journal = _questJournal, Hud = Hud,
                QuestPort = goal.Port, QuestBody = goal.Body,
            };
        }

        private void Draw()
        {
            if (Chart == null) return;
            _isStale = false;
            _isDrawing = true;
            try
            {
                Drawings++;
                _drawnAt = Time.unscaledTime;
                var frame = CurrentFrame;
                Chart.Show(frame == null ? "Solar chart" : $"Solar chart · {frame.Date}{(Math.Abs(frame.RatePermille) < 0.001 ? " · standing still" : string.Empty)}",
                    frame == null || frame.Vantage.Port.Length == 0 ? "Solar chart" : $"From {frame.Vantage.Port}", Tab);
                var state = StateNow();
                SkyView?.Draw(state, new Vector2(Chart.SkySize, Chart.SkyHeight));
                Shown?.Draw(state, new Vector2(Chart.RightWidth, Chart.RightHeight));
            }
            finally
            {
                _isDrawing = false;
            }
        }
    }
}
