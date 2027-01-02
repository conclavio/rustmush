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
        /// <param name="isWholeOrFolded">One that has two heights and none between them. What it gives more than was wanted goes back to those that gave before it.</param>
        /// <returns>The cards that are there, each with its place from the top.</returns>
        internal static List<(T Where, float Top, float High)> Share<T>(IEnumerable<(T Where, float High)> cards, IReadOnlyList<T> givesWay, Func<T, float> least, Func<T, bool> grows, float room, float between, Func<T, bool> isWholeOrFolded = null)
        {
            var same = EqualityComparer<T>.Default;
            var all = cards.ToList();
            var there = all.Select(one => (one.Where, High: Mathf.Ceil(one.High))).Where(one => one.High > 0f).ToList();
            float over = there.Sum(one => one.High) + between * Mathf.Max(0, there.Count - 1) - room;
            foreach (var where in givesWay)
            {
                int at = there.FindIndex(one => same.Equals(one.Where, where));
                if (over <= 0f || at < 0) continue;
                float most = Mathf.Max(0f, there[at].High - least(where)), given = isWholeOrFolded?.Invoke(where) == true ? most : Mathf.Min(over, most);
                there[at] = (where, there[at].High - given);
                over -= given;
            }
            foreach (var where in givesWay)
            {
                int at = there.FindIndex(one => same.Equals(one.Where, where));
                if (over >= 0f || at < 0 || isWholeOrFolded?.Invoke(where) == true) continue;
                float back = Mathf.Min(-over, Mathf.Ceil(all.First(one => same.Equals(one.Where, where)).High) - there[at].High);
                there[at] = (where, there[at].High + back);
                over += back;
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
