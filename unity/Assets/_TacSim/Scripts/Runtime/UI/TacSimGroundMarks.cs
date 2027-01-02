using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    internal enum TacSimGroundSign
    {
        None,
        /// <summary>A pocket: with a grade, or an echo that is faint, strong or odd.</summary>
        Pocket, Faint, Strong, Odd,
        /// <summary>A field that was scanned. On the map its real square stands for it.</summary>
        Field,
        Crate,
        /// <summary>Remains, a wreck or a casualty.</summary>
        Remains,
        /// <summary>Where somebody has drilled, and where nothing is left.</summary>
        Pit, PitWorkedOut,
        OtherRig,
        Ship,
        /// <summary>A rig of the player that is not the picked one.</summary>
        OwnRig
    }

    /// <summary>One mark of the ground. A hole is added to the shape and does not take its place, and a pocket without ore has a stroke through it.</summary>
    internal readonly struct TacSimGroundMark
    {
        internal readonly TacSimGroundSign Sign;
        internal readonly bool IsHole, IsWorkedOut;
        internal TacSimGroundMark(TacSimGroundSign sign, bool isHole = false, bool isWorkedOut = false) => (Sign, IsHole, IsWorkedOut) = (sign, isHole, isWorkedOut);
    }

    /// <summary>
    /// The one place that says which mark a thing of the ground has, for the rows, the map, the legend and the view. Each has a shape of its own, so that
    /// nobody has to go by a color, and none is larger or brighter because it is worth more.
    /// </summary>
    internal static class TacSimGroundMarks
    {
        /// <summary>From the middle of a mark to its edge, in a row and on the map.</summary>
        internal const float Radius = 5f;
        private const float Stroke = 1.5f;

        internal static TacSimGroundMark Of(TacSimSiteView.Row row) =>
            new TacSimGroundMark(row.IsField ? TacSimGroundSign.Field : row.Echo == null ? TacSimGroundSign.Pocket : row.Echo.IsOdd ? TacSimGroundSign.Odd : row.Echo.IsStrong ? TacSimGroundSign.Strong : TacSimGroundSign.Faint,
                row.Echo?.IsDrilled == true, row.IsWorkedOut);

        internal static TacSimGroundMark Of(TacSimSiteView.Thing thing) => new TacSimGroundMark(thing.What == "cargo" ? TacSimGroundSign.Crate : TacSimGroundSign.Remains);

        internal static TacSimGroundMark Of(TacSimGroundMapData.Pit pit) => new TacSimGroundMark(pit.IsWorkedOut ? TacSimGroundSign.PitWorkedOut : TacSimGroundSign.Pit);

        /// <summary>As it stands in the legend.</summary>
        internal static string WordOf(TacSimGroundSign sign) => sign switch
        {
            TacSimGroundSign.Pocket => "pocket", TacSimGroundSign.Faint => "faint", TacSimGroundSign.Strong => "strong", TacSimGroundSign.Odd => "odd", TacSimGroundSign.Field => "field, scanned",
            TacSimGroundSign.Crate => "crate", TacSimGroundSign.Remains => "remains", TacSimGroundSign.Pit => "pit", TacSimGroundSign.PitWorkedOut => "pit, worked out", TacSimGroundSign.OtherRig => "other rig",
            TacSimGroundSign.Ship => "ship", TacSimGroundSign.OwnRig => "your rig", _ => string.Empty,
        };
        internal const string HoleWord = "hole";

        /// <summary>A stroke of a mark of radius 1 around 0, y down. A single point is a dot as wide as <see cref="Wide"/> says.</summary>
        internal readonly struct Part
        {
            internal readonly Vector2[] Points;
            internal readonly bool HasGaps;
            /// <summary>The width against the radius, or 0 for that of a line.</summary>
            internal readonly float Wide;
            internal Part(float wide, bool hasGaps, params Vector2[] points) => (Wide, HasGaps, Points) = (wide, hasGaps, points);
        }

        private static Vector2 P(float x, float y) => new Vector2(x, y);
        private static Part Path(params Vector2[] points) => new Part(0f, false, points);
        private static Vector2[] Box(float half) => new[] { P(-half, -half), P(half, -half), P(half, half), P(-half, half), P(-half, -half) };
        private static Vector2[] Circle(float radius) => Enumerable.Range(0, 25).Select(i => radius * P(Mathf.Cos(i % 24 * Mathf.PI / 12f), Mathf.Sin(i % 24 * Mathf.PI / 12f))).ToArray();

        /// <summary>What a mark is drawn of, also for the view, which draws it in meters.</summary>
        internal static IEnumerable<Part> Parts(TacSimGroundMark mark)
        {
            switch (mark.Sign)
            {
                case TacSimGroundSign.None: yield break;
                case TacSimGroundSign.Pocket: case TacSimGroundSign.Faint: yield return Path(Circle(0.9f)); break;
                case TacSimGroundSign.Strong:
                    yield return Path(Circle(0.9f));
                    yield return new Part(0.8f, false, P(0f, 0f));
                    break;
                case TacSimGroundSign.Odd: yield return Path(P(0f, -1f), P(1f, 0.8f), P(-1f, 0.8f), P(0f, -1f)); break;
                case TacSimGroundSign.Field: yield return new Part(0f, true, Box(0.95f)); break;
                case TacSimGroundSign.Crate: yield return new Part(1.3f, false, P(-0.65f, 0f), P(0.65f, 0f)); break;
                case TacSimGroundSign.Remains:
                    yield return Path(P(-0.8f, -0.8f), P(0.8f, 0.8f));
                    yield return Path(P(-0.8f, 0.8f), P(0.8f, -0.8f));
                    break;
                case TacSimGroundSign.Pit: case TacSimGroundSign.PitWorkedOut:
                    yield return Path(P(-0.8f, -0.45f), P(0f, 0.65f), P(0.8f, -0.45f));
                    if (mark.Sign == TacSimGroundSign.PitWorkedOut) yield return Path(P(-0.8f, 0.95f), P(0.8f, 0.95f));
                    break;
                case TacSimGroundSign.OtherRig:
                    yield return Path(Circle(0.6f));
                    yield return Path(P(-1.3f, 0f), P(-0.6f, 0f));
                    yield return Path(P(0.6f, 0f), P(1.3f, 0f));
                    break;
                case TacSimGroundSign.Ship: yield return Path(Box(1.2f)); break;
                case TacSimGroundSign.OwnRig: yield return Path(P(0f, -1.1f), P(0.8f, 0.95f), P(0f, 0.4f), P(-0.8f, 0.95f), P(0f, -1.1f)); break;
            }
            // A notch under the shape, which leaves the shape whole.
            if (mark.IsHole) yield return new Part(0.5f, false, P(0f, 0.95f), P(0f, 1.75f));
            if (mark.IsWorkedOut) yield return Path(P(-1.2f, 1.2f), P(1.2f, -1.2f));
        }

        /// <summary>Puts the strokes of a mark into a drawing, around this point, which counts to the right and down.</summary>
        internal static void Draw(List<TacSimChartLines.Line> into, Vector2 at, TacSimGroundMark mark, Color ink, float radius = Radius)
        {
            foreach (var part in Parts(mark))
                into.Add(new TacSimChartLines.Line(part.Points.Select(point => at + radius * point).ToArray(), ink, part.Wide > 0f ? part.Wide * radius : Stroke, part.HasGaps ? 2f : 0f, part.HasGaps ? 2f : 0f));
        }

        /// <summary>A pocket without ore is dim as well. The stroke through it says it too.</summary>
        internal static Color InkOf(TacSimGroundMark mark, bool isOfQuest = false) =>
            isOfQuest ? TacSimPalette.Amber : mark.IsWorkedOut || mark.Sign == TacSimGroundSign.PitWorkedOut ? TacSimPalette.TextOff : TacSimPalette.Text;
    }
}
