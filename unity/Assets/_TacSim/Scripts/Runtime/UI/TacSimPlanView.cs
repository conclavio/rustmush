using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The page "Filed plan" of the tab Sailing plan: how the plan stands, one list with the filed orders and the new ones under "To file", the foot
    /// that checks and files them, and at the right the form that makes a new one. Every order of the client comes here before it is filed (ruled on
    /// 2026-12-31). The words are those of <see cref="TacSimPlanRows"/> and <see cref="TacSimPlanFoot"/>, and this puts them in their places.
    /// </summary>
    internal sealed class TacSimPlanView : ITacSimSailingView, ITacSimSailingOrders
    {
        private const float Gap = 24f, Pad = 13f, UnderCard = 10f, TitleTop = 11f, TitleLine = 20f, WordLine = 18f, Between = 6f;
        /// <summary>In the foot: over the sentences, between two, and between them and the buttons.</summary>
        private const float FootTop = 11f, FootGap = 9f, ButtonGap = 8f;
        private const float LookEverySeconds = 1f;

        private readonly TacSimHudController _hud;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimPlanRows _rows;
        private readonly TacSimPlanForm _form;
        private readonly TacSimKitList _list;
        private readonly TacSimKitPicker _wayBack;
        private readonly RectTransform _root, _card;
        private readonly Text _title, _due, _earns, _room;
        private readonly TacSimKitButton _runs, _clear, _check, _file, _drop;
        private readonly TacSimKitLine _why, _deed;
        private readonly TacSimKitLine[] _says = new TacSimKitLine[3];
        private readonly TacSimKitVerdict _verdict;
        private readonly Image _rule;
        private List<TacSimWayBackRow> _wayBackRows = new List<TacSimWayBackRow>();
        private Vector2 _size, _wayBackFor;
        private int? _showNew;
        private bool _isShown, _isDrawing;
        /// <summary>What the second press of an order does, while the list has no room for that and the foot says it.</summary>
        private string _below;
        private float _lookAt, _listTop;
        private string _drawnFor;

        internal TacSimPlanView(TacSimHudController hud, RectTransform into, Font font)
        {
            (_hud, _desk) = (hud, hud.PlanActs);
            _root = TacSimKitChoices.Root(into, "PlanView");
            TacSimPassage PassageOf(TacSimDeparting voyage) => _hud.Trade?.Passages.For(voyage);
            _rows = new TacSimPlanRows(hud, PassageOf, _desk.RowsMoved, OpenWayBack);

            _card = TacSimLogPanel.Framed(_root, "PlanCard", 5f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            Text Word(Transform on, int size, FontStyle style, Color ink)
            {
                var text = TacSimBarParts.Word(on, font, string.Empty, size, style, TextAnchor.UpperLeft, ink);
                text.horizontalOverflow = HorizontalWrapMode.Wrap;
                TacSimKitWords.OpenLines(text);
                return text;
            }
            _title = Word(_card, 14, FontStyle.Bold, TacSimPalette.Text);
            _due = Word(_card, 13, FontStyle.Normal, TacSimPalette.TextOverWorld);
            _earns = Word(_card, 13, FontStyle.Normal, TacSimPalette.TextMuted);
            _why = new TacSimKitLine(_card, font);
            _deed = new TacSimKitLine(_card, font);
            TacSimKitButton Button(Transform on, string name, float height) => new TacSimKitButton(on, name, font, _desk, height, ownLine: false, listens: false) { Fills = true };
            _runs = Button(_card, "PlanRuns", TacSimKitButton.InCard);
            _clear = Button(_card, "PlanClear", TacSimKitButton.InCard);
            _runs.OnRaised = _clear.OnRaised = true;

            _list = new TacSimKitList(TacSimBarParts.Box(_root, "PlanOrders"), font, _desk, () => _hud.AskAgainFor(TacSimSailingPage.Plan), TacSimPlanRows.Columns, TacSimKitTable.Low);
            _list.Table.MoreColumns = TacSimPlanRows.MoreColumns;
            _list.Table.MakePart = on => new TacSimKitFieldPart(on, "PlanLimit", font, TacSimPlanRows.LimitWidth, TacSimKitField.LowHeight, EditLimit);

            _rule = TacSimPanelColumn.Hairline(_root);
            for (int i = 0; i < _says.Length; i++) _says[i] = new TacSimKitLine(_root, font);
            _verdict = new TacSimKitVerdict(_root, font);
            _check = Button(_root, "PlanCheck", TacSimKitButton.Normal);
            _file = Button(_root, "PlanFile", TacSimKitButton.Normal);
            _drop = Button(_root, "PlanDrop", TacSimKitButton.Normal);
            _room = TacSimBarParts.Word(_root, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted);

            _form = new TacSimPlanForm(hud, _root, font, _desk, PassageOf, DrawAgain);
            _wayBack = new TacSimKitPicker(_root, "PlanWayBack", font, PickWayBack, hint: null);
            _desk.OnChanged += Changed;
            SetShown(false);
        }

        // ---- For the tests ------------------------------------------------------------------------------------------

        internal TacSimPlanForm Form => _form;
        internal TacSimKitList List => _list;
        internal TacSimKitPicker WayBack => _wayBack;
        internal RectTransform Root => _root;
        internal RectTransform Card => _card;
        /// <summary>Every button of the kit that stands on the page now.</summary>
        internal IEnumerable<TacSimKitButton> Buttons => _root.GetComponentsInChildren<TacSimKitTouch>(true).Select(touch => touch.On).Where(one => one != null && one.Id != null && one.Root.gameObject.activeSelf);
        /// <summary>The button of this act, such as `3:strike`, or null while it is not there.</summary>
        internal TacSimKitButton ButtonOf(string id) => Buttons.FirstOrDefault(one => one.Id == id);

        public string Words => WordsOn(_root);

        /// <summary>All words that can be read on a page, a line each, and what is typed in its fields.</summary>
        internal static string WordsOn(Transform page)
        {
            var words = new List<string>();
            void Read(Transform part)
            {
                if (!part.gameObject.activeSelf) return;
                if (part.GetComponent<InputField>() is { } input && input != null && input.text.Length > 0)
                {
                    words.Add(input.text);
                    return;
                }
                if (part.GetComponent<Text>() is { } text && text != null && !string.IsNullOrEmpty(text.text)) words.Add(text.text.Replace('\u00a0', ' '));
                for (int i = 0; i < part.childCount; i++) Read(part.GetChild(i));
            }
            for (int i = 0; i < page.childCount; i++) Read(page.GetChild(i));
            return string.Join("\n", words);
        }

        // ---- As a page ----------------------------------------------------------------------------------------------

        public void SetShown(bool on)
        {
            _isShown = on;
            if (!on)
            {
                _form.Leave();
                _wayBack.Leave();
            }
            TacSimKitWords.Switch(_root, on);
        }

        public void Reset()
        {
            _desk.Forget();
            _form.Reset();
            _wayBack.Leave();
            _showNew = null;
            _list.ToTop();
        }

        public bool Leaves() => _form.Leave() | _wayBack.Leave();

        public void ShowNew(int first) => _showNew = first;

        /// <summary>An hour passes and a ship docks without a press. An answer of the server draws the page by itself.</summary>
        public void Follow()
        {
            if (!_isShown || _hud.Trade == null || _size.x <= 0f) return;
            if (Time.unscaledTime < _lookAt) return;
            _lookAt = Time.unscaledTime + LookEverySeconds;
            if (Standing != _drawnFor) DrawAgain();
        }

        /// <summary>What the clock and the ship change by themselves. Each minute the figures are read anew, or nobody would ask for them any more.</summary>
        private string Standing => $"{TacSimOwnTime.Now / 60L} {_hud.ShipStop} {_hud.PlanDraft.HasPast} {_hud.PlanDraft.IsOut} {_hud.WhyNothingGoes} {_form.Made().Why}";

        private void Changed()
        {
            if (_root == null) _desk.OnChanged -= Changed;
            else DrawAgain();
        }

        private void DrawAgain()
        {
            if (_isShown && !_isDrawing) _hud.Sailing.Draw();
        }

        // ---- Drawing ------------------------------------------------------------------------------------------------

        public void Draw(Vector2 size)
        {
            if (_hud.Trade == null || _isDrawing) return;
            _isDrawing = true;
            try
            {
                _size = size;
                TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
                float left = size.x - TacSimPlanForm.Wide - Gap, top = DrawCard(left);
                _wayBackRows = TacSimWayBack.Of(_hud);
                if (_wayBackRows.Count == 0) _wayBack.Leave();
                _listTop = top;
                DrawOrders(top, left, size.y);
                _form.Draw(left + Gap, size);
                if (_wayBack.IsOpen && _wayBackFor != size) _wayBack.StandAt(WayBackAt, new Rect(0f, 0f, size.x, size.y));
                _wayBackFor = size;
                _drawnFor = Standing;
            }
            finally
            {
                _isDrawing = false;
            }
        }

        /// <summary>
        /// The list down to the foot, and the foot. What the second press does can lie under the lower edge of the list, while the button over it
        /// reads Confirm already. A scroll would move that button away from the mouse, and a foot that grows could cover it. So the foot says that
        /// sentence then, in the place of what it says else.
        /// </summary>
        private void DrawOrders(float top, float width, float height)
        {
            float usual = DrawFoot(width, height, null);
            string says = _below;
            for (int i = 0; i < 3; i++)
            {
                _below = says;
                // It gets no larger either: one that is scrolled to its end would move.
                float foot = says == null ? usual : Mathf.Min(usual, DrawFoot(width, height, says));
                _list.Place(0f, top, width, Mathf.Max(0f, foot - top));
                DrawList();
                says = _list.Deed is { } deed && deed.Needs > usual - top ? deed.Says : null;
                if (says == _below) return;
                if (says == null) DrawFoot(width, height, null);
            }
        }

        /// <returns>Where the list begins.</returns>
        private float DrawCard(float width)
        {
            var plan = _hud.SailingPlan;
            bool any = _hud.HullsView.State == PortSectionState.Data && plan.Title.Length > 0;
            TacSimKitWords.Switch(_card, any);
            if (!any) return 0f;
            var acts = TacSimPlanActs.OfPlan(plan);
            TacSimAct runs = acts.Find(act => act.Id != TacSimPlanActs.ClearId), clear = acts.Find(act => act.Id == TacSimPlanActs.ClearId);
            float right = width - Pad, inner = width - 2f * Pad;
            void Put(TacSimKitButton button, TacSimAct act)
            {
                // One width for Pause, Resume and Confirm, so that nothing beside it moves.
                float wide = act == null ? 0f : Mathf.Max(button.WidthFor(act), act.Id == TacSimPlanActs.PauseId ? button.WidthFor(new TacSimAct { Label = "Resume", Names = string.Empty }) : 0f);
                button.Show(act, wide);
                if (act == null) return;
                button.Root.anchoredPosition = new Vector2(right - wide, -TitleTop);
                right -= wide + Between;
            }
            Put(_clear, clear);
            Put(_runs, runs);
            float words = right - Pad - (acts.Count > 0 ? 10f - Between : 0f), y = TitleTop;
            float Say(Text text, string says, float x, float room, float line)
            {
                bool has = !string.IsNullOrEmpty(says);
                TacSimKitWords.Switch(text, has);
                if (!has) return 0f;
                float high = line * TacSimKitWords.Lines(text, says, room);
                TacSimPanelColumn.Stand(text.rectTransform, x, y, room, high);
                return high;
            }
            y += Say(_title, plan.Title, Pad, words, TitleLine);
            string earns = TacSimPlanFigures.PlanProfit(_hud.Trade, plan);
            if (plan.NextDue.Length > 0 || earns.Length > 0) y += 2f;
            (_due.text, _earns.text) = (plan.NextDue, earns);
            float due = Mathf.Ceil(_due.preferredWidth), space = 5f;
            bool isBeside = plan.NextDue.Length > 0 && earns.Length > 0 && due + space + Mathf.Ceil(_earns.preferredWidth) <= words;
            float dueHigh = Say(_due, plan.NextDue, Pad, isBeside ? due : words, WordLine);
            if (isBeside) Say(_earns, earns, Pad + due + space, words - due - space, WordLine);
            y += dueHigh;
            if (!isBeside) y += Say(_earns, earns, Pad, words, WordLine);
            y = Mathf.Max(y, TitleTop + (acts.Count > 0 ? TacSimKitButton.InCard : 0f));

            y = Under(_why, plan.StandsStill?.Why, plan.StandsStill?.Tone ?? TacSimKitLine.Tone.Quiet, y, inner);
            var armed = new[] { _runs, _clear }.FirstOrDefault(button => button.State == TacSimKitState.Armed);
            // Why one of them is off, when it is not for the reason that the foot says for all.
            string off = armed != null ? armed.Line : acts.Select(act => act.Reason).FirstOrDefault(reason => !string.IsNullOrEmpty(reason));
            y = Under(_deed, off, armed != null ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Reason, y, inner);
            float all = y + TitleTop + 1f;
            TacSimPanelColumn.Stand(_card, 0f, 0f, width, all);
            return all + UnderCard;
        }

        private static float Under(TacSimKitLine line, string says, TacSimKitLine.Tone tone, float y, float width)
        {
            float high = line.Show(says, tone, width);
            if (high <= 0f) return y;
            line.Root.anchoredPosition = new Vector2(Pad, -y - 8f);
            return y + 8f + high;
        }

        /// <summary>It stands at the lower edge, and what grows in it takes from the list.</summary>
        /// <param name="deed">What the second press of an order in the list does, in the place of its own words. Null for those.</param>
        /// <returns>Where it begins.</returns>
        private float DrawFoot(float width, float height, string deed)
        {
            var foot = TacSimPlanFoot.Of(_hud.PlanDraft, _hud.SailingPlan, _hud.PlanAhead, _desk.RowsMoved);
            // Without a connection the list says so over its rows, as every list does.
            string offline = _hud.WhyNothingGoes;
            var lines = foot.Lines.Where(line => line.Words != offline).ToList();
            if (deed != null)
            {
                lines = new List<(string Words, TacSimKitLine.Tone Tone)> { (deed, TacSimKitLine.Tone.Deed) };
                if (foot.Check == null) foot.Room = string.Empty;
            }
            bool acts = foot.Check != null;
            float room = acts ? TacSimKitButton.Normal : foot.Room.Length > 0 ? 20f : 0f, y = height - room, x = 0f;
            foreach (var (button, act) in new[] { (_check, foot.Check), (_file, foot.File), (_drop, foot.Drop) })
            {
                // `File all 16` and `Sent` in one width.
                float wide = act == null ? 0f : Mathf.Max(button.WidthFor(act), button == _file ? button.WidthFor(new TacSimAct { Label = act.OutWords }) : 0f);
                button.Show(act, wide);
                if (act == null) continue;
                button.Root.anchoredPosition = new Vector2(x, -y);
                x += wide + ButtonGap;
            }
            _room.text = foot.Room;
            TacSimPanelColumn.Stand(_room.rectTransform, x, y, Mathf.Max(0f, width - x), room);
            for (int i = _says.Length - 1; i >= 0; i--)
            {
                float high = _says[i].Show(i < lines.Count ? lines[i].Words : null, i < lines.Count ? lines[i].Tone : TacSimKitLine.Tone.Quiet, width);
                if (high <= 0f) continue;
                y -= (deed != null && y >= height ? 0f : FootGap) + high;
                _says[i].Root.anchoredPosition = new Vector2(0f, -y);
            }
            float verdict = _verdict.Show(foot.Verdict, width);
            if (verdict > 0f)
            {
                y -= FootGap + verdict;
                _verdict.Root.anchoredPosition = new Vector2(0f, -y);
            }
            bool any = y < height;
            TacSimKitWords.Switch(_rule, any);
            if (!any) return height;
            y -= FootTop;
            TacSimPanelColumn.Stand(_rule.rectTransform, 0f, y - 1f, width, 1f);
            return y - 1f;
        }

        private void DrawList()
        {
            var view = _hud.HullsView;
            // Orders can come before the plan was read. They stand there all the same, and the foot says what is missing.
            bool isRead = view.State == PortSectionState.Data;
            var rows = isRead || _hud.PlanDraft.IsOpen ? _rows.All(_wayBackRows) : new List<TacSimKitTableRow>();
            _list.Draw(isRead || rows.Count == 0 ? view : OnlyNew, rows, "No order is filed.");
            if (!(_showNew is int first)) return;
            _showNew = null;
            _list.Show(TacSimPlanActs.KeyOfNew(_hud.PlanDraft.Orders.Count - 1));
            _list.Show(TacSimPlanActs.KeyOfNew(first));
        }

        private static readonly PortSectionView OnlyNew = new PortSectionView(PortSectionState.Data, Core.JsonNode.NewObject(), Core.JsonNode.NewObject());

        // ---- What the player does -----------------------------------------------------------------------------------

        private void EditLimit(string key, string words)
        {
            for (int i = 0; i < _hud.PlanDraft.Orders.Count; i++)
                if (TacSimPlanActs.KeyOfNew(i) == key) _hud.PlanDraft.SetLimit(i, words);
        }

        private const float WayBackWide = 356f;
        private Vector2 WayBackAt => new Vector2(_size.x - TacSimPlanForm.Wide - Gap - TacSimKitTable.Side - WayBackWide,
            _listTop + _list.Needs - _list.ContentHeight + (_list.Table.TopOf(TacSimPlanRows.ToFile) ?? 0f) + TacSimKitTable.GroupHeight - _list.Down);

        /// <summary>Opens the list under its button, with both right ends over each other.</summary>
        private void OpenWayBack()
        {
            if (_list.Table.TopOf(TacSimPlanRows.ToFile) == null) return;
            _wayBack.Open(WayBackAt, WayBackWide, new Rect(0f, 0f, _size.x, _size.y), new[]
            {
                new TacSimKitPickGroup
                {
                    Head = TacSimWayBack.HeadOf(_hud),
                    Rows = _wayBackRows.ConvertAll(row => new TacSimKitPick { Id = row.Good, Words = row.Name, Second = row.Prices, Figure = row.Gain, Ink = TacSimKitInk.Gain }),
                },
            }, null);
        }

        private void PickWayBack(string good)
        {
            // Worked out once more, since the plan and the bulletin can be others than when the list was opened.
            if (TacSimWayBack.Of(_hud).Find(row => row.Good == good) is { } row) _hud.AddToPlan(row.Label, row.Orders);
        }
    }
}
