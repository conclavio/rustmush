using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Where the player is. While they walk it is the header without a panel and the map of the deck under it. At the quiet helm the card of
    /// the ship stands in place of the map. In an encounter, on the ground and in a fight it is the strip at the top with the keys of that
    /// screen, the frame of the player and the minimap.
    /// </summary>
    public sealed partial class TacSimHudController
    {
        private GameObject _topStripPanel;
        private Text _locationText;
        private Text _shipAndClockText;
        private TacSimPlaceHeader _placeHeader;
        private bool _placeIsHidden;

        internal TacSimDeckMap DeckMap { get; } = new TacSimDeckMap();
        internal string PlaceWords => _placeHeader.Words;

        /// <returns>What the panel bar takes its width from.</returns>
        private RectTransform BuildPlace()
        {
            // 1. Top Telemetry Strip
            // The name of the place and the clock at the left. The panel bar at the right says how much room there is.
            var topBar = CreatePanel(_hudRoot.transform, "TopStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(16f, -TacSimFrameLayout.TopMargin - TacSimFrameLayout.BarHeight), new Vector2(-940f, -TacSimFrameLayout.TopMargin), new Color(0.04f, 0.07f, 0.11f, 0.86f));
            _topStripPanel = topBar;
            _locationText = CreateText(topBar.transform, "CERES FREEPORT — PORT WATCH ARRIVALS [PUBLIC DECK]", 18, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.82f, 0.94f, 1f));
            _locationText.resizeTextForBestFit = true;
            _locationText.resizeTextMinSize = 11;
            _locationText.resizeTextMaxSize = 18;
            SetRect(_locationText.rectTransform, new Vector2(0f, 0.42f), new Vector2(1f, 1f), new Vector2(14f, 0f), new Vector2(-10f, -2f));
            _shipAndClockText = CreateText(topBar.transform, "IC 08:00 UTC | HULL: UNCHARTERED", 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.74f, 0.90f, 1f));
            _shipAndClockText.resizeTextForBestFit = true;
            _shipAndClockText.resizeTextMinSize = 8;
            _shipAndClockText.resizeTextMaxSize = 11;
            SetRect(_shipAndClockText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0.44f), new Vector2(14f, 2f), new Vector2(-10f, 0f));
            _placeHeader = new TacSimPlaceHeader(_hudRoot.transform, _uiFont);
            return topBar.GetComponent<RectTransform>();
        }

        partial void BuildColumnMap(Transform hud) => DeckMap.Build(hud, _uiFont);

        partial void HidePlace(bool h)
        {
            _placeIsHidden = h;
            StandPlace();
        }

        /// <summary>The strip and the frame of the player are written also while the header stands in their place.</summary>
        internal void StandPlace()
        {
            bool isQuiet = HelmState.IsQuiet, walks = OnFoot && !_placeIsHidden, sits = !OnFoot && !isQuiet && !IsOnGround && !_placeIsHidden;
            if (_topStripPanel != null && _topStripPanel.activeSelf != sits) _topStripPanel.SetActive(sits);
            _placeHeader?.SetShown(walks || (isQuiet || IsOnGround && _headsTheGround) && !_placeIsHidden);
            DeckMap.SetShown(walks);
            ShipCard?.SetShown(isQuiet && !_placeIsHidden);
            UnitFrames?.ShowPlayer(!OnFoot && !isQuiet && !IsOnGround);
        }

        /// <summary>The place that the header showed last. The head of the trade terminal says it too.</summary>
        private TacSimPlaceLine _place;

        internal void ShowPlace(in TacSimPlaceLine place)
        {
            _place = place;
            _placeHeader.Show(place);
            _placeHeader.Refresh(_boundTradeState, HelmState, StoppedOnTheWayTo);
        }

        private string StoppedOnTheWayTo() => TacSimHelmVoyage.NowOf(this) is { Legs: { Count: > 0 } legs } ? legs[legs.Count - 1].Name : null;

        partial void FollowPlace()
        {
            _placeHeader.Refresh(_boundTradeState, HelmState, StoppedOnTheWayTo);
            DeckMap.Follow();
            PanelBar.ShowShip(_boundTradeState);
        }

        partial void ResetPlace()
        {
            _place = default;
            _placeHeader?.Forget();
            DeckMap.Forget();
        }

        private string _lastTopBarClockAndHullLabel = string.Empty;
        public string TopBarShipAndClockSnapshot => _shipAndClockText != null ? (_shipAndClockText.text ?? string.Empty) : string.Empty;

        public void UpdateTopBar(string locationLabel, string clockAndHullLabel)
        {
            if (_locationText != null) _locationText.text = locationLabel;
            _lastTopBarClockAndHullLabel = clockAndHullLabel ?? string.Empty;
            RefreshTopBarShipVitals();
        }

        private void RefreshTopBarShipVitals()
        {
            if (_shipAndClockText == null) return;
            var trade = _boundTradeState;
            string suffix = trade != null && trade.IsAboard ? $" | {trade.VoyageLine}" : string.Empty;
            // The feed can name the ship after the room was drawn.
            if (trade != null && trade.ShipHullName.Length > 0 && !_lastTopBarClockAndHullLabel.Contains(trade.ShipHullName))
                suffix = $" | {trade.ShipHullName}{suffix}";
            PanelBar.ShowShip(trade);
            _shipAndClockText.text = (_lastTopBarClockAndHullLabel + suffix).TrimStart(' ', '|');
        }
    }
}
