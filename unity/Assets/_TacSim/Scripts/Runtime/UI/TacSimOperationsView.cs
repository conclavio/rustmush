using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The declared operations: over the table the field that declares one, in the table each operation with the open one's terms, units and acts, and
    /// under it what changes that one. What the rows and the acts say is in <see cref="TacSimOperationsDesk"/>. It knows nothing of the tab that it stands in,
    /// since it can move to another window.
    /// </summary>
    internal sealed class TacSimOperationsView : ITacSimDeskPage
    {
        internal const string TermList = "OperationTerms", ShipList = "OperationShips", ObjectiveName = "OperationObjective", ValueName = "OperationValue", UnitName = "OperationUnit", HoursName = "OperationHours";
        private const string Real = "real", Days = "game", Section = "operations";
        private const float Gap = 10f, TextLine = 16f, BoxWide = 236f, TimeWide = 96f, UnitWide = 130f, UnderRow = 4f, LabelWide = TacSimKitFormRow.LabelWidth;
        /// <summary>Kept free for one line under the field that declares, and over and under the rows that change the open operation.</summary>
        private const float LinePlace = TacSimKitLine.LineHeight + UnderRow;

        private readonly RectTransform _root, _tableBox, _foot;
        private readonly TacSimKitDesk _desk;
        private readonly Func<PortFeedStore> _feeds;
        private readonly Func<string, string> _refusalOf;
        private readonly Action<string[]> _turned;
        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private readonly TacSimPagePen _pen, _footPen;
        private readonly TacSimKitField _objective, _value, _unit;
        private readonly TacSimKitBox _termBox, _shipBox;
        private readonly TacSimKitPicker _terms, _ships;
        private readonly TacSimKitSegments _hours;
        private readonly TacSimKitButton _declare, _set, _add, _take;

        private readonly PortFeedPane _operations = new PortFeedPane(TacSimCampaignFeeds.Feed, Section);
        /// <summary>For the ship that the player commands, and for the money of a bond.</summary>
        private readonly PortFeedPane _hulls = new PortFeedPane(TacSimCampaignFeeds.FleetFeed, "hulls"), _money = new PortFeedPane(TacSimMarketBooks.Feed, "accounts");
        private readonly TacSimAskAgain _again = new TacSimAskAgain();
        private readonly TacSimSentWords _declaring = new TacSimSentWords(TacSimOperationsDesk.DeclaredAs);

        private string _open, _term, _objectiveWords = string.Empty, _valueWords = string.Empty, _unitWords = string.Empty, _scrollTo;
        private bool _isReal = true, _isShown, _moved;
        private JsonNode _readFrame;
        private float _readAt;
        private long _drawnIn;

        /// <param name="into">What the page stands in.</param>
        /// <param name="lists">Lies over it at the same place, for the lists that open from a box.</param>
        /// <param name="refusalOf">What the server said against an act, by its id, or null.</param>
        /// <param name="turned">The acts with these ids would do another thing now, so that what was said against them goes.</param>
        internal TacSimOperationsView(RectTransform into, RectTransform lists, Font font, TacSimKitDesk desk, Func<PortFeedStore> feeds, Func<string, string> refusalOf, Action<string[]> turned)
        {
            (_desk, _feeds, _refusalOf, _turned) = (desk, feeds, refusalOf, turned);
            _root = TacSimKitChoices.Root(into, "OperationsPage");
            _pen = new TacSimPagePen(_root, font);
            _tableBox = TacSimKitChoices.Root(_root, "OperationsTable");
            _list = new TacSimKitList(_tableBox, font, desk, Ask, TacSimOperationsDesk.Columns, TacSimKitTable.Low);
            _foot = TacSimKitChoices.Root(_root, "OperationsFoot");
            _footPen = new TacSimPagePen(_foot, font);
            _list.Table.MoreColumns = new[] { TacSimOperationsDesk.PartColumns };
            TacSimKitField Field(string name, RectTransform on) => new TacSimKitField(on, name, font, () => null, desk) { SaysWhy = false };
            (_objective, _value, _unit) = (Field(ObjectiveName, _root), Field(ValueName, _foot), Field(UnitName, _foot));
            TacSimKitButton Act(string name, RectTransform on) => new TacSimKitButton(on, name, font, desk, TacSimKitButton.Wide, ownLine: false, listens: false) { Fills = false };
            (_declare, _set, _add, _take) = (Act("OperationDeclare", _root), Act("OperationSet", _foot), Act("OperationAdd", _foot), Act("OperationTake", _foot));
            _termBox = new TacSimKitBox(_foot, $"{TermList}_Box", font, () => Toggle(_terms, _termBox, TermGroups, _term));
            _shipBox = new TacSimKitBox(_foot, $"{ShipList}_Box", font, () => Toggle(_ships, _shipBox, ShipGroups, PickedShip));
            _hours = new TacSimKitSegments(_foot, HoursName, font, id =>
            {
                _isReal = id == Real;
                _turned(OfTerm);
                Changed();
            });
            _terms = new TacSimKitPicker(lists, TermList, font, PickTerm);
            _ships = new TacSimKitPicker(lists, ShipList, font, id =>
            {
                _unitWords = id;
                _turned(OfUnit);
                Changed();
            });
            foreach (var list in new[] { _terms, _ships }) list.OnLeft += Changed;
            SetShown(false);
        }

        /// <summary>The player changed something here: draw the page again.</summary>
        internal event Action OnChanged;
        private void Changed() => OnChanged?.Invoke();

        internal TacSimKitList List => _list;
        internal TacSimKitField Objective => _objective;
        internal TacSimKitField Value => _value;
        internal TacSimKitField Unit => _unit;
        internal TacSimKitPicker Terms => _terms;
        internal TacSimKitPicker Ships => _ships;
        internal TacSimKitButton ButtonOf(string id) => new[] { _declare, _set, _add, _take }.FirstOrDefault(button => button.Root.gameObject.activeInHierarchy && button.Id == id);

        private PortSectionView View => _operations.View(Section);
        private JsonNode Hulls => _hulls.View("hulls").Data;
        private JsonNode Changeable => TacSimOperationsDesk.ChangeableIn(View.Data, _open);
        private string PickedShip => TacSimFeedWords.Rows(Hulls).Find(hull => hull.Str("hull_id") == _unitWords)?.Str("hull_id");

        public string Title => "Declared operations";
        public string Line => TacSimOperationsDesk.HowMany(View.Frame);

        // ---- What the page is told --------------------------------------------------------------------------------------

        public void SetShown(bool on)
        {
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
            if (on)
            {
                FollowFeeds();
                return;
            }
            foreach (var pane in new[] { _operations, _hulls, _money }) pane.Close();
            Leaves();
        }

        private void FollowFeeds()
        {
            var feeds = _feeds();
            foreach (var pane in new[] { _operations, _hulls, _money }) pane.Follow(_isShown, feeds);
        }

        public void Follow()
        {
            FollowFeeds();
            foreach (var list in new[] { _terms, _ships }) list.Follow();
            if (!_isShown) return;
            // No hint of the operations says that the money for a bond has come, or that a ship has a captain again.
            bool moved = _hulls.View("hulls").Old || _money.View("accounts").Old;
            if ((moved && !_moved) | _again.IsDue(View)) _operations.Refresh();
            _moved = moved;
            // The times run.
            if (TacSimOwnTime.Now / 60L != _drawnIn) Changed();
        }

        public bool Leaves() => _terms.Leave() | _ships.Leave();

        public void Ask()
        {
            foreach (var pane in new[] { _operations, _hulls, _money }) pane.Refresh();
        }

        public void Reset()
        {
            Leaves();
            (_open, _term, _scrollTo) = (null, null, null);
            _objectiveWords = _valueWords = _unitWords = string.Empty;
            (_isReal, _moved) = (true, false);
            _declaring.Forget();
            foreach (var field in new[] { _objective, _value, _unit }) field.Empty();
        }

        public string Words => string.Join("\n", new[] { _list.Shown }.Concat(_pen.Says).Concat(_foot.gameObject.activeSelf ? _footPen.Says : new List<string>()).Concat(new[] { _declare, _set, _add, _take }.Where(button => button.Root.gameObject.activeSelf).Select(button => button.Says))
            .Concat(new[] { _termBox, _shipBox }.Where(box => box.Root.gameObject.activeSelf).Select(box => box.Shown)).Concat(new[] { _terms.Shown, _ships.Shown }).Where(words => !string.IsNullOrEmpty(words)));

        // ---- The picks --------------------------------------------------------------------------------------------------

        private static readonly string[] OfTerm = { TacSimOperationsDesk.TermId }, OfUnit = { TacSimOperationsDesk.AddId, TacSimOperationsDesk.TakeId };

        /// <summary>Opens the row of an operation, or closes it. What was typed for another one does not go to this one.</summary>
        internal void Turn(string id)
        {
            _open = _open == id ? null : id;
            (_term, _valueWords, _unitWords, _scrollTo) = (null, string.Empty, string.Empty, _open == null ? null : $"op:{_open}");
            _desk.Disarm();
            _desk.RowsMoved();
            _turned(OfTerm);
            _turned(OfUnit);
            Changed();
        }

        internal void PickTerm(string field)
        {
            // The words for one term do not go to another.
            if (_term != field)
            {
                _valueWords = string.Empty;
                _turned(OfTerm);
            }
            _term = field;
            // Its row is marked, and the terms are longer than the table is high.
            _scrollTo = TacSimOperationsDesk.KeyOfField(_open, field);
            Changed();
        }

        private List<TacSimKitPickGroup> TermGroups() => new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Rows = TacSimOperationsDesk.TermPicks() } };
        private List<TacSimKitPickGroup> ShipGroups() => new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Rows = Changeable is { } row ? TacSimOperationsDesk.ShipPicks(row, Hulls) : new List<TacSimKitPick>() } };

        /// <summary>The boxes stand near the foot of the page, so a list ends over its box.</summary>
        private void Toggle(TacSimKitPicker list, TacSimKitBox box, Func<List<TacSimKitPickGroup>> groups, string on)
        {
            if (list.Leave()) return;
            float top = -_foot.anchoredPosition.y - box.Root.anchoredPosition.y;
            list.Open(new Vector2(box.Root.anchoredPosition.x, top), box.Root.sizeDelta.x + 40f, new Rect(0f, 0f, _root.sizeDelta.x, top - TacSimKitBox.UnderBox), groups(), on);
            Changed();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        private double PassedIcSecs
        {
            get
            {
                if (!ReferenceEquals(View.Frame, _readFrame)) (_readFrame, _readAt) = (View.Frame, Time.unscaledTime);
                return (Time.unscaledTime - _readAt) * TacSimIcRate.Now;
            }
        }

        private TacSimAct Wired(TacSimAct act)
        {
            (act.Reads, act.After) = (() => View, _operations.Refresh);
            return act;
        }

        public void Draw(Vector2 size)
        {
            _drawnIn = TacSimOwnTime.Now / 60L;
            _declaring.Settle(View);
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            _pen.Begin();
            // One that is no longer there, or that nobody may read any more, closes by itself. An old answer still has it.
            if (_open != null && View.Data != null && !TacSimFeedWords.Rows(View.Data).Exists(row => TacSimTreasury.Plain(row, "id") == _open)) (_open, _term) = (null, null);
            var row = Changeable;
            if (row == null || !TacSimOperationsDesk.TakesTerms(row)) _term = null;
            float top = DrawDeclare(size.x), foot = DrawChange(row, size);
            _pen.End();
            TacSimKitChoices.Place(_tableBox, 0f, top, size.x, Mathf.Max(0f, size.y - top - foot));
            _list.Place(0f, top, size.x, Mathf.Max(0f, size.y - top - foot));
            var rows = TacSimOperationsDesk.TableOf(new TacSimOperationsLook
            {
                Operations = View.Data, Frame = View.Frame, Hulls = Hulls, Open = _open, Turn = Turn, Term = _term, PassedIcSecs = PassedIcSecs, RefusalOf = _refusalOf,
            });
            foreach (var act in rows.Where(one => one.Acts != null).SelectMany(one => one.Acts)) Wired(act);
            bool isUnread = View.Data != null && View.Data["rows"].AsArray() == null;
            _list.Draw(View, isUnread ? null : rows, TacSimOperationsDesk.NoOperations);
            _armed.Look(_list, Mathf.Max(0f, size.y - top - foot));
            if (_scrollTo == null) return;
            _list.Show(_scrollTo);
            _scrollTo = null;
        }

        private static float WidthOf(TacSimKitButton button, TacSimAct act) => act.Offered ? button.WidthFor(act) : 0f;

        private void Stand(TacSimKitButton button, TacSimAct act, float x, float y, float width)
        {
            button.Show(act, width);
            button.LayOut(width);
            button.Root.anchoredPosition = new Vector2(x, -y);
        }

        /// <returns>Where the table begins.</returns>
        private float DrawDeclare(float width)
        {
            // Before the first answer nobody knows whether the player may.
            bool any = View.Data != null;
            TacSimKitWords.Switch(_objective.Root, any);
            if (!any)
            {
                _declare.Show(null);
                return 0f;
            }
            var act = Wired(TacSimOperationsDesk.DeclareAct(View.Frame, _objectiveWords));
            string command = act.Command;
            act.After = () =>
            {
                _operations.Refresh();
                _declaring.Send(command, View, () => _objectiveWords = string.Empty);
            };
            float wide = WidthOf(_declare, act), room = width - LabelWide - Gap - wide;
            _pen.Label("New", 0f, 11f);
            _objective.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = TacSimKitBox.Height, Hint = "what the operation is for, in words", Words = _objectiveWords, Most = TacSimOperationsDesk.MostLetters, OnEdit = words => Typed(ref _objectiveWords, words, TacSimOperationsDesk.DeclareId) }, room);
            _objective.Root.anchoredPosition = new Vector2(LabelWide, 0f);
            Stand(_declare, act, width - wide, 0f, wide);
            float y = TacSimKitBox.Height + UnderRow;
            string refused = _refusalOf(act.Id);
            // An empty field says by itself what it is for.
            string why = refused ?? (_objectiveWords.Length == 0 && act.Reason == TacSimOperationsDesk.NotSaidFor ? null : _declare.Line);
            float high = _pen.Line(why == _desk.WhyNot ? null : why, refused != null ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, LabelWide, y, width - LabelWide);
            return y + Mathf.Max(LinePlace, high + UnderRow);
        }

        /// <param name="acts">Those that send it.</param>
        private void Typed(ref string into, string words, params string[] acts)
        {
            words ??= string.Empty;
            if (words != into) _turned(acts);
            into = words;
            Changed();
        }

        /// <summary>The rows under the table that change the open operation.</summary>
        /// <returns>Their height, and 0 while none is open that the player can change.</returns>
        private float DrawChange(JsonNode row, Vector2 size)
        {
            bool terms = row != null && TacSimOperationsDesk.TakesTerms(row);
            var (add, take) = row == null ? (null, null) : TacSimOperationsDesk.UnitActs(row, _unitWords);
            bool units = add != null && (add.Offered || take.Offered);
            TacSimKitWords.Switch(_termBox.Root, terms);
            TacSimKitWords.Switch(_shipBox.Root, units);
            TacSimKitWords.Switch(_unit.Root, units);
            if (!terms)
            {
                TacSimKitWords.Switch(_value.Root, false);
                TacSimKitWords.Switch(_hours.Root, false);
                _set.Show(null);
                _terms.Leave();
            }
            if (!units)
            {
                _add.Show(null);
                _take.Show(null);
                _ships.Leave();
            }
            TacSimKitWords.Switch(_foot, terms || units);
            if (!terms && !units) return 0f;
            _footPen.Begin();
            _footPen.Hairline(0f, Gap, size.x);
            float y = 2f * Gap;
            if (terms) y += DrawTerm(row, size.x, y);
            if (units) y += DrawUnit(size.x, y, Wired(add), Wired(take));
            _footPen.End();
            TacSimKitChoices.Place(_foot, 0f, size.y - y, size.x, y);
            return y;
        }

        private float Says(string words, TacSimKitLine.Tone tone, float y, float width) => _footPen.Line(words, tone, LabelWide, y, width - LabelWide);

        private float DrawTerm(JsonNode row, float width, float y)
        {
            string takes = TacSimOperationsDesk.TakesOf(_term);
            bool isTime = TacSimOperationsDesk.IsTime(_term);
            var act = Wired(TacSimOperationsDesk.TermAct(row, _term, _valueWords, _isReal));
            float buttonWide = WidthOf(_set, act);
            _footPen.Label("Set a term", 0f, y + 11f);
            _termBox.Show(new TacSimKitBoxLook { Words = TacSimOperationsDesk.LabelOfField(_term), Hint = "Pick a term", IsOpen = _terms.IsOpen });
            _termBox.LayOut(LabelWide, y, BoxWide);
            float x = LabelWide + BoxWide + Gap;
            TacSimKitWords.Switch(_hours.Root, isTime);
            float field = 0f;
            if (isTime)
            {
                _hours.Show(new[] { new TacSimKitChoice(Real, "real hours"), new TacSimKitChoice(Days, "game days") }, _isReal ? Real : Days);
                // It hangs from its right end, and its width is known once it stands.
                _hours.LayOut(x + 400f, y);
                _hours.Root.anchoredPosition = new Vector2(x + TimeWide + Gap, -y);
                field = TimeWide;
            }
            else if (takes != null) field = width - x - Gap - buttonWide;
            TacSimKitWords.Switch(_value.Root, takes != null);
            if (takes != null)
            {
                _value.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = TacSimKitBox.Height, Hint = isTime ? "how long" : "what it is to be", Words = _valueWords, Most = TacSimOperationsDesk.MostLetters, OnEdit = words => Typed(ref _valueWords, words, OfTerm) }, field);
                _value.Root.anchoredPosition = new Vector2(x, -y);
            }
            Stand(_set, act, width - buttonWide, y, buttonWide);
            float high = TacSimKitBox.Height + UnderRow;
            string typed = isTime && TacSimOperationsDesk.GameHours(_valueWords, _isReal) is { } hours ? $"{TacSimOperationsDesk.Hours(hours)}. " : string.Empty;
            string hint = takes == null ? null : typed.Length > 0 && _term == "window" ? typed.Trim() : $"{typed}{(isTime ? TacSimFeedWords.Capital(takes) : takes)}";
            float says = _footPen.Text(hint, LabelWide, y + high, width - LabelWide, 12, ink: TacSimPalette.TextMuted, line: TextLine);
            string refused = _refusalOf(act.Id), why = refused ?? (_term == null || takes != null && _valueWords.Length == 0 && act.Reason == TacSimOperationsDesk.NotSaidWhat ? null : act.Reason);
            if (why == _desk.WhyNot) why = null;
            says += Says(why, refused != null ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, y + high + says, width);
            return high + Mathf.Max(LinePlace, says + UnderRow);
        }

        private float DrawUnit(float width, float y, TacSimAct add, TacSimAct take)
        {
            float takeWide = WidthOf(_take, take), addWide = WidthOf(_add, add);
            // In a foot the sentence of the second press stands over the buttons. Its place is the one that the row before it keeps free, or one of its own.
            string deed = _desk.IsArmed(take) ? $"Press again to send: {take.Names}" : null;
            float over = Says(deed, TacSimKitLine.Tone.Deed, y, width);
            y += Mathf.Max(LinePlace, over + UnderRow);
            var ship = TacSimFeedWords.Rows(Hulls).Find(hull => hull.Str("hull_id") == _unitWords);
            _footPen.Label("Units", 0f, y + 11f);
            bool none = TacSimFeedWords.Rows(Hulls).Count == 0;
            _shipBox.Show(new TacSimKitBoxLook { Words = ship == null ? null : TacSimTreasury.Plain(ship, "hull_name"), Aside = ship?.Str("hull_id"), Hint = "Your ships", WhyOff = none ? "none" : null, IsOpen = _ships.IsOpen });
            _shipBox.LayOut(LabelWide, y, BoxWide);
            float x = LabelWide + BoxWide + Gap;
            _unit.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = TacSimKitBox.Height, Hint = "or its number", Words = _unitWords, Most = 20, OnEdit = words => Typed(ref _unitWords, words, OfUnit) }, UnitWide);
            _unit.Root.anchoredPosition = new Vector2(x, -y);
            Stand(_take, take, width - takeWide, y, takeWide);
            Stand(_add, add, width - takeWide - (takeWide > 0f ? Gap : 0f) - addWide, y, addWide);
            float high = TacSimKitBox.Height + UnderRow;
            string refused = _refusalOf(add.Id) ?? _refusalOf(take.Id);
            var why = new[] { add, take }.Where(act => act.Offered && act.Reason != null && (act == add ? act.Reason != TacSimOperationsDesk.NoUnit || _unitWords.Length > 0 : _unitWords.Length > 0)).Select(act => act.Reason).Distinct().ToList();
            float says = Says(refused ?? string.Join("\n", why), refused != null ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, y + high, width);
            return Mathf.Max(LinePlace, over + UnderRow) + high + Mathf.Max(0f, says);
        }
    }
}
