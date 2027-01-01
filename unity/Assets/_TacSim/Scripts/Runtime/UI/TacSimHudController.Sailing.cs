using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What both old halves of the tab Sailing plan use. It goes with the second of them.</summary>
    public sealed partial class TacSimHudController
    {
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
    }
}
