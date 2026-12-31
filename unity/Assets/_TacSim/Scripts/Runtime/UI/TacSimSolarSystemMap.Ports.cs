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

        private void BuildOldList(GameObject rightPane)
        {
            var listHdr = CreateText(rightPane.transform, "CORRIDOR DESTINATIONS & SYSTEM BODIES", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.74f, 0.88f, 0.98f));
            SetRect(listHdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -30f), new Vector2(-12f, -6f));

            var listViewport = CreatePanel(rightPane.transform, "DestinationsViewport", new Vector2(0f, 0.60f), new Vector2(1f, 1f), new Vector2(10f, 4f), new Vector2(-10f, -34f), new Color(0.02f, 0.04f, 0.07f, 0.92f));
            listViewport.AddComponent<RectMask2D>();
            var listScroll = TacSimScroll.AddTo(listViewport);
            var contentGo = new GameObject("DestinationsContent", typeof(RectTransform), typeof(VerticalLayoutGroup), typeof(ContentSizeFitter));
            contentGo.transform.SetParent(listViewport.transform, false);
            var contentRt = contentGo.GetComponent<RectTransform>();
            contentRt.anchorMin = new Vector2(0f, 1f);
            contentRt.anchorMax = new Vector2(1f, 1f);
            contentRt.pivot = new Vector2(0.5f, 1f);
            contentRt.offsetMin = Vector2.zero;
            contentRt.offsetMax = Vector2.zero;
            var vlg = contentGo.GetComponent<VerticalLayoutGroup>();
            vlg.spacing = 4f;
            vlg.padding = new RectOffset(6, 6, 6, 6);
            vlg.childControlWidth = true;
            // The height of a row is in its layout element, which the group reads only when it controls the height.
            vlg.childControlHeight = true;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;
            var fitter = contentGo.GetComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            listScroll.viewport = listViewport.GetComponent<RectTransform>();
            listScroll.content = contentRt;
            listScroll.horizontal = false;
            listScroll.vertical = true;
            listScroll.movementType = ScrollRect.MovementType.Clamped;
            listScroll.scrollSensitivity = 26f;
            _routeListRoot = contentGo.transform;
        }

        private static string RealTime(SolarChartPassage passage) => TacSimTradeAndShipState.FormatRealTransitDuration(passage.TotalSeconds);
        /// <summary>The load that `loaded` of a route is for.</summary>
        private string LoadWords => CurrentFrame.Vantage.IsAboard ? "at her load now" : "with a full hold";

        private void RebuildSidebarList()
        {
            FirstSidebarRouteLabelSnapshot = string.Empty;
            SidebarRoutesSummarySnapshot = string.Empty;
            if (_routeListRoot == null) return;
            for (int i = _routeListRoot.childCount - 1; i >= 0; i--)
            {
                var ch = _routeListRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }

            if (CurrentFrame == null) return;

            DrawOldRoutes();
            DrawOldBodies();
            DrawOldBelts();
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
                string bodyId = !string.IsNullOrEmpty(r.Body) ? r.Body : r.To;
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
                if (i == 0) FirstSidebarRouteLabelSnapshot = labelText;
                if (sidebarSummary.Length > 0) sidebarSummary.Append(" | ");
                sidebarSummary.Append(labelText);
                var btn = CreateButton(_routeListRoot, labelText, col, () => SelectBody(bodyId, portId));
                var le = btn.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 30f;
                le.preferredHeight = 30f;
            }
            SidebarRoutesSummarySnapshot = sidebarSummary.ToString();
        }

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
                int ra = a.Here ? 0 : (IsQuestDestinationBody(a) ? 1 : 2);
                int rb = b.Here ? 0 : (IsQuestDestinationBody(b) ? 1 : 2);
                if (ra != rb) return ra.CompareTo(rb);
                return a.RadiusAu.CompareTo(b.RadiusAu);
            });

            for (int i = 0; i < sorted.Count; i++)
            {
                var b = sorted[i];
                string bId = b.Id;
                bool isQuest = IsQuestDestinationBody(b);
                string tag = b.Here
                    ? "HERE"
                    : (b.LagSeconds.HasValue ? TacSimSolarChartFrame.FormatLightLag(b.LagSeconds.Value) : $"{b.RadiusAu:0.00} AU");
                bool isSel = string.Equals(SelectedBodyId, bId, StringComparison.OrdinalIgnoreCase);
                Color col = isQuest && !b.Here
                    ? new Color(0.48f, 0.36f, 0.12f)
                    : (b.Here
                        ? new Color(0.42f, 0.34f, 0.12f)
                        : (isSel ? new Color(0.22f, 0.56f, 0.72f) : new Color(0.10f, 0.17f, 0.25f)));
                string prefix = isQuest ? "[QUEST] " : string.Empty;
                var btn = CreateButton(_routeListRoot, $"{prefix}{b.Label}  —  {b.RadiusAu:0.00} AU  [{tag}]", col, () => SelectBody(bId));
                var le = btn.gameObject.AddComponent<LayoutElement>();
                le.minHeight = 26f;
                le.preferredHeight = 26f;
            }
        }
    }
}
