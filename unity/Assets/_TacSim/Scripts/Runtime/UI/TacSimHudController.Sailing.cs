using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The Sailing tab of the trade terminal: the order in which its two halves are built, and their layout.</summary>
    public sealed partial class TacSimHudController
    {
        private const float PortStripHeight = 40f;
        private RectTransform _sailingPortStripRect;
        /// <summary>How far the rows under the ports lie below their usual place: for more rows of ports, and for the quest.</summary>
        private float _sailingRowsShift;

        private RectTransform _sailingOrderRow1Rect;
        private RectTransform _sailingOrderRow2Rect;
        private RectTransform _sailingOrderRow3Rect;
        private RectTransform _sailingLegPreviewRect;
        private RectTransform _sailingOutputViewportRect;
        private RectTransform _sailingTextScrollViewportRect;

        // Each half has its own file, and a half that is gone takes its calls with it.
        partial void BuildOldPorts();
        partial void BuildOldUndock(GameObject row1);
        partial void BuildOldOrders(GameObject row1);
        partial void BuildOldRoute(GameObject row2);
        partial void BuildOldSales(GameObject row2);
        partial void BuildOldArrivals(GameObject row2);
        partial void BuildOldLoops(GameObject row2);
        partial void BuildOldLeg();
        partial void BuildOldCards(GameObject sailViewport);
        partial void BuildOldText(GameObject sailViewport);
        partial void DrawOldDeparture(StringBuilder sb);
        partial void DrawOldBackhaul(StringBuilder sb, string destCode);
        partial void DrawOldText(StringBuilder sb);
        partial void ResetOldDeparture();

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

        private void RefreshSailingOutputBox()
        {
            RefreshSailingLegPreview();
            if (_sailingPlanOutputText == null || _boundTradeState == null) return;

            var sb = new StringBuilder(640);
            DrawOldDeparture(sb);
            DrawOldBackhaul(sb, SailTo);
            DrawOldText(sb);
            RefreshSailingOrderCards();
            LayoutRebuilder.ForceRebuildLayoutImmediate(_sailingPlanOutputText.rectTransform);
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
            // The window says how high the body is, and the other one is stretched in it.
            float Span(RectTransform rect) => rect.offsetMax.y - rect.offsetMin.y;
            float room = Terminal.BodyHeight + Span(_sailingOutputViewportRect);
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
            _sailingTabBody = CreatePanel(_tradePanel.transform, "SailingTabBody", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);

            BuildOldPorts();

            // 2 rows of 1-click Captain's Standing Order & Passage Actions (exact crates/tacsim/src/port/orders.rs syntax)
            var row1 = CreatePanel(_sailingTabBody.transform, "OrderRow1", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -88f), new Vector2(0f, -46f), Color.clear);
            _sailingOrderRow1Rect = row1.GetComponent<RectTransform>();
            var r1Hlg = row1.AddComponent<HorizontalLayoutGroup>();
            r1Hlg.spacing = 8f; r1Hlg.childControlWidth = true; r1Hlg.childControlHeight = true; r1Hlg.childForceExpandWidth = true;

            BuildOldUndock(row1);
            BuildOldOrders(row1);

            var row2 = CreatePanel(_sailingTabBody.transform, "OrderRow2", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -136f), new Vector2(0f, -94f), Color.clear);
            _sailingOrderRow2Rect = row2.GetComponent<RectTransform>();
            var r2Hlg = row2.AddComponent<HorizontalLayoutGroup>();
            r2Hlg.spacing = 8f; r2Hlg.childControlWidth = true; r2Hlg.childControlHeight = true; r2Hlg.childForceExpandWidth = true;

            BuildOldRoute(row2);
            BuildOldSales(row2);
            BuildOldArrivals(row2);
            BuildOldLoops(row2);
            BuildOldLeg();

            var sailViewport = CreatePanel(_sailingTabBody.transform, "SailingOutputViewport", new Vector2(0f, 0f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, -218f), new Color(0.02f, 0.05f, 0.09f, 0.90f));
            _sailingOutputViewportRect = sailViewport.GetComponent<RectTransform>();
            sailViewport.AddComponent<RectMask2D>();

            BuildOldCards(sailViewport);
            BuildOldText(sailViewport);
        }

        private void ResetSailing()
        {
            ResetOldDeparture();
            ResetSailingLegBuilder();
        }
    }
}
