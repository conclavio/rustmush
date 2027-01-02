using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using static TacSim.UI.TacSimMoneyState;
using static TacSim.UI.TacSimTreasury;

namespace TacSim.UI
{
    /// <summary>What the player picked and typed in the form of the accounts.</summary>
    internal struct TacSimPayment
    {
        /// <summary>The account that it comes from, by its number, or null.</summary>
        public string From;
        /// <summary>The account that gets it, by its number, or null. <see cref="ToTyped"/> is one that the player types.</summary>
        public string To, ToTyped;
        /// <summary>For whom it is set aside, as the command takes it: `#899`, `org:30`, `none`, or `type` with <see cref="ToTyped"/>.</summary>
        public string Whom, WhomWords;
        public string Amount, Reason;
        /// <summary>The thing that goes with the payment, by its number, and its name.</summary>
        public string Thing, ThingName;
    }

    /// <summary>The two acts of that form, and what its boxes offer. The commands are those of <see cref="TacSimEconomyParsers"/>.</summary>
    internal static class TacSimPayActs
    {
        internal const string PickBoth = "Pick who gets it, and an amount.", PickFrom = "Pick the account that it comes from.", SameTwice = "It cannot go into the account that it comes from.", NoNumber = "Type the number of an account, such as #47.", NoWhom = "Pick for whom it is, or Nobody.",
            NoWhomNumber = "Type the number of a person, such as #12.", NoOption = "A reason cannot have for= or expires= in it.", NoThing = "none";
        internal const int MostReason = 80;
        private static readonly Regex Option = new Regex(@"(^|\s)(for|expires)=", RegexOptions.IgnoreCase), Number = new Regex(@"^#?([1-9][0-9]{0,17})$"), Whom = new Regex(@"^(#[1-9][0-9]{0,17}|org:[A-Za-z0-9_.-]+)$");

        /// <summary>The accounts that the player may pay from. One that is frozen or closing is none of them.</summary>
        internal static List<JsonNode> From(JsonNode accounts) => TacSimFeedWords.Rows(accounts).FindAll(row => IsTrue(row, "may_spend") && row.Str("status") == "active" && TacSimMoneyRows.Id(row) != null);

        private static TacSimKitPick PickOf(JsonNode accounts, JsonNode row) => new TacSimKitPick { Id = TacSimMoneyRows.Id(row), Words = TacSimMoneyRows.NameOfAccount(accounts, TacSimMoneyRows.Id(row)), Aside = TacSimAccountPicks.FreeOn(row) };

        internal static List<TacSimKitPickGroup> FromPicks(JsonNode accounts) => Groups(("Yours", From(accounts).FindAll(row => IsTrue(row, "is_personal")).ConvertAll(row => PickOf(accounts, row))), ("Of organizations", From(accounts).FindAll(row => !IsTrue(row, "is_personal")).ConvertAll(row => PickOf(accounts, row))));

        /// <summary>The other accounts of the same money, by name, and then a number. People are none of them: a payment goes into an account.</summary>
        internal static List<TacSimKitPickGroup> ToPicks(JsonNode accounts, string from)
        {
            var source = TacSimAccountPicks.AccountOf(accounts, from);
            var others = source == null ? new List<JsonNode>() : TacSimAccountPicks.OfInstrument(accounts, source.Str("instrument"), from).FindAll(row => row.Str("status") != "closed");
            return Groups(("Accounts", TacSimAccountPicks.ByName(others.Select(row =>
            {
                var pick = PickOf(accounts, row);
                pick.Aside = TacSimMoneyRows.OwnerWords(row);
                return pick;
            }))), ("Other", new List<TacSimKitPick> { TacSimAccountPicks.Typed }));
        }

