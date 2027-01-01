using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// What the drill asks after a core: what came up, a find with all of its words, whether to go deeper and how often that core is crushed, and how long
    /// the rig waits for an answer. Every sentence is the server's, whole. Both answers look the same. A core that left no question but a find has the
    /// same card, with `Close`.
    /// </summary>
    internal sealed class TacSimDrillCard : ITacSimGroundCard
    {
        internal const string Name = "DrillCard", FindName = "DrillFind", GoName = "DrillGo", LeaveName = "DrillLeave";
        /// <summary>It grows up to this. What is over it is taken from the words of the find, which scroll.</summary>
        internal const float Most = 340f;
        private const float Side = 16f, Top = 12f, Foot = 10f, Head = 20f, Gap = 7f, BoxSide = 12f, BoxTop = 7f, TitleLine = 18f, LeastFind = 2f * TacSimPagePen.Body, ScrollBar = 8f;
        private const float QuestionLine = 26f, Diamond = 10f, OverButtons = 10f, Between = 10f, UnderButtons = 6f, OverWait = 4f;

        private readonly TacSimGround _ground;
        private readonly Action<bool> _covers;
        private readonly RectTransform _root, _box, _view, _lines;
        private readonly TacSimPagePen _pen, _title, _find;
        private readonly TacSimKitTag _heat;
        private readonly TacSimKitButton _go, _leave;
        private readonly ScrollRect _scroll;
        private string _findId;
        private float _high;

        /// <param name="covers">The card has come and covers the rig in the view, or it has gone.</param>
        internal TacSimDrillCard(TacSimGround ground, Font font, Action<bool> covers)
        {
            (_ground, _covers) = (ground, covers);
            _root = TacSimLogPanel.Framed(ground.Into(TacSimGroundPlace.Drill), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.ControlBorder);
            _pen = new TacSimPagePen(_root, font);
            _heat = new TacSimKitTag(_root, font);
            _box = TacSimLogPanel.Framed(_root, FindName, 4f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            _title = new TacSimPagePen(_box, font);
            _view = TacSimBarParts.Box(_box, "DrillFindView");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _lines = TacSimKitChoices.Root(_view, "DrillFindWords");
            _find = new TacSimPagePen(_lines, font);
            _scroll = TacSimKitScroll.Make(_view, _lines);
            // They keep their width when one reads `Sent`, or the other would move under the mouse.
            TacSimKitButton Make(string name) => new TacSimKitButton(_root, name, font, ground.Acts, TacSimKitButton.Normal, ownLine: false, listens: false) { Fills = true };
            (_go, _leave) = (Make(GoName), Make(LeaveName));
            TacSimKitWords.Switch(_root, false);
        }

        internal TacSimKitButton GoButton => _go;
        internal TacSimKitButton LeaveButton => _leave;
        /// <summary>How high the words of the find are, and how much of that is seen.</summary>
        internal (float Whole, float Seen) FindHigh { get; private set; }

        public bool Grows => false;
        public float Least(float width) => _high;

        public float High(float width)
        {
            if (!_ground.HasDrillCard) return _high = 0f;
            _high = Write(width, float.MaxValue);
            // All of it is written once more with fewer lines of the find in sight, when it is higher than the card can be.
            if (_high > Most && FindHigh.Whole > LeastFind) _high = Write(width, Mathf.Max(LeastFind, FindHigh.Whole - (_high - Most)));
            return _high;
        }

        private float Write(float width, float findRoom)
        {
            var rig = _ground.RigNow(_ground.Slot);
            var (ask, find, core) = (rig.Ask, rig.Find, rig.CoreIn(_ground.Site));
            float wide = width - 2f * Side, y = Top;
            _pen.Begin();

            string hole = ask?.Addr is { Length: > 0 } asks ? asks : core?.Addr ?? string.Empty;
            string head = hole.Length > 0 ? $"Hole {hole}" : $"Rig {_ground.Slot}";
            _pen.Label(head, Side, y + (Head - 14f) / 2f);
            float x = Side + _pen.WidthOf(head.ToUpperInvariant(), 11, TacSimFace.Label) + Between, tag = _heat.Show(ask?.Heat, TacSimKitTone.Plain);
            if (tag > 0f)
            {
                _heat.Stand(x, y);
                _pen.Says.Add(ask.Heat);
                x += tag + Between;
            }
            if (ask != null && (ask.DepthT ?? _ground.Site?.RowOf(hole)?.Echo?.DrilledT) is { } depth && depth > 0) _pen.Text($"drilled to {depth} t", x, y + (Head - TacSimPagePen.Body) / 2f, wide - x + Side, ink: TacSimPalette.TextMuted);
            y += Head + Gap;

            if (!string.IsNullOrEmpty(core?.Line)) y += Words13(core.Line, Side, y, wide, TacSimPalette.TextSecondary) + Gap;
            y += WriteFind(find, y, wide, findRoom);
            if (!string.IsNullOrEmpty(core?.Echo)) y += Words13(core.Echo, Side, y, wide, TacSimPalette.TextSecondary) + Gap;
            if (ask == null)
            {
                Button(_go, null, 0f, 0f);
                Button(_leave, _ground.CloseFind, Side, y);
                y += TacSimKitButton.Normal;
            }
            else y = WriteQuestion(rig, ask, y, wide);
            _pen.End();
            return Mathf.Ceil(y + Foot);
        }

        private float Words13(string words, float x, float y, float wide, Color ink) => _pen.Text(words, x, y, wide, ink: ink);

        /// <summary>The find in a box of its own: its title, and under it each line of its words.</summary>
        private float WriteFind(TacSimCoreFind find, float y, float wide, float room)
        {
            bool hasFind = find != null && (find.Title.Length > 0 || find.Lines.Count > 0);
            TacSimKitWords.Switch(_box, hasFind);
            if (!hasFind)
            {
                (_findId, FindHigh) = (null, (0f, 0f));
                return 0f;
            }
            float inBox = wide - 2f * BoxSide, top = BoxTop, lines = 0f;
            _title.Begin();
            top += _title.Text(find.Title, BoxSide, BoxTop, inBox, 13, TacSimFace.Strong, line: TitleLine);
            _title.End();
            _find.Begin();
            foreach (string line in find.Lines) lines += _find.Text(line, 0f, lines, inBox - ScrollBar, ink: TacSimPalette.TextSecondary);
            _find.End();
            float seen = Mathf.Min(lines, room);
            TacSimKitWords.Stand(_box, Side, y, wide, top + seen + BoxTop);
            TacSimKitWords.Stand(_view, BoxSide, top, wide - BoxSide - 2f, seen);
            TacSimKitScroll.Fit(_scroll, inBox, lines, seen);
            if (_findId != find.Id) TacSimKitScroll.ScrollTo(_scroll, 0f, lines, seen);
            (_findId, FindHigh) = (find.Id, (lines, seen));
            return top + seen + BoxTop + Gap;
        }

        private float WriteQuestion(TacSimGroundWords.RigNow rig, TacSimCoreAsk ask, float y, float wide)
        {
            y += _pen.Text(ask.Question, Side, y, wide, 20, TacSimFace.Title, line: QuestionLine) + 4f;
            if (ask.Advice != null) y += Words13(ask.Advice, Side, y, wide, TacSimPalette.Text) + 4f;
            if (_ground.HoleGives is { } gives && _ground.NeedsOre is { Length: > 0 } needs && gives != needs)
            {
                _pen.Mark(TacSimBarParts.Of(TacSimBarParts.Shape.Diamond), TacSimPalette.Amber, Side, y + (TacSimPagePen.Body - Diamond) / 2f, Diamond);
                y += Words13($"The hole gives {TacSimGroundWords.Ore(gives)}. The step needs {TacSimGroundWords.Ore(needs)}.", Side + Diamond + 7f, y, wide - Diamond - 7f, TacSimPalette.Text);
            }
            y += OverButtons;
            // The same act as slot 3, with its risk in the name.
            var go = _ground.Deeper.Copy();
            (go.Label, go.Cap) = (_ground.Risk is { } risk ? $"{go.Label} · {risk}" : go.Label, (TacSimRigSlots.Drill + 1).ToString());
            Button(_go, go, Side, y);
            Button(_leave, _ground.LeaveIt, Side + _go.Root.sizeDelta.x + Between, y);
            y += TacSimKitButton.Normal + UnderButtons;
            // A place for one line is always there, so that no button moves when the answer of the server comes.
            string refused = _ground.DrillRefusal, why = refused ?? (go.Reason == ask.Question ? null : go.Reason);
            y += Mathf.Max(TacSimKitLine.LineHeight, _pen.Line(why, refused != null ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, Side, y, wide));
            if (rig.HomeIc == null) return y;
            string waits = string.Join(" ", TacSimGroundState.HomeLines(rig, _ground.Now, _ground.NowUtc, isShort: true).Select(line => line.Words));
            return waits.Length == 0 ? y : y + OverWait + Words13(waits, Side, y + OverWait, wide, TacSimPalette.TextMuted);
        }

        private void Button(TacSimKitButton button, TacSimAct act, float x, float y)
        {
            button.Show(act, act == null ? 0f : button.WidthFor(act));
            if (act == null) return;
            button.Root.anchoredPosition = new Vector2(x, -y);
            _pen.Says.Add(button.Says);
        }

        public void Draw(Rect at) => TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);

        public void SetShown(bool on)
        {
            if (_root.gameObject.activeSelf == on) return;
            TacSimKitWords.Switch(_root, on);
            _covers(on);
        }

        public void Follow() { }
        /// <summary>Esc is no answer to the drill.</summary>
        public bool Leaves() => false;
        public void Reset() => _findId = null;

        public string Words => string.Join("\n", _box.gameObject.activeSelf ? _pen.Says.Concat(_title.Says).Concat(_find.Says) : _pen.Says);
    }
}
