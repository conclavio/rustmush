using System;
using System.Linq;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>Where the parts of a page lie, and how often it says something.</summary>
    internal static class TacSimOnPage
    {
        /// <summary>Where a part lies on its page, from the upper left corner of the page, and its size.</summary>
        internal static Rect On(RectTransform page, Transform part)
        {
            float x = 0f, y = 0f;
            var size = ((RectTransform)part).sizeDelta;
            for (var at = (RectTransform)part; at != page; at = (RectTransform)at.parent)
            {
                // Without an engine only the one of the two is set by which a part was put in its place.
                bool byEdges = at.offsetMin != at.offsetMax;
                (x, y) = (x + (byEdges ? at.offsetMin.x : at.anchoredPosition.x), y - (byEdges ? at.offsetMax.y : at.anchoredPosition.y));
            }
            return new Rect(x, y, size.x, size.y);
        }

        internal static Rect On(RectTransform page, string name) => On(page, page.GetComponentsInChildren<Transform>().First(one => one.name == name));

        internal static int Count(string words, string of) => words.Split(new[] { of }, StringSplitOptions.None).Length - 1;
    }
}
