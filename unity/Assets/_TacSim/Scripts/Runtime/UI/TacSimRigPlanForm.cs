using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The mark of a reading before its name in a row of the form, as the map has it.</summary>
    internal sealed class TacSimRigPlanMark : ITacSimKitPart
    {
        private const float Size = 16f;
        private readonly TacSimChartLines _lines;

        internal TacSimRigPlanMark(Transform into)
        {
            Root = TacSimKitChoices.Root(into, "PlanMark");
            Root.sizeDelta = new Vector2(Size, Size);
            _lines = TacSimChartLines.Make(Root, "PlanMarkLines");
            TacSimKitWords.Stand((RectTransform)_lines.transform, 0f, 0f, Size, Size);
        }

        public RectTransform Root { get; }
        public float Width => Size;

        public void Show(object what)
        {
            TacSimKitWords.Switch(Root, what is TacSimGroundMark);
            if (!(what is TacSimGroundMark mark)) return;
            var drawn = new List<TacSimChartLines.Line>();
            TacSimGroundMarks.Draw(drawn, new Vector2(Size / 2f, Size / 2f), mark, TacSimGroundMarks.InkOf(mark));
            _lines.Show(drawn);
        }
    }

    /// <summary>
    /// The form of a plan, in place of the readings and the hopper: the pockets that the player has read, to tick in the order to work, and whole blocks by
    /// their letters. The rows stand nearest first, as the readings do, and none is ticked or marked for the player.
    /// </summary>
    internal sealed class TacSimRigPlanForm : ITacSimGroundCard
    {
        internal const string Name = "RigPlanForm", OreName = "RigPlanOre", BlockName = "RigPlanBlock_", FootName = "RigPlan_", FieldsKey = "fields";
        private const float Side = 14f, HeadHigh = 30f, OreHigh = 38f, RowHigh = TacSimKitTable.Low, LeastRows = 3f * RowHigh, Gap = 8f, Edge = 1f;
        private const float BlockWide = 54f, BlockHigh = 26f, BlockGap = 5f, LabelHigh = 20f, FootEdge = 10f, UnderButtons = 6f;
        private const string Shut = "shut", Fields = "Sound it first, or take its block.", WhatABlockDoes = "sounds the block, then mines all that reads fair or better";

        private readonly TacSimGround _ground;
        private readonly TacSimRigPlan _plan;
        private readonly Font _font;
        private readonly RectTransform _root, _view, _rows, _under;
        private readonly TacSimPagePen _pen, _low;
        private readonly TacSimKitChooser _ore;
        private readonly TacSimKitTable _table;
        private readonly ScrollRect _scroll;
        private readonly TacSimKitButton _file, _close;
        private readonly Dictionary<string, TacSimLogButton> _blocks = new Dictionary<string, TacSimLogButton>();
        private readonly List<string> _blocksShown = new List<string>();
        private float _top, _rowsHigh, _underHigh;
        private (int Slot, string Family)? _listed;

        internal TacSimRigPlanForm(TacSimGround ground, Font font, TacSimRigPlan plan)
        {
            (_ground, _font, _plan) = (ground, font, plan);
            _root = TacSimLogPanel.Framed(ground.Into(TacSimGroundPlace.Plan), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _pen = new TacSimPagePen(_root, font);
            _view = TacSimBarParts.Box(_root, "RigPlanView");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _rows = TacSimKitChoices.Root(_view, "RigPlanRows");
            var head = TacSimKitChoices.Root(_root, "RigPlanHead");
            _table = new TacSimKitTable(head, _rows, font, ground.Acts, RowHigh)
            {
                Columns = new[]
                {
                    new TacSimKitColumn { Least = 26f }, new TacSimKitColumn { Least = 84f }, new TacSimKitColumn { Least = 120f, Grows = true }, new TacSimKitColumn { Least = 50f, IsRight = true },
                    // Nothing stands in the last one: the bar of the pane lies there.
                    new TacSimKitColumn { Least = 6f },
                },
                MakePart = on => new TacSimRigPlanMark(on), PartColumn = 1,
            };
            TacSimKitWords.Switch(head, false);
            _scroll = TacSimKitScroll.Make(_view, _rows);
            _under = TacSimKitChoices.Root(_root, "RigPlanUnder");
            _low = new TacSimPagePen(_under, font);
            TacSimKitButton Make(string id) => new TacSimKitButton(_under, FootName + id, font, ground.Acts, TacSimKitButton.Wide, ownLine: false, listens: false) { Fills = true };
            (_file, _close) = (Make(TacSimGround.FilePlanId), Make(Shut));
            // Last, so that its list lies over the rows.
            _ore = new TacSimKitChooser(_root, OreName, font, ground.PickTab);
            TacSimKitWords.Switch(_root, false);
        }

        internal TacSimKitTable Table => _table;
        internal TacSimKitButton FileButton => _file;
        internal TacSimKitButton CloseButton => _close;
        /// <summary>The order as it would go out now.</summary>
        internal TacSimAct File => _ground.FilePlan(_plan);
        internal Button BlockOf(string letter) => _blocksShown.Contains(letter) ? _blocks[letter].Button : null;

        public bool Grows => true;
        public float Least(float width) => _top + Mathf.Min(_rowsHigh, LeastRows) + _underHigh;

        public float High(float width)
        {
            float wide = width - 2f * Side;
            _pen.Begin();
            _low.Begin();
            string rig = $"Plan for rig {_ground.Slot}";
            _pen.Label($"{rig} · tick in the order to work", Side, (HeadHigh - 14f) / 2f);
            _pen.Hairline(Edge, HeadHigh - 1f, width - 2f * Edge);
            _top = HeadHigh + WriteOre(HeadHigh, width);
            if (_plan.Dropped != null) _top += _pen.Line(_plan.Dropped, TacSimKitLine.Tone.Reason, Side, _top, wide) + Gap;
            _pen.Hairline(Edge, _top, width - 2f * Edge);
            _top += 1f;
            bool isOld = _ground.IsOfAnotherPick || _ground.Refused != null;
            _rowsHigh = _table.Draw(Rows(), width - 2f * Edge, isOld);
            if (_rowsHigh <= 0f) _rowsHigh = Gap + _pen.Text(_ground.Site?.NoReadings ?? TacSimGroundState.AskingForMap, Side, _top + Gap, wide, ink: TacSimPalette.TextSecondary) + Gap;
            _underHigh = WriteUnder(wide);
            _pen.End();
            _low.End();
            return _top + _rowsHigh + _underHigh;
        }

        private float WriteOre(float y, float width)
        {
            var families = _ground.Site?.Families ?? Array.Empty<string>();
            _ore.Show(families.Select(family => new TacSimKitChoice(family, $"of {TacSimGroundWords.Ore(family)}", family == _ground.QuestFamily ? "the quest needs it" : null)).ToList(), _ground.Tab);
            TacSimKitWords.Switch(_ore.Root, families.Count > 0);
            _ore.LayOut(width - Side, y + (OreHigh - TacSimKitPills.Height) / 2f);
            _pen.Text($"{_plan.Ticks.Count} of {TacSimRigPlan.Most} ticked", Side, y + (OreHigh - TacSimPagePen.Body) / 2f, width, ink: TacSimPalette.TextSecondary);
            if (families.Count > 0) _pen.Says.Add($"of {TacSimGroundWords.Ore(_ground.Tab)}");
            return OreHigh;
        }

        private List<TacSimKitTableRow> Rows()
        {
            var site = _ground.Site;
            var rows = new List<TacSimKitTableRow>();
            if (site == null) return rows;
            bool isOld = _ground.IsOfAnotherPick;
            rows.AddRange(site.Rows.Where(row => !row.IsField).Select(row => Row(row.Target, _plan.StateOf(row), row.IsWorkedOut ? "worked out" : _plan.IsInABlock(row.Target) ? $"{row.Words} · in block {TacSimRigPlan.BlockOf(row.Target)}" : row.Words, TacSimGroundMarks.Of(row), isOld)));
            // One that left the list is still in the plan, so it can be taken out.
            if (!isOld) rows.AddRange(_plan.OutOfTheList(site).Select(target => Row(target, TacSimTick.On, "no longer in the list", new TacSimGroundMark(TacSimGroundSign.Pocket), false)));
            var fields = site.Rows.Where(row => row.IsField).ToList();
            if (fields.Count == 0) return rows;
            rows.Add(new TacSimKitTableRow { Key = FieldsKey, Group = "Fields, scanned", Aside = Fields });
            rows.AddRange(fields.Select(row => Row(row.Target, null, row.Words, TacSimGroundMarks.Of(row), isOld)));
            return rows;
        }

        private TacSimKitTableRow Row(string target, TacSimTick? tick, string words, TacSimGroundMark mark, bool isOld)
        {
            bool isOn = tick == TacSimTick.On, isQuiet = tick == null || tick == TacSimTick.Cannot;
            var ink = isQuiet ? TacSimKitInk.Quiet : TacSimKitInk.Plain;
            return new TacSimKitTableRow
            {
                Key = target, Tick = tick, IsPicked = isOn, Part = mark, Open = isQuiet || isOld ? null : () => Toggle(target),
                Cells = new[]
                {
                    null, new TacSimKitCell { Words = target, IsStrong = true, IsWhole = true, Ink = ink }, new TacSimKitCell { Words = words, Ink = ink },
                    isOn ? new TacSimKitCell { Words = _plan.PlaceOf(target), IsWhole = true } : null,
                },
            };
        }

        /// <summary>What the server said was about other ticks.</summary>
        private void Toggle(string target)
        {
            _plan.Toggle(target);
            _ground.Refusals.Turned(TacSimGround.FilePlanId);
            _ground.Touch();
        }

        private float WriteUnder(float wide)
        {
            float y = Gap;
            _low.Hairline(Edge, 0f, wide + 2f * (Side - Edge));
            y = WriteBlocks(y, wide);
            if (_plan.IsFull) y += _low.Line(TacSimRigPlan.AtMost, TacSimKitLine.Tone.Reason, Side, y, wide) + Gap;
            y += _low.Text(TacSimRigPlan.WhatItDoes(_ground.Site?.IsTrial == true), Side, y, wide, ink: TacSimPalette.TextMuted) + Gap;
            if (_ground.Refusals.Of(TacSimGround.FilePlanId) is { } refused) y += _low.Line(refused, TacSimKitLine.Tone.Refused, Side, y, wide) + Gap;
            float x = Side;
            foreach (var (button, act) in new[] { (_file, File), (_close, new TacSimAct { Id = Shut, Label = "Close", Local = () => _ground.Plans = false }) })
            {
                float its = button.WidthFor(act);
                button.Show(act, its);
                button.Root.anchoredPosition = new Vector2(x, -y);
                _low.Says.Add(button.State == TacSimKitState.Off ? $"{button.Says} (off)" : button.Says);
                x += its + Gap;
            }
            y += TacSimKitButton.Wide + UnderButtons;
            // The place for a reason is always there, so that the buttons stand still with the first tick.
            return y + Mathf.Max(TacSimKitLine.LineHeight, _low.Line(_file.Line, TacSimKitLine.Tone.Reason, Side, y, wide)) + FootEdge;
        }

        /// <summary>One small button for each block that the player has a reading of. A ticked one says its place in the plan.</summary>
        private float WriteBlocks(float y, float wide)
        {
            var letters = _plan.Blocks(_ground.Site);
            foreach (var pair in _blocks.Where(pair => !letters.Contains(pair.Key))) TacSimKitWords.Switch(pair.Value.Root, false);
            _blocksShown.Clear();
            _blocksShown.AddRange(letters);
            if (letters.Count == 0) return y;
            _low.Label("Whole blocks", Side, y + 2f);
            y += LabelHigh;
            float x = Side;
            foreach (string letter in letters)
            {
                if (!_blocks.TryGetValue(letter, out var button))
                {
                    _blocks[letter] = button = new TacSimLogButton(_under, BlockName + letter, _font, string.Empty, 13, FontStyle.Normal, TacSimLogButton.Look.Pill, BlockHigh / 2f);
                    button.Button.onClick.AddListener(() => Toggle(letter));
                }
                bool isOn = _plan.Has(letter);
                string says = isOn ? $"{letter} {_plan.PlaceOf(letter)}" : letter;
                if (button.Word.text != says) button.Say(says);
                (button.IsOn, button.Off) = (isOn, !isOn && _plan.IsFull);
                if (x + BlockWide > Side + wide) (x, y) = (Side, y + BlockHigh + BlockGap);
                TacSimPanelColumn.Stand(button.Root, x, y, BlockWide, BlockHigh);
                TacSimKitWords.Switch(button.Root, true);
                _low.Says.Add(button.Off ? $"{says} (off)" : says);
                x += BlockWide + BlockGap;
            }
            return y + BlockHigh + 4f + _low.Text(WhatABlockDoes, Side, y + BlockHigh + 4f, wide, ink: TacSimPalette.TextMuted) + Gap;
        }

        public void Draw(Rect at)
        {
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            float room = Mathf.Max(0f, at.height - _top - _underHigh);
            TacSimKitWords.Stand(_view, Edge, _top, at.width - 2f * Edge, room);
            TacSimKitScroll.Fit(_scroll, at.width - 2f * Edge, _rowsHigh, room);
            var listed = (_ground.Slot, _ground.Site?.Family ?? string.Empty);
            if (_listed != listed) TacSimKitScroll.ScrollTo(_scroll, 0f, _rowsHigh, room);
            _listed = listed;
            TacSimKitWords.Stand(_under, 0f, at.height - _underHigh, at.width, _underHigh);
        }

        public void SetShown(bool on)
        {
            if (!on) _ore.Leave();
            TacSimKitWords.Switch(_root, on);
        }

        public void Follow() => _ore.Follow();
        public bool Leaves() => _ore.Leave();

        public void Reset()
        {
            _ore.Leave();
            _listed = null;
            _plan.Forget();
        }

        public string Words => string.Join("\n", _pen.Says.Concat(_table.Shown).Concat(_low.Says));
    }
}
