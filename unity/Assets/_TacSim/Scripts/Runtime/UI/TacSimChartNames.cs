using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Space;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>A body in the picture of the sky, with what stands on it and on its moons.</summary>
    internal sealed class TacSimChartStar
    {
        internal string Id, Name;
        /// <summary>From the upper left corner of the picture, to the right and down.</summary>
        internal Vector2 At;
        internal double FromSun;
        /// <summary>The chart is of a place here; the quest goes on here; it is the body of what is picked; the ship flies to it.</summary>
        internal bool IsHere, IsQuest, IsPicked, IsAhead;
        internal List<SolarChartPlace> Places = new List<SolarChartPlace>();

        internal int Ports => Places.Count(place => !place.IsSite);
        internal int Sites => Places.Count(place => place.IsSite);
    }

    /// <summary>One dot of the picture, for one body or for some that lie too close together. The first of them gives it its place and its name.</summary>
    internal sealed class TacSimChartDot
    {
        internal readonly List<TacSimChartStar> Stars = new List<TacSimChartStar>();

        internal TacSimChartStar Lead => Stars[0];
        internal Vector2 At => Lead.At;
        internal bool IsShared => Stars.Count > 1;
        internal bool IsHere => Stars.Exists(star => star.IsHere);
        internal bool IsQuest => Stars.Exists(star => star.IsQuest);
        internal bool IsPicked => Stars.Exists(star => star.IsPicked);
        internal bool IsAhead => Stars.Exists(star => star.IsAhead);
        internal int Ports => Stars.Sum(star => star.Ports);
        internal int Sites => Stars.Sum(star => star.Sites);
    }

    /// <summary>Where a name stands beside its mark. The last four are for a mark on a way, whose line goes through two of these corners and leaves the others free.</summary>
    internal enum TacSimChartSide { Right, Left, Above, Below, RightAbove, RightBelow, LeftAbove, LeftBelow }

    /// <summary>A thing in the picture that has a name, or that no name may lie on.</summary>
    internal sealed class TacSimChartMark
    {
        /// <summary>Which one it is from draw to draw.</summary>
        internal string Key;
        internal Vector2 At;
        /// <summary>From its middle to its edge, with its ring; and to the words of its name.</summary>
        internal float Reach, Gap;
        /// <summary>The name and the line under it. Null for a mark that has none, such as the Sun.</summary>
        internal string Name, Second;
        /// <summary>A press on it opens a list.</summary>
        internal bool Opens;
        /// <summary>The diamond of the quest stands beside it.</summary>
        internal bool HasDiamond;
        /// <summary>A line of the picture goes through it, such as the way of the ship. It has no diamond.</summary>
        internal bool IsOnWay;
        /// <summary>The lower one gets its place first. One that keeps its name has it always, and any other only where a side is free.</summary>
        internal int Rank;
        internal bool Keeps;
        internal double FromSun;
    }

    /// <summary>A name in its place.</summary>
    internal sealed class TacSimChartName
    {
        internal TacSimChartMark Mark;
        internal TacSimChartSide Side;
        /// <summary>The dark plate with the words on it, in the picture.</summary>
        internal Rect Box;
    }

    /// <summary>
    /// Which bodies share a dot in the sky, and where the names stand. It is told how wide the words are and draws nothing. What is picked changes
    /// no dot: else a press would move the picture under the mouse.
    /// </summary>
    internal static class TacSimChartNames
    {
        /// <summary>Two bodies closer than this are one dot.</summary>
        internal const float Shares = 12f;
        /// <summary>From the middle of a dot to its name, and from its ring to it.</summary>
        internal const float FromDot = 7f, FromRing = 2f;
        internal const float NameLine = 14f, SecondLine = 13f, PlatePad = 2f;
        private const float Apart = 2f;
        /// <summary>From the middle of a dot to that of the diamond of the quest, and from there to its edge.</summary>
        internal const float ToDiamond = 17f, Diamond = 5.5f;

        // ---- Which bodies share a dot ---------------------------------------------------------------------------

        /// <summary>The first gives the dot its place: where the chart is of, the quest's, one with a port, one with a landing site, any other, and the nearer to the Sun of two.</summary>
        internal static List<TacSimChartDot> Share(IEnumerable<TacSimChartStar> stars)
        {
            var dots = new List<TacSimChartDot>();
            foreach (var star in stars.OrderBy(Before).ThenBy(star => star.FromSun))
            {
                var dot = dots.Where(one => Vector2.Distance(one.At, star.At) < Shares).OrderBy(one => Vector2.Distance(one.At, star.At)).FirstOrDefault();
                if (dot == null) dots.Add(dot = new TacSimChartDot());
                dot.Stars.Add(star);
            }
            return dots;
        }

        private static int Before(TacSimChartStar star) => star.IsHere ? 0 : star.IsQuest ? 1 : star.Ports > 0 ? 2 : star.Sites > 0 ? 3 : 4;

        /// <summary>The order in which the names get their places. The first four kinds keep theirs always.</summary>
        internal static (int Rank, bool Keeps) RankOf(TacSimChartDot dot)
        {
            int rank = dot.IsPicked ? 0 : dot.IsHere ? 1 : dot.IsQuest || dot.IsAhead ? 2 : dot.Ports > 0 ? 3 : dot.Sites > 0 ? 4 : 5;
            return (rank, rank <= 3);
        }

        // ---- Where the names stand ------------------------------------------------------------------------------

        private static readonly TacSimChartSide[] Sides = { TacSimChartSide.Right, TacSimChartSide.Left, TacSimChartSide.Above, TacSimChartSide.Below };
        private static readonly TacSimChartSide[] SidesOnWay = Sides.Concat(new[] { TacSimChartSide.RightAbove, TacSimChartSide.RightBelow, TacSimChartSide.LeftAbove, TacSimChartSide.LeftBelow }).ToArray();
        /// <summary>How far to each side of its mark a name in a corner begins.</summary>
        private const float ToCorner = 6f;

        /// <summary>The same in a square picture.</summary>
        internal static List<TacSimChartName> Place(IReadOnlyList<TacSimChartMark> marks, float size, Func<TacSimChartMark, float> measure, Func<string, TacSimChartSide?> first = null,
            IReadOnlyList<(Vector2 From, Vector2 To)> ways = null) => Place(marks, new Vector2(size, size), measure, first, ways);

        /// <summary>
        /// The places of the names in a picture of this size. Each tries right, left, above and below, on a way the corners too, and takes a side that leaves the ways in
        /// sight before one that does not. A name that has to stay and finds no free side lies on a dot, before it lies on another name.
        /// </summary>
        /// <param name="measure">How wide the words of a mark are, with what stands behind its name.</param>
        /// <param name="first">The side that a mark tries first, such as the one that it had while the picture is turned, or null.</param>
        /// <param name="ways">Lines that matter more than the others, such as the route to what is picked, or null.</param>
        /// <param name="others">What else has a place in the picture, and is no mark, such as its scale.</param>
        internal static List<TacSimChartName> Place(IReadOnlyList<TacSimChartMark> marks, Vector2 size, Func<TacSimChartMark, float> measure, Func<string, TacSimChartSide?> first = null,
            IReadOnlyList<(Vector2 From, Vector2 To)> ways = null, IEnumerable<Rect> others = null)
        {
            var names = new List<TacSimChartName>();
            var taken = new List<Rect>(others ?? Array.Empty<Rect>());
            var square = new Rect(0f, 0f, size.x, size.y);
            foreach (var mark in marks.Where(one => !string.IsNullOrEmpty(one.Name) && square.Contains(one.At)).OrderBy(one => one.Rank).ThenBy(one => one.FromSun))
            {
                float wide = measure(mark);
                var last = first?.Invoke(mark.Key);
                var sides = (mark.IsOnWay ? SidesOnWay : Sides).OrderBy(side => side == last ? 0 : 1).Select(side => (Side: side, Box: BoxOf(mark, side, wide))).ToList();
                bool IsIn(Rect box) => box.xMin >= 0f && box.yMin >= 0f && box.xMax <= size.x && box.yMax <= size.y;
                bool IsOffNames(TacSimChartSide side, Rect box) => IsIn(box) && !taken.Exists(box.Overlaps) && (!mark.HasDiamond || !taken.Exists(DiamondOf(mark, side).Overlaps));
                bool IsOffDots(Rect box) => !marks.Any(one => one != mark && FromBox(one.At, box) < one.Reach);
                bool IsFree(TacSimChartSide side, Rect box) => IsOffNames(side, box) && IsOffDots(box) && (!mark.HasDiamond || IsIn(DiamondOf(mark, side)) && IsOffDots(DiamondOf(mark, side)));
                bool IsOffWays(Rect box) => ways == null || !ways.Any(way => Meets(way.From, way.To, new Rect(box.x - Apart, box.y - Apart, box.width + 2f * Apart, box.height + 2f * Apart)));
                int found = last != null && IsFree(sides[0].Side, sides[0].Box) ? 0 : sides.FindIndex(one => IsFree(one.Side, one.Box) && IsOffWays(one.Box));
                if (found < 0) found = sides.FindIndex(one => IsFree(one.Side, one.Box));
                if (found < 0 && mark.Keeps) found = sides.FindIndex(one => IsOffNames(one.Side, one.Box));
                if (found < 0 && mark.Keeps) found = sides.FindIndex(one => IsIn(one.Box));
                if (found < 0 && !mark.Keeps) continue;
                // In a corner no side has room, and then it is pushed in.
                var (at, place) = found >= 0 ? sides[found] : sides[0];
                if (found < 0) place = new Rect(Mathf.Clamp(place.x, 0f, Mathf.Max(0f, size.x - place.width)), Mathf.Clamp(place.y, 0f, size.y - place.height), place.width, place.height);
                names.Add(new TacSimChartName { Mark = mark, Side = at, Box = place });
                // Two names with nothing between them read as one.
                taken.Add(new Rect(place.x - Apart, place.y - Apart, place.width + 2f * Apart, place.height + 2f * Apart));
                if (mark.HasDiamond) taken.Add(DiamondOf(mark, at));
            }
            return names;
        }

        /// <summary>Whether this line goes through the box.</summary>
        internal static bool Meets(Vector2 from, Vector2 to, Rect box)
        {
            float enter = 0f, leave = 1f;
            bool Along(float at, float end, float least, float most)
            {
                float way = end - at;
                if (Mathf.Abs(way) < 0.0001f) return at >= least && at <= most;
                float one = (least - at) / way, other = (most - at) / way;
                (enter, leave) = (Mathf.Max(enter, Mathf.Min(one, other)), Mathf.Min(leave, Mathf.Max(one, other)));
                return enter <= leave;
            }
            return Along(from.x, to.x, box.xMin, box.xMax) && Along(from.y, to.y, box.yMin, box.yMax);
        }

        private static float FromBox(Vector2 at, Rect box) => Vector2.Distance(at, new Vector2(Mathf.Clamp(at.x, box.xMin, box.xMax), Mathf.Clamp(at.y, box.yMin, box.yMax)));

        private static Rect BoxOf(TacSimChartMark mark, TacSimChartSide side, float words)
        {
            float wide = words + 2f * PlatePad, high = NameLine + (string.IsNullOrEmpty(mark.Second) ? 0f : SecondLine);
            if (side >= TacSimChartSide.RightAbove)
            {
                bool isRight = side == TacSimChartSide.RightAbove || side == TacSimChartSide.RightBelow, isAbove = side == TacSimChartSide.RightAbove || side == TacSimChartSide.LeftAbove;
                return new Rect(Mathf.Round(isRight ? mark.At.x + ToCorner : mark.At.x - ToCorner - wide), Mathf.Round(isAbove ? mark.At.y - ToCorner - high : mark.At.y + ToCorner), wide, high);
            }
            float x = side == TacSimChartSide.Right ? mark.At.x + mark.Gap - PlatePad : side == TacSimChartSide.Left ? mark.At.x - mark.Gap + PlatePad - wide : mark.At.x - wide / 2f;
            float y = side == TacSimChartSide.Above ? mark.At.y - mark.Gap - high : side == TacSimChartSide.Below ? mark.At.y + mark.Gap : mark.At.y - high / 2f;
            return new Rect(Mathf.Round(x), Mathf.Round(y), wide, high);
        }

        /// <summary>The diamond stands on the side without the name: at the left, or at the right where the name is at the left, or where it is over or under the dot and the picture ends.</summary>
        internal static Rect DiamondOf(TacSimChartMark mark, TacSimChartSide? name)
        {
            float far = Mathf.Max(ToDiamond, mark.Reach + Diamond + 2f);
            bool isRight = name == TacSimChartSide.Left || name != TacSimChartSide.Right && mark.At.x < far + Diamond;
            float x = mark.At.x + (isRight ? far : -far);
            return new Rect(x - Diamond, mark.At.y - Diamond, 2f * Diamond, 2f * Diamond);
        }

        // ---- What a press meets ---------------------------------------------------------------------------------

        /// <summary>How far from the middle of a dot a press still means it.</summary>
        internal const float PressReach = 14f;
        /// <summary>The key of the ship on its way. It is no dot, and a press on its name does nothing.</summary>
        internal const string Ship = "ship";

        /// <summary>The key of the name under the mouse, else that of the nearest dot within 14 of its middle, or null.</summary>
        internal static string At(Vector2 mouse, IReadOnlyList<TacSimChartName> names, IReadOnlyList<TacSimChartMark> marks)
        {
            // Of two names that lie on each other the first is the one that keeps its place.
            var name = names.FirstOrDefault(one => one.Box.Contains(mouse));
            if (name != null) return name.Mark.Key;
            return marks.Where(one => one.Key != null && one.Key != Ship && Vector2.Distance(one.At, mouse) <= PressReach).OrderBy(one => Vector2.Distance(one.At, mouse)).FirstOrDefault()?.Key;
        }
    }
}
