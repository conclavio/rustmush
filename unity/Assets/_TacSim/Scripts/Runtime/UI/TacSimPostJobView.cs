using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The page `Post a job` (board 11-5): one form for a haul and one for an escort, of which one stands there. Nothing is filled in, so nothing is spent on what
    /// the player has not picked. The sums, the reasons and the lines are in <see cref="TacSimHaulForm"/> and <see cref="TacSimEscortForm"/>.
    /// </summary>
    internal sealed class TacSimPostJobView : TacSimJobsPage
    {
        internal const string PageName = "JobsPost", CardName = "PostCard", ListName = "PostWaits", KindName = "PostKind", OfName = "PostOf", ForName = "PostFor", WhatName = "PostWhat", ToName = "PostTo", IntoName = "PostInto", AmountName = "PostAmount", FeeName = "PostFee", ValueName = "PostValue";
        internal const string Haul = "haul", Escort = "escort", AgainId = "post:again", AshoreId = "post:ashore";
        private const float CardWide = 560f, Pad = TacSimKitBlock.Pad, SegmentsWide = 220f, SegmentsHigh = 30f, UnderSegments = 14f, BesideCard = 20f, LeastNotes = 200f, FieldWide = 140f, Small = 16f, BetweenNotes = 8f;

        private readonly TacSimKitList _waits;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitSegments _kind, _of;
        private readonly TacSimKitBlock _block;
        private readonly TacSimPickRow _for, _good, _hull, _haul, _to, _site, _into;
        private readonly TacSimKitFormRow _amountRow, _feeRow, _valueRow;
        private readonly TacSimKitField _amount, _fee, _value;
        private readonly TacSimHaulDraft _typed = new TacSimHaulDraft();
        private readonly TacSimEscortDraft _escort = new TacSimEscortDraft();
        private bool _isEscort;
        /// <summary>The organizations that the two rows named at the last draw, by number and name.</summary>
        private (string Id, string Name) _forWhom, _intoWhom;
        /// <summary>The jobs in hand when this form was sent. One more, and it begins anew.</summary>
        private TacSimPostWent _went;

        internal TacSimPostJobView(TacSimHudController hud, TacSimDeskTab tab, TacSimJobsState state, Font font) : base(hud, tab, state, font, PageName)
        {
            _pen = new TacSimPagePen(Root, font);
            _waits = ListOf(ListName, new[] { new TacSimKitColumn { Grows = true }, new TacSimKitColumn() });
            _kind = new TacSimKitSegments(Root, KindName, font, Turn, shares: true);
            _block = new TacSimKitBlock(Root, CardName, font, tab.Acts);
            var on = _block.Root;
            _of = new TacSimKitSegments(on, OfName, font, id => TurnOf((TacSimEscortOf)Enum.Parse(typeof(TacSimEscortOf), id)), shares: true, onRaised: true);
            TacSimPickRow Row(string name, Action changed = null) => new TacSimPickRow(on, tab.Host.Lists, name, font, changed ?? Changed, Redraw);
            _for = Row(ForName, ForChanged);
            (_good, _hull, _haul, _to, _site, _into) = (Row(WhatName), Row($"{WhatName}Hull"), Row($"{WhatName}Haul"), Row(ToName), Row($"{ToName}Site"), Row(IntoName));
            (_for.TypesBeside, _into.TypesBeside) = (true, true);
            TacSimKitFormRow Line(string name) => new TacSimKitFormRow(on, $"{name}_Row", font);
            (_amountRow, _feeRow, _valueRow) = (Line(AmountName), Line(FeeName), Line(ValueName));
            TacSimKitField Field(TacSimKitFormRow row, string name) => new TacSimKitField(row.Root, name, font, () => null) { SaysWhy = false };
            (_amount, _fee, _value) = (Field(_amountRow, AmountName), Field(_feeRow, FeeName), Field(_valueRow, ValueName));
        }

        public override string Title => TacSimJobsSections.NameOf(TacSimJobsSection.Post);

        // ---- For the tests ----------------------------------------------------------------------------------------------

        internal TacSimPickRow For => _for;
        internal TacSimPickRow Good => _good;
        internal TacSimPickRow Hull => _hull;
        internal TacSimPickRow HaulRow => _haul;
        internal TacSimPickRow To => _to;
        internal TacSimPickRow Site => _site;
        internal TacSimPickRow Into => _into;
        internal TacSimKitField Amount => _amount;
        internal TacSimKitField Fee => _fee;
        internal TacSimKitField Value => _value;
        internal TacSimKitBlock Card => _block;
        private TacSimPickRow[] Rows => new[] { _for, _good, _hull, _haul, _to, _site, _into };
        private TacSimKitField[] Fields => new[] { _amount, _fee, _value };

        // ---- What the player does ---------------------------------------------------------------------------------------

        /// <summary>Turns to the other form. What was picked and typed for one does not go to the other, but for whom it is.</summary>
        internal void Turn(string kind)
        {
            bool escort = kind == Escort;
            if (escort == _isEscort) return;
            Empty();
            _isEscort = escort;
            NoteForm();
            Dropped();
        }

        internal void TurnOf(TacSimEscortOf of)
        {
            if (of == _escort.Of) return;
            foreach (var row in new[] { _hull, _haul, _to, _site }) row.Forget();
            _escort.Of = of;
            Dropped();
        }

        private void Dropped()
        {
            Tab.Refusals.Turned("post:");
            Tab.Acts.RowsMoved();
            Redraw();
        }

        /// <summary>The act would do another thing now, so what was said against the last one goes.</summary>
        private void Changed()
        {
            Tab.Refusals.Turned("post:");
            _went = null;
            Redraw();
        }

        /// <summary>Somebody else pays, who has other goods, ships and hauls.</summary>
        private void ForChanged()
        {
            foreach (var row in new[] { _good, _hull, _haul, _into }) row.Forget();
            Changed();
        }

        private void NoteForm() => State.Form = !IsShown ? TacSimJobsForm.None : _isEscort ? TacSimJobsForm.Escort : TacSimJobsForm.Haul;

        private void Empty()
        {
            foreach (var row in Rows.Where(row => row != _for)) row.Forget();
            foreach (var field in Fields) field.Empty();
            (_typed.Amount, _typed.Fee, _typed.Value, _went) = (string.Empty, string.Empty, string.Empty, null);
        }

        // ---- As a page --------------------------------------------------------------------------------------------------

        public override void SetShown(bool on)
        {
            if (!on) Tab.Refusals.Turned("post:");
            base.SetShown(on);
            // The other page with a form can have set its own already.
            if (on || State.Form == TacSimJobsForm.Haul || State.Form == TacSimJobsForm.Escort) NoteForm();
        }

        public override void Follow()
        {
            foreach (var row in Rows) row.Follow();
            foreach (var field in Fields) field.Follow();
        }

        public override bool Leaves()
        {
            foreach (var field in Fields) field.Leave();
            return Rows.Aggregate(false, (left, row) => row.Leave() | left);
        }

        public override void Reset()
        {
            base.Reset();
            Empty();
            _for.Forget();
            (_forWhom, _intoWhom) = (default, default);
            (_isEscort, _escort.Of) = (false, TacSimEscortOf.Passage);
        }

        protected override void DrawPage(Vector2 size)
        {
            var work = State.Work;
            bool has = work.Data != null;
            TacSimKitWords.Switch((RectTransform)Root.Find(ListName), !has);
            TacSimKitWords.Switch(_kind.Root, has);
            _pen.Begin();
            if (!has)
            {
                Leaves();
                _block.Hide();
                _waits.Place(0f, 0f, size.x, size.y);
                _waits.Draw(work, (IReadOnlyList<TacSimKitTableRow>)null, string.Empty);
                _pen.End();
                return;
            }
            // It is posted: the same is not posted again with the next two presses.
            if (_went != null && _went.IsIn(work.Data)) Empty();
            _kind.Show(new[] { new TacSimKitChoice(Haul, "A haul"), new TacSimKitChoice(Escort, "An escort") }, _isEscort ? Escort : Haul);
            _kind.LayOut(0f, 0f, SegmentsWide, SegmentsHigh);

            float top = SegmentsHigh + UnderSegments, wide = Mathf.Min(CardWide, size.x), room = size.y - top;
            _block.Begin(wide);
            var trade = Hud.Trade;
            var notes = _isEscort ? DrawEscort() : DrawHaul(trade);
            if (work.Trouble != null)
            {
                _block.Foot.Why(work.Notice);
                _block.Foot.Button(new TacSimAct { Id = AgainId, Label = TacSimKitList.TryAgain, Local = () => State.AskAgain() });
            }
            // The words beside the form and not under it: so they are all in sight, however many rows it has.
            bool beside = size.x - wide - BesideCard >= LeastNotes;
            if (!beside)
                foreach (string note in notes) _block.Y += BetweenNotes + _block.Pen.Text(note, Pad, _block.Y + BetweenNotes, _block.Room, 12, ink: TacSimPalette.TextMuted, line: Small);
            _block.Place(0f, top, Mathf.Min(_block.High(), room));
            float y = top + Pad;
            if (beside)
                foreach (string note in notes) y += _pen.Text(note, wide + BesideCard, y, size.x - wide - BesideCard, 12, ink: TacSimPalette.TextMuted, line: Small) + BetweenNotes;
            _pen.End();
            foreach (var row in Rows) row.Stand(new Vector2(0f, top), size);
        }

        // ---- The rows of both forms -------------------------------------------------------------------------------------

        private void Pick(TacSimPickRow row, string label, string hint, List<TacSimKitPickGroup> groups, string whyOff = null) => _block.Y += row.Draw(label, hint, groups, whyOff, null, Pad, _block.Y, _block.Room);

        private void Type(TacSimKitField field, TacSimKitFormRow row, string label, string unit, string hint, string words, Action<string> set)
        {
            TacSimKitWords.Switch(row.Root, true);
            field.LayOut(new TacSimKitFieldLook
            {
                IsInForm = true, Height = TacSimKitFormRow.ControlHeight, Unit = unit, Words = words, Most = 9, OnEdit = typed =>
                {
                    typed ??= string.Empty;
                    if (typed == words) return;
                    set(typed);
                    Changed();
                },
            }, FieldWide);
            _block.Y += row.LayOut(label, field.Root, FieldWide, hint, Pad, _block.Y, _block.Room) + TacSimPickRow.Between;
        }

        /// <summary>For whom it is posted: the player, until they pick an organization. One that was picked stays that one while nobody names it, and then nothing is posted.</summary>
        private (string Id, string Name, string Why) DrawFor()
        {
            if (_for.Id == null) _for.PickAtOnce(TacSimPostWords.You);
            PickOrganization(_for, "For", TacSimPostWords.ForWhom(State.Accounts.Data), _forWhom.Name);
            var whom = TacSimPostWords.OrganizationOf(_for, State.Accounts, _forWhom);
            _forWhom = (whom.Id, whom.Name);
            return whom;
        }

        /// <param name="last">What was picked, which stands there in the quiet ink of a hint while nobody names it.</param>
        private void PickOrganization(TacSimPickRow row, string label, List<TacSimKitPickGroup> groups, string last) =>
            _block.Y += row.Draw(label, last == null ? "Pick an organization" : $"{last}, not told now", groups, null, TacSimPostWords.OrganizationHint, Pad, _block.Y, _block.Room);

        private void Foots(TacSimAct post, params TacSimAct[] more)
        {
            State.Wire(post, () => State.Work, TacSimJobsSection.InHand);
            var after = post.After;
            post.After = () =>
            {
                _went = new TacSimPostWent(State.Work.Data);
                after();
                Hud.AskForTrade();
            };
            _block.Foot.Button(post, height: TacSimKitButton.Normal, least: 180f);
            _block.Foot.Why(Tab.Refusals.Of(post.Id), TacSimKitLine.Tone.Refused);
            foreach (var act in more.Where(act => act != null))
            {
                if (act.Command != null)
                    act.After = () =>
                    {
                        Hud.AskForTrade();
                        Hud.Trade?.RefreshLocker();
                    };
                _block.Foot.Button(act, height: TacSimKitButton.Normal);
                _block.Foot.Why(Tab.Refusals.Of(act.Id), TacSimKitLine.Tone.Refused);
            }
        }

        // ---- A haul -----------------------------------------------------------------------------------------------------

        private TacSimAct Ashore(TacSimTradeAndShipState trade)
        {
            bool isAtBerth = trade != null && trade.AtBerth && !trade.IsOnPad && (trade.IsAboard || trade.AboardDockedPortHint.Length > 0);
            string why = Hud.NoWayAshore;
            return !isAtBerth ? null : new TacSimAct { Id = AshoreId, Label = "Step ashore", GoesOnce = true, Local = why == null ? Hud.StepAshoreToTrade : (Action)null, Reason = why == null ? null : $"{why}." };
        }

        private List<string> DrawHaul(TacSimTradeAndShipState trade)
        {
            TacSimKitWords.Switch(_of.Root, false);
            foreach (var row in new[] { _hull, _haul, _site }) row.Hide();
            if (!TacSimHaulForm.IsAshore(trade))
            {
                foreach (var row in Rows) row.Hide();
                foreach (var row in new[] { _amountRow, _feeRow, _valueRow }) TacSimKitWords.Switch(row.Root, false);
                _block.Y += _block.Pen.Line(TacSimHaulForm.Ashore, TacSimKitLine.Tone.Reason, Pad, _block.Y, _block.Room);
                _block.Foot.Button(Ashore(trade));
                return new List<string>();
            }
            (_typed.For, _typed.ForName, _typed.WhyFor) = DrawFor();
            var goods = TacSimHaulForm.Goods(_typed, trade);
            Pick(_good, "Good", "Pick a good", goods, goods.Count == 0 ? "nothing to ship" : null);
            _typed.Good = _good.Picked?.Id;
            string unit = _typed.Good == null ? null : TacSimReference.Text("goods", _typed.Good, "unit");
            Type(_amount, _amountRow, "Amount", unit == "t" ? "t" : unit == null || unit == "each" ? null : TacSimFeedWords.UnitWord(unit), _typed.For == null ? TacSimHaulForm.MostWords : null, _typed.Amount, words => _typed.Amount = words);
            Pick(_to, "To which port", "Pick a port", TacSimPostWords.Ports(Hud, TacSimTradeAndShipState.ResolveCanonicalVenuePortId(trade.ActiveVenue)));
            (_typed.Port, _typed.PortName) = (_to.Picked?.Id, _to.Picked?.Words);
            Type(_fee, _feeRow, TacSimPostWords.FeeLabel, "cr", TacSimHaulForm.FeeHint(_typed), _typed.Fee, words => _typed.Fee = words);
            Type(_value, _valueRow, "Declared value", "cr", TacSimHaulForm.BondHint(_typed), _typed.Value, words => _typed.Value = words);
            if (string.IsNullOrEmpty(_typed.For))
            {
                _into.Hide();
                _intoWhom = default;
                (_typed.Into, _typed.IntoName, _typed.WhyInto) = (null, null, null);
            }
            else
            {
                if (_into.Id == null) _into.PickAtOnce(_typed.For);
                PickOrganization(_into, "Into vault of", TacSimPostWords.IntoWhose(State.Accounts.Data, _typed.For, _typed.ForName), _intoWhom.Name);
                (_typed.Into, _typed.IntoName, _typed.WhyInto) = TacSimPostWords.OrganizationOf(_into, State.Accounts, _intoWhom);
                _intoWhom = (_typed.Into, _typed.IntoName);
            }
            _block.Y -= TacSimPickRow.Between;

            Foots(TacSimHaulForm.Post(_typed, trade, TacSimPostWords.CreditsOf(State.Accounts.Data)), TacSimHaulForm.Open(_typed, trade), TacSimHaulForm.Move(_typed, trade));
            // It stands there as soon as the good is picked, and so does the way to mend it.
            _block.Foot.Why(TacSimHaulForm.WhyTooLittle(_typed, trade));
            return TacSimHaulForm.Notes(_typed, trade.PortHereName);
        }

        // ---- An escort --------------------------------------------------------------------------------------------------

        private List<string> DrawEscort()
        {
            foreach (var row in new[] { _good, _into }) row.Hide();
            foreach (var row in new[] { _amountRow, _valueRow }) TacSimKitWords.Switch(row.Root, false);
            TacSimKitWords.Switch(_of.Root, true);
            _of.Show(new[] { new TacSimKitChoice(nameof(TacSimEscortOf.Passage), "A ship on its next passage"), new TacSimKitChoice(nameof(TacSimEscortOf.Haul), "A haul that you posted"), new TacSimKitChoice(nameof(TacSimEscortOf.Field), "A ship or rig in a field") }, _escort.Of.ToString());
            _of.LayOut(Pad, _block.Y, _block.Room, SegmentsHigh);
            _block.Y += SegmentsHigh + 12f;
            (_escort.For, _escort.ForName, _escort.WhyFor) = DrawFor();
            bool isHaul = _escort.Of == TacSimEscortOf.Haul, isField = _escort.Of == TacSimEscortOf.Field;
            (_escort.Hull, _escort.Haul, _escort.Port, _escort.Site) = (null, null, null, null);
            if (isHaul)
            {
                foreach (var row in new[] { _hull, _to, _site }) row.Hide();
                var hauls = TacSimEscortForm.Hauls(State.Work.Data);
                Pick(_haul, "Haul", "Pick a haul", TacSimEscortForm.HaulGroups(hauls), hauls.Count == 0 ? "you posted none" : null);
                _escort.Haul = hauls.Find(row => row["job"].AsString() == _haul.Picked?.Id);
                _escort.HaulNumber = _escort.Haul == null ? null : TacSimJobWords.Number(hauls, _escort.Haul);
            }
            else
            {
                _haul.Hide();
                var hulls = TacSimEscortForm.Hulls(TacSimFormHulls.Of(State.Ships.Data, State.Rigs.Data, State.Assets.Data, Hud.OwnId), _escort.Of, _escort.For);
                Pick(_hull, isField ? "Ship or rig" : "Ship", isField ? "Pick a ship or a rig" : "Pick a docked ship", TacSimFormHulls.Groups(hulls), hulls.Count > 0 ? null : State.Ships.Data == null ? State.Ships.Notice : State.Assets.Data == null ? State.Assets.Notice : isField ? "no ship and no rig" : "no ship is docked");
                _escort.Hull = hulls.Find(one => one.Id == _hull.Picked?.Id);
                _escort.HullName = _escort.Hull == null ? null : TacSimFormHulls.NameIn(hulls, _escort.Hull);
                if (isField)
                {
                    _to.Hide();
                    Pick(_site, "Landing site", "Pick a landing site", TacSimPostWords.Sites(Hud));
                    (_escort.Site, _escort.SiteName) = (_site.Picked?.Id, _site.Picked?.Words);
                }
                else
                {
                    _site.Hide();
                    Pick(_to, "To which port", "Pick a port", TacSimPostWords.Ports(Hud, _escort.Hull?.Venue), _escort.Hull == null ? "pick the ship first" : null);
                    (_escort.Port, _escort.PortName) = _escort.Hull == null ? (null, null) : (_to.Picked?.Id, _to.Picked?.Words);
                }
            }
            Type(_fee, _feeRow, TacSimPostWords.FeeLabel, "cr", "in whole credits", _typed.Fee, words => _typed.Fee = words);
            _escort.Fee = _typed.Fee;
            _escort.WhyNoBoard = TacSimEscortForm.NoBoard(Hud.Trade, State.Ships.Data);
            _block.Y -= TacSimPickRow.Between;
            Foots(TacSimEscortForm.Post(_escort, TacSimPostWords.CreditsOf(State.Accounts.Data)));
            return TacSimEscortForm.Notes(_escort);
        }
    }
}