        /// <summary>The things that can go with a payment from this account: the server takes only those of its owner, and none that somebody has a claim on.</summary>
        internal static List<TacSimKitPickGroup> ThingPicks(JsonNode assets, JsonNode account)
        {
            bool Fits(JsonNode row)
            {
                if (account == null || row.Str("lifecycle") != "active" || !IsFalse(row, "is_frozen") || !(row["encumbrances"].AsArray() is { Count: 0 }) || !IsText(row, "object_id")) return false;
                if (IsTrue(account, "is_personal")) return IsTrue(row, "is_personal");
                return IsFalse(account, "is_personal") && row["owner"].Str("kind") == "organization" && TacSimMoneyRows.Id(row["owner"]) is { } owner && owner == TacSimMoneyRows.Id(account, "organization_id");
            }
            var things = TacSimFeedWords.Rows(assets).FindAll(Fits).ConvertAll(row => new TacSimKitPick { Id = row.Str("object_id"), Words = Plain(row, "object_name"), Aside = row.Str("object_id") });
            return Groups((null, new List<TacSimKitPick> { new TacSimKitPick { Id = NoThing, Words = "No thing" } }), ("Yours to hand over", TacSimAccountPicks.ByName(things)));
        }

        private static List<TacSimKitPickGroup> Groups(params (string Head, List<TacSimKitPick> Rows)[] groups) => groups.Where(group => group.Rows.Count > 0).Select(group => new TacSimKitPickGroup { Head = group.Head, Rows = group.Rows }).ToList();

        internal static bool IsInCredits(JsonNode account) => account == null || account.Str("instrument") == TacSimAccountPicks.Credits;

        /// <summary>What the player typed in the smallest unit, or null. Of other money than credits the client knows no parts, so it takes that unit itself.</summary>
        private static long? MinorOf(JsonNode account, string typed)
        {
            if (IsInCredits(account)) return TacSimCoreTable.MinorOf(typed);
            return long.TryParse((typed ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out long minor) && minor > 0L && minor < 1_000_000_000_000L ? minor : (long?)null;
        }

        private static string SumOf(JsonNode account, long minor) => IsInCredits(account) ? TacSimKitWords.Credits(minor) : $"{minor.ToString("#,##0", CultureInfo.InvariantCulture)} of {Plain(account, "instrument")}";
        private static string WhyNoAmount(JsonNode account) => IsInCredits(account) ? TacSimAccountPicks.NoAmount : "Type an amount that is a whole number.";

        internal static TacSimAct Pay(JsonNode accounts, TacSimPayment form)
        {
            TacSimAct Off(string why) => TacSimMoneyRows.Dressed(TacSimAct.Off("Pay", why), PayId);
            if (From(accounts).Count == 0) return Off(TacSimMoneyOverview.NoSpending);
            var source = From(accounts).Find(row => TacSimMoneyRows.Id(row) == form.From);
            if (source == null) return Off(PickFrom);
            bool isTyped = form.To == TacSimAccountPicks.ByNumber;
            if (form.To == null || string.IsNullOrWhiteSpace(form.Amount) || isTyped && string.IsNullOrEmpty(form.ToTyped)) return Off(PickBoth);
            string to = isTyped ? Number.Match(form.ToTyped) is { Success: true } typed ? typed.Groups[1].Value : null : form.To;
            if (to == null) return Off(NoNumber);
            if (to == form.From) return Off(SameTwice);
            if (!(MinorOf(source, form.Amount) is { } minor)) return Off(WhyNoAmount(source));
            string sum = SumOf(source, minor), with = form.Thing == null ? string.Empty : $", and hands over the {form.ThingName} ({form.Thing}) with it";
            var act = Ends($"Pay {sum} into account #{to}", new PortGateButton(true, true, null), TacSimEconomyParsers.FormatEconPayCommand(form.From, to, minor / 100m, form.Thing),
                $"pays {sum} from {TacSimMoneyRows.NumberedAccount(accounts, form.From)} into {TacSimMoneyRows.NumberedAccount(accounts, to)}{with}");
            return TacSimMoneyRows.Dressed(act, PayId);
        }

        internal static TacSimAct SetAside(JsonNode accounts, TacSimPayment form)
        {
            TacSimAct Off(string why) => TacSimMoneyRows.Dressed(TacSimAct.Off("Set aside", why), AsideId);
            if (From(accounts).Count == 0) return Off(TacSimMoneyOverview.NoSpending);
            var source = From(accounts).Find(row => TacSimMoneyRows.Id(row) == form.From);
            if (source == null) return Off(PickFrom);
            if (form.Whom == null) return Off(NoWhom);
            string typed = form.ToTyped ?? string.Empty, whom = form.Whom == TacSimAccountPicks.Nobody ? null : form.Whom == TacSimAccountPicks.ByNumber ? Number.Match(typed) is { Success: true } number ? "#" + number.Groups[1].Value : typed : form.Whom;
            if (whom != null && !Whom.IsMatch(whom)) return Off(NoWhomNumber);
            if (!(MinorOf(source, form.Amount) is { } minor)) return Off(WhyNoAmount(source));
            string reason = Regex.Replace(form.Reason ?? string.Empty, @"\s+", " ").Trim();
            // The server would take the word for an option.
            if (Option.IsMatch(reason)) return Off(NoOption);
            string sum = SumOf(source, minor), name = form.Whom == TacSimAccountPicks.ByNumber ? whom : form.WhomWords;
            var act = Ends($"Set {sum} aside", new PortGateButton(true, true, null), TacSimEconomyParsers.FormatHoldPlaceCommand(form.From, minor / 100m, whom, null, reason),
                $"sets {sum} aside on {TacSimMoneyRows.NumberedAccount(accounts, form.From)}{(whom == null ? ", for nobody else" : $" for {name}")}{(reason.Length == 0 ? string.Empty : $": \"{reason}\"")}");
            return TacSimMoneyRows.Dressed(act, AsideId);
        }
    }

