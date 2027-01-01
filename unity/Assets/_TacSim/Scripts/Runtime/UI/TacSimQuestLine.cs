using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The quest on the ground: its name, the next step and how much of it is done, on two lines at most. A press opens the page of the quest. Under them stands
    /// the step as a button, and only while no slot and no row in sight does it: that is the one amber button of the screen.
    /// </summary>
    internal sealed class TacSimQuestLine : ITacSimGroundCard
    {
        internal const string Name = "GroundQuest", LineName = "GroundQuestLine", StepName = "GroundQuestStep";
        internal const float LineHigh = 50f, StepHigh = 34f;
        private const float Side = 12f, Diamond = 10f, Gap = 11f, TextLine = 18f, StepTop = 46f, StepButton = TacSimKitButton.InRow, Small = 16f, UnderStep = 8f;
        private const float Slack = 6f;
        private const int MostLines = 2;
        private static readonly string Amber = HexOf(TacSimPalette.Amber);

        private readonly TacSimGround _ground;
        private readonly TacSimHudController _hud;
        private TacSimQuestJournal _journal;
        private readonly RectTransform _root, _touch;
        private readonly TacSimChrome _chrome;
        private readonly Image _diamond;
        private readonly TacSimPanelText _says;
        private readonly TacSimKitCap _cap;
        private readonly TacSimKitButton _step;
        private readonly Text _beside;
        private string _plain = string.Empty;
        private float _high;

        internal TacSimQuestLine(TacSimHudController hud, TacSimGround ground, Font font)
        {
            (_hud, _ground) = (hud, ground);
            _root = TacSimLogPanel.Framed(ground.Into(TacSimGroundPlace.QuestLine), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.OnPanel(TacSimPalette.Amber, 0.60f));
            // The whole line takes the press, and the button under it has its own.
            _touch = TacSimLogPanel.Framed(_root, LineName, 5f, TacSimBarParts.Clear, TacSimBarParts.Clear);
            _chrome = _touch.GetComponent<TacSimChrome>();
            Line = _touch.gameObject.AddComponent<Button>();
            Line.targetGraphic = _touch.GetComponent<Image>();
            Line.colors = new ColorBlock
            {
                normalColor = Color.white, highlightedColor = Color.white, pressedColor = Color.white, selectedColor = Color.white, disabledColor = Color.white, colorMultiplier = 1f,
            };
            Line.onClick.AddListener(() => _journal?.OpenFromGround());
            _touch.gameObject.AddComponent<TacSimLogTouch>().On = (over, held) =>
                _chrome.Wear(new TacSimSkin(held ? TacSimPalette.Raised(0.22f) : over ? TacSimPalette.Raised(0.10f) : TacSimBarParts.Clear, TacSimBarParts.Clear));
            _diamond = TacSimBarParts.Box(_root, "Mark").gameObject.AddComponent<Image>();
            _diamond.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            _diamond.color = TacSimPalette.Amber;
            _diamond.raycastTarget = false;
            _says = new TacSimPanelText(_root, font, 13, TextLine, TacSimFace.Body, TacSimPalette.Text, isMarkup: true);
            _cap = new TacSimKitCap(_root, font, "J");
            foreach (var graphic in _cap.Root.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
            _step = new TacSimKitButton(_root, StepName, font, ground.Acts, StepButton, ownLine: false, listens: false) { Fills = true };
            _beside = TacSimBarParts.Word(_root, font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
            _beside.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_beside);
            TacSimKitWords.Switch(_root, false);
        }

        private static string HexOf(Color32 color) => $"{color.r:X2}{color.g:X2}{color.b:X2}";

        internal Button Line { get; }
        internal TacSimKitButton StepButtonForTests => _step;

        public bool Grows => false;
        public float Least(float width) => _high;

        /// <summary>
        /// What the button does: what the quest asks for now of the one who plays, to hand it in or to have a step recorded, and else the order of the next
        /// step. While the drill asks no amber button stands, since a step could lead away from it.
        /// </summary>
        private TacSimAct Act()
        {
            if (_journal?.RecordsOnGround is { } records) return _ground.AsksNow && records.Kind != TacSimKitKind.Ready ? null : records;
            if (!(_ground.StepAct is { } step)) return null;
            // Its own id for each order, so that the next one does not read `Sent` for the last.
            step.Id = $"{step.Id}:{_ground.Step?.Command}";
            return step;
        }

        /// <summary>`for rig 2`, when the order is not for the rig that the screen shows.</summary>
        private string ForAnother()
        {
            string command = _ground.Step?.Command ?? string.Empty;
            var other = _ground.Site?.Rigs.FirstOrDefault(rig => rig.Slot != _ground.Slot && command.StartsWith($"+tv/{rig.Slot} ", StringComparison.Ordinal));
            return other == null ? null : $"for rig {other.Slot}";
        }

        /// <summary>
        /// The Journal is built after the ground, so it is found with the first draw. The feeds of the rigs draw the ground by themselves, and the quests come
        /// with a feed of their own.
        /// </summary>
        private void FindJournal()
        {
            if (_journal != null || _hud.QuestJournal == null) return;
            _journal = _hud.QuestJournal;
            _journal.OnQuestsPanelUpdated += _ground.Touch;
        }

        public float High(float width)
        {
            FindJournal();
            if (!(_journal?.GroundLine is { } line)) return _high = 0f;
            WriteLine(line, width);
            _high = LineHigh;
            var act = Act();
            float wide = act == null ? 0f : _step.WidthFor(act);
            _step.Show(act, wide);
            if (act != null) _step.Root.anchoredPosition = new Vector2(Side, -StepTop);
            string beside = act == null ? string.Empty : string.Join(". ", new[] { act.Local == null ? ForAnother() : null, _ground.IsSaidOnTheLine(act.Reason) ? null : _step.Line }.Where(words => !string.IsNullOrEmpty(words)));
            TacSimKitWords.Switch(_beside, beside.Length > 0);
            if (act == null) return _high;
            float words = 0f, left = Side + wide + Gap, room = width - Side - left;
            if (beside.Length > 0)
            {
                words = Small * TacSimKitWords.Lines(_beside, beside, room);
                TacSimKitWords.Stand(_beside.rectTransform, left, StepTop + Mathf.Max(0f, (StepButton - words) / 2f), room, words);
            }
            return _high = Mathf.Max(LineHigh + StepHigh, StepTop + words + UnderStep);
        }

        /// <summary>What does not fit is taken from the step. The name of the quest and the count stand whole.</summary>
        private void WriteLine((string Title, string Next, string Count) line, float width)
        {
            float left = Side + Diamond + Gap, room = width - left - Gap - _cap.Width - Side, high = 0f;
            float Lines(string part)
            {
                string title = MushProtocol.EscapeUnityRichText(line.Title), count = line.Count.Replace(' ', '\u00a0');
                string rest = string.Join(" · ", new[] { part, count }.Where(words => words.Length > 0));
                _says.Say($"<b><color=#{Amber}>{title}</color></b>{(rest.Length > 0 ? $" · {MushProtocol.EscapeUnityRichText(rest)}" : string.Empty)}", TacSimPalette.Text);
                // The engine can break a line a little earlier than it measures, so some room is left.
                high = _says.LayOut(left, 0f, room - Slack, null);
                return high / TextLine;
            }
            string next = TacSimKitWords.Cut(line.Next, MostLines, Lines);
            // Between two words, and not in one.
            if (next != line.Next && next.LastIndexOf(' ') is var end && end > 0) next = next.Substring(0, end) + "…";
            Lines(next);
            TacSimKitWords.Stand(_says.Text.rectTransform, left, (LineHigh - high) / 2f, room, high);
            _plain = string.Join(" · ", new[] { line.Title, next, line.Count }.Where(words => words.Length > 0));
            TacSimKitWords.Stand(_diamond.rectTransform, Side, (LineHigh - Diamond) / 2f, Diamond, Diamond);
            TacSimKitWords.Stand(_cap.Root, width - Side - _cap.Width, (LineHigh - TacSimKitCap.Size) / 2f, _cap.Width, TacSimKitCap.Size);
        }

        public void Draw(Rect at)
        {
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            TacSimKitWords.Stand(_touch, 1f, 1f, at.width - 2f, LineHigh - 2f - (_step.Says.Length > 0 ? 4f : 0f));
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public void Follow() { }
        public bool Leaves() => false;
        public void Reset() => _plain = string.Empty;

        public string Words => string.Join("\n", new List<string> { _plain, _step.Says.Length > 0 ? $"[{_step.Says}]{(_step.State == TacSimKitState.Off ? " (off)" : string.Empty)}" : string.Empty, _beside.gameObject.activeSelf ? _beside.text : string.Empty }.Where(words => words.Length > 0));
    }
}
