using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The lines and the dots of the sky as one mesh: orbits, routes, the rings of the signal, the way of the ship and the bodies. They slant and
    /// bend, and nothing in the engine smooths a slanted edge, so each gets a strip along its edge that fades out. <see cref="TacSimDeckLines"/>
    /// draws level and upright lines only, and a shape out of a texture that is a few pixels wide comes out as a square.
    /// </summary>
    internal sealed class TacSimChartLines : BaseMeshEffect
    {
        /// <summary>
        /// One line through some points, whole or in dashes, or a dot as wide as the line for a single one. The points count from the upper left
        /// corner of the picture, to the right and down.
        /// </summary>
        internal readonly struct Line
        {
            internal readonly Vector2[] Points;
            internal readonly Color Ink;
            internal readonly float Width, Dash, Gap;

            internal Line(Vector2[] points, Color ink, float width, float dash = 0f, float gap = 0f) => (Points, Ink, Width, Dash, Gap) = (points, ink, width, dash, gap);

            internal static Line Dot(Vector2 at, float radius, Color ink) => new Line(new[] { at }, ink, 2f * radius);

            /// <param name="dashes">How many it has, with gaps as long as they are. None for a whole ring.</param>
            internal static Line Ring(Vector2 at, float radius, Color ink, float width, int dashes = 0)
            {
                var points = new Vector2[RingParts + 1];
                // The last is the first one, to the bit, or a seam would show.
                for (int i = 0; i <= RingParts; i++) points[i] = at + radius * Round(i % RingParts, RingParts);
                float dash = dashes > 0 ? Mathf.PI * radius / dashes : 0f;
                return new Line(points, ink, width, dash, dash);
            }

            internal bool IsWhole => Dash <= 0f;
            internal bool Is(Line other) => Ink.Equals(other.Ink) && (Width, Dash, Gap) == (other.Width, other.Dash, other.Gap) && Points.SequenceEqual(other.Points);
        }

        /// <summary>
        /// How wide the strip that fades is, in pixels. It lies half inside the line and half outside, so that a line is as bright as its width says,
        /// wherever it lies between two pixels.
        /// </summary>
        internal const float Soft = 0.75f;
        /// <summary>A dash that ends so far outside of the picture is not made at all. A chart that is zoomed in has thousands of them.</summary>
        private const float Beyond = 4f;

        /// <summary>The corners of a small ring and of a dot.</summary>
        private const int RingParts = 48;

        private static Vector2 Round(int part, int of) => new Vector2(Mathf.Cos(part * 2f * Mathf.PI / of), Mathf.Sin(part * 2f * Mathf.PI / of));

        private readonly List<Line> _lines = new List<Line>();
        private float _scale;

        /// <summary>How many times the mesh was made new.</summary>
        internal int Written { get; private set; }
        internal IReadOnlyList<Line> Lines => _lines;

        /// <summary>The image that the lines are drawn on. It fills the picture and takes no press.</summary>
        internal static TacSimChartLines Make(Transform parent, string name)
        {
            var box = TacSimBarParts.Box(parent, name);
            var image = box.gameObject.AddComponent<Image>();
            image.sprite = TacSimChromeTexture.Panel;
            image.raycastTarget = false;
            return box.gameObject.AddComponent<TacSimChartLines>();
        }

        /// <summary>The same lines at the same scale of the screen write nothing.</summary>
        internal void Show(IReadOnlyList<Line> lines)
        {
            float scale = Scale;
            if (scale == _scale && lines.Count == _lines.Count && !lines.Where((line, at) => !line.Is(_lines[at])).Any()) return;
            _scale = scale;
            _lines.Clear();
            _lines.AddRange(lines);
            Written++;
            if (graphic != null) graphic.SetVerticesDirty();
        }

        private float Scale
        {
            get
            {
                var canvas = graphic != null ? graphic.canvas : null;
                return canvas != null && canvas.scaleFactor > 0.01f ? canvas.scaleFactor : 1f;
            }
        }

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!isActiveAndEnabled) return;
            vh.Clear();
            float pixel = 1f / Scale;
            var room = graphic.rectTransform.rect;
            foreach (var line in _lines)
            {
                // Under a pixel a line would only be darker.
                float half = Mathf.Max(line.Width, pixel) / 2f, soft = Soft * pixel / 2f;
                if (line.Points.Length == 1) DrawDot(vh, room, line.Points[0], line.Ink, half, soft);
                else if (line.IsWhole) Draw(vh, room, line.Points, line.Ink, half, soft);
                else
                    foreach (var dash in Dashes(line.Points, line.Dash, line.Gap))
                        if (IsIn(dash, room.size)) Draw(vh, room, dash, line.Ink, half, soft);
            }
        }

        private static bool IsIn(IReadOnlyList<Vector2> dash, Vector2 size) => dash.Any(at => at.x > -Beyond && at.y > -Beyond && at.x < size.x + Beyond && at.y < size.y + Beyond);

        /// <summary>The dashes of a line, each with the points of the line that lie in it.</summary>
        internal static IEnumerable<List<Vector2>> Dashes(IReadOnlyList<Vector2> points, float dash, float gap)
        {
            var now = new List<Vector2>();
            bool on = true;
            float left = dash;
            for (int i = 1; i < points.Count; i++)
            {
                Vector2 from = points[i - 1], way = points[i] - from;
                float length = way.magnitude, done = 0f;
                if (on && now.Count == 0) now.Add(from);
                while (length - done > left)
                {
                    done += left;
                    var at = from + way * (done / length);
                    if (on)
                    {
                        now.Add(at);
                        yield return now;
                        now = new List<Vector2>();
                    }
                    else now.Add(at);
                    on = !on;
                    left = on ? dash : gap;
                }
                left -= length - done;
                if (on && length > done) now.Add(points[i]);
            }
            if (now.Count > 1) yield return now;
        }

        /// <summary>Four points across the line at each of its own: the outer two can not be seen, and the inner two are as bright as the line.</summary>
        private static void Draw(VertexHelper vh, Rect room, IReadOnlyList<Vector2> points, Color ink, float half, float soft)
        {
            if (points.Count < 2) return;
            Color32 full = ink, none = new Color(ink.r, ink.g, ink.b, 0f);
            const float white = TacSimChromeTexture.White;
            bool isRing = points.Count > 2 && (points[0] - points[points.Count - 1]).sqrMagnitude < 0.0001f;
            int last = points.Count - 1, first = vh.currentVertCount;
            for (int i = 0; i <= last; i++)
            {
                Vector2 before = i > 0 ? points[i] - points[i - 1] : isRing ? points[last] - points[last - 1] : points[1] - points[0];
                Vector2 behind = i < last ? points[i + 1] - points[i] : isRing ? points[1] - points[0] : before;
                Vector2 one = Across(before), other = Across(behind), side = Across(before.normalized + behind.normalized);
                // Longer in a bend, so that the line stays as wide there, but not without an end.
                side *= 1f / Mathf.Max(0.5f, Vector2.Dot(side, one == Vector2.zero ? other : one));
                void Put(float far, Color32 color)
                {
                    var at = points[i] + side * far;
                    vh.AddVert(new Vector3(room.xMin + at.x, room.yMax - at.y, 0f), color, new Vector4(white, white, 0f, 0f));
                }
                Put(-half - soft, none);
                Put(-Mathf.Max(0f, half - soft), full);
                Put(Mathf.Max(0f, half - soft), full);
                Put(half + soft, none);
            }
            for (int i = 0; i < last; i++)
                for (int strip = 0; strip < 3; strip++)
                {
                    int at = first + i * 4 + strip;
                    vh.AddTriangle(at, at + 1, at + 5);
                    vh.AddTriangle(at + 5, at + 4, at);
                }
        }

        private static void DrawDot(VertexHelper vh, Rect room, Vector2 at, Color ink, float radius, float soft)
        {
            Color32 full = ink, none = new Color(ink.r, ink.g, ink.b, 0f);
            const float white = TacSimChromeTexture.White;
            int first = vh.currentVertCount;
            void Put(Vector2 far, Color32 color) => vh.AddVert(new Vector3(room.xMin + at.x + far.x, room.yMax - at.y - far.y, 0f), color, new Vector4(white, white, 0f, 0f));
            Put(Vector2.zero, full);
            for (int i = 0; i < RingParts; i++)
            {
                Put(Round(i, RingParts) * Mathf.Max(0f, radius - soft), full);
                Put(Round(i, RingParts) * (radius + soft), none);
            }
            for (int i = 0; i < RingParts; i++)
            {
                int one = first + 1 + 2 * i, next = first + 1 + 2 * ((i + 1) % RingParts);
                vh.AddTriangle(first, one, next);
                vh.AddTriangle(one, one + 1, next + 1);
                vh.AddTriangle(next + 1, next, one);
            }
        }

        private static Vector2 Across(Vector2 way) => new Vector2(-way.y, way.x).normalized;
    }
}
