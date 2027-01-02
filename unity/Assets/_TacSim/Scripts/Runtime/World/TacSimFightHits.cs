using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.World
{
    /// <summary>
    /// From which sides the own machine was hit between two frames. The server does not say who fired, nor from where; it sends each plate, so the side is that of the
    /// plate that has less now. Nothing is told of a side where only something inside was hit.
    /// </summary>
    internal static class TacSimFightHits
    {
        private static readonly string[] Around = { "front", "left", "right", "rear" };

        /// <returns>Of `front`, `left`, `right` and `rear` those with a plate that lost armor. And whether anything at all lost some, a plate on top or the inside too.</returns>
        internal static (IReadOnlyList<string> Sides, bool IsHurt) Between(TacSimFightFrame before, TacSimFightFrame now)
        {
            if (before == null || now == null || before.Match != now.Match || before.Callsign != now.Callsign) return (Array.Empty<string>(), false);
            var sides = new List<string>();
            bool isHurt = false;
            foreach (var part in now.Parts)
            {
                if (!(before.Parts.FirstOrDefault(one => one.Id == part.Id) is { } was)) continue;
                isHurt |= part.Inside < was.Inside;
                foreach (var plate in part.Plates.Where(plate => was.Plates.Any(one => one.Id == plate.Id && one.Armor > plate.Armor)))
                {
                    isHurt = true;
                    if (Array.IndexOf(Around, plate.Id) >= 0 && !sides.Contains(plate.Id)) sides.Add(plate.Id);
                }
            }
            return (sides, isHurt);
        }
    }
}
