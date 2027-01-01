using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The card under the terms, which changes the open operation: one term at a time, or its units. Its head has two segments, or a label where the state
    /// allows one of them alone. Its lower edge stands, so the button that sends stays where it is while rows come and go over it. Its rows are one box or one
    /// field wide, with one button behind it.
    /// </summary>
    internal sealed class TacSimOperationCard
    {
        internal const string SegmentsName = "OperationChange", OfTerms = "terms", OfUnits = "units";
        internal const string TermList = "OperationTerms", WhoList = "OperationWho", ShipList = "OperationShips", ValueName = "OperationValue", UnitName = "OperationUnit", HoursName = "OperationHours";
        private const string Real = "real", Days = "game";
        private const float Pad = TacSimKitBlock.Pad, Gap = 10f, RowGap = 8f, Row = TacSimKitFormRow.ControlHeight, LabelWide = TacSimKitFormRow.LabelWidth, BoxWide = 236f, MostTime = 96f, MostUnit = 130f, MostName = 236f, HeadAt = 12f, SegmentWide = 200f;
        /// <summary>Under a row that sends there is always room for one line, so that nothing moves when a reason comes or goes.</summary>
        private const float UnderRow = 4f, LinePlace = TacSimKitLine.LineHeight + UnderRow, SmallLine = 16f;
        private static readonly string[] OfTerm = { TacSimOperationsDesk.TermId }, OfUnit = { TacSimOperationsDesk.AddId, TacSimOperationsDesk.TakeId };

        private readonly TacSimKitDesk _desk;
        private readonly Func<string, string> _refusalOf;
        private readonly Action<string[]> _turned;
        private readonly Action _changed;
        private readonly Action<string> _picked;
        private readonly TacSimKitBlock _block;
        private readonly TacSimKitSegments _segments, _hours;
        private readonly TacSimKitFormRow _termRow;
        private readonly TacSimKitBox _termBox, _whoBox, _shipBox;
        private readonly TacSimKitPicker _terms, _who, _ships;
        private readonly TacSimKitField _value, _unit;
        private readonly TacSimKitButton _set, _add, _take;
        private readonly TacSimKitLine _measure;

        private TacSimOperationTerm _term = new TacSimOperationTerm();
        private TacSimOperationKnown _known = new TacSimOperationKnown();
        private JsonNode _row, _hulls;
        private string _unitWords = string.Empty;
        private bool _showsUnits;
        private float _high;
        /// <summary>Where the card stands. Its root hangs from its middle, so that one does not tell.</summary>
        private Vector2 _at;

        /// <param name="lists">Lies over the page at the same place, for the lists that open from a box.</param>
        /// <param name="turned">The acts with these ids would do another thing now.</param>
        /// <param name="picked">The player picked a term, also by its row, or what it is to be: that row has to be seen.</param>
        /// <param name="changed">Draw the page again.</param>
        internal TacSimOperationCard(RectTransform into, RectTransform lists, Font font, TacSimKitDesk desk, Func<string, string> refusalOf, Action<string[]> turned, Action<string> picked, Action changed)
        {
            (_desk, _refusalOf, _turned, _picked, _changed) = (desk, refusalOf, turned, picked, changed);
            _block = new TacSimKitBlock(into, "OperationCard", font, desk);
            var on = _block.Root;
            _segments = new TacSimKitSegments(on, SegmentsName, font, id => TurnTo(id == OfUnits), shares: true, onRaised: true);
            _termRow = new TacSimKitFormRow(on, "OperationTermRow", font);
            _measure = new TacSimKitLine(on, font);
            TacSimKitField Field(string name) => new TacSimKitField(on, name, font, () => null, desk) { SaysWhy = false };
            (_value, _unit) = (Field(ValueName), Field(UnitName));
            TacSimKitButton Act(string name) => new TacSimKitButton(on, name, font, desk, TacSimKitButton.Wide, ownLine: false, listens: false) { OnRaised = true };
            (_set, _add, _take) = (Act("OperationSet"), Act("OperationAdd"), Act("OperationTake"));
            _hours = new TacSimKitSegments(on, HoursName, font, id =>
            {
                _term.IsReal = id == Real;
                _turned(OfTerm);
                _changed();
            }, onRaised: true);
            _terms = new TacSimKitPicker(lists, TermList, font, PickTerm);
            _who = new TacSimKitPicker(lists, WhoList, font, PickWho);
            _ships = new TacSimKitPicker(lists, ShipList, font, id => TypedUnit(id));
            TacSimKitBox Box(string name, TacSimKitPicker list, Func<List<TacSimKitPickGroup>> groups, Func<string> isOn)
            {
                TacSimKitBox box = null;
                return box = new TacSimKitBox(on, $"{name}_Box", font, () => Toggle(list, box, groups(), isOn()), onRaised: true);
            }
            _termBox = Box(TermList, _terms, TermGroups, () => _term.Field);
            _whoBox = Box(WhoList, _who, WhoGroups, () => _term.Pick);
            _shipBox = Box(ShipList, _ships, ShipGroups, () => _unitWords);
            foreach (var list in Lists) list.OnLeft += _changed;
            Hide();
        }

        private TacSimKitPicker[] Lists => new[] { _terms, _who, _ships };
        private TacSimKitButton[] Buttons => new[] { _set, _add, _take };

        internal RectTransform Root => _block.Root;
        internal TacSimKitField Value => _value;
        internal TacSimKitField Unit => _unit;
        internal TacSimKitPicker Terms => _terms;
        internal TacSimKitPicker Who => _who;
        internal TacSimKitPicker Ships => _ships;
        /// <summary>The term that is picked, or null, and while the units are shown.</summary>
        internal string Field => _showsUnits ? null : _term.Field;
        /// <summary>A term is picked that names somebody.</summary>
        internal bool WantsPeople => Field != null && TacSimOperationPicks.WantsPeople(Field);
        internal TacSimKitButton ButtonOf(string id) => Buttons.FirstOrDefault(button => button.Root.gameObject.activeInHierarchy && button.Id == id);

        internal string Words
        {
            get
            {
                if (!_block.Root.gameObject.activeSelf) return string.Empty;
                IEnumerable<string> If(Component part, string words) => part.gameObject.activeSelf ? new[] { words } : new string[0];
                return string.Join("\n", new[] { _block.Words }.Concat(If(_termRow.Root, _termRow.Shown)).Concat(new[] { _termBox, _whoBox, _shipBox }.SelectMany(box => If(box.Root, box.Shown)))
                    .Concat(Buttons.SelectMany(button => If(button.Root, button.Says))).Concat(Lists.Select(list => list.Shown)).Where(words => !string.IsNullOrEmpty(words)));
            }
        }

        // ---- The picks --------------------------------------------------------------------------------------------------

        /// <summary>Another operation is open, or another character plays: nothing that was picked or typed for the last one stands there.</summary>
        internal void Forget()
        {
            Leave();
            (_term, _unitWords, _showsUnits) = (new TacSimOperationTerm(), string.Empty, false);
            _turned(OfTerm);
            _turned(OfUnit);
        }

        internal bool Leave() => _terms.Leave() | _who.Leave() | _ships.Leave();

        internal void Follow()
        {
            foreach (var list in Lists) list.Follow();
        }

        private void TurnTo(bool units)
        {
            if (_showsUnits == units) return;
            Leave();
            _showsUnits = units;
            // A first press does not wait behind the other half.
            _desk.Disarm();
            _desk.RowsMoved();
            _changed();
        }

        internal void PickTerm(string field)
        {
            TurnTo(false);
            // The words for one term do not go to another.
            if (_term.Field != field)
            {
                _term = new TacSimOperationTerm { Field = field };
                _turned(OfTerm);
            }
            _picked(field);
            _changed();
        }

        internal void PickWho(string id)
        {
            if (_term.Pick == id) return;
            string about = TacSimOperationPicks.FieldOf(_term, _row, _known);
            _term.Pick = id;
            // The number of Dan's account is none of Sid's, and credits are no other coin.
            if (TacSimOperationPicks.FieldOf(_term, _row, _known) != about) _term.Typed = string.Empty;
            _turned(OfTerm);
            // The card can be higher now, and the row of the term stays in sight.
            _picked(_term.Field);
            _changed();
        }

        /// <summary>
        /// For a term that goes out now and adds an entry: empties the pick and the field once the list has the entry, so that the next press does not add it
        /// a second time. What the player picked or typed since then stays.
        /// </summary>
        internal Action EmptyLater()
        {
            var (term, pick, typed) = (_term, _term.Pick, _term.Typed);
            return () =>
            {
                if (_term == term && term.Pick == pick && term.Typed == typed) (term.Pick, term.Typed) = (null, string.Empty);
            };
        }

        private void TypedUnit(string words)
        {
            words ??= string.Empty;
            if (words != _unitWords) _turned(OfUnit);
            _unitWords = words;
            _changed();
        }

        private void TypedValue(string words)
        {
            words ??= string.Empty;
            if (words != _term.Typed) _turned(OfTerm);
            _term.Typed = words;
            _changed();
        }

        private static List<TacSimKitPickGroup> TermGroups() => new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Rows = TacSimOperationsDesk.TermPicks() } };
        private List<TacSimKitPickGroup> WhoGroups() => _row == null ? new List<TacSimKitPickGroup>() : TacSimOperationPicks.Groups(_term.Field, _row, _known);
        private List<TacSimKitPickGroup> ShipGroups() => new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Rows = _row == null ? new List<TacSimKitPick>() : TacSimOperationsDesk.ShipPicks(_row, _hulls) } };

        /// <summary>The card stands near the foot of the page, so a list ends over its box.</summary>
        private (Vector2 At, Rect Within) PlaceOf(TacSimKitBox box)
        {
            float left = _at.x + box.Root.anchoredPosition.x, top = _at.y - box.Root.anchoredPosition.y;
            return (new Vector2(left, top), new Rect(0f, 0f, _at.x + _block.Room + 2f * Pad, top - TacSimKitBox.UnderBox));
        }

        private void Toggle(TacSimKitPicker list, TacSimKitBox box, List<TacSimKitPickGroup> groups, string on)
        {
            if (list.Leave()) return;
            var (at, within) = PlaceOf(box);
            // As wide as the longest words of a reader need.
            list.Open(at, _block.Room - LabelWide, within, groups, on);
            _changed();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        internal void Hide()
        {
            Leave();
            _block.Hide();
            foreach (var button in Buttons) button.Show(null);
            _high = 0f;
        }

        /// <param name="row">The open operation while the player can change it, or null.</param>
        /// <param name="wired">Tells an act what it waits for.</param>
        /// <param name="notes">What of the accounts or the parties is not here yet, or null.</param>
        /// <returns>How high it is, and 0 while there is nothing to change. <see cref="Place"/> puts it in its place.</returns>
        internal float Draw(JsonNode row, JsonNode hulls, TacSimOperationKnown known, float width, Func<TacSimAct, TacSimAct> wired, string notes)
        {
            (_row, _hulls, _known) = (row, hulls, known);
            bool terms = row != null && TacSimOperationsDesk.TakesTerms(row);
            var (add, take) = row == null ? (null, null) : TacSimOperationsDesk.UnitActs(row, _unitWords);
            bool units = add != null && (add.Offered || take.Offered);
            // Its terms were frozen while the card stood open.
            if (!terms && _term.Field != null) _term = new TacSimOperationTerm();
            if (!terms && !units)
            {
                Hide();
                return 0f;
            }
            bool showsUnits = units && (_showsUnits || !terms);
            _block.Begin(width);
            TacSimKitWords.Switch(_segments.Root, terms && units);
            if (terms && units)
            {
                _segments.Show(new[] { new TacSimKitChoice(OfTerms, "Set a term"), new TacSimKitChoice(OfUnits, "Units") }, showsUnits ? OfUnits : OfTerms);
                _segments.LayOut(Pad, HeadAt, SegmentWide, TacSimKitSegments.Low);
                _block.Y = HeadAt + TacSimKitSegments.Low + RowGap;
            }
            else _block.Label(showsUnits ? "Units" : "Set a term");
            foreach (var part in new Component[] { _termRow.Root, _termBox.Root }) TacSimKitWords.Switch(part, !showsUnits);
            foreach (var part in new Component[] { _shipBox.Root, _unit.Root }) TacSimKitWords.Switch(part, showsUnits);
            if (showsUnits)
            {
                foreach (var part in new Component[] { _whoBox.Root, _value.Root, _hours.Root }) TacSimKitWords.Switch(part, false);
                _set.Show(null);
                _terms.Leave();
                _who.Leave();
                DrawUnits(wired(add), wired(take));
            }
            else
            {
                _add.Show(null);
                _take.Show(null);
                _ships.Leave();
                DrawTerm(wired(TacSimOperationsDesk.TermAct(row, _term, _known)), notes);
            }
            // The place for a line at its end is air too.
            _block.Y -= UnderRow + 2f;
            return _high = _block.High();
        }

        internal void Place(float x, float y)
        {
            _at = new Vector2(x, y);
            _block.Place(x, y, _high);
            foreach (var (list, box, groups, on) in new (TacSimKitPicker, TacSimKitBox, Func<List<TacSimKitPickGroup>>, string)[] { (_terms, _termBox, TermGroups, _term.Field), (_who, _whoBox, WhoGroups, _term.Pick), (_ships, _shipBox, ShipGroups, _unitWords) })
            {
                if (!list.IsOpen) continue;
                // A party or an account can have come while it is open.
                list.Show(groups(), on);
                var (at, within) = PlaceOf(box);
                list.StandAt(at, within);
            }
        }

        private float Right => Pad + _block.Room;
        private void Label(string words, float y) => _block.Pen.Label(words, Pad, y + 11f);

        private static void Stand(TacSimKitButton button, TacSimAct act, float right, float y, float width)
        {
            button.Show(act, width);
            button.LayOut(width);
            button.Root.anchoredPosition = new Vector2(right - width, -y);
        }

        private static void LayField(TacSimKitField field, float x, float y, float width, TacSimKitFieldLook look)
        {
            (look.IsInForm, look.Height) = (true, Row);
            field.LayOut(look, width);
            field.Root.anchoredPosition = new Vector2(x, -y);
        }

        /// <summary>A line under the row that sends, or the room for one.</summary>
        private void DrawUnder(string refused, string why, string note)
        {
            _block.Y += UnderRow;
            float wide = _block.Room - LabelWide, high = refused != null || why != null
                ? _block.Pen.Line(refused ?? why, refused != null ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, Pad + LabelWide, _block.Y, wide)
                : _block.Pen.Text(note, Pad + LabelWide, _block.Y, wide, 12, ink: TacSimPalette.TextMuted, line: SmallLine);
            _block.Y += Mathf.Max(LinePlace, high + UnderRow);
        }

        private void DrawTerm(TacSimAct act, string notes)
        {
            var control = TacSimOperationPicks.ControlOf(_term.Field);
            bool hasBox = TacSimOperationPicks.HasBox(_term.Field);
            string about = TacSimOperationPicks.FieldOf(_term, _row, _known);
            float buttonWide = _set.WidthFor(act), left = Pad + LabelWide;

            _termBox.Show(new TacSimKitBoxLook { Words = TacSimOperationsDesk.LabelOfField(_term.Field), Hint = "Pick a term", IsOpen = _terms.IsOpen });
            _termBox.LayOut(0f, 0f, BoxWide);
            // What a typed value looks like. A pick has no such words.
            bool isTyped = control == TacSimOperationControl.Words || control == TacSimOperationControl.Time || about == TacSimOperationPicks.ByNumber;
            string takes = isTyped ? TacSimOperationsDesk.TakesOf(_term.Field) : null;
            _block.Y += _termRow.LayOut("Term", _termBox.Root, BoxWide, takes == null ? null : TacSimFeedWords.Capital(takes), Pad, _block.Y, _block.Room);

            TacSimKitWords.Switch(_whoBox.Root, hasBox);
            if (hasBox)
            {
                _block.Y += RowGap;
                var pick = TacSimOperationPicks.PickOf(_term, _row, _known);
                Label(TacSimOperationPicks.LabelOfBox(_term.Field), _block.Y);
                _whoBox.Show(new TacSimKitBoxLook { Words = pick?.Words, Aside = pick?.Aside, Hint = TacSimOperationPicks.HintOfBox(_term.Field), IsOpen = _who.IsOpen });
                _whoBox.LayOut(left, _block.Y, BoxWide);
                _block.Y += Row;
            }

            bool hasField = about != null, isTime = control == TacSimOperationControl.Time;
            TacSimKitWords.Switch(_value.Root, hasField);
            TacSimKitWords.Switch(_hours.Root, isTime);
            if (hasField)
            {
                _block.Y += RowGap;
                Label(TacSimOperationPicks.LabelOfField(about), _block.Y);
                float room = Right - buttonWide - Gap - left;
                if (isTime)
                {
                    _hours.Show(new[] { new TacSimKitChoice(Real, "real hours"), new TacSimKitChoice(Days, "game days") }, _term.IsReal ? Real : Days);
                    // It hangs from its right end, and its width is known once it stands.
                    _hours.LayOut(Right, _block.Y);
                    float wide = _hours.Root.sizeDelta.x;
                    room = Mathf.Min(MostTime, room - wide - Gap);
                    _hours.Root.anchoredPosition = new Vector2(left + room + Gap, -_block.Y);
                }
                else if (about != TacSimOperationPicks.ByNumber && control != TacSimOperationControl.Words) room = Mathf.Min(MostName, room);
                LayField(_value, left, _block.Y, room, new TacSimKitFieldLook
                {
                    Hint = TacSimOperationPicks.HintOfField(about), Unit = TacSimOperationPicks.IsInCredits(about) ? "cr" : null, Words = _term.Typed, Most = TacSimOperationsDesk.MostLetters, OnEdit = TypedValue,
                });
                _block.Y += Row;
            }
            Stand(_set, act, Right, _block.Y - Row, buttonWide);

            // What is not picked or typed yet is said by the box and the field themselves.
            bool isEmpty = _term.Field == null || control != TacSimOperationControl.Nothing && _term.Pick == null && _term.Typed.Length == 0 || about != null && _term.Typed.Length == 0;
            string why = act.Reason == null || act.Reason == _desk.WhyNot || isEmpty && act.Reason != TacSimOperationPicks.BondFirst && IsOfTheClient(act) ? null : act.Reason;
            DrawUnder(_refusalOf(act.Id), why, TacSimOperationPicks.NoteOf(_term, _row, _known) ?? (hasBox && _term.Pick == null ? notes : null));
        }

        /// <summary>The server allows it, so the reason is that something is missing.</summary>
        private bool IsOfTheClient(TacSimAct act) => TacSim.Net.PortGateButton.From(_row, "can_amend").Interactable;

        private void DrawUnits(TacSimAct add, TacSimAct take)
        {
            float left = Pad + LabelWide;
            var ship = TacSimFeedWords.Rows(_hulls).Find(hull => hull.Str("hull_id") == _unitWords);
            bool none = TacSimFeedWords.Rows(_hulls).Count == 0;
            Label("Which one", _block.Y);
            _shipBox.Show(new TacSimKitBoxLook { Words = ship == null ? null : TacSimTreasury.Plain(ship, "hull_name"), Aside = ship?.Str("hull_id"), Hint = "Your ships", WhyOff = none ? "none" : null, IsOpen = _ships.IsOpen });
            _shipBox.LayOut(left, _block.Y, BoxWide);
            float x = left + BoxWide + Gap;
            LayField(_unit, x, _block.Y, Mathf.Min(MostUnit, Right - x), new TacSimKitFieldLook { Hint = "or its number", Words = _unitWords, Most = 20, OnEdit = TypedUnit });
            _block.Y += Row + RowGap;

            // The sentence of the second press stands over the buttons, and its room is there before the press.
            if (take.Offered)
            {
                string deed = $"Press again to send: {take.Names}";
                float place = take.IsOn ? MeasureOf(deed) : TacSimKitLine.LineHeight;
                if (_desk.IsArmed(take)) _block.Pen.Line(deed, TacSimKitLine.Tone.Deed, left, _block.Y, _block.Room - LabelWide);
                _block.Y += place + RowGap;
            }
            float takeWide = take.Offered ? _take.WidthFor(take) : 0f, addWide = add.Offered ? _add.WidthFor(add) : 0f;
            Stand(_take, take, Right, _block.Y, takeWide);
            Stand(_add, add, Right - (takeWide > 0f ? takeWide + Gap : 0f), _block.Y, addWide);
            _block.Y += Row;
            string refused = _refusalOf(add.Id) ?? _refusalOf(take.Id);
            var why = new[] { add, take }.Where(act => act.Offered && act.Reason != null && act.Reason != _desk.WhyNot && (act.Reason != TacSimOperationsDesk.NoUnit && act == add || _unitWords.Length > 0)).Select(act => act.Reason).Distinct().ToList();
            DrawUnder(refused, why.Count == 0 ? null : string.Join("\n", why), null);
        }

        private float MeasureOf(string plain)
        {
            float high = _measure.Show(plain, TacSimKitLine.Tone.Deed, _block.Room - LabelWide);
            _measure.Show(null, TacSimKitLine.Tone.Deed, 0f);
            return high;
        }
    }
}
