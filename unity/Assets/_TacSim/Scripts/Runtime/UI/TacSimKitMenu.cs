using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// What a list stands in that lies open over everything of its window: a canvas of its own, a pane under it that takes the presses beside the
    /// list and only closes it, and the frame. After it has closed it still takes the presses for a moment.
    /// </summary>
    internal sealed class TacSimKitSheet
    {
        /// <summary>From its middle to each edge of what takes the presses beside the list. No screen is as large.</summary>
        private const float Beyond = 8000f;

        private readonly RectTransform _parent;
        private readonly Canvas _canvas;
        private bool _isOpen;
        private float _holdsUntil = float.MinValue;

        /// <param name="name">Its parts are `name_List`, `name_Beside` and `name_Panel`.</param>
        /// <param name="isBare">Nothing beside the list takes a press, since what it lies over goes on, as a fight does. Its owner closes it, and Esc. For a moment after that only its own place takes the presses.</param>
        internal TacSimKitSheet(RectTransform parent, string name, float radius, bool isBare = false)
        {
            _parent = parent;
            Root = TacSimBarParts.Box(parent, $"{name}_List");
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            _canvas = Root.gameObject.AddComponent<Canvas>();
            _canvas.vertexColorAlwaysGammaSpace = true;
            Root.gameObject.AddComponent<GraphicRaycaster>();
            var frame = Root.gameObject.AddComponent<TacSimKitChooserFrame>();
            frame.On = Follow;
            frame.Gone = () => _isOpen = false;
            // First, so that the rows lie over it.
            var beside = TacSimBarParts.Box(Root, $"{name}_Beside");
            if (isBare) TacSimBarParts.Place(beside, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            else TacSimBarParts.Place(beside, Vector2.up, Vector2.up, new Vector2(-Beyond, -Beyond), new Vector2(Beyond, Beyond));
            beside.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            var closes = beside.gameObject.AddComponent<Button>();
            closes.targetGraphic = beside.GetComponent<Image>();
            closes.onClick.AddListener(() => Leave());
            Panel = TacSimLogPanel.Framed(Root, $"{name}_Panel", radius, TacSimPalette.PanelSolid, TacSimPalette.ControlBorder);
            TacSimKitWords.Switch(Root, false);
        }

        internal RectTransform Root { get; }
        internal RectTransform Panel { get; }
        internal bool IsOpen => _isOpen && _parent.gameObject.activeInHierarchy;

        /// <summary>It has closed, or has let go of the presses that it still took for a moment.</summary>
        internal event Action OnLeft;

        /// <summary>Opens it where it stands. Under a part that is off it stays closed, or it would stand there by itself once that comes back.</summary>
        internal void Open()
        {
            if (!_parent.gameObject.activeInHierarchy) return;
            _isOpen = true;
            TacSimKitWords.Switch(Panel, true);
            TacSimKitWords.Switch(Root, true);
            Rise();
        }

        /// <summary>The engine takes an order only while the canvas is on the screen. It is the next one over that of the window.</summary>
        private void Rise()
        {
            int under = 0;
            for (Transform at = _parent; at != null; at = at.parent)
                if (at.GetComponent<Canvas>() is { } canvas && canvas != null && (canvas.overrideSorting || canvas.rootCanvas == canvas))
                {
                    under = canvas.sortingOrder;
                    break;
                }
            _canvas.overrideSorting = true;
            _canvas.sortingOrder = under + 1;
        }

        /// <summary>Closes the list, for Esc too.</summary>
        /// <returns>False when it was not open.</returns>
        internal bool Leave()
        {
            bool was = IsOpen;
            _isOpen = false;
            TacSimKitWords.Switch(Panel, false);
            // The second press of a quick hand would fall on what lies under the list, such as a button that sells.
            if (was) _holdsUntil = Time.unscaledTime + TacSimKitDesk.HoldSeconds;
            OnLeft?.Invoke();
            Follow();
            return was;
        }

        /// <summary>In each frame while the list, or what takes the presses in its place, is on the screen.</summary>
        internal void Follow()
        {
            if (_isOpen || Time.unscaledTime < _holdsUntil) return;
            OnLeft?.Invoke();
            TacSimKitWords.Switch(Root, false);
        }

        /// <summary>A point for a list of this size, as near to this one as it can be whole within a rectangle.</summary>
        internal static Vector2 Within(Vector2 at, Vector2 size, Rect within) =>
            new Vector2(Mathf.Max(within.xMin, Mathf.Min(at.x, within.xMax - size.x)), Mathf.Max(within.yMin, Mathf.Min(at.y, within.yMax - size.y)));
    }

    /// <summary>
    /// A list of choices that lies open over everything of its window: a head when it has one, and a row for each choice with a check at the
    /// one that is picked. A press beside it only closes it. <see cref="TacSimKitChooser"/> hangs one under its pill. Without a pill
    /// <see cref="Open(Vector2, Rect, string, IReadOnlyList{TacSimKitChoice}, string, bool)"/> puts one beside a thing that was pressed.
    /// </summary>
    internal sealed class TacSimKitMenu
    {
        internal const float RowHeight = 32f, HeadHeight = 26f, Least = 200f;
        internal const float Edge = 4f, Pad = 10f, Check = 14f, CheckGap = 8f;
        private const float AsideGap = 24f;
        private sealed class Row
        {
            public TacSimLogButton Button;
            public Text Aside;
            public Image Mark;
        }

        private readonly string _name;
        private readonly Font _font;
        private readonly bool _countsAside;
        private readonly Action<string> _pick;
        private readonly TacSimKitSheet _sheet;
        private readonly RectTransform _panel;
        private readonly Dictionary<string, Row> _rows = new Dictionary<string, Row>();
        private readonly List<Row> _shown = new List<Row>();
        private Image _headFill;
        private Text _head;
        private float _headHigh;

        /// <param name="name">Its parts are `name_List`, `name_Beside` and `name_Panel`, and each row is the name with its id behind it.</param>
        /// <param name="pick">It is closed when this is called.</param>
        /// <param name="countsAside">What stands at the right of a row is a count, in the face of the figures.</param>
        /// <param name="isBare">As of <see cref="TacSimKitSheet"/>.</param>
        internal TacSimKitMenu(RectTransform parent, string name, Font font, Action<string> pick, bool countsAside = false, bool isBare = false)
        {
            (_name, _font, _pick, _countsAside) = (name, font, pick, countsAside);
            _sheet = new TacSimKitSheet(parent, name, 4f, isBare);
            _sheet.OnLeft += () => OnLeft?.Invoke();
            _panel = _sheet.Panel;
        }

        internal RectTransform Root => _sheet.Root;
        internal bool IsOpen => _sheet.IsOpen;
        internal int Count => _shown.Count;

        /// <summary>It has closed, or has let go of the presses that it still took for a moment.</summary>
        internal event Action OnLeft;

        /// <summary>Writes the rows, also while it is closed.</summary>
        internal void Write(IReadOnlyList<TacSimKitChoice> choices, string on, string head = null)
        {
            WriteHead(head);
            _shown.Clear();
            foreach (var choice in choices)
            {
                if (!_rows.TryGetValue(choice.Id, out var row)) _rows.Add(choice.Id, row = Make(choice.Id));
                bool off = !string.IsNullOrEmpty(choice.WhyOff);
                if (row.Button.Word.text != choice.Words) row.Button.Say(choice.Words);
                if (row.Aside.text != (choice.Behind ?? string.Empty)) row.Aside.text = choice.Behind ?? string.Empty;
                if (row.Button.Off != off) row.Button.Off = off;
                TacSimKitWords.Switch(row.Mark, choice.Id == on);
                TacSimKitWords.Switch(row.Button.Root, true);
                _shown.Add(row);
            }
            foreach (var row in _rows.Values)
                if (!_shown.Contains(row)) TacSimKitWords.Switch(row.Button.Root, false);
        }

        private void WriteHead(string head)
        {
            bool any = !string.IsNullOrEmpty(head);
            _headHigh = any ? HeadHeight : 0f;
            if (_head == null)
            {
                if (!any) return;
                _headFill = TacSimBarParts.Box(_panel, $"{_name}_Head").gameObject.AddComponent<Image>();
                _headFill.color = TacSimPalette.Raised(0.07f);
                _headFill.raycastTarget = false;
                _head = TacSimBarParts.Word(_headFill.transform, _font, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
                TacSimFonts.Wear(_head, TacSimFace.Label);
            }
            TacSimKitWords.Switch(_headFill, any);
            _head.text = (head ?? string.Empty).ToUpperInvariant();
        }

        private Row Make(string id)
        {
            var button = new TacSimLogButton(_panel, $"{_name}_{id}", _font, string.Empty, 13, FontStyle.Normal, TacSimLogButton.Look.Row, 3f, TextAnchor.MiddleLeft);
            button.Button.onClick.AddListener(() =>
            {
                Leave();
                _pick?.Invoke(id);
            });
            var aside = TacSimBarParts.Word(button.Root, _font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted);
            if (_countsAside) TacSimFonts.Wear(aside, TacSimFace.Number);
            return new Row { Button = button, Aside = aside, Mark = TacSimPanelShapes.Put(button.Root, TacSimPanelShape.Check, Check, TacSimPalette.Cyan) };
        }

        /// <summary>Lays out the rows at the width that they need, and at least at this one.</summary>
        /// <returns>The size of the list.</returns>
        internal Vector2 LayOut(float least)
        {
            float names = 0f, asides = 0f, left = Pad + Check + CheckGap;
            foreach (var row in _shown)
            {
                names = Mathf.Max(names, row.Button.WordWidth);
                asides = Mathf.Max(asides, row.Aside.text.Length == 0 ? 0f : AsideGap + Mathf.Ceil(row.Aside.preferredWidth));
            }
            float across = Mathf.Max(least, 2f * Edge + left + names + asides + Pad);
            if (_headHigh > 0f) across = Mathf.Max(across, 2f * (Edge + Pad) + Mathf.Ceil(_head.preferredWidth));
            // Under a head the rows begin with it, so that its fill reaches the frame.
            float top = _headHigh > 0f ? 1f + _headHigh : Edge, high = top + RowHeight * _shown.Count + Edge;
            float rowWide = across - 2f * Edge;
            TacSimPanelColumn.Stand(_panel, 0f, 0f, across, high);
            if (_headHigh > 0f)
            {
                TacSimPanelColumn.Stand(_headFill.rectTransform, 1f, 1f, across - 2f, _headHigh);
                TacSimPanelColumn.Stand(_head.rectTransform, Edge + Pad - 1f, 0f, across - 2f * (Edge + Pad), _headHigh);
            }
            for (int i = 0; i < _shown.Count; i++)
            {
                var row = _shown[i];
                TacSimPanelColumn.Stand(row.Button.Root, Edge, top + i * RowHeight, rowWide, RowHeight);
                if (row.Button.Word.rectTransform.offsetMin.x != left) row.Button.Word.rectTransform.offsetMin = new Vector2(left, 0f);
                TacSimPanelColumn.Stand(row.Mark.rectTransform, Pad, (RowHeight - Check) / 2f, Check, Check);
                if (row.Aside.rectTransform.offsetMax.x != -Pad) TacSimBarParts.Place(row.Aside.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-Pad, 0f));
            }
            return new Vector2(across, high);
        }

        /// <summary>
        /// Opens it with its upper left corner at a point, or as near to that as it can be whole within a rectangle. Both are measured from the
        /// upper left corner of what it is in, to the right and down.
        /// </summary>
        /// <param name="upward">The point is for its lower right corner: for a button at the foot of a window, over which the list stands.</param>
        internal void Open(Vector2 at, Rect within, string head, IReadOnlyList<TacSimKitChoice> choices, string on, bool upward = false)
        {
            Write(choices, on, head);
            if (_shown.Count == 0)
            {
                Leave();
                return;
            }
            var size = LayOut(Least);
            var to = TacSimKitSheet.Within(upward ? at - size : at, size, within);
            Stand(to.x, to.y, size);
            Open();
        }

        /// <summary>The open list goes with its box when the window gets another size.</summary>
        internal void StandAt(Vector2 at, Rect within)
        {
            if (!IsOpen) return;
            var size = Root.sizeDelta;
            var to = TacSimKitSheet.Within(at, size, within);
            Stand(to.x, to.y, size);
        }

        internal void Stand(float x, float y, Vector2 size) => TacSimKitChoices.Place(Root, x, y, size.x, size.y);

        /// <summary>Opens it where it stands, with the rows that it has.</summary>
        internal void Open()
        {
            if (_shown.Count > 0) _sheet.Open();
        }

        /// <summary>Closes the list, for Esc too.</summary>
        /// <returns>False when it was not open.</returns>
        internal bool Leave() => _sheet.Leave();

        /// <summary>In each frame while the list, or what takes the presses in its place, is on the screen.</summary>
        internal void Follow() => _sheet.Follow();

        /// <summary>The words on it, a line each: its head, and each row with what stands at its right. The picked one has a check before it. Empty while it is closed.</summary>
        internal string Shown
        {
            get
            {
                if (!IsOpen) return string.Empty;
                var lines = new List<string>();
                if (_headHigh > 0f) lines.Add(_head.text);
                foreach (var row in _shown)
                    lines.Add($"{(row.Mark.gameObject.activeSelf ? "✓ " : string.Empty)}{row.Button.Word.text}{(row.Aside.text.Length > 0 ? $" | {row.Aside.text}" : string.Empty)}");
                return string.Join("\n", lines);
            }
        }
    }

    /// <summary>Tells a list of choices of each frame, and that its window went away.</summary>
    internal sealed class TacSimKitChooserFrame : MonoBehaviour
    {
        internal Action On, Gone;

        private void LateUpdate() => On?.Invoke();
        // It may switch nothing on or off here: its window is on the way out itself.
        private void OnDisable() => Gone?.Invoke();
    }
}
