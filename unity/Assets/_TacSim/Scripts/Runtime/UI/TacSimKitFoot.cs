using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The foot of a page: a row of buttons, over it the sentence of the second press, and under it a place for the reasons. That place is there whenever
    /// there is a button, so no button moves when it goes off or waits. The reasons of the acts come by themselves, each once. Its owner writes all of it
    /// anew at each draw: <see cref="Begin"/>, the buttons, <see cref="High"/>, and <see cref="Lay"/>.
    /// </summary>
    internal sealed class TacSimKitFoot
    {
        internal const float ReasonPlace = 36f, UnderButtons = 6f, OverButtons = 9f, BetweenButtons = 10f, BetweenReasons = 2f, Gap = 8f;

        private sealed class One
        {
            public TacSimAct Act;
            public TacSimKitButton Button;
            public float Width;
            public string Then;
        }

        private readonly RectTransform _into;
        private readonly string _name;
        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly TacSimPagePen _pen;
        private readonly bool _ownsPen;
        private readonly Dictionary<string, TacSimKitButton> _made = new Dictionary<string, TacSimKitButton>();
        private readonly List<One> _row = new List<One>();
        private readonly List<(string Plain, TacSimKitLine.Tone Tone)> _why = new List<(string, TacSimKitLine.Tone)>();
        private (string Words, System.Action Open)? _link;
        private string _then, _deed;
        private List<List<One>> _rows = new List<List<One>>();
        private float _room, _linkWide, _deedHigh;
        private TacSimKitLine _measure;

        /// <param name="name">A button has this name in the scene, with the id of its act behind it.</param>
        /// <param name="pen">That of a page which the foot is a part of: what the foot says stands behind the rest then, and the page begins and ends it. Null for a foot that stands alone.</param>
        internal TacSimKitFoot(RectTransform into, string name, Font font, TacSimKitDesk desk, TacSimPagePen pen = null)
        {
            (_into, _name, _font, _desk) = (into, name, font, desk);
            _ownsPen = pen == null;
            _pen = pen ?? new TacSimPagePen(into, font);
        }

        /// <summary>Whether it says why nothing can be sent at all now. False where another part of the page says that already. The buttons are off all the same, and a reason of their own stands.</summary>
        internal bool SaysWhyNot { get; set; } = true;
        /// <summary>The button of an act in the row, or null.</summary>
        internal TacSimKitButton ButtonOf(string id) => _row.Find(one => one.Button.Id == id)?.Button;
        /// <summary>All that it says, a line each, for one that stands alone.</summary>
        internal string Words => string.Join("\n", _pen.Says);

        internal void Begin()
        {
            _row.Clear();
            _why.Clear();
            (_link, _then) = (null, null);
            if (_ownsPen) _pen.Begin();
        }

        /// <summary>A button behind the others. Its number tells it apart, and it keeps its width while it waits and after it has gone.</summary>
        /// <param name="then">What stands behind its deed while it waits: all that moves by itself.</param>
        internal void Button(TacSimAct act, string then = null, float height = TacSimKitButton.Normal, float least = 0f)
        {
            if (act == null || !act.Offered) return;
            string id = act.Id ?? act.Label;
            if (!_made.TryGetValue(id, out var button) || button.Height != height)
            {
                if (button != null) button.Root.gameObject.SetActive(false);
                _made[id] = button = new TacSimKitButton(_into, _name + id, _font, _desk, height, ownLine: false, listens: false) { Fills = true };
            }
            _row.Add(new One { Act = act, Button = button, Width = Mathf.Max(least, button.WidthFor(act)), Then = then });
            if (_desk.IsArmed(act)) _then = then;
        }

        /// <summary>A reason under the buttons that no act has, whole.</summary>
        internal void Why(string plain, TacSimKitLine.Tone tone = TacSimKitLine.Tone.Reason)
        {
            if (!string.IsNullOrEmpty(plain) && !_why.Exists(line => line.Plain == plain)) _why.Add((plain, tone));
        }

        /// <summary>Words that open a window, at the right end of the place for the reasons. One of them at most.</summary>
        internal void Link(string words, System.Action open) => _link = (words, open);

        /// <summary>Draws the buttons, and takes off the screen those that this draw has not used.</summary>
        /// <param name="room">The width of the foot.</param>
        /// <returns>How high it is now, and 0 when there is nothing in it. <see cref="Lay"/> puts it in its place.</returns>
        internal float High(float room)
        {
            _room = room;
            foreach (var button in _made.Values.Where(one => !_row.Exists(row => row.Button == one))) TacSimKitWords.Switch(button.Root, false);
            _deed = null;
            foreach (var row in _row)
            {
                row.Button.Show(row.Act, row.Width);
                _pen.Says.Add(row.Button.Says);
                if (row.Button.State == TacSimKitState.Armed) _deed = TacSimKitCard.Joined(row.Button.Line, _then);
                else if (SaysWhyNot || row.Button.Line != _desk.WhyNot) Why(row.Button.Line);
            }
            _linkWide = _link is { } link ? _pen.WidthOf(link.Words, face: TacSimFace.Strong) + 16f : 0f;
            _rows = Rows();
            float whyHigh = _why.Sum(line => Measure(line.Plain, _room - _linkWide)) + Mathf.Max(0, _why.Count - 1) * BetweenReasons;
            bool hasFoot = _row.Count > 0 || _why.Count > 0 || _link != null;
            float place = !hasFoot ? 0f : Mathf.Max(_row.Count > 0 ? ReasonPlace : TacSimPagePen.Body, whyHigh);
            float buttons = _rows.Sum(row => row.Max(one => one.Button.Height)) + Mathf.Max(0, _rows.Count - 1) * Gap;
            _deedHigh = _deed == null ? 0f : Measure(_deed, _room);
            return (_deed == null ? 0f : _deedHigh + OverButtons) + (buttons > 0f ? buttons + UnderButtons : 0f) + place;
        }

        /// <summary>
        /// How much higher it is at most while one of its acts waits for the second press than it is now. Whoever keeps that room free from the start has buttons
        /// that do not move at the press, and nothing over them that gives way. <see cref="High"/> was asked right before.
        /// </summary>
        internal float RoomForDeed()
        {
            float most = 0f;
            foreach (var one in _row)
                if (one.Act.IsOn && one.Act.Names != null)
                    most = Mathf.Max(most, Measure(TacSimKitCard.Joined($"Press again{(one.Act.Local == null ? " to send" : string.Empty)}: {one.Act.Names}", one.Then), _room) + OverButtons);
            return Mathf.Max(0f, most - (_deed == null ? 0f : _deedHigh + OverButtons));
        }

        /// <summary>Puts it so far from the upper left corner of what it is in. <see cref="High"/> was asked right before.</summary>
        internal void Lay(float left, float y)
        {
            if (_deed != null) y += _pen.Line(_deed, TacSimKitLine.Tone.Deed, left, y, _room) + OverButtons;
            foreach (var row in _rows)
            {
                float x = left, tall = row.Max(one => one.Button.Height);
                foreach (var one in row)
                {
                    one.Button.Root.anchoredPosition = new Vector2(x, -y - (tall - one.Button.Height) / 2f);
                    x += Mathf.Min(one.Width, _room) + BetweenButtons;
                }
                y += tall + Gap;
            }
            if (_rows.Count > 0) y += UnderButtons - Gap;
            if (_link is { } opens) _pen.Link(opens.Words, left + _room, y, opens.Open);
            foreach (var (plain, tone) in _why) y += _pen.Line(plain, tone, left, y, _room - _linkWide) + BetweenReasons;
            if (_ownsPen) _pen.End();
        }

        private float Measure(string plain, float width)
        {
            _measure ??= new TacSimKitLine(_into, _font);
            float high = _measure.Show(plain, TacSimKitLine.Tone.Reason, width);
            _measure.Show(null, TacSimKitLine.Tone.Reason, 0f);
            return high;
        }

        /// <summary>The buttons that stand beside each other. One that has no room goes under them.</summary>
        private List<List<One>> Rows()
        {
            var rows = new List<List<One>>();
            float left = 0f;
            foreach (var one in _row)
            {
                if (rows.Count == 0 || one.Width > left)
                {
                    rows.Add(new List<One>());
                    left = _room;
                }
                rows[rows.Count - 1].Add(one);
                left -= one.Width + BetweenButtons;
            }
            return rows;
        }
    }
}
