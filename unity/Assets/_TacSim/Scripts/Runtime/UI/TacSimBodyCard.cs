using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The own machine, part by part: the weakest plate of each with its name, and what is left inside as soon as that is not all of it. At its foot is the way to
    /// the rules and the mind. Without room it is one line with the worst part, and a press opens it.
    /// </summary>
    internal sealed class TacSimBodyCard : ITacSimGroundCard
    {
        internal const string Name = "FightBodyCard", FoldName = "FightBodyFold", MindName = "FightBodyMind", SignName = "BodySign";
        internal const float Folded = 36f;
        private const float Side = 14f, Head = 30f, MindHigh = 30f, PartsTop = 34f, PartHigh = 57f, ColumnGap = 10f, SmallLine = 16f, BarTop = 33f, BarHigh = 4f, InsideTop = 38f, Foot = 2f;
        private const float Chevron = 15f, Sign = TacSimKitAlert.Size;
        private const int Columns = 3;

        private sealed class Press
        {
            internal RectTransform Root;
            internal Image Fill;
        }

        private readonly TacSimFight _fight;
        private readonly Font _font;
        private readonly RectTransform _root, _words;
        private readonly CanvasGroup _fade;
        private readonly TacSimPagePen _pen;
        private readonly Press _fold, _mind;
        private readonly Image _foldChevron, _mindChevron;
        private readonly List<RectTransform> _signs = new List<RectTransform>();

        internal TacSimBodyCard(TacSimFight fight, Font font)
        {
            (_fight, _font) = (fight, font);
            _root = TacSimLogPanel.Framed(fight.Into(TacSimFightPlace.Body), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _fold = Made(FoldName, () => _fight.BodyIsOpen = !_fight.BodyIsOpen);
            _mind = Made(MindName, () => _fight.DrawerIsOpen = true);
            _words = TacSimKitChoices.Root(_root, "FightBodyWords");
            _fade = _words.gameObject.AddComponent<CanvasGroup>();
            _pen = new TacSimPagePen(_words, font);
            _foldChevron = TacSimPanelShapes.Put(_root, TacSimPanelShape.ChevronDown, Chevron, TacSimPalette.Text);
            _mindChevron = TacSimPanelShapes.Put(_root, TacSimPanelShape.ChevronRight, Chevron, TacSimPalette.Text);
            TacSimKitWords.Switch(_root, false);
        }

        private Press Made(string name, System.Action does)
        {
            var made = new Press { Root = TacSimKitChoices.Root(_root, name) };
            made.Fill = made.Root.gameObject.AddComponent<Image>();
            made.Fill.color = TacSimBarParts.Clear;
            var button = made.Root.gameObject.AddComponent<Button>();
            TacSimContactList.Bare(button, made.Fill);
            button.onClick.AddListener(() => does());
            made.Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, held) => made.Fill.color = held ? TacSimPalette.Raised(0.22f) : over ? TacSimPalette.Raised(0.10f) : TacSimBarParts.Clear;
            return made;
        }

        private IReadOnlyList<TacSimFightFrame.Part> Parts => _fight.Frame == null ? System.Array.Empty<TacSimFightFrame.Part>() : TacSimFightParts.Ordered(_fight.Frame.Parts, part => part.Id);

        public bool Grows => false;
        public float High(float width) => PartsTop + (Parts.Count == 0 ? SmallLine + 8f : (Parts.Count + Columns - 1) / Columns * PartHigh) + Foot + MindHigh;
        /// <summary>One that the player has opened keeps its height, and the column scrolls then.</summary>
        public float Least(float width) => _fight.BodyIsOpen ? High(width) : Folded;

        /// <summary>`Line · 2 rules`. What nobody told of the mind is left out.</summary>
        internal static string MindWords(TacSimFightFrame frame) => TacSimFightParts.Join(frame.Mind == null ? null : frame.Mind.IsBuiltIn ? "built-in mind" : frame.Mind.Profile, frame.Rules.Count == 0 ? "no rules" : TacSimFightWords.Count(frame.Rules.Count, "rule"));

        // ---- Drawing -----------------------------------------------------------------------------------------

        internal bool IsFolded { get; private set; }

        public void Draw(Rect at)
        {
            float high = High(at.width);
            IsFolded = at.height < high;
            // It is the last card. Room that is not enough for the parts stays free under it.
            if (IsFolded) high = Folded;
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, high);
            TacSimKitWords.Stand(_words, 0f, 0f, at.width, high);
            _fade.alpha = _fight.Acts.WhyNot != null ? TacSimKitRows.OldAlpha : 1f;
            bool canFold = IsFolded || _fight.BodyIsOpen;
            float head = IsFolded ? Folded : Head, right = at.width - Side;
            _pen.Begin();
            _pen.Label("Your body", Side, (head - 14f) / 2f);
            TacSimKitWords.Switch(_fold.Root, canFold);
            TacSimKitWords.Stand(_fold.Root, 1f, 1f, at.width - 2f, head - 2f);
            Arrow(_foldChevron, canFold, IsFolded ? TacSimPanelShape.ChevronDown : TacSimPanelShape.ChevronUp, right, head / 2f);
            TacSimKitWords.Switch(_mind.Root, !IsFolded);
            Arrow(_mindChevron, !IsFolded, TacSimPanelShape.ChevronRight, right, high - MindHigh / 2f);
            int signs = 0;
            if (IsFolded) WriteFolded(right, ref signs);
            else
            {
                _pen.Hairline(1f, Head, at.width - 2f);
                WriteParts(at.width, ref signs);
                float y = high - MindHigh;
                _pen.Hairline(1f, y, at.width - 2f);
                TacSimKitWords.Stand(_mind.Root, 1f, y + 1f, at.width - 2f, MindHigh - 2f);
                _pen.Text("Mind and rules", Side, y + (MindHigh - TacSimPagePen.Body) / 2f, 140f, ink: TacSimPalette.TextMuted);
                _pen.Text(MindWords(_fight.Frame), 0f, y + (MindHigh - TacSimPagePen.Body) / 2f, 0f, rightEnd: right - Chevron - 4f);
            }
            for (int i = signs; i < _signs.Count; i++) TacSimKitWords.Switch(_signs[i], false);
            _pen.End();
        }

        private static void Arrow(Image on, bool isThere, TacSimPanelShape shape, float right, float middle)
        {
            TacSimKitWords.Switch(on, isThere);
            on.sprite = TacSimPanelShapes.Of(shape);
            TacSimKitWords.Stand(on.rectTransform, right - Chevron + 2f, middle - Chevron / 2f, Chevron, Chevron);
        }

        private void PutSign(float x, float y, ref int signs)
        {
            if (signs == _signs.Count)
            {
                _signs.Add(TacSimKitAlert.Put(_words, _font));
                _signs[signs].name = SignName;
            }
            var sign = _signs[signs++];
            TacSimKitWords.Switch(sign, true);
            TacSimKitWords.Stand(sign, x, y, Sign, Sign);
        }

        private void WriteFolded(float right, ref int signs)
        {
            string worst = TacSimFightParts.Worst(_fight.Frame);
            bool isBad = _fight.Frame.Parts.Any(TacSimFightParts.IsNearlyGone);
            float end = right - Chevron - 4f, its = _pen.Text(worst ?? "unknown", 0f, (Folded - SmallLine) / 2f, 0f, 12, ink: worst == null ? TacSimPalette.TextOff : TacSimPalette.Text, line: SmallLine, rightEnd: end);
            if (isBad) PutSign(end - its - Sign - 6f, (Folded - Sign) / 2f, ref signs);
        }

        private void WriteParts(float width, ref int signs)
        {
            var parts = Parts;
            if (parts.Count == 0) _pen.Text("unknown", Side, PartsTop + 4f, 200f, ink: TacSimPalette.TextOff, line: SmallLine);
            float column = (width - 2f * Side - (Columns - 1) * ColumnGap) / Columns;
            for (int i = 0; i < parts.Count; i++)
            {
                var part = parts[i];
                float x = Side + i % Columns * (column + ColumnGap), y = PartsTop + i / Columns * PartHigh;
                // Red is never alone: a part that is nearly gone has the sign beside its name.
                bool isBad = TacSimFightParts.IsNearlyGone(part);
                string name = TacSimFightWords.Inside(part.Id), plate = TacSimFightParts.PlateWords(part), inside = TacSimFightParts.HurtInside(part);
                name = char.ToUpperInvariant(name[0]) + name.Substring(1);
                float its = _pen.WidthOf(name, 12, TacSimFace.Strong);
                _pen.Text(name, x, y, its + 2f, 12, TacSimFace.Strong, line: SmallLine, says: false);
                if (isBad) PutSign(x + Mathf.Min(its + 5f, column - Sign), y, ref signs);
                _pen.Text(plate, x, y + SmallLine, column + 4f, 12, ink: part.IsGone ? TacSimPalette.Red : TacSimPalette.Text, line: SmallLine, says: false);
                if (TacSimFightParts.BarOf(part) is { } share)
                {
                    _pen.Box(x, y + BarTop, column, BarHigh, TacSimPalette.Track);
                    if (share > 0f) _pen.Box(x, y + BarTop, Mathf.Max(2f, Mathf.Round(column * share)), BarHigh, isBad ? TacSimPalette.Red : TacSimPalette.TextSecondary);
                }
                _pen.Text(inside, x, y + InsideTop, column + 4f, 12, ink: TacSimPalette.TextSecondary, line: SmallLine, says: false);
                _pen.Says.Add($"{(isBad ? "! " : string.Empty)}{name}: {plate}{(inside == null ? string.Empty : $", {inside}")}");
            }
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public void Follow() { }
        public bool Leaves() => false;
        public void Reset() => IsFolded = false;
        public string Words => string.Join("\n", _pen.Says);
    }
}
