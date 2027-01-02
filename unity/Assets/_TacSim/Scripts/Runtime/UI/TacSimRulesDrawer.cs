using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The rules of the machine and its mind, in the place of the contacts, the squad and the own body. Mind, profile, posture and the two switches stand, and
    /// the rules scroll under them, each with the sentence of the server whole. What it shows is what the newest frame has, so a rule that could not go is still there.
    /// </summary>
    internal sealed class TacSimRulesDrawer : ITacSimGroundCard
    {
        internal const string Name = "FightDrawer", CloseId = "fight:drawer:close", ProfileName = "DrawerProfile", PostureName = "DrawerPosture", PercentName = "DrawerPercent", ActName = "DrawerAct_", RuleName = "DrawerRule_";
        internal const float Head = 34f;
        private const float Side = 14f, Top = 8f, LabelWide = 64f, MindRow = 24f, RowGap = 6f, OverRule = 9f, UnderRule = 9f, SwitchGap = 6f, UnderSwitch = 4f, PercentGap = 6f, RulesHead = 38f, Foot = 8f, Gap = 8f;
        private const float RulePad = 7f, RuleLine = 18f, RemoveRoom = 84f, ScrollRoom = 8f, ListOver = 3f;
        /// <summary>So much of the rules is in sight however little room there is: one of two lines.</summary>
        private const float LeastRules = 54f;
        internal static readonly string[] Postures = { "return", "guard", "hold" };

        private sealed class Row
        {
            internal RectTransform Root;
            internal Text Words;
            internal Image Rule;
            internal TacSimKitButton Remove;
            internal string Says;
        }

        private readonly TacSimFight _fight;
        private readonly Func<Vector2> _screen;
        private readonly Font _font;
        private readonly RectTransform _root, _view, _content;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitButton _close, _lock, _fire, _clear;
        private readonly TacSimKitBox _profile;
        private readonly TacSimKitMenu _profiles, _percents;
        private readonly TacSimKitSegments _posture;
        private readonly TacSimKitBox _percent;
        private readonly ScrollRect _scroll;
        private readonly List<Row> _rows = new List<Row>();
        private float _fixed, _whole, _atY, _profileY, _percentY;
        private (long Match, string Callsign) _of;

        /// <param name="screen">How large the screen is, for the lists that open out of it.</param>
        internal TacSimRulesDrawer(TacSimFight fight, Font font, Func<Vector2> screen)
        {
            (_fight, _font, _screen) = (fight, font, screen);
            _root = TacSimLogPanel.Framed(fight.Into(TacSimFightPlace.Drawer), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _pen = new TacSimPagePen(_root, font);
            TacSimKitButton Button(string id, float high, bool half = false) => new TacSimKitButton(_root, ActName + id, font, fight.Acts, high, ownLine: false, half: half, listens: false);
            (_close, _lock, _fire, _clear) = (Button(CloseId, TacSimKitButton.InGroup), Button(TacSimFight.RuleLockId, TacSimKitButton.InCard, half: true), Button(TacSimFight.RuleFireId, TacSimKitButton.InCard, half: true), Button(TacSimFight.RulesClearId, TacSimKitButton.InTable));
            _profile = new TacSimKitBox(_root, ProfileName, font, () => Toggle(_profiles));
            _percent = new TacSimKitBox(_root, PercentName, font, () => Toggle(_percents));
            _posture = new TacSimKitSegments(_root, PostureName, font, word => Press(fight.Posture(word)), shares: true);
            _view = TacSimBarParts.Box(_root, "DrawerView");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimKitChoices.Root(_view, "DrawerRules");
            _scroll = TacSimKitScroll.Make(_view, _content);
            _profiles = new TacSimKitMenu(_root, ProfileName + "s", font, name => Press(fight.Profile(name)), isBare: true);
            _percents = new TacSimKitMenu(_root, PercentName + "s", font, one => fight.Percent = int.Parse(one), countsAside: false, isBare: true);
            TacSimKitWords.Switch(_root, false);
        }

        private void Press(TacSimAct act)
        {
            if (_fight.Acts.CanGo(act)) _fight.Acts.Press(act);
        }

        // ---- For the tests -----------------------------------------------------------------------------------

        internal TacSimKitButton Close => _close;
        internal TacSimKitButton LockSwitch => _lock;
        internal TacSimKitButton FireSwitch => _fire;
        internal TacSimKitButton Clear => _clear;
        internal TacSimKitBox Profile => _profile;
        internal TacSimKitBox Percent => _percent;
        internal TacSimKitMenu Profiles => _profiles;
        internal TacSimKitMenu Percents => _percents;
        internal Button PostureOf(string word) => _posture.Root.GetComponentsInChildren<Button>(true).First(button => button.name == $"{PostureName}_{word}");
        internal TacSimKitButton RemoveOf(int slot) => _rows.FirstOrDefault(row => row.Root.gameObject.activeSelf && row.Remove.Id == TacSimFight.RuleId + slot)?.Remove;
        internal ScrollRect Scroll => _scroll;

        // ---- Drawing -----------------------------------------------------------------------------------------

        public bool Grows => false;
        public float Least(float width) => _fixed + Mathf.Min(_whole, LeastRules) + Foot;

        public float High(float width)
        {
            (_fixed, _whole) = (0f, 0f);
            if (_fight.Frame == null) return 0f;
            _fixed = Write(width);
            _whole = WriteRules(width);
            return Mathf.Ceil(_fixed + _whole + Foot);
        }

        public void Draw(Rect at)
        {
            _atY = at.y;
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            float seen = Mathf.Max(0f, at.height - _fixed - Foot);
            TacSimKitWords.Stand(_view, 1f, _fixed, at.width - 2f, seen);
            TacSimKitScroll.Fit(_scroll, at.width - 2f, _whole, seen);
            var seat = (_fight.Frame.Match, _fight.Frame.Callsign);
            if (_of != seat) TacSimKitScroll.ScrollTo(_scroll, 0f, _whole, seen);
            _of = seat;
            if (_profiles.IsOpen) Open(_profiles);
            if (_percents.IsOpen) Open(_percents);
        }

        private float Write(float width)
        {
            var (frame, mind) = (_fight.Frame, _fight.Frame.Mind);
            float right = width - Side, wide = width - 2f * Side, from = Side + LabelWide;
            _pen.Begin();
            _pen.Label("Rules and mind", Side, (Head - 14f) / 2f);
            var close = new TacSimAct { Id = CloseId, Label = "Close", Local = () => _fight.DrawerIsOpen = false };
            float its = _close.WidthFor(close);
            _close.Show(close, its);
            _close.Root.anchoredPosition = new Vector2(right - its, -(Head - TacSimKitButton.InGroup) / 2f);
            int count = frame.Rules.Count;
            _pen.Text(_fight.FreeSlots is { } free ? $"{count} of {count + free} slots" : TacSimFightWords.Count(count, "rule"), 0f, (Head - 15f) / 2f, 0f, 12, ink: TacSimPalette.TextSecondary, rightEnd: right - its - Gap);
            _pen.Hairline(1f, Head, width - 2f);

            float y = Head + Top;
            bool hasMind = mind != null, hasProfiles = hasMind && mind.Profiles.Count > 1;
            void Name(string words, float high) => _pen.Text(words, Side, y + (high - TacSimPagePen.Body) / 2f, LabelWide, ink: TacSimPalette.TextMuted);
            if (hasMind)
            {
                Name("Mind", MindRow);
                // The server has a name for a doctrine of the house alone.
                _pen.Text(mind.Name ?? "your own", from, y + (MindRow - TacSimPagePen.Body) / 2f, right - from);
                y += MindRow + RowGap;
            }
            TacSimKitWords.Switch(_profile.Root, hasProfiles);
            if (!hasProfiles) _profiles.Leave();
            string whySwitch = null;
            if (hasProfiles)
            {
                // Any other one tells why none can be taken now.
                whySwitch = _fight.Acts.WhyNot ?? _fight.Profile(mind.Profiles.First(one => one != mind.Profile)).Reason;
                Name("Profile", TacSimKitBox.Height);
                _profile.Show(new TacSimKitBoxLook { Words = mind.Profile, Aside = $"{mind.Active + 1} of {mind.Profiles.Count}", WhyOff = whySwitch == null ? null : mind.IsBuiltIn || whySwitch == _fight.Acts.WhyNot ? "off" : whySwitch, IsOpen = _profiles.IsOpen });
                _profile.LayOut(from, y, right - from);
                _pen.Says.Add(_profile.Shown);
                _profileY = y;
                y += TacSimKitBox.Height + RowGap;
            }
            TacSimKitWords.Switch(_posture.Root, hasMind);
            if (hasMind)
            {
                Name("Posture", TacSimKitSegments.Low);
                var acts = Postures.Select(word => (Word: word, Why: word == frame.Posture ? null : _fight.Acts.WhyNot ?? _fight.Posture(word).Reason)).ToList();
                bool isOff = acts.Any(one => one.Why != null);
                _posture.Show(acts.Select(one => new TacSimKitChoice(one.Word, char.ToUpperInvariant(one.Word[0]) + one.Word.Substring(1), whyOff: isOff ? one.Why ?? "off" : null)).ToList(), frame.Posture);
                _posture.LayOut(from, y, 186f, TacSimKitSegments.Low);
                _pen.Says.Add(string.Join(" ", acts.Select(one => one.Word == frame.Posture ? $"({one.Word})" : one.Word)) + (isOff ? " (off)" : string.Empty));
                y += TacSimKitSegments.Low;
                // One reason for both.
                if (mind.IsBuiltIn) y += RowGap + _pen.Line(TacSimFightWords.BuiltInMind, TacSimKitLine.Tone.Reason, Side, y + RowGap, wide);
                y += OverRule;
                _pen.Hairline(1f, y, width - 2f);
                y += UnderRule;
            }
            y = Switches(y, wide, right);

            y += OverRule - SwitchGap;
            _pen.Hairline(1f, y, width - 2f);
            if (count == 0) _pen.Text("No rules", Side, y + (RulesHead - TacSimPagePen.Body) / 2f, wide, ink: TacSimPalette.TextMuted);
            else _pen.Label("Rules", Side, y + (RulesHead - 14f) / 2f);
            var clear = _fight.RulesClear;
            float clearWide = _clear.WidthFor(clear);
            _clear.Show(clear, clearWide);
            _clear.Root.anchoredPosition = new Vector2(right - clearWide, -y - (RulesHead - TacSimKitButton.InTable) / 2f);
            if (clear.Offered) _pen.Says.Add(Said(_clear));
            y += RulesHead;
            _pen.End();
            return y;
        }

        private static string Said(TacSimKitButton button) => button.State == TacSimKitState.Off ? $"{button.Says} (off)" : button.Says;

        /// <summary>Two switches under each other, so that the words of both states fit. What holds one back stands under it.</summary>
        private float Switches(float y, float wide, float right)
        {
            foreach (var (button, act) in new[] { (_lock, _fight.RuleLock), (_fire, _fight.RuleFire) })
            {
                // The figure is for a rule that is not set yet. One that stands has its own in its sentence.
                bool hasPercent = button == _fire && _fight.Frame.Rules.All(rule => !rule.Fires) && _fight.Frame.Guns.Count > 0;
                float its = hasPercent ? wide - PercentWide - PercentGap : wide;
                button.Show(act, its);
                button.Root.anchoredPosition = new Vector2(Side, -y);
                _pen.Says.Add($"{act.Cap} {Said(button)}");
                if (button == _fire)
                {
                    TacSimKitWords.Switch(_percent.Root, hasPercent);
                    if (!hasPercent) _percents.Leave();
                    else
                    {
                        _percent.Show(new TacSimKitBoxLook { Words = $"{_fight.Percent}%", IsOpen = _percents.IsOpen });
                        // It has the height of a field, and the button beside it is a little lower.
                        _percent.LayOut(right - PercentWide, y - (TacSimKitBox.Height - TacSimKitButton.InCard) / 2f, PercentWide);
                        _percentY = y - (TacSimKitBox.Height - TacSimKitButton.InCard) / 2f;
                    }
                }
                y += TacSimKitButton.InCard;
                if (button.State == TacSimKitState.Off && act.Reason != null) y += UnderSwitch + _pen.Line(Sentence(act.Reason), TacSimKitLine.Tone.Reason, Side, y + UnderSwitch, wide);
                y += SwitchGap;
            }
            return y;
        }

        private const float PercentWide = 84f;
        private static string Sentence(string why) => char.ToUpperInvariant(why[0]) + why.Substring(1).TrimEnd('.') + ".";

        private float WriteRules(float width)
        {
            var rules = _fight.Frame.Rules;
            float y = 0f, wide = width - 2f, room = wide - Side - RemoveRoom - Side - ScrollRoom;
            for (int i = 0; i < rules.Count; i++)
            {
                if (i == _rows.Count) _rows.Add(Make());
                var (row, rule) = (_rows[i], rules[i]);
                TacSimKitWords.Switch(row.Root, true);
                TacSimKitWords.Switch(row.Rule, true);
                TacSimKitWords.Stand(row.Rule.rectTransform, 0f, 0f, wide, 1f);
                float text = RuleLine * TacSimKitWords.Lines(row.Words, rule.Text, room), high = Mathf.Max(text, TacSimKitButton.InTable) + 2f * RulePad;
                TacSimKitWords.Stand(row.Words.rectTransform, Side - 1f, (high - text) / 2f, room, text);
                var act = _fight.Rule(rule.Slot);
                float its = row.Remove.WidthFor(act);
                row.Remove.Show(act, its);
                row.Remove.Root.anchoredPosition = new Vector2(wide - Side - ScrollRoom + 1f - its, -RulePad);
                row.Says = $"{rule.Text} | {Said(row.Remove)}";
                TacSimKitWords.Stand(row.Root, 0f, y, wide, high);
                y += high;
            }
            for (int i = rules.Count; i < _rows.Count; i++) TacSimKitWords.Switch(_rows[i].Root, false);
            return y;
        }

        private Row Make()
        {
            var row = new Row { Root = TacSimKitChoices.Root(_content, $"{RuleName}{_rows.Count + 1}") };
            row.Rule = TacSimBarParts.Box(row.Root, "Rule").gameObject.AddComponent<Image>();
            (row.Rule.color, row.Rule.raycastTarget) = (TacSimPalette.Hairline, false);
            row.Words = TacSimBarParts.Word(row.Root, _font, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.Text);
            row.Words.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(row.Words);
            row.Remove = new TacSimKitButton(row.Root, $"{RuleName}{_rows.Count + 1}_Remove", _font, _fight.Acts, TacSimKitButton.InTable, ownLine: false, listens: false);
            return row;
        }

        // ---- Lists -------------------------------------------------------------------------------------------

        private void Toggle(TacSimKitMenu list)
        {
            bool wasOpen = list.IsOpen;
            LeaveLists();
            if (!wasOpen) Open(list);
            _fight.Touch();
        }

        private bool LeaveLists() => _profiles.Leave() | _percents.Leave();

        private void Open(TacSimKitMenu list)
        {
            bool isProfile = list == _profiles;
            if (isProfile && !_profile.Button.interactable)
            {
                list.Leave();
                return;
            }
            var mind = _fight.Frame.Mind;
            var choices = isProfile ? mind.Profiles.Select(one => new TacSimKitChoice(one, one)).ToList() : _fight.Percents.Select(one => new TacSimKitChoice($"{one}", $"{one}%")).ToList();
            var (size, box) = (_screen(), (isProfile ? _profile : _percent).Root);
            float top = TacSimFight.ColumnTop + _atY - ((RectTransform)_root.parent).anchoredPosition.y, left = size.x - TacSimFrameLayout.SideMargin - TacSimFight.ColumnWidth;
            list.Open(new Vector2(box.anchoredPosition.x, (isProfile ? _profileY : _percentY) + TacSimKitBox.Height + ListOver), new Rect(-left, -top, size.x - TacSimFrameLayout.SideMargin, size.y - TacSimFrameLayout.BottomMargin), null, choices, isProfile ? mind.Profile : $"{_fight.Percent}");
        }

        public void SetShown(bool on)
        {
            if (!on) LeaveLists();
            TacSimKitWords.Switch(_root, on);
        }

        public void Follow()
        {
            _profiles.Follow();
            _percents.Follow();
        }

        public bool Leaves()
        {
            if (!LeaveLists()) return false;
            _fight.Touch();
            return true;
        }

        public void Reset()
        {
            LeaveLists();
            _of = default;
        }

        public string Words => string.Join("\n", _pen.Says.Concat(_rows.Where(row => row.Root.gameObject.activeSelf).Select(row => row.Says)));
    }
}
