using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A row of work that goes on by itself, such as that of a rig: what it is, how long it still takes, and a line under both that fills.</summary>
    internal sealed class TacSimKitWork
    {
        internal const float Height = 30f;
        internal const string Name = "Work", DoneName = "WorkDone";
        private const float TextTop = 3f, TextLine = 18f, LineHeight = 3f, Gap = 12f;

        private readonly Text _words, _time;
        private readonly Image _track, _done;

        internal TacSimKitWork(Transform parent, Font font)
        {
            Root = TacSimKitChoices.Root(parent, Name);
            _words = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _time = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            TacSimFonts.Wear(_time, TacSimFace.Number);
            _track = Box("WorkTrack", TacSimPalette.Track);
            _done = Box(DoneName, TacSimPalette.TextSecondary);
        }

        internal RectTransform Root { get; }
        internal string Says => _time.text.Length == 0 ? _words.text : $"{_words.text} {_time.text}";

        private Image Box(string name, Color color)
        {
            var image = TacSimBarParts.Box(Root, name).gameObject.AddComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return image;
        }

        /// <param name="words">`Rig 1: Mining ice ore, cycle 1 of 4`. Nothing takes the row off the screen.</param>
        /// <param name="time">`1:14 left`, or nothing. It is never cut, and the words give way to it.</param>
        /// <param name="done01">How much is done, or null while nobody can say: then the line stays empty.</param>
        /// <returns>Its height, and 0 without words.</returns>
        internal float Show(string words, string time, float? done01, float width)
        {
            bool isThere = !string.IsNullOrEmpty(words);
            TacSimKitWords.Switch(Root, isThere);
            if (!isThere) return 0f;
            _time.text = time ?? string.Empty;
            float its = _time.text.Length == 0 ? 0f : Mathf.Ceil(_time.preferredWidth), room = width - its - (its > 0f ? Gap : 0f);
            _words.text = TacSimKitWords.Cut(words, room, one =>
            {
                _words.text = one;
                return Mathf.Ceil(_words.preferredWidth);
            });
            TacSimKitWords.Stand(_words.rectTransform, 0f, TextTop, room, TextLine);
            TacSimKitWords.Stand(_time.rectTransform, width - its, TextTop, its, TextLine);
            TacSimKitWords.Stand(_track.rectTransform, 0f, Height - LineHeight, width, LineHeight);
            float over = Mathf.Round(width * Mathf.Clamp01(done01 ?? 0f));
            TacSimKitWords.Switch(_done, over > 0f);
            TacSimKitWords.Stand(_done.rectTransform, 0f, Height - LineHeight, over, LineHeight);
            var size = new Vector2(width, Height);
            if (Root.sizeDelta != size) Root.sizeDelta = size;
            return Height;
        }
    }
}
