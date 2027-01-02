using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;
using static TacSim.UI.TacSimMoneyState;

namespace TacSim.UI
{
    /// <summary>
    /// The things of the player and the loans of ships and rigs (board 10a-4) in one list, and at the lower edge three buttons, each of which opens its form
    /// over them. A press on a thing opens its row with all that is told of it.
    /// </summary>
    internal sealed class TacSimThingsView : TacSimMoneyPage
    {
        internal const string PageName = "MoneyThings", ListName = "ThingList", MenuName = "ThingInto", ButtonName = "ThingForm_";
        private static readonly (TacSimLendForm Form, string Id, string Label)[] Forms = { (TacSimLendForm.Thing, "form:thing", "Lend a thing"), (TacSimLendForm.Unit, "form:unit", "Lend a ship or a rig"), (TacSimLendForm.Check, "form:check", "Check access") };

        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private readonly HashSet<string> _open = new HashSet<string>();
        private readonly TacSimKitButton[] _buttons;

        internal TacSimThingsView(TacSimHudController hud, TacSimDeskTab tab, TacSimMoneyState state, Font font) : base(hud, tab, state, font, PageName)
        {
            _list = ListOf(ListName, TacSimThingRows.Columns);
            _buttons = Forms.Select(one => new TacSimKitButton(Root, ButtonName + one.Form, font, tab.Acts, TacSimKitButton.InCard, ownLine: false, listens: false)).ToArray();
            Card = new TacSimLendCard(Root, tab, font, () => hud.PeopleHere, Redraw);
            Menu = new TacSimWhereMenu(tab.Host.Lists, MenuName, font, tab.Acts, state.Look);
        }

        internal TacSimKitList List => _list;
        internal TacSimLendCard Card { get; }
        internal TacSimWhereMenu Menu { get; }
        public override string Title => "Things and loans";
        public override string Line => "a loan is a right to use something, and no money";

        internal void Turn(string key)
        {
            if (!_open.Remove(key)) _open.Add(key);
            Tab.Acts.RowsMoved();
            Redraw();
        }

        internal void OpenForm(TacSimLendForm form, string what = null)
        {
            Card.Turn(form, what);
            State.WantsPeople = Card.WantsPeople;
            Redraw();
        }

        public override void SetShown(bool on)
        {
            State.WantsPeople = on && Card.WantsPeople;
            base.SetShown(on);
        }

        public override void Follow()
        {
            Card.Follow();
            Menu.Follow();
        }

        /// <summary>A list closes first, and then the form.</summary>
        public override bool Leaves()
        {
            if (Card.Leave() | Menu.Leave()) return true;
            if (!IsShown || Card.Form == TacSimLendForm.None) return false;
            OpenForm(Card.Form);
            return true;
        }

        public override void Reset()
        {
            Card.Forget();
            base.Reset();
            _open.Clear();
            _list.ToTop();
        }

        protected override void DrawPage(TacSimMoneyLook look, Vector2 size)
        {
            // The loans come with another feed, and say for themselves that they are not here.
            var view = look.View(Assets);
            bool stands = view.Data != null;
            look.Choose = button =>
            {
                Menu.Toggle(button);
                Redraw();
            };
            float foot = size.y;
            if (stands) foot -= DrawButtons(size.y) + Gap;
            else
            {
                foreach (var button in _buttons) button.Show(null);
                Card.Hide();
            }
            float form = stands ? Card.Draw(look, size.x, foot, size) : 0f;
            if (form > 0f) foot -= form + Gap;
            _list.Place(0f, 0f, size.x, foot);
            _list.Draw(Alone(view), view.Data?["rows"].AsArray() == null ? null : TacSimThingRows.Things(look, _open.Contains, Turn, id => OpenForm(TacSimLendForm.Thing, id)), string.Empty);
            _armed.Look(_list, foot);
            Menu.Stand(_list, Vector2.zero, size);
        }

        private float DrawButtons(float foot)
        {
            float x = 0f;
            for (int i = 0; i < Forms.Length; i++)
            {
                var (form, id, label) = Forms[i];
                var act = new TacSimAct { Id = id, Label = label, Local = () => OpenForm(form) };
                float wide = _buttons[i].WidthFor(act);
                _buttons[i].Show(act, wide);
                _buttons[i].LayOut(wide);
                _buttons[i].Focused = Card.Form == form;
                _buttons[i].Root.anchoredPosition = new Vector2(x, -(foot - TacSimKitButton.InCard));
                x += wide + 8f;
            }
            return TacSimKitButton.InCard;
        }
    }
}
