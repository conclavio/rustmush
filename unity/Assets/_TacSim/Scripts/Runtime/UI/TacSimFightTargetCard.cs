using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// What the player has locked: what it is and whose, where it stands to the own machine, its parts as far as they were read, the chance of each gun, and the row
    /// with the acts. The card has two heights, with parts and without, and in each of them every line has a place of its own, so the row stands still whatever they say.
    /// Nothing on it says which gun to fire or what to shoot at.
    /// </summary>
    internal sealed class TacSimFightTargetCard : ITacSimGroundCard
    {
        internal const string Name = "FightTargetCard", ActName = "TargetAct_", ChanceName = "Chance to hit";
        /// <summary>The height without parts, with nobody locked, and with nobody there to lock.</summary>
        internal const float Plain = 180f, NoLock = 62f, Nothing = 40f;
        private const float Side = 14f, Head = 30f, MarkAt = 20f, NameAt = 34f, Gap = 7f, FactsTop = 36f, PartsTop = 58f, PartHigh = 44f, ColumnGap = 10f;
        /// <summary>From the foot of the card up: the reason, the acts, the chances, and the line about the reading.</summary>
        private const float ReasonUp = 34f, RowUp = 72f, ChanceUp = 98f, ReadUp = 120f;
        private const float SmallLine = 16f, StepsTop = 34f, ButtonGap = 6f;
        private const int Columns = 3;
        /// <summary>The widths of the four acts, measured with the real letters. No word of them changes one.</summary>
        private static readonly float[] Wide = { 93f, 84f, 75f, 82f };

        private readonly TacSimFight _fight;
        private readonly RectTransform _root, _words, _parts;
        private readonly CanvasGroup _fade;
        private readonly TacSimPagePen _pen;
        private readonly TacSimChartLines _marks;
        private readonly TacSimKitButton[] _row;
        private readonly List<TacSimKitSteps> _steps = new List<TacSimKitSteps>();
        private readonly List<string> _says = new List<string>();

        internal TacSimFightTargetCard(TacSimFight fight, Font font)
        {
            _fight = fight;
            _root = TacSimLogPanel.Framed(fight.Into(TacSimFightPlace.Target), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _words = TacSimKitChoices.Root(_root, "FightTargetWords");
            _fade = _words.gameObject.AddComponent<CanvasGroup>();
            _pen = new TacSimPagePen(_words, font);
            _marks = TacSimChartLines.Make(_words, "FightTargetMark");
            _parts = TacSimKitChoices.Root(_words, "FightTargetParts");
            _row = new[] { "fire", "volley", "scan", "next" }.Select(name => new TacSimKitButton(_root, ActName + name, font, fight.Acts, TacSimKitButton.InCard, ownLine: false, half: true, listens: false)).ToArray();
            TacSimKitWords.Switch(_root, false);
        }

        internal TacSimKitButton Fire => _row[0];
        internal TacSimKitButton Volley => _row[1];
        internal TacSimKitButton Scan => _row[2];
        internal TacSimKitButton Next => _row[3];

        private TacSimFightTarget Kind => _fight.State.Target;
        private TacSimFightFrame.Contact Target => _fight.Frame?.Lock;
        private IReadOnlyList<(string Part, char Letter)> Parts => Kind == TacSimFightTarget.Hostile ? TacSimFightParts.Ordered(Target.Read.Parts, one => one.Part) : System.Array.Empty<(string, char)>();
        private static int RowsOf(int parts) => (parts + Columns - 1) / Columns;

        public bool Grows => false;
        public float High(float width) => Kind switch
        {
            TacSimFightTarget.NothingThere => Nothing,
            TacSimFightTarget.NoLock => NoLock,
            TacSimFightTarget.Hostile => Plain + RowsOf(Parts.Count) * (PartHigh - 1f) + 1f,
            _ => Plain,
        };
        public float Least(float width) => High(width);

        // ---- Drawing -----------------------------------------------------------------------------------------

        public void Draw(Rect at)
        {
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            TacSimKitWords.Stand(_words, 0f, 0f, at.width, at.height);
            TacSimKitWords.Stand((RectTransform)_marks.transform, 0f, 0f, at.width, at.height);
            TacSimKitWords.Stand(_parts, 0f, 0f, at.width, at.height);
            _fade.alpha = _fight.Acts.WhyNot != null ? TacSimKitRows.OldAlpha : 1f;
            _says.Clear();
            _pen.Begin();
            var mark = new List<TacSimChartLines.Line>();
            int steps = 0;
            if (Kind is TacSimFightTarget.NothingThere or TacSimFightTarget.NoLock)
            {
                _pen.Text("No target", Side, (at.height - TacSimPagePen.Body) / 2f, at.width - 2f * Side, ink: TacSimPalette.TextSecondary);
                Acts(at, Kind == TacSimFightTarget.NoLock ? (at.height - TacSimKitButton.InCard) / 2f : (float?)null);
            }
            else
            {
                float wide = at.width - 2f * Side;
                WriteHead(at.width, mark);
                _pen.Text(Fitting(TacSimFightParts.FactsOf(_fight.Frame), wide, out int size), Side, FactsTop, wide, size);
                steps = WriteParts(at.width);
                WriteReading(at, wide);
                WriteChances(at, wide);
                Acts(at, at.height - RowUp);
            }
            for (int i = steps; i < _steps.Count; i++) TacSimKitWords.Switch(_steps[i].Root, false);
            _marks.Show(mark);
            _pen.End();
        }

        private void WriteHead(float width, List<TacSimChartLines.Line> mark)
        {
            var (one, sign) = (Target, TacSimContactMarks.Of(Target));
            var ink = TacSimContactMarks.InkOf(sign);
            TacSimContactMarks.Draw(mark, new Vector2(MarkAt, Head / 2f), sign, ink, 1.1f * TacSimContactMarks.Radius);
            // The side stands once, at the right. One that nobody has told apart has no type.
            float right = width - Side - _pen.Text(TacSimContactMarks.WordOf(sign), 0f, 6f, 0f, ink: sign == TacSimContactSign.Hostile ? ink : TacSimPalette.TextSecondary, rightEnd: width - Side, says: false) - Gap;
            float name = _pen.WidthOf(one.Name, 16, TacSimFace.Strong);
            _pen.Text(one.Name, NameAt, 4f, name + 2f, 16, TacSimFace.Strong, line: 22f, says: false);
            string type = Kind == TacSimFightTarget.NotToldApart ? "a contact" : TacSimFightWords.Machine(one.UnitType);
            float from = NameAt + name + Gap;
            if (type != null) _pen.Text(TacSimKitWords.Cut(type, right - from, words => _pen.WidthOf(words)), from, 6f, right - from + 2f, ink: TacSimPalette.TextSecondary, says: false);
            _pen.Says.Insert(0, $"{one.Name}{(type == null ? string.Empty : $" {type}")} | {TacSimContactMarks.WordOf(sign)}");
            _pen.Hairline(1f, Head, width - 2f);
        }

        /// <summary>The fullest words that have room, in smaller letters only when the shortest have none.</summary>
        private string Fitting(IEnumerable<string> forms, float room, out int size)
        {
            string last = string.Empty;
            size = 13;
            foreach (string words in forms)
            {
                if (_pen.WidthOf(words) <= room) return words;
                last = words;
            }
            size = 12;
            return last;
        }

        private int WriteParts(float width)
        {
            var parts = Parts;
            float column = (width - 2f * Side - (Columns - 1) * ColumnGap) / Columns;
            for (int i = 0; i < parts.Count; i++)
            {
                var (part, letter) = parts[i];
                float x = Side + i % Columns * (column + ColumnGap), y = PartsTop + i / Columns * PartHigh;
                string name = TacSimFightWords.Inside(part), word = TacSimFightParts.WordOf(letter);
                name = char.ToUpperInvariant(name[0]) + name.Substring(1);
                bool isVital = Target.Read.Fatal.Contains(part);
                float its = _pen.WidthOf(name, 12, TacSimFace.Strong);
                _pen.Text(name, x, y, its + 2f, 12, TacSimFace.Strong, line: SmallLine, says: false);
                if (isVital) _pen.Text("vital", x + its + 4f, y, 40f, 12, ink: TacSimPalette.TextMuted, line: SmallLine, says: false);
                _pen.Text(word, x, y + SmallLine, column + 4f, 12, ink: letter == 'd' ? TacSimPalette.Red : letter == 'g' ? TacSimPalette.TextSecondary : TacSimPalette.Text, line: SmallLine, says: false);
                _pen.Says.Add($"{name}{(isVital ? " vital" : string.Empty)}: {word}");
                if (i == _steps.Count) _steps.Add(new TacSimKitSteps(_parts));
                // No step of a letter that nobody knows: three empty ones would read as destroyed.
                TacSimKitWords.Switch(_steps[i].Root, TacSimFightParts.StepsOf(letter) != null);
                _steps[i].Show(TacSimFightParts.StepsOf(letter) ?? 0);
                TacSimKitWords.Stand(_steps[i].Root, x, y + StepsTop, TacSimKitSteps.Width, TacSimKitSteps.Height);
            }
            return parts.Count;
        }

        /// <summary>How old the reading is, and at the right when the contact itself was seen last.</summary>
        private void WriteReading(Rect at, float wide)
        {
            float y = at.height - ReadUp;
            string read = Kind == TacSimFightTarget.HostileUnread ? TacSimFightWords.NoReading
                : Kind == TacSimFightTarget.Hostile && Target.Read.AgeMs is { } age ? TacSimFightWords.Read(_fight.Clock.Age(age, TacSimFight.Now)) : null;
            _pen.Text(read, Side, y, wide, ink: TacSimPalette.TextSecondary);
            // As the newest frame has it. It is not counted on: the server sends another frame as soon as the age passes a second, and none while the contact is seen again and again.
            if (!(Target.AgeMs is { } seen)) return;
            string words = TacSimFightWords.Seen(seen);
            var ink = seen < TacSimFightWords.OldAfterMs ? TacSimPalette.TextMuted : TacSimPalette.Text;
            if (read == null) _pen.Text(words, Side, y, wide, ink: ink);
            else _pen.Text(words, 0f, y, 0f, ink: ink, rightEnd: Side + wide);
        }

        /// <summary>The chance of each gun at a hostile lock. At another one the same place says what there is to know before a shot.</summary>
        private void WriteChances(Rect at, float wide)
        {
            float y = at.height - ChanceUp;
            if (Kind == TacSimFightTarget.NotToldApart) _pen.Text(TacSimFightWords.NotToldApart, Side, y, wide, ink: TacSimPalette.TextSecondary);
            // In the smaller letters it has room on one line, over the button that waits.
            if (Kind == TacSimFightTarget.Neutral && _fight.NeutralAsks is { } asks) _pen.Text(asks, Side, y + 1f, wide, 12, line: SmallLine);
            var chances = TacSimFightParts.Chances(_fight.Frame, _fight.State.Guns);
            if (chances.Count == 0) return;
            const string far = "out of reach";
            var (quiet, plain) = (TacSimPalette.TextMuted, TacSimPalette.Text);
            var pieces = new List<(string Words, bool IsFigure)>();
            void Each(IEnumerable<(string Gun, string Chance)> some)
            {
                foreach (var (gun, chance) in some)
                {
                    pieces.Add(($" · {gun} ", false));
                    pieces.Add((chance ?? far, chance != null));
                }
            }
            pieces.Add((ChanceName, false));
            Each(chances);
            float Width() => pieces.Sum(piece => _pen.WidthOf(piece.Words, 12, piece.IsFigure ? TacSimFace.Strong : TacSimFace.Body));
            if (Width() > wide && chances.Any(one => one.Chance == null))
            {
                // Two guns without reach have no room each for it.
                pieces.RemoveRange(1, pieces.Count - 1);
                Each(chances.Where(one => one.Chance != null));
                pieces.Add(($" · {far}: {string.Join(", ", chances.Where(one => one.Chance == null).Select(one => one.Gun))}", false));
            }
            float x = Side;
            foreach (var (words, isFigure) in pieces)
            {
                float its = _pen.WidthOf(words, 12, isFigure ? TacSimFace.Strong : TacSimFace.Body);
                _pen.Text(words, x, y + 1f, its + 2f, 12, isFigure ? TacSimFace.Strong : TacSimFace.Body, isFigure ? plain : quiet, SmallLine, says: false);
                x += its;
            }
            _pen.Says.Add(string.Concat(pieces.Select(piece => piece.Words)));
        }

        // ---- The row -----------------------------------------------------------------------------------------

        /// <param name="top">Where it stands, or null without one. Without a lock only the way to one is there.</param>
        private void Acts(Rect at, float? top)
        {
            var acts = new[] { _fight.Fire, _fight.Volley, _fight.Scan, _fight.Next };
            // The line of 2 is for a shot that goes out with this press, and it gives nothing of itself while it does not.
            if (_fight.Acts.CanGo(acts[0]) && Kind != TacSimFightTarget.Neutral) acts[0].Kind = TacSimKitKind.Leads;
            float x = Side;
            for (int i = 0; i < _row.Length; i++)
            {
                bool isIn = top != null && (Kind != TacSimFightTarget.NoLock || i == _row.Length - 1);
                _row[i].Show(isIn ? acts[i] : null, Wide[i]);
                if (isIn)
                {
                    _row[i].Root.anchoredPosition = new Vector2(x, -top.Value);
                    _says.Add($"[{(acts[i].Cap != null && acts[i].Waits == null ? $"{acts[i].Cap} " : string.Empty)}{_row[i].Says}]{(_row[i].State == TacSimKitState.Off ? " (off)" : string.Empty)}");
                }
                x += Wide[i] + ButtonGap;
            }
            if (top == null || Kind == TacSimFightTarget.NoLock) return;

            // One reason, that of the first that is off. `Next` has its own under it, as far as there is room.
            float y = at.height - ReasonUp, room = at.width - 2f * Side;
            string why = acts.Take(3).Select(act => act.Reason).FirstOrDefault(reason => !string.IsNullOrEmpty(reason)), next = acts[3].Reason;
            float beside = why == null ? 0f : _pen.WidthOf(why) + Gap;
            _pen.Text(why, Side, y, room, ink: TacSimPalette.TextOverWorld);
            if (!string.IsNullOrEmpty(next) && next != why && beside + _pen.WidthOf(next, 12) <= room) _pen.Text(next, 0f, y + 1f, 0f, 12, ink: TacSimPalette.TextMuted, line: SmallLine, rightEnd: Side + room);
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public void Follow() { }
        public bool Leaves() => false;
        public void Reset() => _says.Clear();
        /// <summary>Where the row stands, from the top of the card, and how many steps are on it, for the tests.</summary>
        internal float RowTop => -Fire.Root.anchoredPosition.y;
        internal IReadOnlyList<int> StepsShown => _steps.Where(steps => steps.Root.gameObject.activeSelf).Select(steps => steps.Left).ToList();
        public string Words => string.Join("\n", _pen.Says.Concat(new[] { string.Join(" ", _says) }).Where(words => words.Length > 0));
    }
}
