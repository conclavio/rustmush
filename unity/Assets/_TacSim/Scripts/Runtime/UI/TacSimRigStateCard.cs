using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// What the picked rig does, or why it waits, with the acts of that state (<see cref="TacSimGroundState"/>). A plan that has ended stands under it, whatever
    /// the state is. No button moves while it waits for its second press: the place for the sentence of `Dump the hopper` is there before it is asked, and
    /// under an act of the menu, which is seldom, the card gets higher.
    /// </summary>
    internal sealed class TacSimRigStateCard : ITacSimGroundCard
    {
        internal const string Name = "RigStateCard", MenuName = "RigMore", OrePills = "RigOre", ActName = "RigAct_", CloseName = "RigPlanClose";
        private const float Side = 14f, Top = 12f, Foot = 12f, KickerLine = 14f, TitleLine = 21f, UnderKicker = 5f, UnderTitle = 2f, Diamond = 10f, DiamondGap = 7f;
        private const float OverPills = 6f, OverButtons = 10f, Between = 8f, UnderButtons = 7f, OverPlan = 10f, TwoLines = 2f * TacSimKitLine.LineHeight;

        private readonly TacSimGround _ground;
        private readonly TacSimRigPlan _plan;
        private readonly Font _font;
        private readonly RectTransform _root, _words;
        private readonly CanvasGroup _fade;
        private readonly TacSimPagePen _pen, _foot;
        private readonly List<TacSimKitPills> _pills = new List<TacSimKitPills>();
        private readonly Dictionary<string, TacSimKitButton> _buttons = new Dictionary<string, TacSimKitButton>();
        private readonly HashSet<string> _used = new HashSet<string>();
        private readonly TacSimKitMenu _menu;
        private float _high, _atY;
        private string _picked;

        internal TacSimRigStateCard(TacSimGround ground, Font font, TacSimRigPlan plan)
        {
            (_ground, _font, _plan) = (ground, font, plan);
            _root = TacSimLogPanel.Framed(ground.Into(TacSimGroundPlace.Card), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _words = TacSimKitChoices.Root(_root, "RigStateWords");
            _fade = _words.gameObject.AddComponent<CanvasGroup>();
            (_pen, _foot) = (new TacSimPagePen(_words, font), new TacSimPagePen(_root, font));
            _menu = new TacSimKitMenu(_root, MenuName, font, PickMore);
            TacSimKitWords.Switch(_root, false);
        }

        internal TacSimKitButton ButtonOf(string id) => _used.Contains(id) ? _buttons[id] : null;
        /// <summary>The pill of this ore.</summary>
        internal Button PillOf(string family) => _pills.Where(pill => pill.Root.gameObject.activeSelf).SelectMany(pill => pill.Root.GetComponentsInChildren<Button>()).FirstOrDefault(button => button.name == $"{OrePills}_{family}");
        /// <summary>The open menu, a line for each row. Empty while it is closed.</summary>
        internal string MenuShown => _menu.Shown;

        public bool Grows => false;
        public float Least(float width) => _high;

        public float High(float width)
        {
            // This card is there in every state, and the form of a plan is not. So the ticks go by what is known from here.
            _ground.Keep(_plan);
            return _high = Write(_ground.State, width - 2f * Side);
        }

        private float Write(TacSimGroundState state, float wide)
        {
            _pen.Begin();
            _foot.Begin();
            _used.Clear();
            float alpha = state.IsOld && _ground.Site != null ? TacSimKitRows.OldAlpha : 1f;
            if (_fade.alpha != alpha) _fade.alpha = alpha;

            float y = Top;
            _pen.Label(state.Kicker, Side, y);
            bool isBeside = state.Aside.Length > 0 && _pen.WidthOf(state.Kicker.ToUpperInvariant(), 11, TacSimFace.Label) + 2f * Between + AsideWidth(state.Aside) <= wide;
            if (isBeside) Aside(state.Aside, y - 2f, Side + wide);
            y += KickerLine + UnderKicker;
            y += _pen.Text(state.Title, Side, y, wide, 16, TacSimFace.Strong, line: TitleLine) + UnderTitle;
            // The hour of a plan has no room beside its long name.
            if (state.Aside.Length > 0 && !isBeside) y += _pen.Text($"{TacSimGroundWords.Capital(state.Aside)}.", Side, y, wide, ink: TacSimPalette.TextSecondary);
            var menu = Menu(state);
            // The three acts of a plan take the whole row, so the menu stands beside the lines over them.
            bool isOver = menu != null && state.Kind is TacSimGroundKind.Plan or TacSimGroundKind.Parking;
            float from = y, room = isOver ? wide - Button(menu.Id, ActName + menu.Id, TacSimKitButton.InCard).WidthFor(menu) - Between : wide;
            foreach (var line in state.Lines)
            {
                float lead = line.IsOfQuest ? Diamond + DiamondGap : 0f;
                if (line.IsOfQuest) _pen.Mark(TacSimBarParts.Of(TacSimBarParts.Shape.Diamond), TacSimPalette.Amber, Side, y + (TacSimPagePen.Body - Diamond) / 2f, Diamond);
                y += _pen.Text(line.Words, Side + lead, y, room - lead, ink: line.IsOfQuest ? TacSimPalette.Text : TacSimPalette.TextSecondary);
            }
            if (isOver) y = Mathf.Max(y, from + TacSimKitButton.InCard);
            y = Ores(state.Ores, y, wide);
            y = Acts(state, menu, isOver ? from : (float?)null, y, wide);
            if (state.EndedPlan != null) y = Ended(state.EndedPlan, y, wide);
            foreach (var pair in _buttons.Where(pair => !_used.Contains(pair.Key))) pair.Value.Show(null);
            TacSimKitWords.Stand(_words, 0f, 0f, wide + 2f * Side, y + Foot);
            _pen.End();
            _foot.End();
            return Mathf.Ceil(y + Foot);
        }

        /// <summary>A time that is left is a figure by itself. An hour has words.</summary>
        private static TacSimFace FaceOf(string aside) => char.IsDigit(aside[0]) ? TacSimFace.Number : TacSimFace.Body;
        private float AsideWidth(string aside) => _pen.WidthOf(aside, face: FaceOf(aside));
        private void Aside(string aside, float y, float rightEnd) => _pen.Text(aside, 0f, y, 0f, face: FaceOf(aside), ink: _ground.Acts.WhyNot == null ? TacSimPalette.Text : TacSimPalette.TextOff, rightEnd: rightEnd);

        /// <summary>The ores of this pocket. What is picked here is what slot 3 mines. None is marked as the better one.</summary>
        private float Ores(IReadOnlyList<string> ores, float y, float wide)
        {
            for (int i = ores.Count; i < _pills.Count; i++) TacSimKitWords.Switch(_pills[i].Root, false);
            if (ores.Count == 0) return y;
            y += OverPills;
            const string label = "this pocket has";
            _foot.Text(label, Side, y + (TacSimKitPills.Height - TacSimPagePen.Body) / 2f, wide, ink: TacSimPalette.TextMuted);
            float x = Side + _foot.WidthOf(label) + Between;
            for (int i = 0; i < ores.Count; i++)
            {
                if (i == _pills.Count) _pills.Add(new TacSimKitPills(_root, OrePills, _font, _ground.PickOre));
                var pill = _pills[i];
                TacSimKitWords.Switch(pill.Root, true);
                pill.Show(new[] { new TacSimKitChoice(ores[i], TacSimGroundWords.Ore(ores[i]), isOfQuest: ores[i] == _ground.QuestFamily) }, _ground.Ore);
                float end = pill.LayOut(x, y);
                if (end > Side + wide && x > Side)
                {
                    y += TacSimKitPills.Height + 4f;
                    end = pill.LayOut(Side, y);
                }
                x = end + TacSimKitPills.Gap;
                _foot.Says.Add(ores[i] == _ground.Ore ? $"({TacSimGroundWords.Ore(ores[i])})" : TacSimGroundWords.Ore(ores[i]));
            }
            return y + TacSimKitPills.Height;
        }

        private TacSimAct ActOf(string id) => id switch
        {
            TacSimGroundState.PlanAct => _ground.PlanForm,
            TacSimGroundState.ClearAct => _ground.ClearPlan,
            TacSimGroundState.StopAct => _ground.Stop,
            TacSimGroundState.DumpAct => _ground.Dump,
            _ => null,
        };

        /// <summary>
        /// The button of the menu, or null when there is nothing in it. An act of the menu that waits for its second press, or is on its way, has a button
        /// of its own in that place.
        /// </summary>
        private TacSimAct Menu(TacSimGroundState state)
        {
            var more = _ground.More;
            var pick = _picked == null ? default : more.FirstOrDefault(one => one.Act.Id == _picked);
            if (_picked != null && (pick.Act == null || !_ground.Acts.IsArmed(pick.Act) && !_ground.Acts.IsOut(pick.Act)))
            {
                // What it was about has gone, so the press falls back.
                if (pick.Act == null) _ground.Acts.Disarm();
                (_picked, pick) = (null, default);
            }
            // The state has no menu while a plan works the rig, and the plan can be read then too.
            if (more.Count == 0 || !state.Acts.Contains(TacSimGroundState.MoreAct) && !(state.Kind is TacSimGroundKind.Plan or TacSimGroundKind.Parking))
            {
                _menu.Leave();
                return null;
            }
            if (pick.Act == null) return new TacSimAct { Id = TacSimGroundState.MoreAct, Label = "More", Local = OpenMenu };
            // What it is about stands in the sentence, and the button has the room of the menu.
            pick.Act.Label = pick.Name;
            return pick.Act;
        }

        /// <param name="over">Where the button of the menu stands when it is not in the row, or null.</param>
        private float Acts(TacSimGroundState state, TacSimAct menu, float? over, float y, float wide)
        {
            var acts = state.Acts.Select(ActOf).Where(act => act != null).ToList();
            // `Dump the hopper` can wait here. Its sentence has two lines, and they have their place before the press.
            bool canWait = acts.Any(act => act.Names != null);
            if (menu != null) acts.Add(menu);
            if (acts.Count == 0) return y;

            y += OverButtons;
            float x = Side;
            var whys = new List<string>();
            string deed = null;
            foreach (var act in acts)
            {
                var button = Button(act.Id, ActName + act.Id, TacSimKitButton.InCard);
                float its = button.WidthFor(act);
                bool isApart = act == menu && over != null;
                if (!isApart && x + its > Side + wide && x > Side) (x, y) = (Side, y + TacSimKitButton.InCard + Between);
                button.Show(act, its);
                button.Root.anchoredPosition = new Vector2(act == menu ? Side + wide - its : x, isApart ? -over.Value : -y);
                _foot.Says.Add(button.State == TacSimKitState.Off ? $"{button.Says} (off)" : button.Says);
                x += its + Between;
                if (button.State == TacSimKitState.Armed) deed = button.Line;
                else if (button.Line.Length > 0 && !IsSaid(state, button.Line) && !whys.Contains(button.Line)) whys.Add(button.Line);
            }
            y += TacSimKitButton.InCard;
            if (deed == null && whys.Count == 0 && !canWait) return y;
            y += UnderButtons;
            float under = 0f;
            if (deed != null) under = _foot.Line(deed, TacSimKitLine.Tone.Deed, Side, y, wide);
            else foreach (string why in whys) under += _foot.Line(TacSimGroundWords.Capital(why).TrimEnd('.') + ".", TacSimKitLine.Tone.Reason, Side, y + under, wide);
            return y + (canWait ? Mathf.Max(TwoLines, under) : under);
        }

        private bool IsSaid(TacSimGroundState state, string why) => _ground.IsSaidOnTheLine(why) || state.Title == why || state.Lines.Any(line => line.Words == why);

        private TacSimKitButton Button(string id, string name, float height)
        {
            if (!_buttons.TryGetValue(id, out var button)) _buttons[id] = button = new TacSimKitButton(_root, name, _font, _ground.Acts, height, ownLine: false, listens: false) { Fills = true };
            _used.Add(id);
            return button;
        }

        /// <summary>The server's line of a plan that is over, until the next one is filed or this is closed.</summary>
        private float Ended(string words, float y, float wide)
        {
            y += OverPlan;
            _foot.Hairline(1f, y, wide + 2f * Side - 2f);
            y += OverPlan;
            var close = Button(CloseName, CloseName, TacSimKitButton.InTable);
            var act = _ground.ClearPlan;
            float its = close.WidthFor(act), high = _foot.Text(words, Side, y + 4f, wide - its - Between, ink: TacSimPalette.TextSecondary);
            close.Show(act, its);
            close.Root.anchoredPosition = new Vector2(Side + wide - its, -y);
            _foot.Says.Add(close.State == TacSimKitState.Off ? $"{close.Says} (off)" : close.Says);
            return y + Mathf.Max(TacSimKitButton.InTable, high + 4f);
        }

        private void OpenMenu()
        {
            var at = _buttons[TacSimGroundState.MoreAct].Root;
            var choices = _ground.More.Select(one => new TacSimKitChoice(one.Act.Id, one.Act.Label, one.Aside, _ground.ShortlyOff(one.Act))).ToList();
            _menu.Open(new Vector2(at.anchoredPosition.x + at.sizeDelta.x, -at.anchoredPosition.y - Between / 2f), _ground.ScreenFrom(_atY), null, choices, null, upward: true);
        }

        private void PickMore(string id)
        {
            _picked = id;
            _ground.PressMore(id);
            _ground.Touch();
        }

        public void Draw(Rect at)
        {
            _atY = at.y;
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            // What lies beside the rig can have changed under an open menu.
            if (_menu.IsOpen) OpenMenu();
        }

        public void SetShown(bool on)
        {
            if (!on) _menu.Leave();
            TacSimKitWords.Switch(_root, on);
        }

        public void Follow() => _menu.Follow();
        public bool Leaves() => _menu.Leave();

        public void Reset()
        {
            _menu.Leave();
            _picked = null;
            _plan.Forget();
        }

        public string Words => string.Join("\n", _pen.Says.Concat(_foot.Says));
    }
}
