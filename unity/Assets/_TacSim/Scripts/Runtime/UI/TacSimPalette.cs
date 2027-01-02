using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The colors of the interface, one for each role. The boards (`docs/interface/11-unity-hud-assessment.md`) give several of them as
    /// see-through colors that a browser mixes in sRGB. This project blends in linear light, where the same see-through color comes out much
    /// brighter. So a role that lies on a panel is an opaque color here, mixed as the browser does, and the few that lie over
    /// the world have another alpha.
    /// </summary>
    public static class TacSimPalette
    {
        /// <summary>What the lines, the borders and the raised fills are made of, thin on a panel.</summary>
        private static readonly Color Line = Rgb(170, 195, 225);
        private static readonly Color Panel = Rgb(9, 14, 21);
        private static readonly Color Dim = Rgb(6, 10, 15);

        public static readonly Color Text = Rgb(230, 237, 245);
        /// <summary>A choice that is not picked, and the body of a list.</summary>
        public static readonly Color TextSecondary = Rgb(195, 206, 219);
        /// <summary>Labels, units and times.</summary>
        public static readonly Color TextMuted = Rgb(147, 164, 184);
        /// <summary>A choice that cannot be picked.</summary>
        public static readonly Color TextDisabled = Rgb(95, 111, 130);
        /// <summary>Words over the 3D view, and the reason why an act is off.</summary>
        public static readonly Color TextOverWorld = Rgb(180, 194, 211);
        /// <summary>The label of a button that is off, and the hint in an empty field.</summary>
        public static readonly Color TextOff = Rgb(125, 143, 166);
        /// <summary>The line beside a reason.</summary>
        public static readonly Color QuietRule = Rgb(91, 107, 128);
        public static readonly Color LogBody = Rgb(213, 222, 233);

        /// <summary>Only for the quest and the player's next step.</summary>
        public static readonly Color Amber = Rgb(242, 181, 68);
        public static readonly Color OnAmber = Rgb(26, 18, 4);
        /// <summary>Information, the thing that is chosen, and "you".</summary>
        public static readonly Color Cyan = Rgb(108, 199, 230);
        public static readonly Color CyanLight = Rgb(165, 224, 242);
        public static readonly Color OnCyan = Rgb(6, 20, 27);
        /// <summary>Credits, done, ready and in force.</summary>
        public static readonly Color Green = Rgb(111, 212, 154);
        public static readonly Color OnGreen = Rgb(6, 20, 12);
        /// <summary>Hostile, destructive, or short of something.</summary>
        public static readonly Color Red = Rgb(240, 119, 107);
        public static readonly Color OnRed = Rgb(27, 9, 6);
        /// <summary>Words on a button that waits for its second press, which is as light as <see cref="Text"/>.</summary>
        public static readonly Color OnLight = Rgb(10, 16, 23);

        /// <summary>A panel over the world.</summary>
        public static readonly Color PanelFill = OverWorld(Panel, 0.92f);
        /// <summary>A panel over other panels.</summary>
        public static readonly Color PanelSolid = Panel;
        /// <summary>A panel that fills the right area, such as a desk.</summary>
        public static readonly Color TerminalFill = OverWorld(Panel, 0.95f);
        /// <summary>Over the 3D view while a desk is open.</summary>
        public static readonly Color WorldDim = OverWorld(Dim, 0.60f);

        /// <summary>The border of a panel, and the line between two rows.</summary>
        public static readonly Color Hairline = OnPanel(Line, 0.16f);
        /// <summary>The border of a button, a field and a key cap.</summary>
        public static readonly Color ControlBorder = OnPanel(Line, 0.34f);
        public static readonly Color Track = OnPanel(Line, 0.22f);
        /// <summary>A wall on the map of a deck.</summary>
        public static readonly Color Wall = OnPanel(Line, 0.55f);
        public static readonly Color SelectedFill = OnPanel(Cyan, 0.14f);
        /// <summary>A row or a card that the quest points at.</summary>
        public static readonly Color QuestFill = OnPanel(Amber, 0.08f);
        public static readonly Color HostileFill = OnPanel(Red, 0.10f);

        /// <summary>
        /// The ground of a map, from dark to light. Each is told from the next by a contrast of 1.3 at least, and none is near the red, the green or the
        /// amber of a state. Ground that nobody told is as dark as the card, with a dot in each cell.
        /// </summary>
        internal static readonly Color GroundShut = Rgb(4, 6, 9), GroundUntold = Panel, GroundUntoldDot = Rgb(50, 62, 78);
        internal static readonly Color GroundLoose = Rgb(37, 45, 57), GroundOther = Rgb(66, 61, 81), GroundRock = Rgb(77, 88, 105), GroundIce = Rgb(44, 113, 147);
        /// <summary>
        /// The ground of a fight, dim, so that every mark on it is brighter. Two kinds differ by a contrast of 1.3 at least or by their tint, and none is near
        /// the red, the green or the amber of a state. Ground that is not loaded has stripes.
        /// </summary>
        internal static readonly Color FightWall = Rgb(3, 4, 6), FightWaterDeep = Rgb(14, 38, 62), FightWater = Rgb(30, 76, 106), FightWoodsDeep = Rgb(27, 38, 40), FightWoods = Rgb(47, 60, 62),
            FightOpen = Rgb(71, 76, 83), FightRough = Rgb(101, 80, 106), FightRoad = Rgb(104, 112, 123);
        public static readonly Color GroundGrass = Rgb(22, 32, 27);
        public static readonly Color GroundRoad = Rgb(57, 67, 79);

        /// <summary>How bright the 3D view behind a panel is taken to be, in sRGB. The rooms of a station are about this bright.</summary>
        private const float World = 0.35f;

        private static Color Rgb(byte r, byte g, byte b) => new Color(r / 255f, g / 255f, b / 255f, 1f);

        /// <summary>The opaque color that a browser shows for this color at this alpha on a panel.</summary>
        public static Color OnPanel(Color over, float alpha) => Mix(over, alpha, Panel);

        /// <summary>Raised a little from a panel: a card, a row, a button.</summary>
        internal static Color Raised(float alpha) => OnPanel(Line, alpha);

        /// <summary>Two colors mixed in sRGB, as a browser does it.</summary>
        public static Color Mix(Color over, float alpha, Color under) => new Color(
            Mathf.Lerp(under.r, over.r, alpha),
            Mathf.Lerp(under.g, over.g, alpha),
            Mathf.Lerp(under.b, over.b, alpha),
            under.a);

        private static Color OverWorld(Color color, float alpha) => new Color(color.r, color.g, color.b, LinearAlpha(color, alpha, World));

        /// <summary>
        /// The alpha that looks in linear light as this one does in sRGB, over a gray of this brightness. It is exact for that
        /// gray only: no single alpha is right for every one.
        /// </summary>
        public static float LinearAlpha(Color color, float alpha, float behind)
        {
            float over = Luminance(color);
            float under = ToLinear(behind);
            if (Mathf.Abs(under - over) < 0.0001f) return alpha;
            float wanted = Luminance(Mix(color, alpha, new Color(behind, behind, behind, 1f)));
            return Mathf.Clamp01((under - wanted) / (under - over));
        }

        /// <summary>From 1, the same, to 21, black on white. Words need 4.5.</summary>
        public static float Contrast(Color one, Color other)
        {
            float a = Luminance(one), b = Luminance(other);
            return (Mathf.Max(a, b) + 0.05f) / (Mathf.Min(a, b) + 0.05f);
        }

        private static float Luminance(Color c) => 0.2126f * ToLinear(c.r) + 0.7152f * ToLinear(c.g) + 0.0722f * ToLinear(c.b);

        private static float ToLinear(float s) => s <= 0.04045f ? s / 12.92f : Mathf.Pow((s + 0.055f) / 1.055f, 2.4f);
    }
}
