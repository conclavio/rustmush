#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// A box with a name in a place of the screen of a fight whose part is not built yet, for the pictures and the tests of a lane. It goes when the last
    /// part has come.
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

        /// <summary>Fills every place that has no part yet.</summary>
        internal static Dictionary<TacSimFightPlace, FightStandIn> Fill(TacSimHudController hud)
        {
            var made = new Dictionary<TacSimFightPlace, FightStandIn>();
            foreach (var where in ((TacSimFightPlace[])Enum.GetValues(typeof(TacSimFightPlace))).Where(where => hud.Fight.PartOf(where) == null)) hud.Fight.Put(where, made[where] = new FightStandIn(hud, where));
            return made;
        }

        /// <summary>A box in this place instead of the part that is there, for a test of how the places share their room. Before the fight is shown.</summary>
        internal static FightStandIn InPlaceOf(TacSimHudController hud, TacSimFightPlace where)
        {
            var made = new FightStandIn(hud, where);
            hud.Fight.Put(where, made);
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
