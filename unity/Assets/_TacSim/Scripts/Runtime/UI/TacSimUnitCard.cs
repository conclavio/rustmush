using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The machine of the player in a fight, under the header: what it is and whose, its power, speed, heading and heat, and a line of trouble. It always has the
    /// same size. A machine that has no heat has no column for it, and what nobody told reads `unknown`.
    /// </summary>
    internal sealed class TacSimUnitCard : ITacSimGroundPart
    {
        internal const string Name = "FightUnitPanel", HeatSignName = "HeatSign";
        private const float Pad = 14f, Between = 12f, GaugeTop = 35f, LineTop = 85f, Sign = TacSimKitAlert.Size, ArrowInset = 21f;
        /// <summary>The columns: power, speed, heading, heat.</summary>
        private static readonly float[] Wide = { 78f, 118f, 74f, 86f };

        private readonly TacSimFight _fight;
        private readonly RectTransform _root, _sign, _hot;
        private readonly CanvasGroup _figures;
        private readonly Text _call, _what, _trouble, _jam;
        private readonly TacSimKitGauge _power, _speed, _heading, _heat;
        private readonly Image _arrow;
        private float? _turned;

        internal TacSimUnitCard(TacSimFight fight, RectTransform into, Font font)
        {
            _fight = fight;
            _root = TacSimKitChoices.Root(into, Name);
            TacSimUiTheme.ApplyPanelChrome(_root.gameObject.AddComponent<Image>(), TacSimBarParts.Panel);
            var figures = TacSimKitChoices.Root(_root, "FightUnitFigures");
            TacSimKitWords.Stand(figures, 0f, 0f, TacSimFrameLayout.ColumnWidth, TacSimFight.UnitHeight);
            _figures = figures.gameObject.AddComponent<CanvasGroup>();
            Text Word(int size, Color ink, TacSimFace face, TextAnchor align = TextAnchor.MiddleLeft)
            {
                var text = TacSimBarParts.Word(_root, font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, align, ink);
                TacSimFonts.Wear(text, face);
                return text;
            }
            _call = Word(11, TacSimPalette.TextMuted, TacSimFace.Label);
            _what = Word(13, TacSimPalette.Text, TacSimFace.Strong);
            (_power, _speed, _heading, _heat) = (new TacSimKitGauge(figures, font), new TacSimKitGauge(figures, font), new TacSimKitGauge(figures, font), new TacSimKitGauge(figures, font));
            _hot = TacSimKitAlert.Put(figures, font);
            _hot.name = HeatSignName;
            _sign = TacSimKitAlert.Put(_root, font);
            TacSimKitWords.Stand(_sign, Pad, LineTop + 1f, Sign, Sign);
            _trouble = Word(13, TacSimPalette.Text, TacSimFace.Body);
            _jam = Word(13, TacSimPalette.TextSecondary, TacSimFace.Body, TextAnchor.MiddleRight);
            _arrow = TacSimBarParts.Box(_root, "FightUnitArrow").gameObject.AddComponent<Image>();
            (_arrow.sprite, _arrow.raycastTarget) = (TacSimChartArrow.Shape, false);
            var place = _arrow.rectTransform;
            place.anchorMin = place.anchorMax = Vector2.one;
            place.pivot = new Vector2(0.5f, 0.5f);
            (place.sizeDelta, place.anchoredPosition) = (TacSimChartArrow.Size, new Vector2(-ArrowInset, -18f));
        }

        private static float LeftOf(int column) => Pad + Wide.Take(column).Sum() + column * Between;

        public string Words { get; private set; } = string.Empty;

        // ---- Words -------------------------------------------------------------------------------------------

        /// <summary>`090°`. North is 000.</summary>
        internal static string Degrees(float heading) => $"{(Mathf.RoundToInt(heading) % 360 + 360) % 360:000}°";

        internal static string Power(TacSimFightFrame frame) => frame.Power switch { TacSimFightPower.Online => "online", TacSimFightPower.Starting => "coming up", TacSimFightPower.Off => "off", _ => null };

        /// <summary>`32 of 43 kph`, `back 5 kph`, or `32 kph` where nobody told the most.</summary>
        internal static string Speed(TacSimFightFrame frame) => !(frame.SpeedKph is { } now) ? null : now < 0 ? $"back {-now} kph" : frame.MaxKph is { } most ? $"{now} of {most} kph" : $"{now} kph";

        internal static float? SpeedShare(TacSimFightFrame frame) => frame.SpeedKph is { } now && (now < 0 ? frame.ReverseKph : frame.MaxKph) is { } most && most != 0 ? Mathf.Abs(now) / (float)Mathf.Abs(most) : (float?)null;

        /// <summary>
        /// What is wrong with it, the worst first: a part that is gone, one without a plate or with little of one, and one with little left inside. `gone` is a part
        /// that the server calls destroyed, and no other.
        /// </summary>
        internal static IReadOnlyList<string> Trouble(TacSimFightFrame frame)
        {
            var found = new List<(float Share, string Words)>();
            foreach (var part in frame.Parts)
            {
                string name = TacSimFightWords.Inside(part.Id);
                if (part.IsGone)
                {
                    found.Add((-1f, $"{name} gone"));
                    continue;
                }
                var plate = part.Plates.Where(one => one.Most > 0).OrderBy(one => one.Armor / (float)one.Most).FirstOrDefault();
                float armor = plate == null ? 1f : plate.Armor / (float)plate.Most, inside = part.Inside is { } left && part.InsideMax > 0 ? left / (float)part.InsideMax.Value : 1f;
                if (Mathf.Min(armor, inside) * 100f > TacSimFightState.NearlyGonePercent) continue;
                string within = part.Inside != null && part.InsideMax != null ? $"{part.Inside} of {part.InsideMax} inside" : null;
                // The plate of a left track is its left one: the word is there already.
                string side = plate == null ? null : name.Split(' ').Contains(plate.Id) ? "armor" : TacSimFightWords.Inside(plate.Id);
                if (plate?.Armor == 0) found.Add((Mathf.Min(0f, inside), $"{name}: no {(side == "armor" ? side : $"{side} armor")}{(within == null ? string.Empty : $", {within}")}"));
                else found.Add(inside < armor ? (inside, $"{name}, {within}") : (armor, $"{name}, {side} {plate.Armor} of {plate.Most}"));
            }
            return found.OrderBy(one => one.Share).Select(one => one.Words).ToList();
        }

        /// <summary>Its own jammer, and that somebody jams it. How much of the sight is left stands on the line of alerts.</summary>
        internal static string Jam(TacSimFightFrame frame) =>
            string.Join(" · ", new[] { frame.ReachPercent < 100 ? "sight jammed" : null, frame.JammerOn == true ? "jammer on" : null }.Where(word => word != null));

        internal static bool IsHot(TacSimFightFrame frame) => frame.Heat is { } heat && (heat.IsOver || heat.Now * 100 >= heat.Most * TacSimFightState.WarmPercent);

        // ---- Drawing -----------------------------------------------------------------------------------------

        public void Draw(Rect at)
        {
            if (!(_fight.Frame is { } frame)) return;
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            _figures.alpha = _fight.Acts.WhyNot != null ? TacSimKitRows.OldAlpha : 1f;
            var says = new List<string>();
            _call.text = frame.Callsign.ToUpperInvariant();
            float beside = Pad + Mathf.Ceil(_call.preferredWidth) + 8f;
            TacSimKitWords.Stand(_call.rectTransform, Pad, 9f, beside - Pad, 18f);
            string what = string.Join(" · ", new[] { TacSimFightWords.Machine(frame.UnitType), TacSimFightWords.SideOf(frame) }.Where(word => !string.IsNullOrEmpty(word)));
            string jam = frame.IsWreck ? string.Empty : Jam(frame);
            TacSimKitWords.Switch(_jam, jam.Length > 0);
            _jam.text = jam;
            float right = 2f * ArrowInset - 4f, wide = jam.Length == 0 ? 0f : Mathf.Ceil(_jam.preferredWidth);
            TacSimKitWords.Stand(_jam.rectTransform, at.width - right - wide, 9f, wide, 18f);
            // It begins the line.
            if (what.Length > 0) what = char.ToUpperInvariant(what[0]) + what.Substring(1);
            Write(_what, what, beside, 9f, at.width - beside - right - wide - 10f);
            says.Add($"{frame.Callsign} {what}");
            if (jam.Length > 0) says.Add(jam);

            Show(_power, 0, "Power", Power(frame), null, TacSimKitTone.Plain, isWords: true);
            Show(_speed, 1, "Speed", Speed(frame), SpeedShare(frame), TacSimKitTone.Plain);
            _turned = null;
            Turn();
            says.Add(_heading.Says);
            bool isHot = IsHot(frame);
            if (frame.Heat is { } heat) Show(_heat, 3, "Heat", $"{heat.Now} of {heat.Most}", heat.Most > 0 ? heat.Now / (float)heat.Most : (float?)null, isHot ? TacSimKitTone.Bad : TacSimKitTone.Plain);
            else TacSimKitWords.Switch(_heat.Root, false);
            // Red is never alone: the sign stands at the name of the figure.
            TacSimKitWords.Switch(_hot, isHot);
            TacSimKitWords.Stand(_hot, LeftOf(3) + 40f, GaugeTop - 2f, Sign, Sign);

            var trouble = frame.IsWreck ? new[] { TacSimFightWords.OwnWreck } : Trouble(frame);
            TacSimKitWords.Switch(_sign, trouble.Count > 0);
            const float from = Pad + Sign + 7f;
            string line = TroubleIn(trouble, at.width - from - Pad);
            Write(_trouble, line, from, LineTop, at.width - from - Pad);
            if (line.Length > 0) says.Add($"! {line}");
            Words = string.Join("\n", says);

            void Show(TacSimKitGauge gauge, int column, string name, string value, float? share, TacSimKitTone tone, bool isWords = false)
            {
                gauge.Show(name, value ?? TacSimGroundWords.Unknown, share, tone, isWords || value == null, Wide[column]);
                TacSimKitWords.Stand(gauge.Root, LeftOf(column), GaugeTop, Wide[column], TacSimKitGauge.Height);
                says.Add(gauge.Says);
            }
        }

        /// <summary>The worst two, or the worst one with how many more there are where two have no room.</summary>
        private string TroubleIn(IReadOnlyList<string> trouble, float room)
        {
            if (trouble.Count == 0) return string.Empty;
            string Line(int count)
            {
                string line = string.Join(" · ", trouble.Take(count).Append(trouble.Count > count ? $"{trouble.Count - count} more" : null).Where(word => word != null));
                return char.ToUpperInvariant(line[0]) + line.Substring(1);
            }
            string two = Line(2);
            _trouble.text = two;
            return trouble.Count == 1 || _trouble.preferredWidth <= room ? two : Line(1);
        }

        private static void Write(Text text, string words, float x, float y, float room)
        {
            TacSimKitWords.Switch(text, words.Length > 0);
            text.text = TacSimKitWords.Cut(words, room, part =>
            {
                text.text = part;
                return Mathf.Ceil(text.preferredWidth);
            });
            TacSimKitWords.Stand(text.rectTransform, x, y, room, 18f);
        }

        /// <summary>The heading runs on between two frames, so its figure and the arrow do too.</summary>
        private void Turn()
        {
            float? heading = _fight.HeadingDeg;
            if (heading != null && _turned != null && Mathf.Abs(Mathf.DeltaAngle(heading.Value, _turned.Value)) < 0.5f) return;
            _turned = heading;
            _heading.Show("Heading", heading is { } degrees ? Degrees(degrees) : TacSimGroundWords.Unknown, null, TacSimKitTone.Plain, heading == null, Wide[2]);
            TacSimKitWords.Stand(_heading.Root, LeftOf(2), GaugeTop, Wide[2], TacSimKitGauge.Height);
            TacSimKitWords.Switch(_arrow, heading != null);
            _arrow.rectTransform.localRotation = Quaternion.Euler(0f, 0f, -(heading ?? 0f));
        }

        public void Follow()
        {
            if (_fight.Frame != null) Turn();
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public bool Leaves() => false;
        public void Reset() => (Words, _turned) = (string.Empty, null);
    }
}
