using System;
using System.Collections.Generic;
using UnityEngine;
using static TacSim.UI.TacSimMoneyState;

namespace TacSim.UI
{
    /// <summary>The vaults of the player with what lies in them, and the cargo of a lost ship (board 10a-4). A press on a row opens it.</summary>
    internal sealed class TacSimVaultsView : TacSimMoneyPage
    {
        internal const string PageName = "MoneyVaults", ListName = "VaultList", MenuName = "VaultInto";

        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private readonly HashSet<string> _open = new HashSet<string>();

        internal TacSimVaultsView(TacSimHudController hud, TacSimDeskTab tab, TacSimMoneyState state, Font font) : base(hud, tab, state, font, PageName)
        {
            _list = ListOf(ListName, TacSimThingRows.Columns);
            Menu = new TacSimWhereMenu(tab.Host.Lists, MenuName, font, tab.Acts, state.Look);
        }

        internal TacSimKitList List => _list;
        internal TacSimWhereMenu Menu { get; }
        public override string Title => "Vaults";

        internal void Turn(string key)
        {
            if (!_open.Remove(key)) _open.Add(key);
            Tab.Acts.RowsMoved();
            Redraw();
        }

        /// <summary>The goods stand where they can be moved, sold or collected.</summary>
        private void Leads(string word)
        {
            switch (word)
            {
                case "Cargo":
                    Hud.OpenCargoWindow();
                    break;
                case "Your orders":
                    Hud.OpenWorks(TacSimWorksSection.Orders);
                    break;
                default:
                    Hud.OpenPrices(TacSimPricesSection.Lots);
                    break;
            }
        }

        public override void Follow() => Menu.Follow();
        public override bool Leaves() => Menu.Leave();

        public override void Reset()
        {
            base.Reset();
            _open.Clear();
            _list.ToTop();
        }

        protected override void DrawPage(TacSimMoneyLook look, Vector2 size)
        {
            var view = look.View(Vaults);
            look.Choose = button =>
            {
                Menu.Toggle(button);
                Redraw();
            };
            _list.Place(0f, 0f, size.x, size.y);
            _list.Draw(Alone(view), view.Data?["rows"].AsArray() == null ? null : TacSimThingRows.VaultsAndCargo(look, _open.Contains, Turn, Leads), string.Empty);
            _armed.Look(_list, size.y);
            Menu.Stand(_list, Vector2.zero, size);
        }
    }
}