    /// <summary>The form beside the accounts (board 10a-3): `Pay` or `Set aside`, in one card. What was picked and typed for the one stays while the player looks at the other.</summary>
    internal sealed class TacSimPayForm
    {
        internal const string CardName = "MoneyForm", SegmentsName = "MoneyFormOf", FromName = "MoneyFrom", ToName = "MoneyTo", WhomName = "MoneyFor", ThingName = "MoneyThing", AmountName = "MoneyAmount", ReasonName = "MoneyReason", WithAThing = "With a thing of yours";
        private const float Pad = TacSimKitBlock.Pad, HeadAt = 14f, SegmentWide = 200f, UnderSegments = 14f, AmountWide = 170f;

        private readonly TacSimDeskTab _tab;
        private readonly TacSimMoneyState _state;
        private readonly Action _redraw;
        private readonly TacSimKitBlock _block;
        private readonly TacSimKitSegments _segments;
        private readonly TacSimPickRow _from, _to, _whom, _thing;
        private readonly TacSimKitFormRow _amountRow, _reasonRow;
        private readonly TacSimKitField _amount, _reason;
        private string _sum = string.Empty, _why = string.Empty;
        private bool _hasThing;
        /// <summary>What went out, until the accounts were read again: then the form is empty, unless the server said no or wants signatures.</summary>
        private (string Id, string Command)? _went;

        internal TacSimPayForm(RectTransform into, TacSimDeskTab tab, TacSimMoneyState state, Font font, Action redraw)
        {
            (_tab, _state, _redraw) = (tab, state, redraw);
            _block = new TacSimKitBlock(into, CardName, font, tab.Acts) { Foot = { SaysWhyNot = false } };
            var on = _block.Root;
            _segments = new TacSimKitSegments(on, SegmentsName, font, Turn, shares: true, onRaised: true);
            TacSimPickRow Row(string name) => new TacSimPickRow(on, tab.Host.Lists, name, font, Changed, redraw);
            (_from, _to, _whom, _thing) = (Row(FromName), Row(ToName), Row(WhomName), Row(ThingName));
            (_amountRow, _reasonRow) = (new TacSimKitFormRow(on, $"{AmountName}_Row", font), new TacSimKitFormRow(on, $"{ReasonName}_Row", font));
            TacSimKitField Field(TacSimKitFormRow row, string name) => new TacSimKitField(row.Root, name, font, () => null) { SaysWhy = false };
            (_amount, _reason) = (Field(_amountRow, AmountName), Field(_reasonRow, ReasonName));
        }

