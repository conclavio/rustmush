#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// A part of the ground in place of one that is not there yet: a box with the name of its place, as high as a test says. For tests and pictures of the
    /// frame alone. No player ever sees it, since the older screen stands while a part is missing.
    /// </summary>
    internal sealed class GroundStandIn : ITacSimGroundCard, ITacSimGroundKeys
    {
        private readonly RectTransform _root;
        private readonly Text _words;
        internal readonly TacSimGroundPlace Where;
        internal Func<float> HighNow;
        internal float LeastNow;
        internal bool IsOpen, IsShown;
        internal int Draws, Follows, Resets;
        internal Rect At;
        internal readonly List<int> Keys = new List<int>();

        private GroundStandIn(TacSimGround ground, TacSimGroundPlace where, float high)
        {
            (Where, HighNow, LeastNow) = (where, () => high, Mathf.Min(high, where == TacSimGroundPlace.Readings ? 190f : where == TacSimGroundPlace.Hopper ? 66f : high));
            _root = TacSimLogPanel.Framed(ground.Into(where), $"GroundStandIn_{where}", 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _words = TacSimBarParts.Word(_root, TacSimFonts.Base, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextSecondary);
        }

        internal static float UsualHeight(TacSimGroundPlace where) => where switch
        {
            TacSimGroundPlace.QuestLine => 50f, TacSimGroundPlace.Chips => 68f, TacSimGroundPlace.Card => 130f, TacSimGroundPlace.Plan => 400f, TacSimGroundPlace.Readings => 436f, TacSimGroundPlace.Hopper => 162f,
            TacSimGroundPlace.GoesOn => TacSimGoesOnLine.WithSentence, TacSimGroundPlace.Drill => 0f, _ => 0f,
        };

        /// <summary>Puts one into each place that has no part yet. With all of them there the ground stands.</summary>
        /// <param name="all">Into each place that has a part too, for the tests of the frame alone.</param>
        internal static Dictionary<TacSimGroundPlace, GroundStandIn> Fill(TacSimHudController hud, bool all = false)
        {
            var made = new Dictionary<TacSimGroundPlace, GroundStandIn>();
            foreach (TacSimGroundPlace where in Enum.GetValues(typeof(TacSimGroundPlace)))
                if (all || hud.Ground.PartOf(where) == null)
                {
                    made[where] = new GroundStandIn(hud.Ground, where, UsualHeight(where));
                    hud.Ground.Put(where, made[where]);
                }
            return made;
        }

        public float High(float width) => HighNow();
        public float Least(float width) => LeastNow;
        public bool Grows => Where == TacSimGroundPlace.Readings || Where == TacSimGroundPlace.Plan;

        public void Draw(Rect at)
        {
            (Draws, At) = (Draws + 1, at);
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            _words.text = $"{Where}  {at.width:0} x {at.height:0}";
            TacSimKitWords.Stand(_words.rectTransform, 10f, 6f, at.width - 20f, 18f);
        }

        public void SetShown(bool on)
        {
            IsShown = on;
            TacSimKitWords.Switch(_root, on);
        }

        public void Follow() => Follows++;

        public bool Leaves()
        {
            bool was = IsOpen;
            IsOpen = false;
            return was;
        }

        public void Reset() => Resets++;
        public bool Press(int number)
        {
            Keys.Add(number);
            return number <= 6;
        }

        public string Words => Where.ToString();
    }
}
#endif
