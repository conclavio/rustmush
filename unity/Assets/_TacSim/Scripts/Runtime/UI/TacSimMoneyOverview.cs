using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;
using static TacSim.UI.TacSimMoneyState;

namespace TacSim.UI
{
    /// <summary>
    /// The overview of the money (board 10a-1): on top the card of the player's own account with what is set aside on it, and under it one list with the other
    /// accounts and what waits for the player, each with its act. A charge that pays itself is a quiet line on the card. All else stands in its section.
    /// </summary>
    internal sealed class TacSimMoneyOverview : TacSimMoneyPage
    {
        internal const string PageName = "MoneyOverview", CardName = "MoneyCard", ListName = "MoneyNeeds", ButtonName = "MoneyCard_", PayId = "money:pay", AsideId = "money:aside", NoCredits = "No credit account open", NoSpending = "You have no account that you may pay from.", UnknownHold = "What for is unknown.";
        /// <summary>The height of the card, and how much a charge at its lower edge adds. Most holds are shown there, and the rest is in the accounts.</summary>
        internal const float CardHigh = 192f;
        internal const int MostHolds = 3;
        private const float Pad = 16f, Left = 300f, RuleAt = Pad + Left + 18f, HoldsAt = RuleAt + 18f, AmountWide = 84f, HoldRow = 30f, LabelHigh = 14f, UnderLabel = 8f, FigureHigh = 38f, LineHigh = 24f, OverButtons = 10f, NoneHigh = 52f, ChargeLine = 16f, UnderMore = 22f, OverCharge = 7f;

        private readonly RectTransform _card;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitList _list;
        private readonly TacSimKitButton _pay, _aside;

