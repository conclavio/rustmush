#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// A box with a name in a place of the screen of a fight, for the tests of the frame: how the places share their room, and when a part is drawn.
    /// </summary>
    internal sealed class FightStandIn : ITacSimGroundCard
    {
        private readonly TacSimFightPlace _where;
        private readonly RectTransform _box;
        private readonly Text _words;
        internal Rect At;
        internal int Draws, Resets;
        internal bool IsShown;
        /// <summary>How high a card is, and how low it can be made. A new one is as high as in the contract.</summary>
        internal Func<float> HighNow, LeastNow;

        private FightStandIn(TacSimHudController hud, TacSimFightPlace where)
        {
            _where = where;
            _box = TacSimLogPanel.Framed(hud.Fight.Into(where), $"StandIn_{where}", 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _words = TacSimBarParts.Word(_box, TacSimFonts.Base, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            var fight = hud.Fight;
            (float high, float least) = where switch
            {
                TacSimFightPlace.Match => (98f, 66f), TacSimFightPlace.Target => (267f, 267f), TacSimFightPlace.Contacts => (30f + 30f * 11, 120f), TacSimFightPlace.Body => (180f, 36f), TacSimFightPlace.Drawer => (600f, 200f), _ => (0f, 0f),
            };
            HighNow = where == TacSimFightPlace.Alert ? () => fight.Alerts.Count > 0 || fight.Asks != null ? TacSimGoesOnLine.Least : 0f : () => high;
            LeastNow = () => least;
        }

        /// <summary>A box in every place, over the real parts. Before the fight is shown.</summary>
        internal static Dictionary<TacSimFightPlace, FightStandIn> Everywhere(TacSimHudController hud)
        {
            var made = new Dictionary<TacSimFightPlace, FightStandIn>();
            foreach (var where in (TacSimFightPlace[])Enum.GetValues(typeof(TacSimFightPlace))) hud.Fight.Put(where, made[where] = new FightStandIn(hud, where));
            return made;
        }

        public void Draw(Rect at)
        {
            (At, Draws) = (at, Draws + 1);
            TacSimKitWords.Stand(_box, at.x, at.y, at.width, at.height);
            _words.text = _where.ToString();
            TacSimKitWords.Stand(_words.rectTransform, 8f, 6f, at.width - 16f, 16f);
        }

        public void SetShown(bool on)
        {
            IsShown = on;
            TacSimKitWords.Switch(_box, on);
        }

        public void Follow() { }
        public bool Leaves() => false;
        public void Reset() => Resets++;
        public string Words => _where.ToString();
        public float High(float width) => HighNow();
        public float Least(float width) => LeastNow();
        public bool Grows => _where is TacSimFightPlace.Contacts or TacSimFightPlace.Drawer;
    }
}
#endif
