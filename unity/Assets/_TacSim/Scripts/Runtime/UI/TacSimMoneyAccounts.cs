using UnityEngine;
using static TacSim.UI.TacSimMoneyState;

namespace TacSim.UI
{
    /// <summary>The accounts (board 10a-3): at the left the accounts and what is set aside, and beside them the form to pay or to set money aside.</summary>
    internal sealed class TacSimMoneyAccounts : TacSimMoneyPage
    {
        internal const string PageName = "MoneyAccounts", ListName = "AccountList", MenuName = "MoneyInto";
        internal const float ListWide = 330f, FormAt = ListWide + BetweenColumns;

        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();

        internal TacSimMoneyAccounts(TacSimHudController hud, TacSimDeskTab tab, TacSimMoneyState state, Font font) : base(hud, tab, state, font, PageName)
        {
            _list = ListOf(ListName, TacSimMoneyRows.Narrow);
            _list.Table.MoreColumns = new[] { TacSimMoneyRows.Held };
            Form = new TacSimPayForm(Root, tab, state, font, Redraw) { People = () => hud.PeopleHere };
            Menu = new TacSimWhereMenu(tab.Host.Lists, MenuName, font, tab.Acts, state.Look);
        }

        internal TacSimKitList List => _list;
        internal TacSimPayForm Form { get; }
        internal TacSimWhereMenu Menu { get; }
        public override string Title => "Accounts";

        public override void SetShown(bool on)
        {
            if (!on) (State.WantsPeople, State.WantsThings) = (false, false);
            base.SetShown(on);
        }

        public override void Follow()
        {
            Form.Follow();
            Menu.Follow();
        }

        public override bool Leaves() => Form.Leave() | Menu.Leave();

        public override void Reset()
        {
            base.Reset();
            Form.Reset();
            _list.ToTop();
        }

        protected override void DrawPage(TacSimMoneyLook look, Vector2 size)
        {
            var view = State.Worst(Accounts, Holds);
            bool stands = view.Data != null && look.View(Accounts).Data != null;
            _list.Place(0f, 0f, stands ? ListWide : size.x, size.y);
            look.Choose = button =>
            {
                Menu.Toggle(button);
                Redraw();
            };
            _list.Draw(Alone(view), stands ? TacSimMoneyRows.AccountsAndHolds(look) : null, string.Empty);
            _armed.Look(_list, size.y);
            Menu.Stand(_list, Vector2.zero, size);
            if (stands) Form.Draw(look, new Vector2(FormAt, 0f), size.x - FormAt, size);
            else Form.Hide();
        }
    }
}
