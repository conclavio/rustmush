using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A row of a list over the strip of the drive.</summary>
    internal sealed class TacSimFightMoreRow
    {
        internal TacSimAct Act;
        internal string Words = string.Empty, Aside = string.Empty;
        /// <summary>The machine does this now.</summary>
        internal bool IsLit;
    }

    /// <summary>
    /// The two lists over the strip of the drive: `More` with what has no place in the slots, and the places of a ground that has more than the strip
    /// has room for. Plain data, out of <see cref="TacSimFight"/>.
    /// </summary>
    internal static class TacSimFightMoreRows
    {
        private static readonly TacSimFightMove[] Moves = (TacSimFightMove[])Enum.GetValues(typeof(TacSimFightMove));

        /// <summary>The jammer, what steers, and last what ends the match. An act that is not for this player is not there.</summary>
        internal static IReadOnlyList<TacSimFightMoreRow> More(TacSimFight fight) =>
            new[] { Row(fight.Jammer) }.Concat(Moves.Select(move => Row(fight.Move(move), AsideOf(move)))).Concat(new[] { Row(fight.Concede), Row(fight.Abort) }).Where(row => row.Act.Offered).ToList();

        internal static IReadOnlyList<TacSimFightMoreRow> Places(TacSimFight fight) => (fight.Ground?.Places ?? Array.Empty<TacSimFightMapData.Place>())
            .Select(place => Row(fight.DriveTo(place.Letter), fight.DrivesTo(place) ? "drives there" : string.Empty, $"{place.Letter}  {place.Name}", fight.DrivesTo(place))).ToList();

        private static TacSimFightMoreRow Row(TacSimAct act, string aside = "", string words = null, bool isLit = false) => new TacSimFightMoreRow { Act = act, Words = words ?? act.Label, Aside = aside, IsLit = isLit };

        private static string AsideOf(TacSimFightMove move) => move switch
        {
            TacSimFightMove.FlankLeft => "45° left of it",
            TacSimFightMove.FlankRight => "45° right of it",
            TacSimFightMove.Angle => "60° off it",
            _ => string.Empty,
        };

        /// <summary>Why the dim ones are off, each reason once. It stands over the rows, and not at each of them.</summary>
        internal static string WhyOff(IReadOnlyList<TacSimFightMoreRow> rows, string noConnection) =>
            noConnection ?? string.Join(" ", rows.Where(row => !row.Act.IsOn && !string.IsNullOrEmpty(row.Act.Reason)).Select(row => row.Act.Reason).Distinct());
    }

    /// <summary>
    /// A list that stands open over the strip of the drive while the fight goes on. Nothing lies under it that takes the presses beside it: one in the
    /// view still locks. It closes with its button, with Esc and with an act that went out, and not with the first press of one that asks.
    /// </summary>
    internal sealed class TacSimFightMenu
    {
        internal const float Width = 272f, RowHeight = 30f;
        private const float Edge = 5f, Pad = 10f, HeadTop = 8f, HeadLine = 17f, HeadFoot = 7f, EndsOver = 11f, EndsHeight = 32f, EndsGap = 6f, CapGap = 8f;
        private const int HeadSize = 12;

        private sealed class View
        {
            internal TacSimLogButton Button;
            internal Text Aside;
            internal TacSimKitCap Cap;
            internal TacSimAct Act;
        }

        private readonly string _name;
        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly Action _went;
        private readonly Text _head;
        private readonly Image _rule;
        private readonly Dictionary<string, View> _rows = new Dictionary<string, View>();
        private readonly Dictionary<string, TacSimAct> _endActs = new Dictionary<string, TacSimAct>();
        private readonly Dictionary<string, TacSimKitButton> _ends = new Dictionary<string, TacSimKitButton>();

        /// <param name="went">An act went out.</param>
        internal TacSimFightMenu(Transform parent, string name, Font font, TacSimKitDesk desk, Action went)
        {
            (_name, _font, _desk, _went) = (name, font, desk, went);
            Root = TacSimLogPanel.Framed(parent, name, 6f, TacSimPalette.PanelSolid, TacSimPalette.ControlBorder);
            _head = TacSimBarParts.Word(Root, font, string.Empty, HeadSize, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextSecondary);
            _head.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_head);
            _rule = TacSimBarParts.Box(Root, "Rule").gameObject.AddComponent<Image>();
            _rule.color = TacSimPalette.Hairline;
            _rule.raycastTarget = false;
            TacSimKitWords.Switch(Root, false);
        }

        internal RectTransform Root { get; }
        internal bool IsOpen => Root.gameObject.activeSelf;

        internal void Close() => TacSimKitWords.Switch(Root, false);

        /// <summary>Draws it with its lower right corner here. What ends the match stands at the foot, under a line and as buttons of their own.</summary>
        internal void Show(IReadOnlyList<TacSimFightMoreRow> rows, string head, float right, float foot)
        {
            var (plain, ends) = (rows.Where(row => row.Act.Kind != TacSimKitKind.Destructive).ToList(), rows.Where(row => row.Act.Kind == TacSimKitKind.Destructive).ToList());
            float y = Edge, inner = Width - 2f * Edge;
            bool hasHead = !string.IsNullOrEmpty(head);
            TacSimKitWords.Switch(_head, hasHead);
            if (hasHead)
            {
                float high = TacSimKitWords.Lines(_head, head, inner - 2f * Pad) * HeadLine;
                TacSimKitWords.Stand(_head.rectTransform, Edge + Pad, HeadTop, inner - 2f * Pad, high);
                y = HeadTop + high + HeadFoot;
            }
            foreach (var view in _rows.Values) view.Act = null;
            foreach (var row in plain)
            {
                Draw(row, y, inner);
                y += RowHeight;
            }
            foreach (var view in _rows.Values.Where(view => view.Act == null)) TacSimKitWords.Switch(view.Button.Root, false);
            TacSimKitWords.Switch(_rule, ends.Count > 0 && plain.Count > 0);
            if (ends.Count > 0)
            {
                TacSimKitWords.Stand(_rule.rectTransform, 1f, y + EndsOver / 2f, Width - 2f, 1f);
                y += EndsOver;
            }
            foreach (var row in ends)
            {
                if (!_ends.TryGetValue(row.Act.Id, out var button)) _ends[row.Act.Id] = button = MakeEnd(row.Act.Id);
                _endActs[row.Act.Id] = row.Act;
                button.Show(row.Act, inner - 2f * Pad);
                button.Root.anchoredPosition = new Vector2(Edge + Pad, -y);
                y += EndsHeight + EndsGap;
            }
            foreach (var other in _ends.Where(one => ends.All(row => row.Act.Id != one.Key))) other.Value.Show(null);
            y += Edge;
            TacSimKitWords.Stand(Root, right - Width, foot - y, Width, y);
            TacSimKitWords.Switch(Root, true);
        }

        private void Draw(TacSimFightMoreRow row, float y, float width)
        {
            if (!_rows.TryGetValue(row.Act.Id, out var view)) _rows[row.Act.Id] = view = Make(row.Act.Id);
            view.Act = row.Act;
            bool isOn = _desk.CanGo(row.Act);
            view.Button.Off = !isOn;
            view.Button.IsOn = row.IsLit;
            view.Button.Say(row.Words);
            view.Aside.text = row.Aside;
            view.Aside.color = isOn ? TacSimPalette.TextMuted : TacSimPalette.TextOff;
            TacSimKitWords.Switch(view.Button.Root, true);
            TacSimKitWords.Stand(view.Button.Root, Edge, y, width, RowHeight);
            float left = Pad;
            if (!string.IsNullOrEmpty(row.Act.Cap))
            {
                view.Cap ??= new TacSimKitCap(view.Button.Root, _font, row.Act.Cap);
                view.Cap.Say(row.Act.Cap);
                view.Cap.Dim(!isOn || row.Act.IsKeyOff);
                TacSimKitWords.Stand(view.Cap.Root, Pad, (RowHeight - TacSimKitCap.Size) / 2f, view.Cap.Width, TacSimKitCap.Size);
                left += view.Cap.Width + CapGap;
            }
            TacSimBarParts.Place(view.Button.Word.rectTransform, Vector2.zero, Vector2.one, new Vector2(left, 0f), new Vector2(-Pad, 0f));
        }

        private TacSimKitButton MakeEnd(string id)
        {
            var button = new TacSimKitButton(Root, $"{_name}_{id}", _font, _desk, EndsHeight, ownLine: false, half: true, listens: false);
            // The first press waits here for the second, in the same place.
            button.Button.onClick.AddListener(() =>
            {
                if (!_desk.IsArmed(_endActs[id])) _went();
            });
            return button;
        }

        private View Make(string id)
        {
            var view = new View { Button = new TacSimLogButton(Root, $"{_name}_{id}", _font, string.Empty, 13, FontStyle.Normal, TacSimLogButton.Look.Row, 3f, TextAnchor.MiddleLeft) };
            view.Button.Button.onClick.AddListener(() =>
            {
                if (!_desk.CanGo(view.Act)) return;
                _desk.Press(view.Act);
                _went();
            });
            view.Aside = TacSimBarParts.Word(view.Button.Root, _font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted);
            TacSimBarParts.Place(view.Aside.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-Pad, 0f));
            return view;
        }

        /// <summary>The act with this id as a press of the mouse, for the tests.</summary>
        internal void Press(string id)
        {
            if (_ends.TryGetValue(id, out var button) && button.Id == id) button.Button.onClick.Invoke();
            else if (_rows.TryGetValue(id, out var view) && view.Act != null && view.Button.Button.interactable) view.Button.Button.onClick.Invoke();
        }

        /// <summary>A line each: what stands over them, then the rows with what is dim. Empty while it is closed.</summary>
        internal string Words => !IsOpen ? string.Empty : string.Join("\n", new[] { _head.gameObject.activeSelf ? _head.text : null }
            .Concat(_rows.Values.Where(view => view.Act != null).OrderByDescending(view => view.Button.Root.offsetMax.y).Select(view =>
                $"{(string.IsNullOrEmpty(view.Act.Cap) ? string.Empty : $"{view.Act.Cap} ")}{view.Button.Word.text}{(view.Aside.text.Length > 0 ? $" | {view.Aside.text}" : string.Empty)}{(view.Button.Off ? " (off)" : string.Empty)}"))
            .Concat(_ends.Values.Where(button => button.Id != null).OrderByDescending(button => button.Root.anchoredPosition.y).Select(button => $"{button.Says}{(button.State == TacSimKitState.Off ? " (off)" : string.Empty)}"))
            .Where(words => !string.IsNullOrEmpty(words)));
    }
}
