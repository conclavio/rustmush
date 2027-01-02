using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.UI.TacSimMoneyState;

namespace TacSim.UI
{
    /// <summary>The three forms of the things and loans.</summary>
    internal enum TacSimLendForm { None, Thing, Unit, Check }

    /// <summary>The form at the lower edge of the things: to lend a thing, to lend a ship or a rig, or to ask who may use one. One of them stands there at a time, in two columns.</summary>
    internal sealed class TacSimLendCard
    {
        internal const string CardName = "LendCard", WhatName = "LendWhat", UseName = "LendUse", WhoName = "LendWho", PurposeName = "LendFor", OnName = "LendOn", MayLendOn = "It may be lent on",
            CheckNote = "An organization can let you use its ship or rig without a loan, and a loan allows nothing any more when its ship or rig has changed hands. This asks the game.";
        private const float Pad = TacSimKitBlock.Pad, Between = 24f, TickWords = 28f;

        private readonly TacSimDeskTab _tab;
        private readonly Action _redraw;
        private readonly Func<IReadOnlyList<(string Id, string Name)>> _people;
        private readonly TacSimKitBlock _block;
        private readonly TacSimPickRow _what, _use, _who;
        private readonly TacSimKitFormRow _purposeRow;
        private readonly TacSimKitField _purpose;
        private readonly RectTransform _onRoot;
        private readonly TacSimKitTick _on;
        private string _for = string.Empty;
        private bool _mayLendOn;

