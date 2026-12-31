using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The one place that makes a pane scroll.</summary>
    internal static class TacSimScroll
    {
        /// <summary>
        /// Makes a pane scroll. The mouse wheel goes to what lies under the mouse, and up from there. A clear pane takes no
        /// mouse by itself, and neither do its texts, so that the wheel went to the panel behind it and did nothing. What
        /// lies in the pane is drawn above it and still gets its own clicks.
        /// </summary>
        internal static ScrollRect AddTo(GameObject viewport)
        {
            viewport.GetComponent<Image>().raycastTarget = true;
            return viewport.AddComponent<ScrollRect>();
        }

        /// <summary>Puts a bar at the right edge of a pane that scrolls.</summary>
        internal static Scrollbar AddBar(ScrollRect scroll, GameObject track, GameObject handle)
        {
            var area = new GameObject("SlidingArea", typeof(RectTransform)).GetComponent<RectTransform>();
            area.SetParent(track.transform, false);
            Fill(area, new Vector2(1f, 2f), new Vector2(-1f, -2f));
            handle.transform.SetParent(area, false);
            Fill(handle.GetComponent<RectTransform>(), Vector2.zero, Vector2.zero);
            var bar = track.AddComponent<Scrollbar>();
            bar.handleRect = handle.GetComponent<RectTransform>();
            bar.targetGraphic = handle.GetComponent<Image>();
            bar.direction = Scrollbar.Direction.BottomToTop;
            scroll.verticalScrollbar = bar;
            return bar;
        }

        private static void Fill(RectTransform rect, Vector2 offsetMin, Vector2 offsetMax)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = offsetMin;
            rect.offsetMax = offsetMax;
        }
    }
}