        internal bool IsAside { get; private set; }
        internal TacSimPickRow From => _from;
        internal TacSimPickRow To => _to;
        internal TacSimPickRow Whom => _whom;
        internal TacSimPickRow Thing => _thing;
        internal TacSimKitField Amount => _amount;
        internal TacSimKitField Reason => _reason;
        internal TacSimKitFoot Foot => _block.Foot;
        internal RectTransform Root => _block.Root;
        private TacSimPickRow[] Rows => new[] { _from, _to, _whom, _thing };

        // ---- What the player does ---------------------------------------------------------------------------------------

        /// <summary>Turns to the other half. `pay` or `aside`.</summary>
        internal void Turn(string form)
        {
            bool aside = form == AsideId;
            if (aside == IsAside) return;
            Leave();
            IsAside = aside;
            // A first press does not wait behind the other half.
            _tab.Acts.Disarm();
            _tab.Acts.RowsMoved();
            _redraw();
        }

        /// <summary>The acts would do another thing now, so what was said against the last one goes.</summary>
        private void Changed()
        {
            _tab.Refusals.Turned(PayId, AsideId);
            _tab.Refusals.Forget(PayId);
            _tab.Refusals.Forget(AsideId);
            _went = null;
            _redraw();
        }

        private void OpenThing()
        {
            _hasThing = true;
            _tab.Acts.RowsMoved();
            _redraw();
        }

        internal bool Leave()
        {
            _amount.Leave();
            _reason.Leave();
            return Rows.Aggregate(false, (left, row) => row.Leave() | left);
        }

        internal void Follow()
        {
            foreach (var row in Rows) row.Follow();
            _amount.Follow();
            _reason.Follow();
        }

        internal void Reset()
        {
            foreach (var row in Rows) row.Forget();
            (IsAside, _hasThing, _sum, _why, _went) = (false, false, string.Empty, string.Empty, null);
        }

        internal void Hide()
        {
            Leave();
            _block.Hide();
        }

        // ---- Drawing ----------------------------------------------------------------------------------------------------

        /// <summary>It went through: what was paid is not paid again with the next two presses. The account stays.</summary>
        private void Settle(TacSimMoneyLook look)
        {
            if (!(_went is { } went) || look.IsOut(went.Id)) return;
            _went = null;
            if (look.RefusalOf(went.Id) != null || look.LateOf(went.Id) != null || look.View(Accounts).Trouble != null) return;
            (_sum, _why, _hasThing) = (string.Empty, string.Empty, false);
            _thing.Forget();
        }

        private TacSimPayment Filled()
        {
            return new TacSimPayment
            {
                From = _from.Picked?.Id, To = _to.Picked?.Id, ToTyped = IsAside ? _whom.Typed : _to.Typed, Whom = _whom.Picked?.Id, WhomWords = _whom.Picked?.Words, Amount = _sum, Reason = _why,
                Thing = _hasThing && _thing.Picked?.Id is { } thing && thing != TacSimPayActs.NoThing ? thing : null, ThingName = _thing.Picked?.Words,
            };
        }