        internal TacSimLendCard(RectTransform into, TacSimDeskTab tab, Font font, Func<IReadOnlyList<(string Id, string Name)>> people, Action redraw)
        {
            (_tab, _people, _redraw) = (tab, people, redraw);
            _block = new TacSimKitBlock(into, CardName, font, tab.Acts) { Foot = { SaysWhyNot = false } };
            var on = _block.Root;
            TacSimPickRow Row(string name) => new TacSimPickRow(on, tab.Host.Lists, name, font, Changed, redraw);
            (_what, _use, _who) = (Row(WhatName), Row(UseName), Row(WhoName));
            _purposeRow = new TacSimKitFormRow(on, $"{PurposeName}_Row", font);
            _purpose = new TacSimKitField(_purposeRow.Root, PurposeName, font, () => null) { SaysWhy = false };
            _onRoot = TacSimBarParts.Box(on, OnName);
            var fill = _onRoot.gameObject.AddComponent<Image>();
            fill.color = TacSimBarParts.Clear;
            var button = _onRoot.gameObject.AddComponent<Button>();
            button.targetGraphic = fill;
            button.onClick.AddListener(() =>
            {
                _mayLendOn = !_mayLendOn;
                Changed();
            });
            _on = new TacSimKitTick(_onRoot);
            TacSimPanelColumn.Stand(_on.Root, 0f, (TacSimKitFormRow.ControlHeight - TacSimKitTick.Size) / 2f, TacSimKitTick.Size, TacSimKitTick.Size);
            var words = TacSimBarParts.Word(_onRoot, font, MayLendOn, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            TacSimPanelColumn.Stand(words.rectTransform, TickWords, 0f, 200f, TacSimKitFormRow.ControlHeight);
        }

        internal TacSimLendForm Form { get; private set; }
        internal TacSimPickRow What => _what;
        internal TacSimPickRow Use => _use;
        internal TacSimPickRow Who => _who;
        internal TacSimKitField Purpose => _purpose;
        internal TacSimKitFoot Foot => _block.Foot;
        private TacSimPickRow[] Rows => new[] { _what, _use, _who };

        /// <summary>A form names somebody, so the party is asked for.</summary>
        internal bool WantsPeople => Form == TacSimLendForm.Thing || Form == TacSimLendForm.Unit;

        /// <summary>Opens a form in place of the other one. The same one again closes it. What stood in the last one does not go to this one.</summary>
        /// <param name="what">What is lent, or null for the player to pick. Then a form that is open stays.</param>
        internal void Turn(TacSimLendForm form, string what = null)
        {
            if (form == Form && what == null) form = TacSimLendForm.None;
            if (form != Form)
            {
                Forget();
                Form = form;
            }
            if (what != null) _what.Pick(what);
            _tab.Acts.Disarm();
            _tab.Acts.RowsMoved();
        }

        private void Changed()
        {
            _tab.Refusals.Turned(TacSimThingRows.LendThingId, TacSimThingRows.LendUnitId, TacSimThingRows.CheckId);
            _redraw();
        }

        internal bool Leave()
        {
            _purpose.Leave();
            return Rows.Aggregate(false, (left, row) => row.Leave() | left);
        }

        internal void Follow()
        {
            foreach (var row in Rows) row.Follow();
            _purpose.Follow();
        }

        internal void Forget()
        {
            foreach (var row in Rows) row.Forget();
            (Form, _for, _mayLendOn) = (TacSimLendForm.None, string.Empty, false);
        }

        internal void Hide()
        {
            Leave();
            _block.Hide();
        }

        /// <returns>How high it is, and 0 while no form is open. Its lower edge stands at the one that it is told.</returns>
        internal float Draw(TacSimMoneyLook look, float width, float foot, Vector2 page)
        {
            if (Form == TacSimLendForm.None)
            {
                Hide();
                return 0f;
            }
            _block.Begin(width);
            _block.Label(Form == TacSimLendForm.Thing ? "Lend a thing" : Form == TacSimLendForm.Unit ? "Lend a ship or a rig" : "Check access");
            float half = Mathf.Floor((_block.Room - Between) / 2f), right = Pad + half + Between, top = _block.Y, left = 0f, beside = 0f;
            bool isThing = Form == TacSimLendForm.Thing, isUnit = Form == TacSimLendForm.Unit;
            var (assets, grants) = (look.Of(Assets), look.Of(Grants));

            var what = isThing ? TacSimThingRows.ThingPicks(assets) : isUnit ? TacSimThingRows.OfferPicks(grants) : TacSimThingRows.UnitPicks(assets, look.Of(Hulls), grants);
            var of = look.View(isThing ? Assets : Grants);
            string none = what[0].Rows.Count > 0 ? null : of.Data == null ? of.Notice : TacSimFeedWords.CutLine(isThing ? assets : grants["can_lend"]) != null ? "not told" : isThing || isUnit ? "nothing to lend now" : "no ship and no rig";
            left += _what.Draw("What", isThing ? "Choose a thing" : "Choose a ship or a rig", what, none, null, Pad, top, half);
            if (isThing) _use.Hide();
            else beside += _use.Draw("For what", "Choose what for", isUnit ? TacSimThingRows.UsePicks(grants, _what.Picked?.Id) : TacSimThingRows.AllUses(), isUnit && _what.Picked == null ? "choose what first" : null, null, right, top, half);
            if (isThing || isUnit)
            {
                // The command for a ship or a rig takes a person alone.
                var people = TacSimAccountPicks.People(null, isThing ? look.Of(Accounts) : JsonNode.Null, look.View(Parties).Data, _people(), look.Me);
                if (isThing) beside += _who.Draw("To", "Pick who gets it", people, null, "such as #12", right, top, half);
                else left += _who.Draw("To", "Pick who gets it", people, null, "such as #12", Pad, top + left, half);
            }
            else _who.Hide();
            TacSimKitWords.Switch(_purposeRow.Root, isThing);
            if (isThing)
            {
                _purpose.LayOut(new TacSimKitFieldLook
                {
                    IsInForm = true, Height = TacSimKitFormRow.ControlHeight, Hint = "if you like", Words = _for, Most = 64,
                    OnEdit = words =>
                    {
                        if (words == _for) return;
                        _for = words ?? string.Empty;
                        Changed();
                    },
                }, half - TacSimKitFormRow.LabelWidth);
                left += _purposeRow.LayOut("For what", _purpose.Root, half - TacSimKitFormRow.LabelWidth, null, Pad, top + left, half) + TacSimPickRow.Between;
            }
            TacSimKitWords.Switch(_onRoot, isUnit);
            if (isUnit)
            {
                _on.Show(_mayLendOn ? TacSimTick.On : TacSimTick.Off);
                TacSimPanelColumn.Stand(_onRoot, right + TacSimKitFormRow.LabelWidth, top + beside, half - TacSimKitFormRow.LabelWidth, TacSimKitFormRow.ControlHeight);
                beside += TacSimKitFormRow.ControlHeight + TacSimPickRow.Between;
            }
            _block.Y = top + Mathf.Max(left, beside) - TacSimPickRow.Between;
            if (Form == TacSimLendForm.Check) _block.Y += 8f + _block.Pen.Text(CheckNote, Pad, _block.Y + 8f, _block.Room, 12, ink: TacSimPalette.TextMuted, line: 16f);

            var form = new TacSimLoanForm { What = _what.Picked?.Id, Use = _use.Picked?.Id, Who = TacSimThingRows.WhoOf(_who.Picked?.Id, _who.Typed), WhoWords = _who.IsTyped ? null : _who.Picked?.Words, Purpose = _for, MayLendOn = _mayLendOn };
            var act = isThing ? look.Wire(TacSimThingRows.LendThing(assets, form), Assets) : isUnit ? look.Wire(TacSimThingRows.LendUnit(grants, form), Grants) : TacSimThingRows.Check(form);
            _block.Foot.Button(act, isUnit ? TacSimThingRows.EndOfParent(grants, look.Frame(Grants), look.Passed(Grants), form.What) : null, least: 120f);
            _block.Foot.Why(look.RefusalOf(act.Id), TacSimKitLine.Tone.Refused);
            if (Form == TacSimLendForm.Check && look.IsOut(act.Id)) _block.Foot.Why(TacSimMoneyRows.InTheLog);
            float high = _block.High();
            var at = new Vector2(0f, foot - high);
            _block.Place(at.x, at.y, high);
            foreach (var row in Rows) row.Stand(at, page);
            return high;
        }
    }
}
