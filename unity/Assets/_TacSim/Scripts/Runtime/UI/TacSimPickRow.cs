using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// A row of a form with a box to pick from, and under it a field for a number while `Type a number` is picked. It keeps what the player picked and typed. Its
    /// owner draws it on a card, and says then where that card stands, since the list lies over the whole page.
    /// </summary>
    internal sealed class TacSimPickRow
    {
        internal const float Between = 8f;
        /// <summary>With less room under its box the list stands over it.</summary>
        private const float LeastBelow = 190f;
        /// <summary>A field beside its box, and the air between the two.</summary>
        private const float BesideWide = 168f, BesideGap = 8f;

        private readonly TacSimKitFormRow _row, _typedRow;
        private readonly TacSimKitBox _box;
        private readonly TacSimKitField _typed;
        private readonly TacSimKitPicker _picker;
        private readonly Action _changed;
        private List<TacSimKitPickGroup> _groups = new List<TacSimKitPickGroup>();
        private Rect _at;
        private Vector2 _card, _page;
        private string _words = string.Empty;

        /// <param name="on">The card.</param>
        /// <param name="lists">Lies over the page at the same place.</param>
        /// <param name="name">Its box is `name_Box`, and a row of its list is the name with the id behind it.</param>
        /// <param name="changed">The player picked or typed something, and the acts of the form would do another thing now.</param>
        /// <param name="redraw">Its list opened or closed.</param>
        internal TacSimPickRow(RectTransform on, RectTransform lists, string name, Font font, Action changed, Action redraw)
        {
            _changed = changed;
            _row = new TacSimKitFormRow(on, $"{name}_Row", font);
            _typedRow = new TacSimKitFormRow(on, $"{name}_TypedRow", font);
            _box = new TacSimKitBox(_row.Root, $"{name}_Box", font, () =>
            {
                Toggle();
                redraw();
            }, onRaised: true);
            _typed = new TacSimKitField(_typedRow.Root, $"{name}_Typed", font, () => null) { SaysWhy = false };
            _picker = new TacSimKitPicker(lists, name, font, Pick);
            _picker.OnLeft += redraw;
        }

        /// <summary>The id of what is picked, or null. It stays when it has gone from the list, so that it is there again with the next answer.</summary>
        internal string Id { get; private set; }
        /// <summary>What is picked and can still be picked, or null.</summary>
        internal TacSimKitPick Picked => Id == null ? null : _groups.SelectMany(group => group.Rows).FirstOrDefault(pick => pick.Id == Id && pick.WhyOff == null);
        internal string Typed => _words.Trim();
        /// <summary>The label of the field for what is typed.</summary>
        internal string TypedLabel { get; set; } = "Number";
        /// <summary>The field for what is typed stands at the right end of the box, which gives way, and not on a row of its own. For a form that has no height to spare.</summary>
        internal bool TypesBeside { get; set; }
        internal bool IsTyped => Picked?.Id == TacSimAccountPicks.ByNumber;
        internal TacSimKitPicker Picker => _picker;
        internal TacSimKitField Field => _typed;
        internal string Shown => _box.Shown;

        internal void Pick(string id)
        {
            if (id == Id) return;
            (Id, _words) = (id, string.Empty);
            _changed();
        }

        /// <summary>What stands there from the start, such as the player themselves. It is no change of the player, and nobody is told.</summary>
        internal void PickAtOnce(string id) => (Id, _words) = (id, string.Empty);

        internal void Forget()
        {
            Leave();
            (Id, _words) = (null, string.Empty);
            _typed.Empty();
        }

        internal bool Leave() => _picker.Leave();

        internal void Follow()
        {
            _picker.Follow();
            _typed.Follow();
        }

        internal void Hide()
        {
            Leave();
            TacSimKitWords.Switch(_row.Root, false);
            TacSimKitWords.Switch(_typedRow.Root, false);
        }

        /// <param name="whyOff">Why there is nothing to pick from, or null.</param>
        /// <param name="typedHint">In the field for a number.</param>
        /// <returns>The height with the air under it.</returns>
        internal float Draw(string label, string hint, List<TacSimKitPickGroup> groups, string whyOff, string typedHint, float x, float y, float width)
        {
            _groups = groups;
            TacSimKitWords.Switch(_row.Root, true);
            var pick = Picked;
            bool typed = IsTyped, beside = typed && TypesBeside;
            float wide = width - TacSimKitFormRow.LabelWidth - (beside ? BesideWide + BesideGap : 0f), typedWide = beside ? BesideWide : wide;
            _box.Show(new TacSimKitBoxLook { Words = pick?.Words, Aside = pick?.Aside, Hint = hint, WhyOff = whyOff, IsOpen = _picker.IsOpen });
            _box.LayOut(0f, 0f, wide);
            _at = new Rect(x + TacSimKitFormRow.LabelWidth, y, wide, TacSimKitBox.Height);
            float high = _row.LayOut(label, _box.Root, wide, null, x, y, width) + Between;
            TacSimKitWords.Switch(_typedRow.Root, typed);
            if (!typed) return high;
            _typed.LayOut(new TacSimKitFieldLook
            {
                IsInForm = true, Height = TacSimKitFormRow.ControlHeight, Hint = typedHint, Words = _words, Most = 40,
                OnEdit = words =>
                {
                    _words = words ?? string.Empty;
                    _changed();
                },
            }, typedWide);
            if (beside)
            {
                // The row without its label, so far to the right that its control stands behind the box.
                _typedRow.LayOut(null, _typed.Root, typedWide, null, x + wide + BesideGap, y, TacSimKitFormRow.LabelWidth + typedWide);
                return high;
            }
            return high + _typedRow.LayOut(TypedLabel, _typed.Root, wide, null, x, y + high, width) + Between;
        }

        /// <summary>After the card was put in its place: an open list goes with its box, and has what the last answer brought.</summary>
        internal void Stand(Vector2 card, Vector2 page)
        {
            (_card, _page) = (card, page);
            if (!_picker.IsOpen) return;
            _picker.Show(_groups, Id);
            var (at, within) = Place();
            _picker.StandAt(at, within);
        }

        private (Vector2 At, Rect Within) Place()
        {
            float left = _card.x + _at.x, over = _card.y + _at.y - TacSimKitBox.UnderBox, under = _card.y + _at.yMax + TacSimKitBox.UnderBox;
            return _page.y - under >= LeastBelow ? (new Vector2(left, under), new Rect(0f, under, _page.x, _page.y - under)) : (new Vector2(left, over), new Rect(0f, 0f, _page.x, over));
        }

        private void Toggle()
        {
            if (_picker.Leave()) return;
            var (at, within) = Place();
            _picker.Open(at, _at.width, within, _groups, Id);
        }
    }
}