        internal TacSimMoneyOverview(TacSimHudController hud, TacSimDeskTab tab, TacSimMoneyState state, Font font) : base(hud, tab, state, font, PageName)
        {
            _card = TacSimLogPanel.Framed(Root, CardName, 5f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            _pen = new TacSimPagePen(_card, font);
            TacSimKitButton Make(string id) => new TacSimKitButton(_card, ButtonName + id, font, tab.Acts, TacSimKitButton.InCard, ownLine: false, listens: false) { OnRaised = true };
            (_pay, _aside) = (Make(PayId), Make(AsideId));
            _list = ListOf(ListName, TacSimMoneyRows.WithKind);
        }

        internal TacSimKitList List => _list;
        internal RectTransform Card => _card;
        internal string CardWords => _card.gameObject.activeSelf ? string.Join("\n", _pen.Says) : string.Empty;

        public override string Title => "Overview";

        public override void Reset()
        {
            base.Reset();
            _list.ToTop();
        }

        protected override void DrawPage(TacSimMoneyLook look, Vector2 size)
        {
            var view = State.Worst(Accounts, Approvals, Holds, Debts, Contracts);
            bool stands = view.Data != null && look.View(Accounts).Data != null;
            TacSimKitWords.Switch(_card, stands);
            float y = stands ? DrawCard(look, size.x) + Gap : 0f;
            _list.Place(0f, y, size.x, size.y - y);
            _list.Draw(Alone(view), stands ? TacSimMoneyRows.Overview(look) : null, string.Empty);
        }

        /// <returns>How high the card is.</returns>
        private float DrawCard(TacSimMoneyLook look, float width)
        {
            var own = TacSimMoneyRows.OwnAccount(look.Of(Accounts));
            _pen.Begin();
            float high = own == null ? DrawNone() : DrawOwn(own, look, width);
            _pen.End();
            TacSimPanelColumn.Stand(_card, 0f, 0f, width, high);
            return high;
        }

        private float DrawNone()
        {
            _pen.Text(NoCredits, Pad, Pad + 1f, Left);
            _pay.Show(null);
            _aside.Show(null);
            return NoneHigh;
        }

        private float DrawOwn(Core.JsonNode own, TacSimMoneyLook look, float width)
        {
            float y = Pad;
            _pen.Label("Your account", Pad, y);
            y += LabelHigh + UnderLabel;
            string free = TacSimMoneyWords.Amount(own, "available");
            _pen.Text(free, Pad, y, Left, 30, TacSimFace.Readout, TacSimPalette.Green, FigureHigh);
            _pen.Text("to spend", Pad + _pen.WidthOf(free, 30, TacSimFace.Readout) + 10f, y + 15f, 80f, ink: TacSimPalette.TextSecondary);
            y += FigureHigh;
            foreach (var (label, field) in new[] { ("Set aside", "held"), ("In all", "posted") })
            {
                _pen.Text(TacSimMoneyWords.Amount(own, field), 0f, y + 3f, 0f, 13, TacSimFace.Number, rightEnd: Pad + Left, joins: label);
                _pen.Text(label, Pad, y + 3f, Left / 2f, ink: TacSimPalette.TextMuted, says: false);
                y += LineHigh;
            }
            y += OverButtons;
            bool may = TacSimPayActs.From(look.Of(Accounts)).Count > 0;
            TacSimAct Opens(string id, string label, string form) => new TacSimAct { Id = id, Label = label, Local = may ? () => Hud.OpenMoney(TacSimMoneySection.Accounts, form) : (System.Action)null, Reason = may ? null : NoSpending };
            float x = Pad;
            foreach (var (button, act) in new[] { (_pay, Opens(PayId, "Pay", TacSimMoneyState.PayId)), (_aside, Opens(AsideId, "Set aside", TacSimMoneyState.AsideId)) })
            {
                float wide = button.WidthFor(act);
                button.Show(act, wide);
                button.LayOut(wide);
                button.Root.anchoredPosition = new Vector2(x, -y);
                x += wide + 8f;
            }
            if (!may) _pen.Text(NoSpending, x + 4f, y + 2f, Pad + Left - x - 4f, 12, ink: TacSimPalette.TextMuted, line: 16f);
            DrawHolds(own, look, width);
            _pen.Box(RuleAt, Pad - 4f, 1f, CardHigh - 2f * Pad + 8f, TacSimPalette.Hairline);
            return CardHigh + DrawCharge(own, look, width);
        }

        private void DrawHolds(Core.JsonNode own, TacSimMoneyLook look, float width)
        {
            float y = Pad, room = width - Pad - HoldsAt;
            _pen.Label("Set aside, and what for", HoldsAt, y);
            y += LabelHigh + UnderLabel;
            var holds = look.View(Holds).Data?["rows"].AsArray() == null ? null : TacSimMoneyRows.HoldsOn(look.Of(Holds), TacSimMoneyRows.Id(own));
            if (holds == null || holds.Count == 0)
            {
                // A list that did not come whole says nothing of what is missing, and the account itself can tell that something is set aside.
                string left = string.Join(" ", TacSimMoneyRows.LeftOutOf(look.View(Holds).Data)), none = own["held_minor"].IsNumber && own.Long("held_minor") != 0L ? UnknownHold : TacSimMoneyRows.NoHold;
                _pen.Text(holds == null && left.Length == 0 ? TacSimFeedWords.UnknownList : left.Length > 0 ? left : none, HoldsAt, y + 2f, room, ink: TacSimPalette.TextSecondary);
                return;
            }
            foreach (var row in holds.Take(MostHolds))
            {
                string amount = TacSimMoneyWords.Amount(row, "amount"), what = TacSimMoneyRows.WhatFor(row, look);
                _pen.Text(amount, 0f, y + 6f, 0f, 13, TacSimFace.Number, rightEnd: HoldsAt + AmountWide, joins: what);
                float from = HoldsAt + AmountWide + 10f, left = width - Pad - from;
                // The accounts have all of a long one.
                _pen.Text(TacSimKitWords.Cut(what, left, words => _pen.WidthOf(words)), from, y + 6f, left, says: false);
                y += HoldRow;
                _pen.Hairline(HoldsAt, y - 1f, room);
            }
            int more = holds.Count - MostHolds;
            if (more > 0 || TacSimFeedWords.CutLine(look.Of(Holds)) != null)
            {
                string words = more > 0 && TacSimFeedWords.CutLine(look.Of(Holds)) == null ? $"{more} more" : "There are more";
                _pen.Link(words, HoldsAt + _pen.WidthOf(words, face: TacSimFace.Strong), y + 6f, () => Hud.OpenMoney(TacSimMoneySection.Accounts));
                y += UnderMore;
            }
            if (look.Of(Holds).Bool("record_unreadable")) _pen.Text(TacSimMoneyRows.NotAllRead, HoldsAt, y + 6f, room, 12, ink: TacSimPalette.TextMuted, line: ChargeLine);
        }

        /// <summary>The next charge that the server takes by itself, over the whole width of the card.</summary>
        /// <returns>How much higher the card is for it.</returns>
        private float DrawCharge(Core.JsonNode own, TacSimMoneyLook look, float width)
        {
            if (!(TacSimMoneyRows.TakenByItself(look, TacSimMoneyRows.Id(own)) is { } says)) return 0f;
            const string link = "Debts";
            float y = CardHigh - 6f, room = width - 2f * Pad - _pen.WidthOf(link, face: TacSimFace.Strong) - 16f;
            _pen.Hairline(Pad, y, width - 2f * Pad);
            y += OverCharge;
            _pen.Link(link, width - Pad, y - 1f, () => Hud.OpenMoney(TacSimMoneySection.Debts));
            float high = _pen.Text(says, Pad, y, room, 12, ink: TacSimPalette.TextMuted, line: ChargeLine);
            return y + high + OverCharge - CardHigh;
        }
    }
}
