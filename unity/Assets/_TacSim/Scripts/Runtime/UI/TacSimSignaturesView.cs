using UnityEngine;
using static TacSim.UI.TacSimMoneyState;

namespace TacSim.UI
{
    /// <summary>A section of the money that is one list over the whole page: the payments that wait for a signature, or the debts.</summary>
    internal sealed class TacSimSignaturesView : TacSimMoneyPage
    {
        private readonly bool _ofDebts;
        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();

        /// <param name="ofDebts">The debts, and else the signatures.</param>
        internal TacSimSignaturesView(TacSimHudController hud, TacSimDeskTab tab, TacSimMoneyState state, Font font, bool ofDebts) : base(hud, tab, state, font, ofDebts ? "MoneyDebts" : "MoneySignatures")
        {
            _ofDebts = ofDebts;
            _list = ListOf(ofDebts ? "DebtList" : "SignatureList", TacSimMoneyRows.Alone);
        }

        internal TacSimKitList List => _list;
        public override string Title => _ofDebts ? "Debts" : "Signatures";
        public override string Line => _ofDebts ? null : "the soonest to lapse first, and behind them those that you have signed";

        public override void Reset()
        {
            base.Reset();
            _list.ToTop();
        }

        protected override void DrawPage(TacSimMoneyLook look, Vector2 size)
        {
            string section = _ofDebts ? Debts : Approvals;
            var view = look.View(section);
            var rows = view.Data?["rows"].AsArray() == null ? null : _ofDebts ? TacSimMoneyRows.DebtGroups(look) : TacSimMoneyRows.Signatures(look);
            _list.Place(0f, 0f, size.x, size.y);
            _list.Draw(Alone(view), rows, _ofDebts ? TacSimMoneyRows.NoDebts : TacSimMoneyRows.NoSignature);
            _armed.Look(_list, size.y);
        }
    }
}
