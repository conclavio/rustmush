using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>How many lines these words take at this width. A test counts them with the letters of the real font.</summary>
    internal delegate int TacSimLinesOf(string plain, TacSimFace face, int size, float width);

    /// <summary>
    /// A text of a side panel, whose lines stand as far apart as on the boards. It wraps, it is never cut, and it is measured once for
    /// its words, its width and the scale of the interface, since a panel is drawn often.
    /// </summary>
    internal sealed class TacSimPanelText
    {
        private readonly TacSimFace _face;
        private readonly float _line;
        private (string words, float width, float scale, TacSimLinesOf by) _measured;
        private int _lines;

        /// <param name="line">The height of a line.</param>
        /// <param name="isMarkup">The words are rich text. Else they stand as they are.</param>
        internal TacSimPanelText(Transform parent, Font font, int size, float line, TacSimFace face, Color ink, bool isMarkup = false)
        {
            _face = face;
            _line = line;
            Text = TacSimBarParts.Word(parent, font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, TextAnchor.UpperLeft, ink);
            TacSimFonts.Wear(Text, face);
            TacSimKitWords.OpenLines(Text);
            Text.lineSpacing = line / (size * LetterLine);
            Text.supportRichText = isMarkup;
            Text.horizontalOverflow = HorizontalWrapMode.Wrap;
        }

        internal Text Text { get; }

        /// <summary>How high a line of the font is, in parts of its size.</summary>
        private static float LetterLine => TacSimFonts.Of(TacSimFace.Body) != null ? TacSimFonts.PlexLine : TacSimFonts.BuiltInLine;

        /// <summary>What it reads, without markup.</summary>
        internal string Plain => Text.supportRichText ? TacSimButtonWords.Plain(Text.text) : Text.text;

        internal void Say(string words, Color ink)
        {
            Text.text = words ?? string.Empty;
            Text.color = ink;
        }

        /// <summary>The width of the words on one line.</summary>
        internal float Width => Mathf.Ceil(Text.preferredWidth);

        /// <summary>Puts it so far from the upper left corner of what it is in.</summary>
        /// <returns>The height of all its lines.</returns>
        internal float LayOut(float x, float y, float width, TacSimLinesOf linesOf)
        {
            Hang(HorizontalWrapMode.Wrap, TextAnchor.UpperLeft);
            return Stand(x, y, width, LinesAt(width, linesOf));
        }

        /// <summary>The same for words that have room on one line, whose box is just as wide as they are: a pixel less would break them.</summary>
        /// <param name="atRight">It ends at the right end of its box, such as a figure at the end of its row.</param>
        internal float LayOutLine(float x, float y, bool atRight = false)
        {
            Hang(HorizontalWrapMode.Overflow, atRight ? TextAnchor.UpperRight : TextAnchor.UpperLeft);
            return Stand(x, y, Width, 1);
        }

        private void Hang(HorizontalWrapMode mode, TextAnchor on)
        {
            if (Text.horizontalOverflow != mode) Text.horizontalOverflow = mode;
            if (Text.alignment != on) Text.alignment = on;
        }

        private float Stand(float x, float y, float width, int lines)
        {
            float height = _line * lines;
            // The boards put half of the air of a line above it, and the engine all of it below.
            float air = (_line - Text.fontSize * LetterLine) * 0.5f;
            TacSimPanelColumn.Stand(Text.rectTransform, x, y + air, width, height - air);
            return height;
        }

        private int LinesAt(float width, TacSimLinesOf linesOf)
        {
            string words = Text.text;
            var now = (words, width, Text.pixelsPerUnit, linesOf);
            if (_lines > 0 && _measured == now) return _lines;
            _measured = now;
            if (linesOf != null) return _lines = Mathf.Max(1, linesOf(Plain, _face, Text.fontSize, width));
            float high = Text is TacSimText ours ? ours.Measure(ours.Drawn, Text.fontSize, width).y : 0f;
            if (high > 1f) return _lines = 1 + Mathf.Max(0, Mathf.RoundToInt((high - Text.fontSize * LetterLine) / _line));
            // Without an engine nothing tells the height.
            _lines = TacSimKitWords.Lines(Text, Plain, width);
            Text.text = words;
            return _lines;
        }
    }
}
