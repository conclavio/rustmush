using System.Globalization;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// What a trip takes beside what is aboard, as two bars: the fuel and the provisions. The page Departure has them, and the helm. All figures are
    /// those of the server.
    /// </summary>
    internal sealed class TacSimNeedBars
    {
        internal const float Gap = 24f, Inset = 11f, Rule = 2f, FigureLine = 18f, UnderFigure = 9f;

        private readonly TacSimPagePen _pen;

        internal TacSimNeedBars(Transform parent, Font font, TacSimPagePen pen)
        {
            _pen = pen;
            Bars = new[] { new TacSimKitBar(parent, font), new TacSimKitBar(parent, font) };
        }

        /// <summary>That of the fuel, and that of the provisions.</summary>
        internal TacSimKitBar[] Bars { get; }

        internal void Hide()
        {
            foreach (var bar in Bars) TacSimKitWords.Switch(bar.Root, false);
        }

        internal static string Count(int? figure) => figure?.ToString("#,##0", CultureInfo.InvariantCulture) ?? "?";

        /// <summary>`5 of 9 t · 4 t short`, and `4 of 10 crew-days · 6 short`.</summary>
        internal static string OfNeed(int? has, int? needs, int? missing, string unit, string shortUnit) => $"{Count(has)} of {Count(needs)} {unit}{(missing > 0 ? $" · {Count(missing)}{shortUnit} short" : string.Empty)}";

        /// <summary>A need in one part, with the fuel that stays aboard for maneuvers apart from it.</summary>
        internal static TacSimKitBarPart[] Takes(int needed, int kept, string unit)
        {
            var takes = new TacSimKitBarPart("takes", $"{Count(needed - kept)}{unit}", needed - kept);
            return kept > 0 ? new[] { takes, TacSimKitBar.Kept($"{Count(kept)}{unit}", kept) } : new[] { takes };
        }

        /// <returns>The height of both, or 0 when nobody has said what the trip takes.</returns>
        internal float Show(TacSimPassage passage, float x, float y, float wide)
        {
            float half = Mathf.Floor((wide - Gap) / 2f), high = 0f;
            var needs = new[]
            {
                ("Fuel", passage.TankT, passage.TankNeededT, passage.TankShortT, "t", " t"), ("Provisions", passage.StoresDays, passage.StoresNeededDays, passage.StoresShortDays, "crew-days", string.Empty),
            };
            // Three figures on both sides and a shortage have no room beside the name. Then both figures go under their names, so that the bars stay beside each other.
            bool isTall = needs.Any(need => Inset + _pen.WidthOf(need.Item1) + 9f + _pen.WidthOf(OfNeed(need.Item2, need.Item3, need.Item4, need.Item5, need.Item6), face: TacSimFace.Number) > half);
            for (int i = 0; i < needs.Length; i++)
            {
                var (name, has, needed, missing, unit, shortUnit) = needs[i];
                TacSimKitWords.Switch(Bars[i].Root, needed != null);
                if (needed == null) continue;
                float left = x + i * (half + Gap), room = half - Inset, at = y + Figure(name, OfNeed(has, needed, missing, unit, shortUnit), missing > 0, left, y, half, isTall) + UnderFigure;
                int kept = i == 0 ? passage.ManeuverT ?? 0 : 0;
                // Of a landing site the way home is held back, and the bar says how much of it.
                float its = i == 0 && passage.BurnT is { } there && passage.HomeBurnT is { } home && has is { } tank ? Bars[i].Show(there, home, kept, needed.Value, tank, room)
                    : Bars[i].Show(Takes(needed.Value, kept, string.Empty), has is { } aboard ? ("aboard", Count(aboard), aboard) : ((string, string, float)?)null, Mathf.Max(needed.Value, has ?? 0), room);
                Bars[i].Root.anchoredPosition = new Vector2(left + Inset, -at);
                _pen.Says.Add(Bars[i].Shown);
                at += its;
                if (missing > 0) _pen.Box(left, y, Rule, at - y, TacSimPalette.Red);
                high = Mathf.Max(high, at - y);
            }
            return high;
        }

        /// <summary>A name with its figure at the right end of its part, or under it.</summary>
        internal float Figure(string name, string figure, bool isShort, float x, float y, float wide, bool isTall)
        {
            float under = isTall ? FigureLine : 0f;
            _pen.Text(name, x + Inset, y, wide, ink: TacSimPalette.TextMuted, says: false);
            _pen.Text(figure, 0f, y + under, 0f, 13, TacSimFace.Number, isShort ? TacSimPalette.Red : TacSimPalette.Text, rightEnd: x + wide, joins: name);
            return FigureLine + under;
        }
    }
}
