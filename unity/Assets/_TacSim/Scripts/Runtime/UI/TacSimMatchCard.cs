using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>What the card of the match says, without a part of the screen.</summary>
    internal sealed class TacSimMatchNow
    {
        internal const int LastMinutesS = 120;

        internal sealed class Line
        {
            internal string Words = string.Empty;
            /// <summary>It stays when the card has no room for all of its lines.</summary>
            internal bool Keeps;
            /// <summary>A sign stands at its end.</summary>
            internal bool HasSign;
        }

        internal string Kicker = "Match", Title = string.Empty;
        /// <summary>A figure that runs, what stands over it, and the word behind it when nothing stands over it. Null for none.</summary>
        internal string Time, TimeName, TimeWord;
        /// <summary>The match is over soon.</summary>
        internal bool IsShort;
        internal readonly List<Line> Lines = new List<Line>();
        /// <summary>The sentence of the server about the end of the own machine, whole.</summary>
        internal string End;
        /// <summary>An open field is no match: one line says where it is, and whose the machine is.</summary>
        internal bool IsField;

        internal static TacSimMatchNow Of(TacSimFight fight)
        {
            var (frame, now) = (fight.Frame, new TacSimMatchNow());
            now.End = fight.EndWords ?? (frame.IsWreck ? TacSimFightWords.OwnWreck : null);
            if (fight.State.Where == TacSimFightWhere.Field)
            {
                now.IsField = true;
                now.Title = TacSimFightParts.Join(frame.Campaign?.No is { } no ? $"Open field {no}" : "Open field", frame.Campaign?.Site, frame.Party.Length == 0 ? null : $"party {frame.Party}");
                return now;
            }

            long? left = frame.TimeLeftMs is { } ms ? Up(fight.Clock.LeftSinceFrame(ms, TacSimFight.Now)) : (long?)null;
            bool isShort = left < LastMinutesS;
            var ship = frame.ShipSim;
            if (ship?.Drill is { Length: > 0 } drill)
            {
                (now.Kicker, now.Title) = ("Drill", drill);
                if (fight.Clock.Arena(TacSimFight.Now) is { } gone) (now.Time, now.TimeName, now.TimeWord) = (TacSimFightWords.Clock(gone / 1_000L), "Time", "so far");
                // Two figures, and never one of the other: a drill goes on past the time to beat.
                if (ship.TargetS is { } beat) now.Lines.Add(new Line { Words = $"time to beat {TacSimFightWords.Clock(beat)}", Keeps = true });
                if (left is { } until) now.Lines.Add(new Line { Words = $"{TacSimFightWords.Clock(until)} until the match ends", Keeps = isShort, HasSign = isShort });
            }
            else
            {
                now.Title = Played(frame, fight.Size);
                if (left is { } rest) (now.Time, now.TimeName, now.TimeWord, now.IsShort) = (TacSimFightWords.Clock(rest), "Left", "left", isShort);
            }
            if (frame.Objective is { } zone)
            {
                string place = TacSimFightWords.PlaceOf(fight.Ground, zone.Cell, zone.Letter);
                now.Lines.Add(new Line { Words = $"keep {place}{(zone.HoldS is { } hold ? $" for {hold} s" : string.Empty)}", Keeps = true });
            }
            if (!string.IsNullOrEmpty(frame.Score)) now.Lines.Add(new Line { Words = frame.Score });
            if (ship is { IsDocked: false, Destination: { Length: > 0 } port })
            {
                long? there = ship.ArrivesInS is { } eta ? Up(fight.Clock.LeftSinceFrame(eta * 1_000L, TacSimFight.Now)) : (long?)null;
                now.Lines.Add(new Line { Words = there == null ? $"under way to {port}" : there == 0L ? $"{port}: arriving now" : $"{port} in {TacSimFightWords.Clock(there.Value)}", Keeps = true });
            }
            // One line at the least, whatever it is.
            if (now.Lines.Count > 0 && !now.Lines.Any(line => line.Keeps)) now.Lines[0].Keeps = true;
            return now;
        }

        /// <summary>A time that is left is rounded up, so that it reads 0 only when nothing is left.</summary>
        private static long Up(long ms) => (ms + 999L) / 1_000L;

        /// <summary>`Hold · 6 v 6`. Without a running match in the newest answer nobody knows the size, and a range has no two sides.</summary>
        internal static string Played(TacSimFightFrame frame, (int Red, int Blue)? size)
        {
            string mode = TacSimFightWords.Inside(frame.Mode);
            mode = mode.Length == 0 ? "Match" : char.ToUpperInvariant(mode[0]) + mode.Substring(1);
            return size is { } sides && frame.Mode != "range" ? $"{mode} · {sides.Red} v {sides.Blue}" : mode;
        }
    }

    /// <summary>
    /// The match of a fight: what is played and by how many, the time that runs, what has to be held, the own score, and the sentence of the server when the own
    /// machine is out of it. Without room the captions go first, and then the lines that can be read elsewhere.
    /// </summary>
    internal sealed class TacSimMatchCard : ITacSimGroundCard
    {
        internal const string Name = "FightMatchCard", SignName = "MatchTimeSign";
        private const float Side = 14f, Caption = 18f, TitleLine = 22f, UnderTitle = 2f, TimeSize = 24f, Gap = 12f, Sign = TacSimKitAlert.Size;
        /// <summary>The air over and under the words: with the captions, without them, and for the one line of a field.</summary>
        private const float Top = 12f, Foot = 8f, LowTop = 11f, FieldPad = 10f;
        private enum Form { Whole, NoCaptions, Low }

        private readonly TacSimFight _fight;
        private readonly RectTransform _root, _words, _sign;
        private readonly CanvasGroup _fade;
        private readonly TacSimPagePen _pen;
        private TacSimMatchNow _now;
        private float _width;
        private Form? _written;

        internal TacSimMatchCard(TacSimFight fight, Font font)
        {
            _fight = fight;
            _root = TacSimLogPanel.Framed(fight.Into(TacSimFightPlace.Match), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _words = TacSimKitChoices.Root(_root, "FightMatchWords");
            _fade = _words.gameObject.AddComponent<CanvasGroup>();
            _pen = new TacSimPagePen(_words, font);
            _sign = TacSimKitAlert.Put(_words, font);
            _sign.name = SignName;
            TacSimKitWords.Switch(_root, false);
        }

        public bool Grows => false;

        public float High(float width)
        {
            (_now, _width) = (TacSimMatchNow.Of(_fight), width);
            return Write(Form.Whole);
        }

        public float Least(float width) => Write(Form.Low);

        private float Write(Form form)
        {
            _written = form;
            float wide = _width - 2f * Side, right = _width - Side, y;
            _pen.Begin();
            bool hasSign = _now.IsShort;
            float signAt = 0f, signTop = 0f;
            if (_now.IsField) y = FieldPad + _pen.Text(_now.Title, Side, FieldPad, wide, 13, TacSimFace.Strong);
            else
            {
                bool captions = form == Form.Whole;
                y = captions ? Top : LowTop;
                float beside = 0f;
                if (_now.Time != null)
                {
                    float end = right;
                    if (!captions) end -= _pen.Text(_now.TimeWord, 0f, y + 3f, 0f, 12, ink: TacSimPalette.TextMuted, rightEnd: right, line: 16f, says: false) + 5f;
                    else
                    {
                        float caption = _pen.WidthOf(_now.TimeName.ToUpperInvariant(), 11, TacSimFace.Label);
                        _pen.Label(_now.TimeName, right - caption, y);
                    }
                    float top = captions ? y + Caption - 4f : y - 4f, its = _pen.Text(_now.Time, 0f, top, 0f, (int)TimeSize, TacSimFace.Readout, hasSign ? TacSimPalette.Red : TacSimPalette.Text, 28f, end, captions ? null : _now.TimeWord);
                    (signAt, signTop) = (end - its - Sign - 6f, top + 7f);
                    beside = right - end + its + (hasSign ? Sign + 6f : 0f) + Gap;
                }
                if (captions)
                {
                    _pen.Label(_now.Kicker, Side, y);
                    y += Caption;
                }
                y += _pen.Text(_now.Title, Side, y, wide - beside, 17, TacSimFace.Title, line: TitleLine) + UnderTitle;
                foreach (var line in _now.Lines.Where(line => form != Form.Low || line.Keeps))
                {
                    y += _pen.Text(line.Words, Side, y, wide, ink: line.HasSign ? TacSimPalette.Red : TacSimPalette.TextSecondary);
                    if (!line.HasSign) continue;
                    (hasSign, signAt, signTop) = (true, Side + _pen.WidthOf(line.Words) + 6f, y - 17f);
                }
            }
            if (_now.End != null) y += 4f + _pen.Line(_now.End, TacSimKitLine.Tone.Refused, Side, y + 4f, wide);
            _pen.End();
            TacSimKitWords.Switch(_sign, hasSign);
            if (hasSign) TacSimKitWords.Stand(_sign, signAt, signTop, Sign, Sign);
            return Mathf.Ceil(y + (_now.IsField ? FieldPad : Foot));
        }

        public void Draw(Rect at)
        {
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            TacSimKitWords.Stand(_words, 0f, 0f, at.width, at.height);
            // The fullest that has room here.
            foreach (var form in new[] { Form.Whole, Form.NoCaptions, Form.Low })
                if (Write(form) <= at.height) break;
            _fade.alpha = _fight.Acts.WhyNot != null ? TacSimKitRows.OldAlpha : 1f;
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public void Follow() { }
        public bool Leaves() => false;
        public void Reset() => (_now, _written) = (null, null);
        /// <summary>It has no captions, or not all of its lines.</summary>
        internal bool IsLow => _written != null && _written != Form.Whole;
        public string Words => _now == null ? string.Empty : string.Join("\n", _pen.Says) + (_sign.gameObject.activeSelf ? " !" : string.Empty);
    }
}
