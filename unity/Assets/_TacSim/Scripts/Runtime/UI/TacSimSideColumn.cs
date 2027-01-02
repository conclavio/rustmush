using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// How the cards of the right column of a seat share its height, for the ground and for a fight. What has no room takes it from the cards that give way, one
    /// after the other, and after that the column scrolls whole. What is left goes to the first that grows.
    /// </summary>
    internal static class TacSimSideColumn
    {
        /// <param name="cards">From above. One that has nothing to say has a height of 0, and is not there.</param>
        /// <param name="givesWay">The first gives first.</param>
        /// <returns>The cards that are there, each with its place from the top.</returns>
        internal static List<(T Where, float Top, float High)> Share<T>(IEnumerable<(T Where, float High)> cards, IReadOnlyList<T> givesWay, Func<T, float> least, Func<T, bool> grows, float room, float between)
        {
            var same = EqualityComparer<T>.Default;
            var there = cards.Select(one => (one.Where, High: Mathf.Ceil(one.High))).Where(one => one.High > 0f).ToList();
            float over = there.Sum(one => one.High) + between * Mathf.Max(0, there.Count - 1) - room;
            foreach (var where in givesWay)
            {
                int at = there.FindIndex(one => same.Equals(one.Where, where));
                if (over <= 0f || at < 0) continue;
                float given = Mathf.Min(over, Mathf.Max(0f, there[at].High - least(where)));
                there[at] = (where, there[at].High - given);
                over -= given;
            }
            int tall = there.FindIndex(one => grows(one.Where));
            if (over < 0f && tall >= 0) there[tall] = (there[tall].Where, there[tall].High - over);
            var placed = new List<(T, float, float)>();
            float y = 0f;
            foreach (var (where, high) in there)
            {
                placed.Add((where, y, high));
                y += high + between;
            }
            return placed;
        }
    }
}
