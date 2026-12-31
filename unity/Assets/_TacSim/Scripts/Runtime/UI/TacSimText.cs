using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A text that can do two things more than the engine's own: put air between its letters, and stand in the height that
    /// was made for the built-in font, whose lines are lower than those of Plex. With neither it is a plain
    /// <see cref="Text"/>. <see cref="TacSimFonts"/> makes and dresses it.
    /// </summary>
    public sealed class TacSimText : Text
    {
        /// <summary>How often a text is laid out again when its letters with air do not fit on the line.</summary>
        private const int Tries = 3;

        private readonly UIVertex[] _quad = new UIVertex[4];
        private float _tracking;
        private float _lineSlack;

        /// <summary>The air after each letter, in parts of the letters' size.</summary>
        internal float Tracking
        {
            get => _tracking;
            set => Set(ref _tracking, value);
        }

        /// <summary>What a line of this font is too high, in parts of the letters' size. There is nothing to see in it.</summary>
        internal float LineSlack
        {
            get => _lineSlack;
            set => Set(ref _lineSlack, value);
        }

        /// <summary>The style that the client asked for, when the face goes by the words. A caption can become a sentence, and the other way around.</summary>
        internal FontStyle? Asked { get; set; }

        internal TacSimFace Face { get; set; }

        public override string text
        {
            get => base.text;
            set
            {
                base.text = value;
                if (Asked is { } style && TacSimFonts.FaceOf(this, style) != Face) TacSimFonts.Dress(this, style);
            }
        }

        /// <summary>
        /// The words as the engine gets them. In a face that is bold already, it would draw what is marked as bold with
        /// thicker lines once more, and that looks smeared.
        /// </summary>
        internal string Drawn =>
            supportRichText && TacSimFonts.IsBold(Face) && text != null && text.Contains("<b>") ? text.Replace("<b>", string.Empty).Replace("</b>", string.Empty) : text;

        private void Set(ref float field, float value)
        {
            if (field == value) return;
            field = value;
            SetVerticesDirty();
            SetLayoutDirty();
        }

        /// <summary>
        /// Puts its first letter on a whole pixel, as every text with a slack is. The engine itself leaves one whose box is an odd number
        /// of pixels high between two of them, and it looks blurred.
        /// </summary>
        internal bool OnPixels { get; set; }

        private bool IsPlain => _tracking <= 0f && _lineSlack <= 0f;

        /// <summary>In whole pixels, or the letters would be blurred.</summary>
        internal static float Air(float tracking, float pixels) => tracking <= 0f ? 0f : Mathf.Max(1f, Mathf.Round(tracking * pixels));

        public override float preferredWidth
        {
            get
            {
                string words = Drawn;
                float width = ReferenceEquals(words, text)
                    ? base.preferredWidth
                    : cachedTextGeneratorForLayout.GetPreferredWidth(words, GetGenerationSettings(Vector2.zero)) / pixelsPerUnit;
                return _tracking <= 0f ? width : width + AirOf(supportRichText ? TacSimButtonWords.Plain(words) : words, fontSize);
            }
        }

        public override float preferredHeight =>
            IsPlain ? base.preferredHeight : HeightOf(GetGenerationSettings(Vector2.zero), Drawn, GetPixelAdjustedRect().size.x);

        /// <summary>How wide the words are on one line, and how high they are on lines of this width.</summary>
        internal Vector2 Measure(string words, int size, float width)
        {
            var settings = GetGenerationSettings(Vector2.zero);
            settings.fontSize = size;
            settings.resizeTextForBestFit = false;
            return new Vector2(
                cachedTextGeneratorForLayout.GetPreferredWidth(words, settings) / pixelsPerUnit + AirOf(words, size),
                width > 0f ? HeightOf(settings, words, width) : 0f);
        }

        /// <summary>The air in the longest line of the words, in units.</summary>
        private float AirOf(string words, int size)
        {
            if (_tracking <= 0f || string.IsNullOrEmpty(words)) return 0f;
            int longest = 0;
            foreach (string line in words.Split('\n')) longest = Mathf.Max(longest, line.TrimEnd().Length);
            return Mathf.Max(0, longest - 1) * Air(_tracking, size * pixelsPerUnit) / pixelsPerUnit;
        }

        private float HeightOf(TextGenerationSettings settings, string words, float width)
        {
            settings.generationExtents = new Vector2(width, 0f);
            if (_tracking > 0f)
            {
                // The engine does not know of the air, so its line is as much shorter as the air is long.
                float bare = cachedTextGeneratorForLayout.GetPreferredWidth(words, settings) / pixelsPerUnit;
                float air = AirOf(words, settings.fontSize);
                if (bare > 0f && bare + air > width) settings.generationExtents = new Vector2(width * bare / (bare + air), 0f);
            }
            return Mathf.Max(0f, cachedTextGeneratorForLayout.GetPreferredHeight(words, settings) / pixelsPerUnit - _lineSlack * settings.fontSize);
        }

        protected override void OnPopulateMesh(VertexHelper toFill)
        {
            if (font == null || IsPlain && !OnPixels)
            {
                base.OnPopulateMesh(toFill);
                return;
            }
            // As in the engine's own: the letters that this puts into the font's texture must not start it again.
            m_DisableFontTextureRebuiltCallback = true;
            string words = Drawn;
            var room = rectTransform.rect.size;
            var given = new Vector2(room.x, room.y + _lineSlack * fontSize);
            var made = cachedTextGenerator;
            float scale = pixelsPerUnit;
            made.PopulateWithErrors(words, GetGenerationSettings(given), gameObject);
            float air = AirIn(made, scale);
            for (int i = 1; i < Tries && air > 0f && horizontalOverflow == HorizontalWrapMode.Wrap; i++)
            {
                float widest = WidestWithSpaces(words, made.characters, made.lines, air);
                if (widest <= room.x * scale) break;
                given.x *= room.x * scale / widest;
                made.PopulateWithErrors(words, GetGenerationSettings(given), gameObject);
                air = AirIn(made, scale);
            }

            toFill.Clear();
            var verts = made.verts;
            if (verts.Count > 0)
            {
                // The lines hang on the edges of the narrower room, so they move back to those of the real one.
                var pivot = rectTransform.pivot;
                float anchor = GetTextAnchorPivot(alignment).x;
                var moved = new Vector2((room.x - given.x) * (anchor - pivot.x), (given.y - room.y) * (pivot.y - 0.5f));
                float[] shifts = air > 0f ? Shifts(words, made.characters, made.lines, air, anchor) : null;
                int[] letters = air > 0f ? LetterOfQuad(words, made.characters, verts.Count / 4) : null;
                var first = new Vector2(verts[0].position.x, verts[0].position.y) / scale + moved;
                moved += ToPixel(first);
                for (int quad = 0; quad < verts.Count / 4; quad++)
                {
                    float shift = shifts != null && letters[quad] >= 0 ? shifts[letters[quad]] / scale : 0f;
                    for (int corner = 0; corner < 4; corner++)
                    {
                        var vertex = verts[quad * 4 + corner];
                        vertex.position = new Vector3(vertex.position.x / scale + moved.x + shift, vertex.position.y / scale + moved.y, vertex.position.z / scale);
                        _quad[corner] = vertex;
                    }
                    toFill.AddUIVertexQuad(_quad);
                }
            }
            m_DisableFontTextureRebuiltCallback = false;
        }

        /// <summary>
        /// The way from this point to the next whole pixel of the screen. The engine does that only on a canvas that puts all boxes on
        /// whole pixels too. A text in the middle of a box of odd size would be half a pixel off, and look blurred.
        /// </summary>
        private Vector2 ToPixel(Vector2 point)
        {
            var root = canvas != null ? canvas.rootCanvas : null;
            if (root == null || root.renderMode != RenderMode.ScreenSpaceOverlay) return PixelAdjustPoint(point) - point;
            Vector3 at = rectTransform.TransformPoint(new Vector3(point.x, point.y, 0f));
            var whole = WholePixel(new Vector2(at.x, at.y));
            Vector3 way = rectTransform.InverseTransformVector(new Vector3(whole.x - at.x, whole.y - at.y, 0f));
            return new Vector2(way.x, way.y);
        }

        /// <summary>
        /// The nearest whole pixel, and for a point in the middle of two always the one to the right and further down. A box of odd size has all its
        /// letters there, and the engine rounds to the even one: then a word that begins with a high letter would stand one pixel higher or lower
        /// than one beside it that begins with a low one.
        /// </summary>
        internal static Vector2 WholePixel(Vector2 at) => new Vector2(Mathf.Floor(at.x + 0.5f + Hair), Mathf.Ceil(at.y - 0.5f - Hair));

        /// <summary>What the sums of the engine are off by.</summary>
        private const float Hair = 0.01f;

        /// <summary>In pixels. The size that the engine chose by itself is in pixels already.</summary>
        private float AirIn(TextGenerator made, float scale) =>
            Air(_tracking, resizeTextForBestFit && made.fontSizeUsedForBestFit > 0 ? made.fontSizeUsedForBestFit : fontSize * scale);

        /// <summary>The place of a line's last letter that shows, plus one. A mark of the markup has no width.</summary>
        private static int EndOf(string words, IList<UICharInfo> characters, IList<UILineInfo> lines, int line)
        {
            int end = Mathf.Min(line + 1 < lines.Count ? lines[line + 1].startCharIdx : characters.Count, Mathf.Min(characters.Count, words.Length));
            while (end > lines[line].startCharIdx && !Shows(words, characters, end - 1)) end--;
            return end;
        }

        private static bool Shows(string words, IList<UICharInfo> characters, int at) => characters[at].charWidth > 0f && !char.IsWhiteSpace(words[at]);

        /// <summary>The width of the widest line that can still be broken between two words. One long word is not cut for the sake of its air.</summary>
        internal static float WidestWithSpaces(string words, IList<UICharInfo> characters, IList<UILineInfo> lines, float air)
        {
            float widest = 0f;
            for (int line = 0; line < lines.Count; line++)
            {
                int end = EndOf(words, characters, lines, line), count = 0;
                bool spaces = false;
                float width = 0f;
                for (int at = lines[line].startCharIdx; at < end; at++)
                {
                    if (characters[at].charWidth <= 0f) continue;
                    count++;
                    width += characters[at].charWidth;
                    spaces |= char.IsWhiteSpace(words[at]);
                }
                if (spaces) widest = Mathf.Max(widest, width + (count - 1) * air);
            }
            return widest;
        }

        /// <summary>
        /// How far each letter moves to the right for the air before it. A line that stands in the middle or at the right
        /// also moves back by half of its air or by all of it.
        /// </summary>
        internal static float[] Shifts(string words, IList<UICharInfo> characters, IList<UILineInfo> lines, float air, float anchor)
        {
            var shifts = new float[characters.Count];
            for (int line = 0; line < lines.Count; line++)
            {
                int start = lines[line].startCharIdx, end = EndOf(words, characters, lines, line), count = 0;
                for (int at = start; at < end; at++)
                    if (characters[at].charWidth > 0f) shifts[at] = count++ * air;
                float back = Mathf.Round(Mathf.Max(0, count - 1) * air * anchor);
                for (int at = start; at < end; at++) shifts[at] -= back;
            }
            return shifts;
        }

        /// <summary>
        /// The letter that each quad draws, or -1. The engine makes a quad for every character, or only for those that show:
        /// that has changed between its versions.
        /// </summary>
        internal static int[] LetterOfQuad(string words, IList<UICharInfo> characters, int quads)
        {
            var letters = new int[quads];
            int known = Mathf.Min(characters.Count, words.Length);
            bool all = quads >= known;
            int at = 0;
            for (int quad = 0; quad < quads; quad++)
            {
                while (!all && at < known && !Shows(words, characters, at)) at++;
                letters[quad] = at < known ? at++ : -1;
            }
            return letters;
        }
    }
}
