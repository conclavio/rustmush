using System;
using System.Collections.Generic;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>A section of a desk with a sidebar that a test of the frame fills itself, in place of the real one. No player ever sees it.</summary>
    internal sealed class DeskStandIn : ITacSimDeskPage
    {
        internal const string Name = "DeskStandIn";
        private readonly RectTransform _root;
        private readonly Text _says;
        internal string Title = "A sample", Line = "A quiet line beside the title";
        internal string Says = "A page of a test.";
        internal bool IsOpen, IsShown;
        internal int Draws, Follows, Asks, Resets;
        internal Vector2 Size;

        internal DeskStandIn(TacSimDeskHost host)
        {
            _root = TacSimLogPanel.Framed(host.Into, Name, 4f, TacSimBarParts.Clear, TacSimPalette.Hairline);
            _says = TacSimBarParts.Word(_root, TacSimFonts.Base, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleCenter, TacSimPalette.TextMuted);
            TacSimBarParts.Place(_says.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _root.gameObject.SetActive(false);
        }

        /// <summary>Puts one into each section of the works.</summary>
        internal static Dictionary<TacSimWorksSection, DeskStandIn> Fill(TacSimHudController hud)
        {
            var made = new Dictionary<TacSimWorksSection, DeskStandIn>();
            foreach (TacSimWorksSection section in Enum.GetValues(typeof(TacSimWorksSection)))
            {
                var page = new DeskStandIn(hud.Works.Host) { Title = TacSimWorksTab.NameOf(section) };
                made.Add(section, page);
                hud.Works.Put(section, page);
            }
            return made;
        }

        /// <summary>Puts one into each of these sections of a tab, so that it stands.</summary>
        internal static Dictionary<string, DeskStandIn> Fill(TacSimDeskTab tab, IEnumerable<string> sections)
        {
            var made = new Dictionary<string, DeskStandIn>();
            foreach (string section in sections)
            {
                made.Add(section, new DeskStandIn(tab.Host) { Title = section });
                tab.Put(section, made[section]);
            }
            return made;
        }

        string ITacSimDeskPage.Title => Title;
        string ITacSimDeskPage.Line => Line;

        public void Draw(Vector2 size)
        {
            Draws++;
            Size = size;
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            _says.text = $"{Says}\n{size.x:0} x {size.y:0}";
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

        public void Ask() => Asks++;
        public void Reset() => Resets++;
        public string Words => Says;

        /// <summary>A band or a strip that is as high as a test says.</summary>
        internal sealed class Band : ITacSimDeskBand
        {
            private readonly RectTransform _root;
            internal Func<string, float> High = _ => 0f;
            internal readonly List<string> Drawn = new List<string>();

            internal Band(RectTransform into)
            {
                _root = TacSimLogPanel.Framed(into, $"{into.name}_StandIn", 4f, TacSimPalette.QuestFill, TacSimPalette.OnPanel(TacSimPalette.Amber, 0.40f));
            }

            public float Draw(string section, float width)
            {
                Drawn.Add(section);
                float high = High(section);
                TacSimKitChoices.Place(_root, 0f, 0f, width, high);
                return high;
            }

            public string Words => "A band";
        }
    }
}
