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
    /// The declared operations: a list at the left, and beside it the open one with its terms, its units, the card that changes it (<see cref="TacSimOperationCard"/>)
    /// and the acts that move it on. While none is open the form for a new one stands there. What the rows and the acts say is in
    /// <see cref="TacSimOperationsDesk"/>. It knows nothing of the tab that it stands in, since it can move to another window.
    /// </summary>
    internal sealed class TacSimOperationsView : ITacSimDeskPage
    {
        internal const string TermList = TacSimOperationCard.TermList, WhoList = TacSimOperationCard.WhoList, ShipList = TacSimOperationCard.ShipList, ObjectiveName = "OperationObjective", HoursName = TacSimOperationCard.HoursName;
        /// <summary>The act of the window that closes the open one, so that the form for a new one comes back.</summary>
        internal const string NewId = "op:new";
        internal const float ListWide = 262f, DetailAt = 286f;
        private const string Section = "operations", Parties = "parties", Accounts = "accounts", Hulls = "hulls";
        private const float RuleAt = 274f, Gap = 10f, UnderHead = 8f, OverFoot = 11f, TitleLine = 26f, TitleGap = 10f, SmallLine = 16f, LeastTerms = 64f;
        private const int TitleLines = 2;

        private readonly RectTransform _root, _listBox, _partsBox;
        private readonly TacSimKitDesk _desk;
        private readonly Func<PortFeedStore> _feeds;
        private readonly Func<string, string> _refusalOf;
        private readonly Action<string[]> _turned;
        private readonly TacSimKitList _list, _parts;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitFoot _foot;
        private readonly TacSimKitButton _new;
        private readonly TacSimKitBlock _form;
        private readonly TacSimKitField _objective;
        private readonly TacSimKitTag _state;
        private readonly Text _title;
        private readonly TacSimOperationCard _card;

        private readonly PortFeedPane _operations = new PortFeedPane(TacSimCampaignFeeds.Feed, Section);
        /// <summary>For the ship that the player commands, and for the money of a bond.</summary>
        private readonly PortFeedPane _hulls = new PortFeedPane(TacSimCampaignFeeds.FleetFeed, Hulls), _money = new PortFeedPane(TacSimMarketBooks.Feed, Accounts);
        /// <summary>Only while a term is picked that names somebody.</summary>
        private readonly PortFeedPane _party = new PortFeedPane(TacSimSquadFeeds.PartyFeed, Parties);
        private readonly TacSimAskAgain _again = new TacSimAskAgain();
        private readonly TacSimSentWords _declaring = new TacSimSentWords(TacSimOperationsDesk.DeclaredAs);

        /// <summary>An entry of a term that went out, how many there were before it, and what empties the card when it is in the list.</summary>
        private (string Field, int Before, Action Empty)? _adds;
        private string _open, _objectiveWords = string.Empty, _scrollTo;
        private bool _isShown, _moved, _isDrawing, _showsOpen;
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
            _listBox = TacSimKitChoices.Root(_root, "OperationsList");
            _list = new TacSimKitList(_listBox, font, desk, Ask, TacSimOperationsDesk.Columns, TacSimKitTable.Low);
            _partsBox = TacSimKitChoices.Root(_root, "OperationsParts");
            // The list beside it says what both have to say of the connection and of an old answer.
            _parts = new TacSimKitList(_partsBox, font, desk, Ask, TacSimOperationsDesk.PartColumns, TacSimKitTable.Low) { SaysNotices = false };
            _foot = new TacSimKitFoot(_root, "OperationFoot_", font, desk, _pen) { SaysWhyNot = false };
            _new = new TacSimKitButton(_root, "OperationNew", font, desk, TacSimKitButton.InCard, ownLine: false, listens: false);
            _title = TacSimBarParts.Word(_root, font, string.Empty, 20, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.Text);
            TacSimFonts.Wear(_title, TacSimFace.Title);
            TacSimKitWords.OpenLines(_title);
            _state = new TacSimKitTag(_root, font);
            _form = new TacSimKitBlock(_root, "OperationForm", font, desk);
            _form.Foot.SaysWhyNot = false;
            _objective = new TacSimKitField(_form.Root, ObjectiveName, font, () => null, desk) { SaysWhy = false };
            _card = new TacSimOperationCard(_root, lists, font, desk, refusalOf, turned, Picked, Changed);
            SetShown(false);
        }

        /// <summary>The player changed something here: draw the page again.</summary>
        internal event Action OnChanged;
        private void Changed()
        {
            // A list that closes while the page is drawn is drawn closed already.
            if (!_isDrawing) OnChanged?.Invoke();
        }

        /// <summary>The operations at the left.</summary>
        internal TacSimKitList List => _list;
        /// <summary>The terms and the units of the open one.</summary>
        internal TacSimKitList Parts => _parts;
        internal TacSimOperationCard Card => _card;
        internal TacSimKitField Objective => _objective;
        internal TacSimKitField Value => _card.Value;
        internal TacSimKitField Unit => _card.Unit;
        internal TacSimKitPicker Terms => _card.Terms;
        internal TacSimKitPicker Ships => _card.Ships;
        /// <summary>A button of the card, of the foot or of the form, or null.</summary>
        internal TacSimKitButton ButtonOf(string id) => new[] { _card.ButtonOf(id), _foot.ButtonOf(id), _form.ButtonOf(id), _new.Id == id ? _new : null }.FirstOrDefault(button => button != null && button.Root.gameObject.activeInHierarchy);

        private PortFeedPane[] Panes => new[] { _operations, _hulls, _money, _party };
        private PortSectionView View => _operations.View(Section);
        private TacSimOperationKnown Known => new TacSimOperationKnown { Operations = View.Data, Accounts = _money.View(Accounts).Data, Parties = _party.IsShown ? _party.View(Parties).Data : null };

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
            foreach (var pane in Panes) pane.Close();
            Leaves();
        }

        private void FollowFeeds()
        {
            var feeds = _feeds();
            foreach (var pane in Panes) pane.Follow(_isShown && (pane != _party || _open != null && _card.WantsPeople), feeds);
        }

        public void Follow()
        {
            FollowFeeds();
            _card.Follow();
            if (!_isShown) return;
            // No hint of the operations says that the money for a bond has come, or that a ship has a captain again.
            bool moved = _hulls.View(Hulls).Old || _money.View(Accounts).Old;
            if ((moved && !_moved) | _again.IsDue(View)) _operations.Refresh();
            _moved = moved;
            // The times run.
            if (TacSimOwnTime.Now / 60L != _drawnIn) Changed();
        }

        public bool Leaves() => _card.Leave();

        public void Ask()
        {
            foreach (var pane in Panes) pane.Refresh();
        }

        public void Reset()
        {
            _card.Forget();
            _adds = null;
            (_open, _scrollTo, _objectiveWords, _moved) = (null, null, string.Empty, false);
            _declaring.Forget();
            foreach (var field in new[] { _objective, Value, Unit }) field.Empty();
            foreach (var list in new[] { _list, _parts }) list.ToTop();
        }

        public string Words => string.Join("\n", new[] { _list.Shown, _partsBox.gameObject.activeSelf ? _parts.Shown : null, _title.gameObject.activeSelf ? _title.text : null, _state.Says }
            .Concat(_pen.Says).Concat(new[] { _form.Words, _card.Words, _new.Root.gameObject.activeSelf ? _new.Says : null }).Where(words => !string.IsNullOrEmpty(words)));

        // ---- The picks --------------------------------------------------------------------------------------------------

        /// <summary>Opens an operation, or closes it. What was typed for another one does not go to this one.</summary>
        internal void Turn(string id)
        {
            _open = _open == id ? null : id;
            _scrollTo = null;
            // The button under the list takes some of its room, perhaps that of this row.
            _showsOpen = _open != null;
            _adds = null;
            _card.Forget();
            _parts.ToTop();
            _desk.Disarm();
            _desk.RowsMoved();
            Changed();
        }

        /// <summary>A term is picked, in its box or by its row.</summary>
        private void Picked(string field)
        {
            _scrollTo = TacSimOperationsDesk.KeyOfField(_open, field);
            // One that names somebody wants the parties.
            FollowFeeds();
        }

        internal void PickTerm(string field) => _card.PickTerm(field);
        internal void PickWho(string id) => _card.PickWho(id);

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
            if (act.Id == TacSimOperationsDesk.TermId) act.After = TermWent;
            act.WaitForNews(View);
            return act;
        }

        private JsonNode OpenRow => View.Data == null ? null : TacSimOperationsDesk.OpenIn(View.Data, _open);

        private void TermWent()
        {
            string field = _card.Field;
            _adds = OpenRow is { } row && TacSimOperationsDesk.EntriesOf(row, field) is { } before ? (field, before, _card.EmptyLater()) : ((string, int, Action)?)null;
            _operations.Refresh();
        }

        /// <summary>The list can have the entry later than with its first answer, so this waits for it.</summary>
        private void SettleEntry(JsonNode row)
        {
            if (!(_adds is { } adds) || row == null || !(TacSimOperationsDesk.EntriesOf(row, adds.Field) > adds.Before)) return;
            _adds = null;
            adds.Empty();
        }

        public void Draw(Vector2 size)
        {
            _isDrawing = true;
            try
            {
                DrawAll(size);
            }
            finally
            {
                _isDrawing = false;
            }
        }

        private void DrawAll(Vector2 size)
        {
            _drawnIn = TacSimOwnTime.Now / 60L;
            _declaring.Settle(View);
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            var look = new TacSimOperationsLook
            {
                Operations = View.Data, Frame = View.Frame, Hulls = _hulls.View(Hulls).Data, Open = _open, Turn = Turn, PickTerm = PickTerm, PassedIcSecs = PassedIcSecs, RefusalOf = _refusalOf,
            };
            var row = OpenRow;
            SettleEntry(row);
            // One that is no longer there, or that nobody may read any more, closes by itself. An old answer still has it.
            if (View.Data != null && row == null) _open = look.Open = null;
            _pen.Begin();
            DrawList(look, row != null, size);
            bool isNew = View.Data != null && row == null;
            if (isNew) DrawForm(size.x - DetailAt);
            else _form.Hide();
            TacSimKitWords.Switch(_title, row != null);
            TacSimKitWords.Switch(_partsBox, row != null);
            if (row != null) DrawOpen(look, row, size);
            else
            {
                _state.Show(null, TacSimKitTone.Plain);
                _card.Hide();
                _foot.Begin();
                _foot.High(0f);
            }
            _pen.End();
        }

        private void DrawList(TacSimOperationsLook look, bool isOpen, Vector2 size)
        {
            // Before the first answer, and after a refusal, this list says so for the whole page.
            bool has = View.Data != null;
            var rows = has && View.Data["rows"].AsArray() != null ? TacSimOperationsDesk.ListOf(look) : null;
            float top = rows == null || rows.Count == 0 ? 0f : _pen.Text(TacSimOperationsDesk.Order, 0f, 0f, ListWide, 12, ink: TacSimPalette.TextMuted, line: SmallLine) + 6f;
            float foot = isOpen ? TacSimKitButton.InCard + Gap : 0f;
            _list.Place(0f, top, has ? ListWide : size.x, Mathf.Max(0f, size.y - top - foot));
            _list.Draw(View, rows, TacSimOperationsDesk.NoOperations);
            if (_showsOpen) _list.Show($"op:{_open}");
            _showsOpen = false;
            var declares = new TacSimAct { Id = NewId, Label = "Declare a new one", Local = () => Turn(_open) };
            _new.Show(isOpen ? declares : null);
            _new.Root.anchoredPosition = new Vector2(0f, -(size.y - TacSimKitButton.InCard));
            if (has) _pen.Box(RuleAt, 0f, 1f, size.y, TacSimPalette.Hairline);
        }

        private void Typed(string words)
        {
            words ??= string.Empty;
            if (words != _objectiveWords) _turned(new[] { TacSimOperationsDesk.DeclareId });
            _objectiveWords = words;
            Changed();
        }

        private void DrawForm(float width)
        {
            var act = Wired(TacSimOperationsDesk.DeclareAct(View.Frame, _objectiveWords));
            string command = act.Command;
            act.After = () =>
            {
                _operations.Refresh();
                _declaring.Send(command, View, () => _objectiveWords = string.Empty);
            };
            _form.Begin(width);
            _form.Label("Declare a new operation");
            _objective.Input.interactable = PortGateButton.From(View.Frame, "can_declare").Interactable;
            _objective.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = TacSimKitBox.Height, Hint = "what the operation is for, in words", Words = _objectiveWords, Most = TacSimOperationsDesk.MostLetters, OnEdit = Typed }, _form.Room);
            _objective.Root.anchoredPosition = new Vector2(TacSimKitBlock.Pad, -_form.Y);
            _form.Y += TacSimKitBox.Height + 8f;
            _form.Y += _form.Pen.Text("Its terms can be changed until you activate it.", TacSimKitBlock.Pad, _form.Y, _form.Room, 12, ink: TacSimPalette.TextMuted, line: SmallLine);
            _form.Foot.Button(act);
            _form.Foot.Why(_refusalOf(act.Id), TacSimKitLine.Tone.Refused);
            _form.Place(DetailAt, 0f, _form.High());
        }

        private void DrawOpen(TacSimOperationsLook look, JsonNode row, Vector2 size)
        {
            float width = size.x - DetailAt, top = DrawHead(row, look, width) + UnderHead;

            var acts = TacSimOperationsDesk.IsPlan(row) ? TacSimOperationsDesk.StateActsOf(row) : new List<TacSimAct>();
            _foot.Begin();
            foreach (var act in acts)
            {
                _foot.Button(Wired(act));
                _foot.Why(_refusalOf(act.Id), TacSimKitLine.Tone.Refused);
            }
            float foot = _foot.High(width), down = size.y;
            if (acts.Count > 0)
            {
                down -= foot;
                _foot.Lay(DetailAt, down);
                // What ends an operation stands apart, at the right.
                float right = size.x;
                foreach (var button in acts.Where(act => act.Offered && act.Kind == TacSimKitKind.Destructive).Reverse().Select(act => _foot.ButtonOf(act.Id)))
                {
                    button.Root.anchoredPosition = new Vector2(right - button.Root.sizeDelta.x, button.Root.anchoredPosition.y);
                    right -= button.Root.sizeDelta.x + TacSimKitFoot.BetweenButtons;
                }
                down -= OverFoot;
                _pen.Hairline(DetailAt, down, width);
                down -= Gap;
            }

            var changeable = TacSimOperationsDesk.ChangeableIn(look.Operations, _open);
            float card = _card.Draw(changeable, look.Hulls, Known, width, Wired, Missing());
            // A long sentence of a second press in the foot can take the room of the card. It comes back after that, as it was.
            if (card > 0f && down - card - Gap - top < LeastTerms && acts.Exists(_desk.IsArmed))
            {
                _card.Hide();
                card = 0f;
            }
            if (card > 0f)
            {
                down -= card;
                _card.Place(DetailAt, down);
                down -= Gap;
            }

            look.Term = _card.Field;
            var parts = TacSimOperationsDesk.PartsOf(look);
            foreach (var act in parts.Where(one => one.Acts != null).SelectMany(one => one.Acts)) Wired(act);
            float high = Mathf.Max(0f, down - top);
            _parts.Place(DetailAt, top, width, high);
            // That the server cut the list of the operations says nothing of this one.
            _parts.Draw(new PortSectionView(PortSectionState.Data, row, View.Frame, View.Old, View.Trouble, View.FailedAsk), parts, string.Empty);
            _armed.Look(_parts, high);
            if (_scrollTo == null) return;
            _parts.Show(_scrollTo);
            _scrollTo = null;
        }

        /// <summary>What the boxes of the card do not have yet, or null.</summary>
        private string Missing()
        {
            var lines = new List<string>();
            void Look(string what, PortSectionView view)
            {
                if (view.Data == null && view.State != PortSectionState.NotHere) lines.Add($"{what}: {view.Notice}");
            }
            if (TacSimOperationPicks.ControlOf(_card.Field) == TacSimOperationControl.Bond || TacSimOperationPicks.ControlOf(_card.Field) == TacSimOperationControl.Forfeit) Look("Your accounts", _money.View(Accounts));
            if (_card.WantsPeople) Look("Your parties", _party.View(Parties));
            return lines.Count == 0 ? null : string.Join("\n", lines);
        }

        /// <summary>The name with the state and who declared it, the times, and that it has stopped. It stands while the terms scroll.</summary>
        /// <returns>Where it ends.</returns>
        private float DrawHead(JsonNode row, TacSimOperationsLook look, float width)
        {
            string name = TacSimOperationsDesk.NameOf(row), by = TacSimOperationsDesk.WhoDeclared(row);
            // The list and the row of the objective have all of a long one.
            float WidthOf(string words)
            {
                _title.text = words;
                return Mathf.Ceil(_title.preferredWidth);
            }
            var lines = TacSimKitWords.Broken(_title, name, width);
            if (lines.Count > TitleLines) lines = lines.Take(TitleLines - 1).Append(string.Join(" ", lines.Skip(TitleLines - 1))).ToList();
            lines = lines.ConvertAll(line => TacSimKitWords.Cut(line, width, WidthOf));
            _title.text = string.Join("\n", lines);
            float wide = Mathf.Ceil(_title.preferredWidth), y = TitleLine * lines.Count;
            TacSimPanelColumn.Stand(_title.rectTransform, DetailAt, 0f, width, y);

            float state = TacSimOperationsDesk.StateOf(row) is { } pill ? _state.Show(pill.Word, pill.Tone) + TitleGap : _state.Show(null, TacSimKitTone.Plain);
            float said = _pen.WidthOf(by, 12);
            // Beside the name on one line, and else whole under it.
            bool beside = lines.Count == 1 && wide + TitleGap + state + said <= width;
            float x = beside ? wide + TitleGap : 0f, at = beside ? 0f : y;
            if (state > 0f) _state.Stand(DetailAt + x, at + 4f);
            _pen.Text(by, DetailAt + x + state, at + 6f, width - x - state, 12, ink: TacSimPalette.TextMuted, line: SmallLine);
            if (!beside) y += TitleLine;

            y += _pen.Text(TacSimOperationsDesk.TimesOf(row, look.Frame, look.PassedIcSecs), DetailAt, y + 2f, width, ink: TacSimPalette.TextSecondary) + 2f;
            string stopped = TacSimOperationsDesk.StoppedWords(row);
            if (stopped != null) y += 4f + _pen.Line(stopped, row.ContainsKey("paused_text") ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, DetailAt, y + 4f, width);
            return y;
        }
    }
}