        internal void Draw(TacSimMoneyLook look, Vector2 at, float width, Vector2 page)
        {
            Settle(look);
            var accounts = look.Of(Accounts);
            // What only the form reads is asked for while it needs it.
            (_state.WantsPeople, _state.WantsThings) = (IsAside, _hasThing && !IsAside);
            _block.Begin(width);
            _segments.Show(new[] { new TacSimKitChoice(PayId, "Pay"), new TacSimKitChoice(AsideId, "Set aside") }, IsAside ? AsideId : PayId);
            _segments.LayOut(Pad, HeadAt, SegmentWide, TacSimKitSegments.Low + 4f);
            _block.Y = HeadAt + TacSimKitSegments.Low + 4f + UnderSegments;

            var from = TacSimPayActs.FromPicks(accounts);
            // There is nothing to choose with one alone.
            if (_from.Id == null && from.Sum(group => group.Rows.Count) == 1) _from.Pick(from[0].Rows[0].Id);
            _block.Y += _from.Draw("From", "Pick an account", from, from.Count == 0 ? "none" : null, null, Pad, _block.Y, _block.Room);
            string source = _from.Picked?.Id;
            var account = TacSimAccountPicks.AccountOf(accounts, source);
            if (IsAside)
            {
                _to.Hide();
                _thing.Hide();
                _block.Y += _whom.Draw("For whom", "Pick who can take it", TacSimAccountPicks.People("Nobody", accounts, look.View(Parties).Data, _people(), look.Me), null, "such as #12", Pad, _block.Y, _block.Room);
            }
            else
            {
                _whom.Hide();
                _block.Y += _to.Draw("To", "Pick an account", TacSimPayActs.ToPicks(accounts, source), source == null ? "pick where it comes from" : null, "such as #47", Pad, _block.Y, _block.Room);
            }
            DrawField(_amount, _amountRow, "Amount", AmountWide, IsAside ? "It waits on the account until it is released or taken." : null, new TacSimKitFieldLook { Unit = TacSimPayActs.IsInCredits(account) ? "cr" : null, Words = _sum, Most = 16, OnEdit = words => Typed(ref _sum, words) });
            TacSimKitWords.Switch(_reasonRow.Root, IsAside);
            if (IsAside) DrawField(_reason, _reasonRow, "Reason", _block.Room - TacSimKitFormRow.LabelWidth, null, new TacSimKitFieldLook { Hint = "what for, if you like", Words = _why, Most = TacSimPayActs.MostReason, OnEdit = words => Typed(ref _why, words) });
            else if (_hasThing) _block.Y += _thing.Draw("Thing", "Pick a thing", TacSimPayActs.ThingPicks(look.Of(Assets), account), look.View(Assets).Data == null ? look.View(Assets).Notice : null, null, Pad, _block.Y, _block.Room);
            else
            {
                _thing.Hide();
                float link = _block.Pen.WidthOf(WithAThing, face: TacSimFace.Strong);
                _block.Pen.Link(WithAThing, Pad + TacSimKitFormRow.LabelWidth + link, _block.Y + 2f, OpenThing);
                _block.Y += TacSimPagePen.Body + 6f;
            }
            _block.Y -= TacSimPickRow.Between;

            var form = Filled();
            var act = look.Wire(IsAside ? TacSimPayActs.SetAside(accounts, form) : TacSimPayActs.Pay(accounts, form), Accounts);
            var after = act.After;
            string command = act.Command, id = act.Id;
            act.After = () =>
            {
                after();
                _went = (id, command);
            };
            _block.Foot.Button(act, least: 120f);
            _block.Foot.Why(look.RefusalOf(act.Id), TacSimKitLine.Tone.Refused);
            if (look.LateOf(act.Id) != null) _block.Foot.Why(WaitsForSignatures);
            _block.Place(at.x, at.y, Mathf.Min(_block.High(), page.y - at.y));
            foreach (var row in Rows) row.Stand(at, page);
        }

        internal Func<IReadOnlyList<(string Id, string Name)>> People { set => _people = value; }
        private Func<IReadOnlyList<(string Id, string Name)>> _people = Array.Empty<(string, string)>;

        private void DrawField(TacSimKitField field, TacSimKitFormRow row, string label, float width, string hint, TacSimKitFieldLook look)
        {
            (look.IsInForm, look.Height) = (true, TacSimKitFormRow.ControlHeight);
            field.LayOut(look, width);
            _block.Y += row.LayOut(label, field.Root, width, hint, Pad, _block.Y, _block.Room) + TacSimPickRow.Between;
        }

        private void Typed(ref string field, string words)
        {
            words ??= string.Empty;
            if (words == field) return;
            field = words;
            Changed();
        }
    }
}
