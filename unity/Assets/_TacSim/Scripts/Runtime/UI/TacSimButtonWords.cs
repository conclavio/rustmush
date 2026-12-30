using System;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Keeps the words on a button whole. Unity breaks a word that is wider than its button in the middle, also when it may
    /// choose the size of the letters itself. This makes the letters smaller until each word fits its line, and the lines
    /// fit the button. <see cref="TacSimUiTheme.ApplyButtonChrome"/> puts it on every button.
    /// </summary>
    public sealed class TacSimButtonWords : MonoBehaviour
    {
        internal const int Smallest = 8;
        private static readonly Regex Tags = new Regex("<[^<>]*>", RegexOptions.Compiled);

        private Text _label;
        private int _asked;
        private int _given;
        private string _words;
        private Vector2 _room;

        private void LateUpdate()
        {
            if (_label == null && (_label = GetComponentInChildren<Text>()) == null) return;
            // What the window asks for can change while it is open.
            if (_label.resizeTextForBestFit)
            {
                _asked = _label.resizeTextMaxSize;
                _label.resizeTextForBestFit = false;
                _given = 0;
            }
            else if (_label.fontSize != _given)
            {
                _asked = _label.fontSize;
                _given = 0;
            }
            var room = _label.rectTransform.rect.size;
            if (_given != 0 && _words == _label.text && _room == room) return;
            _words = _label.text;
            _room = room;
            if (room.x < 1f || room.y < 1f) return;
            _given = SizeFor(_label.supportRichText ? Plain(_words) : _words, _asked, room, Measure);
            _label.fontSize = _given;
        }

        /// <summary>The words without their markup.</summary>
        internal static string Plain(string words) => Tags.Replace(words ?? string.Empty, string.Empty);

        /// <summary>The largest size up to the one asked for at which each word fits the width and all lines fit the height.</summary>
        internal static int SizeFor(string words, int asked, Vector2 room, Func<string, int, float, Vector2> measure)
        {
            string[] each = (words ?? string.Empty).Split(new[] { ' ', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            for (int size = asked; size > Smallest; size--)
                if (Array.TrueForAll(each, word => measure(word, size, 0f).x <= room.x) && measure(words, size, room.x).y <= room.y) return size;
            return Mathf.Min(asked, Smallest);
        }

        /// <summary>How wide the words are on one line, and how high they are on lines of this width.</summary>
        private Vector2 Measure(string words, int size, float width)
        {
            if (_label is TacSimText ours) return ours.Measure(words, size, width);
            var settings = _label.GetGenerationSettings(new Vector2(width, 0f));
            settings.fontSize = size;
            settings.resizeTextForBestFit = false;
            var generator = _label.cachedTextGeneratorForLayout;
            return new Vector2(
                generator.GetPreferredWidth(words, settings) / _label.pixelsPerUnit,
                width > 0f ? generator.GetPreferredHeight(words, settings) / _label.pixelsPerUnit : 0f);
        }
    }
}
