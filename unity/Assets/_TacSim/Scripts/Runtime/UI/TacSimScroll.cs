using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The one place that makes a pane scroll.</summary>
    internal static class TacSimScroll
    {
        /// <summary>Pixels a wheel notch moves a list, in every panel.</summary>
        internal const float Speed = 28f;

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

        /// <summary>Makes a text that is longer than its viewport scroll in it.</summary>
        internal static void MakeScrolling(GameObject viewport, Text txt)
        {
            LetGrow(txt);
            MakeScrolling(viewport, txt.rectTransform);
        }

        /// <summary>Makes a text wrap at its width and be as high as its lines.</summary>
        internal static void LetGrow(Text txt)
        {
            txt.supportRichText = true;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Overflow;
        }

        internal static void MakeScrolling(GameObject viewport, RectTransform content)
        {
            viewport.AddComponent<RectMask2D>();
            var sr = AddTo(viewport);
            sr.scrollSensitivity = Speed;
            var csf = content.gameObject.AddComponent<ContentSizeFitter>();
            csf.horizontalFit = ContentSizeFitter.FitMode.Unconstrained;
            csf.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            content.anchorMin = new Vector2(0f, 1f);
            content.anchorMax = new Vector2(1f, 1f);
            content.pivot = new Vector2(0.5f, 1f);
            content.offsetMin = new Vector2(12f, 0f);
            content.offsetMax = new Vector2(-12f, 0f);

            sr.viewport = viewport.GetComponent<RectTransform>();
            sr.content = content;
            sr.horizontal = false;
            sr.vertical = true;
            sr.movementType = ScrollRect.MovementType.Clamped;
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
