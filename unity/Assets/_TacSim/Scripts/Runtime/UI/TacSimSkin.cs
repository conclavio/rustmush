using System;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// A fill and the line around it. The windows still write their own colors into the code, from the look before this one. Here
    /// each old color gets its place in the palette, by its hue, its lightness and how it differs from the color that the
    /// same thing was made with. The caller's color stays on the Image, and only what is drawn changes
    /// (<see cref="TacSimChrome"/>). So a window that sets the color of a tab later needs no change.
    /// </summary>
    public readonly struct TacSimSkin : IEquatable<TacSimSkin>
    {
        public readonly Color Fill;
        /// <summary>Without a line when its alpha is 0.</summary>
        public readonly Color Ring;
        /// <summary>How wide the line is, in units of the board. Up to 1 it is the thinnest one that is sharp on this screen.</summary>
        public readonly float Line;

        public TacSimSkin(Color fill, Color ring, float line = 0f)
        {
            Fill = fill;
            Ring = ring;
            Line = line;
        }

        public bool Equals(TacSimSkin other) => Fill.Equals(other.Fill) && Ring.Equals(other.Ring) && Line == other.Line;

        public static readonly TacSimSkin Panel = new TacSimSkin(TacSimPalette.PanelFill, TacSimPalette.Hairline);
        public static readonly TacSimSkin Card = new TacSimSkin(TacSimPalette.Raised(0.05f), TacSimPalette.Hairline);
        public static readonly TacSimSkin HighCard = new TacSimSkin(TacSimPalette.Raised(0.09f), TacSimPalette.Track);
        /// <summary>A card that said something with orange, which is no quest. It keeps a stronger line.</summary>
        public static readonly TacSimSkin NotedCard = new TacSimSkin(TacSimPalette.Raised(0.09f), TacSimPalette.Raised(0.50f));

        public static readonly TacSimSkin Field = new TacSimSkin(TacSimPalette.Raised(0.03f), TacSimPalette.ControlBorder);
        public static readonly TacSimSkin Button = new TacSimSkin(TacSimPalette.Raised(0.05f), TacSimPalette.ControlBorder);
        public static readonly TacSimSkin OffButton = new TacSimSkin(TacSimPalette.Raised(0.07f), TacSimPalette.Raised(0.10f));
        /// <summary>A button of a group that is off as a whole, which is still the one that is chosen.</summary>
        public static readonly TacSimSkin OffChoice = new TacSimSkin(TacSimPalette.Raised(0.07f), TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.45f));
        /// <summary>A button that is on, where the old look had orange.</summary>
        public static readonly TacSimSkin LitButton = new TacSimSkin(TacSimPalette.Raised(0.18f), TacSimPalette.Raised(0.75f));

        public static readonly TacSimSkin Selected = new TacSimSkin(TacSimPalette.SelectedFill, TacSimPalette.Cyan);
        public static readonly TacSimSkin Quest = new TacSimSkin(TacSimPalette.QuestFill, TacSimPalette.OnPanel(TacSimPalette.Amber, 0.45f));
        public static readonly TacSimSkin StrongQuest = new TacSimSkin(TacSimPalette.OnPanel(TacSimPalette.Amber, 0.20f), TacSimPalette.Amber);
        public static readonly TacSimSkin Good = new TacSimSkin(TacSimPalette.OnPanel(TacSimPalette.Green, 0.10f), TacSimPalette.OnPanel(TacSimPalette.Green, 0.45f));
        public static readonly TacSimSkin StrongGood = new TacSimSkin(TacSimPalette.OnPanel(TacSimPalette.Green, 0.22f), TacSimPalette.Green);
        public static readonly TacSimSkin Bad = new TacSimSkin(TacSimPalette.HostileFill, TacSimPalette.OnPanel(TacSimPalette.Red, 0.45f));
        public static readonly TacSimSkin StrongBad = new TacSimSkin(TacSimPalette.OnPanel(TacSimPalette.Red, 0.26f), TacSimPalette.Red);

        /// <summary>The skin of a button, a slot or a pill.</summary>
        /// <param name="now">The color that the window gives it now.</param>
        /// <param name="made">The color that it was made with.</param>
        public static TacSimSkin ForButton(Color now, Color made) => RoleOf(now, made).At(now.a);

        /// <summary>The skin of a button that cannot be pressed.</summary>
        public static TacSimSkin ForOffButton(Color now, Color made)
        {
            bool chosen = !Same(now, made) && Same(RoleOf(now, made).Ring, Selected.Ring);
            return (chosen ? OffChoice : OffButton).At(now.a);
        }

        private static TacSimSkin RoleOf(Color now, Color made)
        {
            var c = new Hsl(now);
            var old = new Hsl(made);
            float rise = c.L - old.L;
            // The windows raise some greens by just 0.06, which comes out a hair less.
            bool strong = c.L >= 0.40f || rise >= 0.055f;
            // Most windows say "on" with a blue or a teal that is no lighter than the one at rest, but stronger.
            bool stronger = c.Chroma >= 0.27f && c.Chroma - old.Chroma >= 0.075f;
            return c.Red ? (strong ? StrongBad : Bad)
                : c.Gold ? (strong ? StrongQuest : Quest)
                : c.Green ? (strong ? StrongGood : Good)
                // Gray where it was made brighter: it cannot be used now.
                : c.S < 0.30f && rise <= -0.06f ? OffButton
                : c.Orange ? (Same(now, made) ? Button : LitButton)
                : c.Blue && ((c.S >= 0.50f && c.L >= 0.43f) || (c.S >= 0.35f && rise >= 0.10f && now.b >= 0.54f) || stronger) ? Selected
                : c.L >= 0.43f ? LitButton
                : Button;
        }

        /// <summary>The skin of a panel, a card or a row. Nothing for a bright one, which is a bar, a mark or a light.</summary>
        public static TacSimSkin? ForPanel(Color now, Color made)
        {
            var c = new Hsl(now);
            if (c.L >= 0.45f) return null;
            float rise = c.L - new Hsl(made).L;
            var skin = c.Red ? (c.L >= 0.28f ? StrongBad : Bad)
                : c.Gold ? (c.L >= 0.30f ? StrongQuest : Quest)
                : c.Green || c.Teal ? (c.L >= 0.30f ? StrongGood : Good)
                : c.Orange && c.L >= 0.15f ? NotedCard
                : c.Blue && c.S >= 0.35f && (c.L >= 0.30f || (rise >= 0.10f && now.b >= 0.34f)) ? Selected
                : c.L < 0.085f ? Panel
                : c.L < 0.165f ? Card
                : HighCard;
            return skin.At(now.a);
        }

        /// <summary>A field keeps one look, but for the red of a wrong entry.</summary>
        public static TacSimSkin ForField(Color now) => (new Hsl(now).Red ? Bad : Field).At(now.a);

        /// <summary>With the pointer on it, or held down.</summary>
        public TacSimSkin Touched(bool held) => new TacSimSkin(Lift(Fill, held ? 0.16f : 0.08f), Lift(Ring, held ? 0.40f : 0.28f), Line);

        private static Color Lift(Color color, float by)
        {
            var lifted = TacSimPalette.Mix(TacSimPalette.Text, by, color);
            lifted.a = color.a;
            return lifted;
        }

        /// <summary>
        /// A color that let the world or the panel behind it through still does. From 0.85 on the caller meant a solid one, and gets
        /// the alpha of the role. A tint of a row has no line.
        /// </summary>
        private TacSimSkin At(float alpha)
        {
            if (alpha >= 0.85f) return this;
            var fill = Fill;
            var ring = Ring;
            fill.a = alpha;
            ring.a = alpha < 0.35f ? 0f : Mathf.Min(1f, alpha + 0.25f);
            return new TacSimSkin(fill, ring, Line);
        }

        private static bool Same(Color a, Color b) =>
            Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.02f;

        /// <summary>Hue in degrees, saturation and lightness, and the names of the old colors.</summary>
        private readonly struct Hsl
        {
            private readonly float _hue;
            public readonly float S;
            public readonly float L;
            /// <summary>How far it is from a gray.</summary>
            public readonly float Chroma;

            public Hsl(Color c)
            {
                float max = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
                float min = Mathf.Min(c.r, Mathf.Min(c.g, c.b));
                float d = max - min;
                Chroma = d;
                L = (max + min) * 0.5f;
                S = d < 0.0001f ? 0f : d / (1f - Mathf.Abs(2f * L - 1f) + 0.0001f);
                float sixth = d < 0.0001f ? 0f
                    : max == c.r ? (c.g - c.b) / d
                    : max == c.g ? 2f + (c.b - c.r) / d
                    : 4f + (c.r - c.g) / d;
                _hue = sixth < 0f ? sixth * 60f + 360f : sixth * 60f;
            }

            public bool Red => S >= 0.25f && (_hue >= 340f || _hue < 16.5f);
            /// <summary>What the old look gave the quest, and a few things beside it that cannot be told apart from here.</summary>
            public bool Gold => S >= 0.55f && _hue >= 34f && _hue <= 52f;
            public bool Orange => S >= 0.20f && _hue >= 16.5f && _hue < 90f;
            public bool Green => S >= 0.30f && _hue >= 90f && _hue < 165f;
            /// <summary>The cards of the works desk that said "in order". On a button this is one more blue.</summary>
            public bool Teal => S >= 0.45f && L >= 0.12f && _hue >= 165f && _hue <= 181f;
            public bool Blue => _hue >= 165f && _hue <= 235f;
        }
    }
}
