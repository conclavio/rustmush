using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The old list at the right: the routes, and all bodies that go around the Sun.</summary>
    public sealed partial class TacSimSolarSystemMap
    {
        private Transform _routeListRoot;

        public string FirstSidebarRouteLabelSnapshot
        {
            get
            {
                Read(TacSimChartTab.Places);
                return _firstRoute;
            }
        }
        public string SidebarRoutesSummarySnapshot
        {
            get
            {
                Read(TacSimChartTab.Places);
                return _allRoutes;
            }
        }
        private string _firstRoute = string.Empty, _allRoutes = string.Empty;

        partial void PutOldPlaces()
        {
            var pane = CreatePanel(Chart.Right, "AstrogationSidebar", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, OldBack);
            BuildOldQuickBar(pane.transform);
            var listHdr = CreateText(pane.transform, "CORRIDOR DESTINATIONS & SYSTEM BODIES", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.74f, 0.88f, 0.98f));
            SetRect(listHdr.rectTransform, new Vector2(0f, 0.91f), new Vector2(1f, 0.95f), new Vector2(12f, 0f), new Vector2(-12f, 0f));
            _routeListRoot = MakeOldList(pane.transform, "Destinations", 0.60f, 0.91f);
            BuildOldCard(pane);
            PlacesView = new OldPane
            {
                Root = pane, Says = () => _dossierText.text, Hides = () => _twiceSupplies.Disarm(),
                Draws = state =>
                {
                    _places = state;
                    DrawOldQuest();
                    RebuildSidebarList();
                    RefreshSelectedDossier();
                },
            };
        }

        private TacSimChartState _places;

        private static string RealTime(SolarChartPassage passage) => TacSimTradeAndShipState.FormatRealTransitDuration(passage.TotalSeconds);
        /// <summary>The load that `loaded` of a route is for.</summary>
        private string LoadWords => CurrentFrame.Vantage.IsAboard ? "at her load now" : "with a full hold";

        private void RebuildSidebarList()
        {
            _firstRoute = _allRoutes = string.Empty;
            EmptyOldList(_routeListRoot);

            if (CurrentFrame == null) return;

            DrawOldRoutes();
            DrawOldBodies();
        }

        private void DrawOldRoutes()
        {
            // 1. Cleared Passage Routes first (most actionable for captains), with active quest destination sorted first
            var orderedRoutes = new List<SolarChartRoute>(CurrentFrame.Routes.Count);
            var restRoutes = new List<SolarChartRoute>(CurrentFrame.Routes.Count);
            for (int i = 0; i < CurrentFrame.Routes.Count; i++)
            {
                var r = CurrentFrame.Routes[i];
                if (IsQuestDestinationRoute(r)) orderedRoutes.Add(r);
                else restRoutes.Add(r);
            }
            orderedRoutes.AddRange(restRoutes);


            var sidebarSummary = new StringBuilder(256);
            for (int i = 0; i < orderedRoutes.Count; i++)
            {
                var r = orderedRoutes[i];
                string portId = r.PortId;
                bool isQuest = IsQuestDestinationRoute(r);
                string tradeBadge = string.Empty;
                if (_boundTradeState != null)
                {
                    if (_boundTradeState.TryEstimateDestinationCargoNetPnl(portId, out var netPnl))
                    {
                        tradeBadge = $"  [~{netPnl.Payout.EstimatedGrossMinor / 100}cr {netPnl.Label}]";
                    }
                    else if (_boundTradeState.TryFindBestOutboundArbitrageForPort(portId, out var arb))
                    {
                        tradeBadge = $"  [+{arb.UnitSpreadMinor / 100}cr/t {arb.ItemLabel}]";
                    }
                }
                string summary = $"{r.To.ToUpperInvariant()}  ({(r.Loaded != null ? $"{RealTime(r.Loaded)}, {r.Loaded.BurnTonnes:0.#}t {LoadWords}" : $"not plannable {LoadWords}")}){tradeBadge}";
                bool isSel = string.Equals(SelectedPortId, portId, StringComparison.OrdinalIgnoreCase) ||
                             string.Equals(SelectedPortId, r.To, StringComparison.OrdinalIgnoreCase);
                Color col = isQuest
                    ? (isSel ? new Color(0.68f, 0.48f, 0.14f) : new Color(0.54f, 0.38f, 0.12f))
                    : (isSel ? new Color(0.22f, 0.56f, 0.72f) : new Color(0.14f, 0.28f, 0.40f));
                string prefix = isQuest ? "[QUEST] ROUTE: " : "ROUTE: ";
                string labelText = prefix + summary;
                if (i == 0) _firstRoute = labelText;
                if (sidebarSummary.Length > 0) sidebarSummary.Append(" | ");
                sidebarSummary.Append(labelText);
                AddOldRow(_routeListRoot, labelText, col, 30f, () => Pick(pick => pick.PickPort(portId)));
            }
            _allRoutes = sidebarSummary.ToString();
        }

        private bool IsOldQuestBody(SolarChartBody body) => _places.QuestBody != null && string.Equals(body.Id, _places.QuestBody, StringComparison.OrdinalIgnoreCase);

        private void DrawOldBodies()
        {
            // 2. All primary solar bodies sorted nearest-Sun first, bubbling quest destination body right after HERE
            var sorted = new List<SolarChartBody>();
            for (int i = 0; i < CurrentFrame.Bodies.Count; i++)
            {
                if (string.IsNullOrEmpty(CurrentFrame.Bodies[i].ParentId))
                    sorted.Add(CurrentFrame.Bodies[i]);
            }
            sorted.Sort((a, b) =>
            {
                int ra = a.Here ? 0 : (IsOldQuestBody(a) ? 1 : 2);
                int rb = b.Here ? 0 : (IsOldQuestBody(b) ? 1 : 2);
                if (ra != rb) return ra.CompareTo(rb);
                return a.RadiusAu.CompareTo(b.RadiusAu);
            });

            for (int i = 0; i < sorted.Count; i++)
            {
                var b = sorted[i];
                string bId = b.Id;
                bool isQuest = IsOldQuestBody(b);
                string tag = b.Here
                    ? "HERE"
                    : (b.LagSeconds.HasValue ? TacSimSolarChartFrame.FormatLightLag(b.LagSeconds.Value) : $"{b.RadiusAu:0.00} AU");
                bool isSel = string.Equals(Picked.RingBody, bId, StringComparison.OrdinalIgnoreCase);
                Color col = isQuest && !b.Here
                    ? new Color(0.48f, 0.36f, 0.12f)
                    : (b.Here
                        ? new Color(0.42f, 0.34f, 0.12f)
                        : (isSel ? new Color(0.22f, 0.56f, 0.72f) : new Color(0.10f, 0.17f, 0.25f)));
                string prefix = isQuest ? "[QUEST] " : string.Empty;
                AddOldRow(_routeListRoot, $"{prefix}{b.Label}  —  {b.RadiusAu:0.00} AU  [{tag}]", col, 26f, () => Pick(pick => pick.PickBody(bId)));
            }
        }
    }
}
