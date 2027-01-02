using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>The acts of the three forms under the salvage: to let somebody recover a hull, to post a job that brings one in, and to hand evidence over.</summary>
    internal static class TacSimSalvageActs
    {
        internal const string AuthorizeId = "salvage:authorize", QuoteId = "salvage:quote", RetrieveId = "salvage:retrieve", ReportId = "salvage:report";
        internal const string PickWhatAndWho = "Pick what, and who.", PickHullAndPort = "Pick a hull and a port.", PickHullAndWho = "Pick a hull, and who gets it.", NoFee = "Type the fee in whole credits.", NoBlock = "Type a block of ground as a site and a letter, such as ahuna_port/C.", NoName = "A name cannot have = in it.",
            NoOwnHull = "You have no ship and no rig of your own to bring in. A leased rig is brought in by its owner.";
        /// <summary>How long a retrieval waits for somebody to take it, in game days. Its contract ends after twice that. A test holds both to the server.</summary>
        internal const int WaitDays = 28, ContractDays = 2 * WaitDays;
        internal const string OverHull = "They may recover it and load it. It stands until you take it back under Money, Things and loans.", OverBlock = "They may recover hulls off it, while your claim on it stands. It stands until you refuse them there.";
        private static readonly Regex Block = new Regex("^[A-Za-z0-9_]+/[A-Za-z]$");

        /// <summary>`1 d 4 h (28 game days)`</summary>
        internal static string Days(int days) => TacSimJobWords.Term(days * 86_400.0) is var (real, game) && real != null ? $"{real} ({game})" : game;

        internal static string WaitWords => $"It waits {Days(WaitDays)} for a taker, and it cannot be withdrawn. If nobody takes it, Tycho Mutual does when it goes to their home port. To any other port it stays on the board, and the fee comes back after {Days(ContractDays)}.";

        private static TacSimAct Off(string label, string why, string id) => TacSimMoneyRows.Dressed(TacSimAct.Off(label, why), id);

        /// <param name="what">A hull, or null for a block that was typed.</param>
        /// <param name="who">`#4`: a name would end at its first space.</param>
        internal static TacSimAct Authorize(TacSimFormHull what, string hullName, bool isBlock, string block, string who, string whoName)
        {
            const string label = "Authorize";
            block = (block ?? string.Empty).Trim();
            if (isBlock && block.Length > 0 && !Block.IsMatch(block)) return Off(label, NoBlock, AuthorizeId);
            if (who == null || (isBlock ? block.Length == 0 : what == null)) return Off(label, PickWhatAndWho, AuthorizeId);
            string names = isBlock ? $"lets {whoName ?? who} recover hulls off your block {block}, while your claim on it stands." : $"lets {whoName ?? who} recover {(what.IsRig ? hullName : $"the {hullName}")} and load it. A claim that they file on it afterwards fails by your right.";
            return TacSimMoneyRows.Dressed(TacSimAct.From(label, new PortGateButton(true, true, null), TacSimEconomyParsers.FormatSalvageAuthorizeCommand(isBlock ? block : what.Id, who, null, true), names), AuthorizeId);
        }

        /// <summary>The server says in the log what Tycho Mutual takes at least. Nothing is posted.</summary>
        internal static TacSimAct Quote(TacSimFormHull hull, string port) => hull == null || port == null ? Off("Ask for the quote", null, QuoteId)
            : TacSimMoneyRows.Reads(QuoteId, "Ask for the quote", TacSimEconomyParsers.FormatSalvageRetrieveCommand(hull.Id, port, null, false));

        /// <param name="creditsMinor">What the player has to spend, or null while nobody knows. The fee for the hull of an organization comes from another account.</param>
        internal static TacSimAct Retrieve(TacSimFormHull hull, string hullName, string port, string portName, string typedFee, long? creditsMinor)
        {
            const string label = "Post the retrieval";
            if (hull == null || port == null) return Off(label, PickHullAndPort, RetrieveId);
            if (!(TacSimPostWords.WholeCredits(typedFee) is { } fee)) return Off(label, NoFee, RetrieveId);
            string price = TacSimKitWords.Credits(fee * 100L);
            bool isOwn = hull.IsTitled || hull.Owner == null;
            if (isOwn && creditsMinor is { } has && has < fee * 100L) return Off(label, TacSimPostWords.Short(fee * 100L - has), RetrieveId);
            return TacSimMoneyRows.Dressed(TacSimAct.From(label, new PortGateButton(true, true, null), TacSimEconomyParsers.FormatSalvageRetrieveCommand(hull.Id, port, fee, true),
                $"posts a job to bring {(hull.IsRig ? hullName : $"the {hullName}")} to {portName}. The fee of {price}{(isOwn ? string.Empty : $" from the account of {hull.OwnerName}")} is held now, and the job cannot be withdrawn."), RetrieveId, price);
        }

        internal static TacSimAct Report(string hull, string hullName, string who)
        {
            const string label = "Hand over";
            who = (who ?? string.Empty).Trim();
            if (hull == null || who.Length == 0) return Off(label, PickHullAndWho, ReportId);
            if (who.Contains('=')) return Off(label, NoName, ReportId);
            return TacSimMoneyRows.Dressed(TacSimAct.From(label, new PortGateButton(true, true, null), TacSimEconomyParsers.FormatSalvageReportCommand(hull, who, true), $"hands your evidence of how the {hullName} was recovered to {who}."), ReportId);
        }
    }

    /// <summary>The form at the lower edge of the salvage, one of three at a time and in two columns. What its lists offer is asked for while it lies open.</summary>
    internal sealed class TacSimSalvageForm
    {
        internal const string CardName = "SalvageCard", WhatName = "SalvageWhat", WhoName = "SalvageWho", PortName = "SalvagePort", FeeName = "SalvageFee", NameTyped = "Type a name", BlockTyped = "Type a block of ground";
        private const float Pad = TacSimKitBlock.Pad, Between = 24f, FeeWide = 120f, Small = 16f;

        private readonly TacSimHudController _hud;
        private readonly TacSimDeskTab _tab;
        private readonly TacSimJobsState _state;
        private readonly Action _redraw;
        private readonly TacSimKitBlock _block;
        private readonly TacSimPickRow _what, _who, _port;
        private readonly TacSimKitFormRow _feeRow;
        private readonly TacSimKitField _fee;
        private string _typedFee = string.Empty;
        /// <summary>The jobs in hand when a retrieval went out. One more, and the fee is emptied.</summary>
        private TacSimPostWent _went;

        internal TacSimSalvageForm(RectTransform into, TacSimHudController hud, TacSimDeskTab tab, TacSimJobsState state, Font font, Action redraw)
        {
            (_hud, _tab, _state, _redraw) = (hud, tab, state, redraw);
            _block = new TacSimKitBlock(into, CardName, font, tab.Acts) { Foot = { SaysWhyNot = false } };
            TacSimPickRow Row(string name) => new TacSimPickRow(_block.Root, tab.Host.Lists, name, font, Changed, redraw);
            (_what, _who, _port) = (Row(WhatName), Row(WhoName), Row(PortName));
            _feeRow = new TacSimKitFormRow(_block.Root, $"{FeeName}_Row", font);
            _fee = new TacSimKitField(_feeRow.Root, FeeName, font, () => null) { SaysWhy = false };
        }

        internal TacSimJobsForm Form { get; private set; }
        internal TacSimPickRow What => _what;
        internal TacSimPickRow Who => _who;
        internal TacSimPickRow Port => _port;
        internal TacSimKitField Fee => _fee;
        internal TacSimKitFoot Foot => _block.Foot;
        internal string Words => _block.Words;
        private TacSimPickRow[] Rows => new[] { _what, _who, _port };

        /// <summary>Opens a form in place of the other one. The same one again closes it. What stood in the last one does not go to this one.</summary>
        internal void Turn(TacSimJobsForm form)
        {
            var next = form == Form ? TacSimJobsForm.None : form;
            Forget();
            Form = next;
            _tab.Acts.Disarm();
            _tab.Acts.RowsMoved();
        }

        private void Changed()
        {
            _tab.Refusals.Turned("salvage:");
            _went = null;
            _redraw();
        }

        internal bool Leave()
        {
            _fee.Leave();
            return Rows.Aggregate(false, (left, row) => row.Leave() | left);
        }

        internal void Follow()
        {
            foreach (var row in Rows) row.Follow();
            _fee.Follow();
        }

        internal void Forget()
        {
            foreach (var row in Rows) row.Forget();
            _fee.Empty();
            (Form, _typedFee, _went) = (TacSimJobsForm.None, string.Empty, null);
        }

        internal void Hide()
        {
            Leave();
            _block.Hide();
        }

        private static List<TacSimKitPickGroup> With(List<TacSimKitPickGroup> groups, string words)
        {
            groups.Add(new TacSimKitPickGroup { Head = "Other", Rows = { new TacSimKitPick { Id = TacSimAccountPicks.ByNumber, Words = words } } });
            return groups;
        }

        private List<TacSimKitPickGroup> People() => TacSimAccountPicks.People(null, JsonNode.Null, _state.Parties.Data, _hud.PeopleHere, _hud.OwnId);

        /// <summary>The people with a name, since this command takes nothing else, and then a name to type.</summary>
        private List<TacSimKitPickGroup> PeopleByName()
        {
            var groups = People();
            groups.RemoveAll(group => group.Rows.Exists(row => row.Id == TacSimAccountPicks.ByNumber));
            foreach (var group in groups) group.Rows.RemoveAll(row => row.Words == row.Id);
            groups.RemoveAll(group => group.Rows.Count == 0);
            return With(groups, NameTyped);
        }

        /// <returns>How high it is, and 0 while no form is open. Its lower edge stands at the one that it is told.</returns>
        internal float Draw(float width, float foot, Vector2 page)
        {
            if (Form == TacSimJobsForm.None)
            {
                Hide();
                return 0f;
            }
            if (_went != null && _went.IsIn(_state.Work.Data)) (_typedFee, _went) = (string.Empty, null);
            _block.Begin(width);
            _block.Label(Form == TacSimJobsForm.Authorize ? "Let somebody recover it" : Form == TacSimJobsForm.Retrieval ? "Post a job to bring it in" : "Hand over your evidence");
            float half = Mathf.Floor((_block.Room - Between) / 2f), right = Pad + half + Between, top = _block.Y;
            if (Form == TacSimJobsForm.Authorize) DrawAuthorize(half, right, top);
            else if (Form == TacSimJobsForm.Retrieval) DrawRetrieval(half, right, top);
            else DrawEvidence(half, right, top);
            float high = _block.High();
            var at = new Vector2(0f, foot - high);
            _block.Place(at.x, at.y, high);
            foreach (var row in Rows) row.Stand(at, page);
            return high;
        }

        /// <summary>Quiet words under the fields, over the whole width.</summary>
        private void Note(string words) => _block.Y += 6f + _block.Pen.Text(words, Pad, _block.Y + 6f, _block.Room, 12, ink: TacSimPalette.TextMuted, line: Small);

        /// <summary>The buttons of the foot, what the server said against them, and where an answer comes.</summary>
        private void Foots(params TacSimAct[] acts)
        {
            foreach (var act in acts)
            {
                _block.Foot.Button(act, least: 120f);
                _block.Foot.Why(_tab.Refusals.Of(act.Id), TacSimKitLine.Tone.Refused);
                if (act.GoesOnce && act.Names == null && _tab.Acts.IsOut(act.Id)) _block.Foot.Why(TacSimMoneyRows.InTheLog);
            }
        }

        private List<TacSimFormHull> Hulls => TacSimFormHulls.Of(_state.Ships.Data, _state.Rigs.Data, _state.Assets.Data, _hud.OwnId);

        /// <summary>Why a list has nothing to pick, in a word for its box. What did not come yet, or cannot be read, is not nothing.</summary>
        private static string WhyNone(int many, string none, params PortSectionView[] views) => many > 0 ? null : views.FirstOrDefault(view => view.Data == null)?.Notice ?? (views.Any(view => TacSimMoneyRows.LeftOutOf(view.Data).Any()) ? "not told" : none);

        private void DrawAuthorize(float half, float right, float top)
        {
            _port.Hide();
            TacSimKitWords.Switch(_feeRow.Root, false);
            var hulls = TacSimFormHulls.ToAuthorize(Hulls);
            _what.TypedLabel = "Block";
            float left = _what.Draw("What", "Pick a ship, a rig or a block", With(TacSimFormHulls.Groups(hulls), BlockTyped), null, "such as ahuna_port/C", Pad, top, half);
            float beside = _who.Draw("Who", "Pick somebody", People(), null, "such as #12", right, top, half);
            _block.Y = top + Mathf.Max(left, beside) - TacSimPickRow.Between;
            Note(_what.IsTyped ? TacSimSalvageActs.OverBlock : TacSimSalvageActs.OverHull);
            var hull = hulls.Find(one => one.Id == _what.Picked?.Id);
            var act = TacSimSalvageActs.Authorize(hull, hull == null ? null : TacSimFormHulls.NameIn(hulls, hull), _what.IsTyped, _what.Typed, TacSimThingRows.WhoOf(_who.Picked?.Id, _who.Typed), _who.IsTyped ? null : _who.Picked?.Words);
            // No list of this tab says when it is done.
            act.WaitForNews(_state.Ships);
            Foots(act);
        }

        private void DrawRetrieval(float half, float right, float top)
        {
            _who.Hide();
            var hulls = TacSimFormHulls.ToBringIn(Hulls, organization => TacSimFeedWords.Rows(_state.Accounts.Data).Exists(row => TacSimAccountPicks.Number(row, "organization_id") == organization && IsTrue(row, "may_spend")));
            string none = WhyNone(hulls.Count, "none to bring in", _state.Ships, _state.Assets, _state.Accounts);
            float left = _what.Draw("Hull", "Pick a ship or a rig", TacSimFormHulls.Groups(hulls), none, null, Pad, top, half);
            left += _port.Draw("To which port", "Pick a port", TacSimPostWords.Ports(_hud, null), null, null, Pad, top + left, half);
            TacSimKitWords.Switch(_feeRow.Root, true);
            _fee.LayOut(new TacSimKitFieldLook { IsInForm = true, Height = TacSimKitFormRow.ControlHeight, Unit = "cr", Words = _typedFee, Most = 9, OnEdit = Type }, FeeWide);
            float beside = _feeRow.LayOut("Fee", _fee.Root, FeeWide, "in whole credits", right, top, half) + TacSimPickRow.Between;
            var hull = hulls.Find(one => one.Id == _what.Picked?.Id);
            bool isOwn = hull == null || hull.IsTitled || hull.Owner == null;
            if (!isOwn) beside += _block.Pen.Text($"The fee comes from the account of {hull.OwnerName}.", right, top + beside, half, 12, ink: TacSimPalette.TextMuted, line: Small);
            _block.Y = top + Mathf.Max(left, beside) - TacSimPickRow.Between;
            if (none == "none to bring in") Note(TacSimSalvageActs.NoOwnHull);
            Note(TacSimSalvageActs.WaitWords);
            string port = _port.Picked?.Id;
            var quote = TacSimSalvageActs.Quote(hull, port);
            quote.WaitForNews(_state.Assets);
            var act = TacSimSalvageActs.Retrieve(hull, hull == null ? null : TacSimFormHulls.NameIn(hulls, hull), port, _port.Picked?.Words, _typedFee, TacSimPostWords.CreditsOf(_state.Accounts.Data));
            _state.Wire(act, () => _state.Work, TacSimJobsSection.InHand);
            var after = act.After;
            act.After = () =>
            {
                _went = new TacSimPostWent(_state.Work.Data);
                after();
            };
            Foots(act, quote);
        }

        private void DrawEvidence(float half, float right, float top)
        {
            _port.Hide();
            TacSimKitWords.Switch(_feeRow.Root, false);
            var custody = _state.Salvage.Data?["custody"];
            var held = TacSimFeedWords.Rows(custody).FindAll(TacSimSalvageRows.HasEvidence);
            string NameOf(JsonNode row) => $"{Plain(row, "hull_name")}{(TacSimJobWords.Number(held, row, one => Plain(one, "hull_name"), "hull_id") is { } number ? $" ({number})" : string.Empty)}";
            float left = _what.Draw("Hull", "Pick a hull", new List<TacSimKitPickGroup> { new TacSimKitPickGroup { Head = "Hulls that you hold evidence of", Rows = held.ConvertAll(row => new TacSimKitPick { Id = row.Str("hull_id"), Words = NameOf(row) }) } }, held.Count == 0 ? "none" : null, null, Pad, top, half);
            _who.TypedLabel = "Name";
            float beside = _who.Draw("Who", "Pick somebody", PeopleByName(), null, "the whole name", right, top, half);
            _who.TypedLabel = "Number";
            _block.Y = top + Mathf.Max(left, beside) - TacSimPickRow.Between;
            var act = TacSimSalvageActs.Report(_what.Picked?.Id, _what.Picked?.Words, _who.IsTyped ? _who.Typed : _who.Picked?.Words);
            Foots(_state.Wire(act, () => _state.Salvage, TacSimJobsSection.Salvage));
        }

        private void Type(string words)
        {
            words ??= string.Empty;
            if (words == _typedFee) return;
            _typedFee = words;
            Changed();
        }
    }
}
