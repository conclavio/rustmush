using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The hulls in salvage with what can be done about each claim, and the restored ones for sale (board 11-4), and at the lower edge the buttons of the forms,
    /// each of which opens over them. What the rows say is in <see cref="TacSimSalvageRows"/>.
    /// </summary>
    internal sealed class TacSimSalvageView : TacSimJobsPage
    {
        internal const string PageName = "JobsSalvage", ListName = "SalvageList", ButtonName = "SalvageForm_";
        private const float Gap = 8f;
        private static readonly (TacSimJobsForm Form, string Id, string Label)[] Forms = { (TacSimJobsForm.Authorize, "form:authorize", "Authorize"), (TacSimJobsForm.Retrieval, "form:retrieval", "Post a retrieval"), (TacSimJobsForm.Evidence, "form:evidence", "Hand over evidence") };

        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private readonly TacSimKitButton[] _buttons;
        private readonly TacSimSalvageRows.Contests _contests = new TacSimSalvageRows.Contests();

        internal TacSimSalvageView(TacSimHudController hud, TacSimDeskTab tab, TacSimJobsState state, Font font) : base(hud, tab, state, font, PageName)
        {
            _list = ListOf(ListName, TacSimSalvageRows.Columns);
            _list.Table.MoreColumns = new[] { TacSimSalvageRows.GroundColumns };
            _buttons = Forms.Select(one => new TacSimKitButton(Root, ButtonName + one.Form, font, tab.Acts, TacSimKitButton.InCard, ownLine: false, listens: false)).ToArray();
            Card = new TacSimSalvageForm(Root, hud, tab, state, font, Redraw);
            (_contests.Turn, _contests.Pick) = (TurnContest, PickGround);
        }

        internal TacSimKitList List => _list;
        internal TacSimSalvageForm Card { get; }
        public override string Title => TacSimJobsSections.NameOf(TacSimJobsSection.Salvage);
        public override string Line => "claims, and hulls that a recovery house has restored";

        // ---- What the player does ---------------------------------------------------------------------------------------

        /// <summary>Opens the grounds of a contest under this hull, or closes them.</summary>
        internal void TurnContest(string hull)
        {
            (_contests.Open, _contests.Ground) = (_contests.Open == hull ? null : hull, null);
            Tab.Refusals.Turned("hull:");
            Tab.Acts.Disarm();
            Tab.Acts.RowsMoved();
            Redraw();
        }

        /// <summary>Another ground is another act.</summary>
        internal void PickGround(string word)
        {
            _contests.Ground = word;
            Tab.Refusals.Turned($"hull:{_contests.Open}:contest");
            Tab.Acts.Disarm();
            Redraw();
        }

        internal void OpenForm(TacSimJobsForm form)
        {
            Card.Turn(form);
            Tab.Refusals.Turned("salvage:");
            NoteForm();
            Redraw();
        }

        private void NoteForm() => State.Form = IsShown ? Card.Form : TacSimJobsForm.None;

        // ---- As a page --------------------------------------------------------------------------------------------------

        public override void SetShown(bool on)
        {
            if (!on) Tab.Refusals.Turned("hull:", "salvage:");
            base.SetShown(on);
            // The other page with a form can have set its own already.
            if (on || State.Form != TacSimJobsForm.Haul && State.Form != TacSimJobsForm.Escort) NoteForm();
        }

        public override void Follow() => Card.Follow();

        /// <summary>A list closes first, then the form, and then the grounds of a contest.</summary>
        public override bool Leaves()
        {
            if (Card.Leave()) return true;
            if (!IsShown) return false;
            if (Card.Form != TacSimJobsForm.None) OpenForm(Card.Form);
            else if (_contests.Open != null) TurnContest(_contests.Open);
            else return false;
            return true;
        }

        public override void Reset()
        {
            Card.Forget();
            (_contests.Open, _contests.Ground) = (null, null);
            base.Reset();
            _list.ToTop();
        }

        protected override void DrawPage(Vector2 size)
        {
            // One question has both lists, so they come and fail together.
            var view = State.Salvage;
            var custody = view.Data?["custody"];
            var look = LookOn(view);
            look.Wire = act => act.Local != null ? act : State.Wire(act, () => State.Salvage, TacSimJobsSection.Salvage);
            Counts = TacSimSalvageRows.Counts(custody, look);
            bool has = view.Data != null, hasEvidence = TacSimFeedWords.Rows(custody).Exists(TacSimSalvageRows.HasEvidence);
            // The evidence was handed over, or the claim has ended.
            if (has && !hasEvidence && Card.Form == TacSimJobsForm.Evidence)
            {
                Card.Forget();
                NoteForm();
            }
            float foot = size.y;
            if (has) foot -= DrawButtons(size.y, hasEvidence) + Gap;
            else
            {
                foreach (var button in _buttons) button.Show(null);
                Card.Hide();
            }
            float form = has ? Card.Draw(size.x, foot, size) : 0f;
            if (form > 0f) foot -= form + Gap;
            _list.Place(0f, 0f, size.x, foot);
            _list.Draw(Alone(view), has ? TacSimSalvageRows.Of(custody, State.UsedHulls.Data, look, _contests) : null, string.Empty);
            _armed.Look(_list, foot);
        }

        /// <summary>The form for evidence is there only for a hull that the player holds some of.</summary>
        private float DrawButtons(float foot, bool hasEvidence)
        {
            float x = 0f;
            for (int i = 0; i < Forms.Length; i++)
            {
                var (form, id, label) = Forms[i];
                if (form == TacSimJobsForm.Evidence && !hasEvidence)
                {
                    _buttons[i].Show(null);
                    continue;
                }
                var act = new TacSimAct { Id = id, Label = label, Local = () => OpenForm(form) };
                float wide = _buttons[i].WidthFor(act);
                _buttons[i].Show(act, wide);
                _buttons[i].LayOut(wide);
                _buttons[i].Focused = Card.Form == form;
                _buttons[i].Root.anchoredPosition = new Vector2(x, -(foot - TacSimKitButton.InCard));
                x += wide + Gap;
            }
            return TacSimKitButton.InCard;
        }
    }
}
