using System;
using System.Collections.Generic;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// Which names over the ground are seen. They stand where the camera has them, so one of them can lie behind a card, which lets the scene shine through, or
    /// on another name. Such a name is left out. What it names stays in the view, and the map and the list have the name too.
    /// </summary>
    internal static class TacSimClearNames
    {
        /// <summary>The way from a name to a card. One that came back needs more of it than one that is there, so that none blinks at the edge of a card.</summary>
        internal const float Away = 4f, BackFrom = 10f;

        /// <param name="names">The first one gets its place first.</param>
        /// <param name="placeOf">From the middle of the screen. Null for one that the camera does not see: nothing is done with it.</param>
        /// <param name="covered">Where the cards and the windows are, from the middle of the screen.</param>
        internal static void Keep<T>(IEnumerable<T> names, Func<T, Rect?> placeOf, Func<T, bool> isSeen, Action<T, bool> see, IReadOnlyList<Rect> covered)
        {
            var taken = new List<Rect>(covered ?? Array.Empty<Rect>());
            foreach (var name in names)
            {
                if (placeOf(name) is not { } at) continue;
                float more = isSeen(name) ? Away : BackFrom;
                var wide = new Rect(at.x - more, at.y - more, at.width + 2f * more, at.height + 2f * more);
                bool isClear = !taken.Exists(one => one.Overlaps(wide));
                see(name, isClear);
                if (isClear) taken.Add(at);
            }
        }
    }
}
