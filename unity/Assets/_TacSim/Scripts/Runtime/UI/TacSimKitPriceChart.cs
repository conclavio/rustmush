using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>One line of a <see cref="TacSimKitPriceChart"/>. All words are plain text.</summary>
    internal sealed class TacSimPriceChartLine
    {
        /// <summary>Over the chart, behind a piece of the line, such as "a house asks".</summary>
        public string Words;
        /// <summary>At the right end, such as "asks 450": what is true now, whatever the last point says.</summary>
        public string End;
        /// <summary>The price at whose height those words stand, or null for that of the last point.</summary>
        public long? EndMinor;
        /// <summary>Dashed with rings. Else whole with squares.</summary>
        public bool IsDashed;
        /// <summary>A week and its price, in the order of the weeks. No line is drawn over a week that is not there.</summary>
        public IReadOnlyList<(long Week, long Minor)> Points = new List<(long, long)>();
    }

    internal sealed class TacSimPriceChartLook
    {
        public TacSimPriceScale Scale;
        /// <summary>The first and the last week of the axis.</summary>
        public long First, Last;
        /// <summary>Words under the axis. One in the middle that has no room beside the others is left out.</summary>
        public IReadOnlyList<(long Week, string Words)> Axis = new List<(long, string)>();
        /// <summary>Weeks without a price, with words over the axis.</summary>
        public IReadOnlyList<(long From, long To, string Words)> Gaps = new List<(long, long, string)>();
        public IReadOnlyList<TacSimPriceChartLine> Lines = new List<TacSimPriceChartLine>();
    }

    /// <summary>
    /// A chart of two prices over some weeks, which knows no feed and takes no press. The two lines differ by their form: one is whole with squares, the other
    /// dashed with rings. One week alone is one mark.
    /// </summary>
    internal sealed class TacSimKitPriceChart
    {
        internal const float Height = 206f;
        private const float Left = 42f, PlotTop = 8f, PlotFoot = 168f, AxisAt = 186f, Small = 16f, BesideEnd = 10f, MostEnd = 150f, LineWide = 2f, Mark = 5f, Ring = 2.75f, Dash = 5f, Gap = 4f, Between = 10f, MostGap = 12f;

        private readonly TacSimChartLines _lines;
        private readonly TacSimPagePen _pen;

        internal TacSimKitPriceChart(RectTransform into, string name, Font font)
        {
            Root = TacSimKitChoices.Root(into, name);
            _lines = TacSimChartLines.Make(Root, $"{name}_Lines");
            _pen = new TacSimPagePen(Root, font);
        }

        internal RectTransform Root { get; }
        /// <summary>All words on it, a line each.</summary>
        internal IReadOnlyList<string> Says => _pen.Says;
        internal IReadOnlyList<TacSimChartLines.Line> Lines => _lines.Lines;
        /// <summary>From where to where the weeks go, from the left edge.</summary>
        internal (float From, float To) Plot { get; private set; }

        private static float High(TacSimPriceScale scale, long minor) => Mathf.Lerp(PlotFoot, PlotTop, (float)scale.At(minor));

        /// <summary>Draws all of it, at the upper left corner of <see cref="Root"/>.</summary>
        /// <returns>Its height, always the same.</returns>
        internal float Show(TacSimPriceChartLook look, float width)
        {
            TacSimKitWords.Switch(Root, look != null);
            if (look == null) return 0f;
            TacSimPanelColumn.Stand((RectTransform)_lines.transform, 0f, 0f, width, Height);
            _pen.Begin();
            var ends = look.Lines.Where(line => !string.IsNullOrEmpty(line.End)).ToList();
            float end = Mathf.Min(MostEnd, ends.Select(line => _pen.WidthOf(line.End, 12)).DefaultIfEmpty(0f).Max());
            Plot = (Left, Mathf.Max(Left + 1f, width - (end > 0f ? end + BesideEnd + Ring : Ring)));
            float X(long week) => look.Last == look.First ? Plot.To : Mathf.Lerp(Plot.From, Plot.To, (week - look.First) / (float)(look.Last - look.First));

            var lines = new List<TacSimChartLines.Line>();
            void Straight(float fromX, float fromY, float toX, float toY, Color ink, float wide) => lines.Add(new TacSimChartLines.Line(new[] { new Vector2(fromX, fromY), new Vector2(toX, toY) }, ink, wide));
            foreach (long minor in look.Scale.Lines)
            {
                float y = Mathf.Round(High(look.Scale, minor)) + 0.5f;
                Straight(Plot.From, y, Plot.To, y, TacSimPalette.Raised(0.14f), 1f);
                _pen.Text(TacSimTradeWords.Number(minor), 0f, y - Small / 2f, 0f, 12, TacSimFace.Number, TacSimPalette.TextMuted, Small, rightEnd: Left - 8f);
            }
            Straight(Plot.From, AxisAt + 0.5f, Plot.To, AxisAt + 0.5f, TacSimPalette.ControlBorder, 1f);
            DrawAxis(look, X, Straight);
            DrawGaps(look, X, lines);
            foreach (var line in look.Lines) DrawLine(line, look.Scale, X, lines);
            DrawEnds(ends, look.Scale);
            _lines.Show(lines);
            _pen.End();
            TacSimPanelColumn.Stand(Root, Root.anchoredPosition.x, -Root.anchoredPosition.y, width, Height);
            return Height;
        }

        private void DrawAxis(TacSimPriceChartLook look, System.Func<long, float> x, System.Action<float, float, float, float, Color, float> straight)
        {
            float WidthOf(string words) => _pen.WidthOf(words, 12);
            float PlaceOf(int i)
            {
                float at = x(look.Axis[i].Week), wide = WidthOf(look.Axis[i].Words);
                // The first words begin at their week and the last ones end there, so that neither leaves the chart.
                return look.Axis.Count == 1 || i == look.Axis.Count - 1 ? Mathf.Min(at - wide / 2f, Plot.To - wide) : i == 0 ? Plot.From : at - wide / 2f;
            }
            if (look.Axis.Count == 0) return;
            int last = look.Axis.Count - 1;
            float lastAt = PlaceOf(last), free = float.MinValue;
            for (int i = 0; i <= last; i++)
            {
                float at = PlaceOf(i), wide = WidthOf(look.Axis[i].Words), mark = x(look.Axis[i].Week);
                bool fits = i == last || at >= free && at + wide + Between <= lastAt;
                if (!fits) continue;
                straight(mark, AxisAt, mark, AxisAt + 5f, TacSimPalette.ControlBorder, 1f);
                _pen.Text(look.Axis[i].Words, at, AxisAt + 5f, wide + 2f, 12, ink: TacSimPalette.TextMuted, line: Small);
                free = at + wide + Between;
            }
        }

        /// <summary>A dotted line under the weeks that have no price, and the words over it. A second one that has no room for its words beside the first has the dots alone.</summary>
        private void DrawGaps(TacSimPriceChartLook look, System.Func<long, float> x, List<TacSimChartLines.Line> lines)
        {
            float free = 0f;
            foreach (var (from, to, words) in look.Gaps)
            {
                // Half the way to the weeks beside it, but for a wide chart.
                float half = Mathf.Min(MostGap, look.Last == look.First ? 0f : (Plot.To - Plot.From) / (look.Last - look.First) / 2f);
                float left = Mathf.Max(Plot.From, x(from) - half), right = Mathf.Min(Plot.To, x(to) + half), wide = _pen.WidthOf(words, 12), y = AxisAt - 3f;
                lines.Add(new TacSimChartLines.Line(new[] { new Vector2(left, y), new Vector2(right, y) }, TacSimPalette.TextMuted, 1.5f, 1.5f, 3f));
                float at = Mathf.Clamp((left + right - wide) / 2f, Plot.From, Mathf.Max(Plot.From, Plot.To - wide));
                if (at < free) continue;
                _pen.Text(words, at, AxisAt - 4f - Small, wide + 2f, 12, ink: TacSimPalette.TextMuted, line: Small);
                free = at + wide + Between;
            }
        }

        /// <summary>A piece of a line with its mark, as it stands over the chart too.</summary>
        internal static void Piece(List<TacSimChartLines.Line> lines, bool isDashed, float x, float y, float width)
        {
            var ink = InkOf(isDashed);
            lines.Add(new TacSimChartLines.Line(new[] { new Vector2(x, y), new Vector2(x + width, y) }, ink, LineWide, isDashed ? Dash : 0f, isDashed ? Gap : 0f));
            Put(lines, isDashed, new Vector2(x + width / 2f, y));
        }

        private static Color InkOf(bool isDashed) => isDashed ? TacSimPalette.TextMuted : TacSimPalette.Text;

        private static void Put(List<TacSimChartLines.Line> lines, bool isDashed, Vector2 at)
        {
            if (isDashed)
            {
                // The ring is empty: the line ends at it.
                lines.Add(TacSimChartLines.Line.Dot(at, Ring, TacSimPalette.PanelSolid));
                lines.Add(TacSimChartLines.Line.Ring(at, Ring, InkOf(true), 1.25f));
            }
            else lines.Add(new TacSimChartLines.Line(new[] { at - new Vector2(Mark / 2f, 0f), at + new Vector2(Mark / 2f, 0f) }, InkOf(false), Mark));
        }

        private static void DrawLine(TacSimPriceChartLine line, TacSimPriceScale scale, System.Func<long, float> x, List<TacSimChartLines.Line> lines)
        {
            var run = new List<Vector2>();
            void End()
            {
                if (run.Count > 1) lines.Add(new TacSimChartLines.Line(run.ToArray(), InkOf(line.IsDashed), LineWide, line.IsDashed ? Dash : 0f, line.IsDashed ? Gap : 0f));
                run.Clear();
            }
            for (int i = 0; i < line.Points.Count; i++)
            {
                if (i > 0 && line.Points[i].Week != line.Points[i - 1].Week + 1L) End();
                run.Add(new Vector2(x(line.Points[i].Week), High(scale, line.Points[i].Minor)));
            }
            End();
            foreach (var (week, minor) in line.Points) Put(lines, line.IsDashed, new Vector2(x(week), High(scale, minor)));
        }

        /// <summary>The words at the right end, each at the height of its price, and never one over the other.</summary>
        private void DrawEnds(List<TacSimPriceChartLine> ends, TacSimPriceScale scale)
        {
            float HeightOf(TacSimPriceChartLine line) => line.EndMinor is { } minor ? High(scale, minor) : line.Points.Count > 0 ? High(scale, line.Points[line.Points.Count - 1].Minor) : PlotFoot;
            var placed = ends.Select(line => (line.End, Y: HeightOf(line) - Small / 2f)).OrderBy(one => one.Y).ToList();
            if (placed.Count == 2 && placed[1].Y - placed[0].Y < Small)
            {
                float middle = Mathf.Clamp((placed[0].Y + placed[1].Y) / 2f, PlotTop, PlotFoot - Small);
                placed[0] = (placed[0].End, middle - Small / 2f);
                placed[1] = (placed[1].End, middle + Small / 2f);
            }
            foreach (var (words, y) in placed) _pen.Text(words, Plot.To + BesideEnd, Mathf.Clamp(y, 0f, PlotFoot), MostEnd, 12, ink: TacSimPalette.Text, line: Small);
        }
    }
}
