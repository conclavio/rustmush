using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What stands first in the state of a job: a pill with a word, or how many pockets of a survey are done.</summary>
    internal readonly struct TacSimJobStateOf : IEquatable<TacSimJobStateOf>
    {
        internal readonly string Pill;
        internal readonly TacSimKitTone Tone;
        internal readonly long? Done, Of;

        internal TacSimJobStateOf(string pill, TacSimKitTone tone) => (Pill, Tone, Done, Of) = (pill, tone, null, null);
        internal TacSimJobStateOf(long? done, long? of) => (Pill, Tone, Done, Of) = (null, TacSimKitTone.Plain, done, of);

        /// <summary>`0 of 256 pockets`</summary>
        internal string Says => Pill ?? $"{Count(Done)} of {Count(Of)} pockets";
        /// <summary>How long the bar is, or null when nobody has said.</summary>
        internal float? Share => Done is { } done && Of > 0 ? Mathf.Clamp01((float)done / Of.Value) : (float?)null;
        private static string Count(long? many) => many is { } known ? TacSimTradeWords.Count(known) : TacSimFeedWords.Unknown;

        public bool Equals(TacSimJobStateOf other) => Pill == other.Pill && Tone == other.Tone && Done == other.Done && Of == other.Of;
        public override bool Equals(object other) => other is TacSimJobStateOf one && Equals(one);
        public override int GetHashCode() => (Pill, Tone, Done, Of).GetHashCode();
    }

    /// <summary>
    /// The pill or the pockets as the part of a table (<see cref="TacSimKitTable.PartColumn"/>). Under the words of the pockets lies a thin bar, which is not there when
    /// nobody told the figure: an empty one would say that nothing is done.
    /// </summary>
    internal sealed class TacSimPocketsPart : ITacSimKitPart
    {
        internal const string Name = "JobState", BarName = "PocketsBar", FillName = "PocketsFill";
        private const float Wide = 150f, Line = 17f, Gap = 5f, Bar = 4f;

        private readonly TacSimKitTag _tag;
        private readonly Text _words;
        private readonly Image _track, _fill;

        internal TacSimPocketsPart(Transform into, Font font)
        {
            Root = TacSimKitChoices.Root(into, Name);
            _tag = new TacSimKitTag(Root, font);
            _words = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.Text);
            TacSimKitWords.OpenLines(_words);
            _track = Box(BarName, TacSimPalette.Track);
            _fill = Box(FillName, TacSimPalette.TextSecondary);
        }

        private Image Box(string name, Color color)
        {
            var image = TacSimBarParts.Box(Root, name).gameObject.AddComponent<Image>();
            (image.color, image.raycastTarget) = (color, false);
            return image;
        }

        public RectTransform Root { get; }
        public float Width => Wide;

        public void Show(object what)
        {
            var shown = what as TacSimJobStateOf?;
            TacSimKitWords.Switch(Root, shown != null);
            if (!(shown is { } now)) return;
            bool isPill = now.Pill != null;
            float pill = _tag.Show(now.Pill, now.Tone);
            var share = isPill ? null : now.Share;
            TacSimKitWords.Switch(_words, !isPill);
            TacSimKitWords.Switch(_track, share != null);
            TacSimKitWords.Switch(_fill, share > 0f);
            if (isPill)
            {
                _tag.Stand(0f, 0f);
                Root.sizeDelta = new Vector2(pill, TacSimKitTag.Height);
                return;
            }
            _words.text = now.Says;
            float wide = Mathf.Max(Wide, Mathf.Ceil(_words.preferredWidth));
            TacSimPanelColumn.Stand(_words.rectTransform, 0f, 0f, wide, Line);
            TacSimPanelColumn.Stand(_track.rectTransform, 0f, Line + Gap, wide, Bar);
            // One pocket of many is seen too.
            TacSimPanelColumn.Stand(_fill.rectTransform, 0f, Line + Gap, share is { } part ? Mathf.Max(2f, Mathf.Round(wide * part)) : 0f, Bar);
            Root.sizeDelta = new Vector2(wide, share == null ? Line : Line + Gap + Bar);
        }
    }
}
