using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>What a contact is, for its mark. A new one comes at the end: a torpedo is for the space around a ship.</summary>
    internal enum TacSimContactSign { None, Hostile, NotToldApart, Friend, Neutral, Wreck }

    /// <summary>
    /// The one place that says which mark a contact has, for the list, the card of the target, the map and the view, and for the radar of a ship. Each has a
    /// shape of its own, so that nobody has to go by a color: a hostile one points down, one that is not told apart has gaps, a friend is round, a neutral
    /// one is square and a wreck is a cross.
    /// </summary>
    internal static class TacSimContactMarks
    {
        /// <summary>From the middle of a mark to its edge, in a row and on the map.</summary>
        internal const float Radius = 5f;
        private const float Stroke = 1.5f;
        /// <summary>How many strokes fill a triangle.</summary>
        private const int Slices = 5;

        internal static TacSimContactSign Of(TacSimFightFrame.Contact contact) => contact.IsWreck ? TacSimContactSign.Wreck : contact.Side switch
        {
            TacSimFightSide.Hostile => TacSimContactSign.Hostile,
            TacSimFightSide.Friend => TacSimContactSign.Friend,
            TacSimFightSide.Neutral => TacSimContactSign.Neutral,
            _ => TacSimContactSign.NotToldApart,
        };

        /// <summary>Red is for a hostile one alone. The shape says the same.</summary>
        internal static Color InkOf(TacSimContactSign sign) => sign switch
        {
            TacSimContactSign.Hostile => TacSimPalette.Red,
            TacSimContactSign.Friend => TacSimPalette.Green,
            TacSimContactSign.Wreck => TacSimPalette.TextOff,
            TacSimContactSign.Neutral => TacSimPalette.TextSecondary,
            _ => TacSimPalette.Text,
        };

        private static Vector2 P(float x, float y) => new Vector2(x, y);

        /// <summary>Puts the strokes of a mark into a drawing, around this point, which counts to the right and down.</summary>
        internal static void Draw(List<TacSimChartLines.Line> into, Vector2 at, TacSimContactSign sign, Color ink, float radius = Radius)
        {
            void Path(params Vector2[] points) => into.Add(new TacSimChartLines.Line(points.Select(point => at + radius * point).ToArray(), ink, Stroke));
            switch (sign)
            {
                case TacSimContactSign.Hostile:
                    Path(P(-1f, -0.8f), P(1f, -0.8f), P(0f, 1f), P(-1f, -0.8f));
                    // From the broad edge down to the point.
                    for (int i = 0; i < Slices; i++)
                    {
                        float share = (i + 0.5f) / Slices, half = 1f - share, y = -0.8f + 1.8f * share;
                        into.Add(new TacSimChartLines.Line(new[] { at + radius * P(-half, y), at + radius * P(half, y) }, ink, radius * 1.8f / Slices + 0.5f));
                    }
                    break;
                case TacSimContactSign.NotToldApart: into.Add(TacSimChartLines.Line.Ring(at, 0.9f * radius, ink, Stroke, dashes: 4)); break;
                case TacSimContactSign.Friend: into.Add(TacSimChartLines.Line.Dot(at, 0.85f * radius, ink)); break;
                case TacSimContactSign.Neutral: Path(P(-0.8f, -0.8f), P(0.8f, -0.8f), P(0.8f, 0.8f), P(-0.8f, 0.8f), P(-0.8f, -0.8f)); break;
                case TacSimContactSign.Wreck:
                    Path(P(-0.8f, -0.8f), P(0.8f, 0.8f));
                    Path(P(-0.8f, 0.8f), P(0.8f, -0.8f));
                    break;
            }
        }

        internal static string WordOf(TacSimContactSign sign) => sign switch
        {
            TacSimContactSign.Hostile => "hostile",
            TacSimContactSign.NotToldApart => "not told apart",
            TacSimContactSign.Friend => "friend",
            TacSimContactSign.Neutral => "neutral",
            TacSimContactSign.Wreck => "wreck",
            _ => string.Empty,
        };
    }
}
