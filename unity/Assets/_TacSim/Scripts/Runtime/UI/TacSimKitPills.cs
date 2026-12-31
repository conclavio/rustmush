using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>One of several things that a window can show. It is a choice of the window alone, and sends nothing.</summary>
    internal readonly struct TacSimKitChoice
    {
        /// <summary><see cref="Aside"/> is said behind the words, such as how many there are. <see cref="WhyOff"/>, or null, takes the choice away and stands in its place.</summary>
        internal readonly string Id, Words, Aside, WhyOff;

        internal TacSimKitChoice(string id, string words, string aside = null, string whyOff = null) => (Id, Words, Aside, WhyOff) = (id, words, aside, whyOff);

        internal string Behind => string.IsNullOrEmpty(WhyOff) ? Aside : WhyOff;
        /// <summary>All of it on one line.</summary>
        internal string Says => string.IsNullOrEmpty(Behind) ? Words : $"{Words} · {Behind}";
    }

    /// <summary>
    /// The buttons of some choices, each by its id, so that it stays the same one under the mouse when another one comes or goes. The name of
    /// each in the scene is that of the group with its id behind it.
    /// </summary>
    internal sealed class TacSimKitChoices
    {
        private readonly RectTransform _root;
        private readonly string _name;
        private readonly Font _font;
        private readonly TacSimLogButton.Look _look;
        private readonly float _radius;
        private readonly Action<string> _pick;
        private readonly Dictionary<string, TacSimLogButton> _buttons = new Dictionary<string, TacSimLogButton>();
        private readonly List<TacSimLogButton> _shown = new List<TacSimLogButton>();

        internal TacSimKitChoices(RectTransform root, string name, Font font, TacSimLogButton.Look look, float radius, Action<string> pick) =>
            (_root, _name, _font, _look, _radius, _pick) = (root, name, font, look, radius, pick);

        internal void Show(IReadOnlyList<TacSimKitChoice> choices, string on)
        {
            _shown.Clear();
            foreach (var choice in choices)
            {
                if (!_buttons.TryGetValue(choice.Id, out var button))
                {
                    string id = choice.Id;
                    button = new TacSimLogButton(_root, $"{_name}_{id}", _font, string.Empty, 13, _look == TacSimLogButton.Look.Segment ? FontStyle.Bold : FontStyle.Normal, _look, _radius);
                    button.Button.onClick.AddListener(() => _pick?.Invoke(id));
                    _buttons.Add(id, button);
                }
                if (button.Word.text != choice.Says) button.Say(choice.Says);
                bool off = !string.IsNullOrEmpty(choice.WhyOff);
                if (button.Off != off) button.Off = off;
                if (button.IsOn != (choice.Id == on)) button.IsOn = choice.Id == on;
                TacSimKitWords.Switch(button.Root, true);
                _shown.Add(button);
            }
            foreach (var button in _buttons.Values)
                if (!_shown.Contains(button)) TacSimKitWords.Switch(button.Root, false);
        }

        /// <summary>Puts them one behind the other.</summary>
        /// <returns>Where the last one ends.</returns>
        internal float LayOut(float inset, float height, float pad, float gap)
        {
            float x = inset;
            foreach (var button in _shown)
            {
                float wide = button.WordWidth + 2f * pad;
                TacSimPanelColumn.Stand(button.Root, x, inset, wide, height);
                x += wide + gap;
            }
            return _shown.Count == 0 ? inset : x - gap;
        }

        internal static RectTransform Root(Transform parent, string name)
        {
            var root = TacSimBarParts.Box(parent, name);
            root.anchorMin = root.anchorMax = root.pivot = Vector2.up;
            return root;
        }

        internal static void Place(RectTransform root, float x, float y, float width, float height)
        {
            var (at, size) = (new Vector2(x, -y), new Vector2(width, height));
            if (root.anchoredPosition != at) root.anchoredPosition = at;
            if (root.sizeDelta != size) root.sizeDelta = size;
        }
    }

    /// <summary>Choices that stand by themselves, such as the views of the Exchange.</summary>
    internal sealed class TacSimKitPills
    {
        internal const float Height = 28f, Pad = 11f, Gap = 6f, Radius = 14f;

        private readonly TacSimKitChoices _choices;

        internal TacSimKitPills(Transform parent, string name, Font font, Action<string> pick)
        {
            Root = TacSimKitChoices.Root(parent, name);
            _choices = new TacSimKitChoices(Root, name, font, TacSimLogButton.Look.Pill, Radius, pick);
        }

        internal RectTransform Root { get; }

        /// <param name="on">The id of the one that is chosen, or null for none. A press on it is told too: a pill can stand alone, and then the press takes it off again.</param>
        internal void Show(IReadOnlyList<TacSimKitChoice> choices, string on) => _choices.Show(choices, on);

        /// <returns>The right end.</returns>
        internal float LayOut(float x, float y)
        {
            float wide = _choices.LayOut(0f, Height, Pad, Gap);
            TacSimKitChoices.Place(Root, x, y, wide, Height);
            return x + wide;
        }
    }

    /// <summary>Choices in one box, of which one is always in force, such as the size of a lot.</summary>
    internal sealed class TacSimKitSegments
    {
        internal const float Height = 36f, Pad = 11f;
        private const float Inset = 3f, PartHeight = 30f, Gap = 2f;

        private readonly TacSimKitChoices _choices;

        internal TacSimKitSegments(Transform parent, string name, Font font, Action<string> pick)
        {
            Root = TacSimKitChoices.Root(parent, name);
            var frame = Root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(frame, TacSimPalette.PanelSolid);
            TacSimChrome.Put(frame, TacSimChrome.Kind.Button, TacSimPalette.PanelSolid, 5f).Wear(new TacSimSkin(new Color(0f, 0f, 0f, 0f), TacSimPalette.Track));
            frame.raycastTarget = false;
            _choices = new TacSimKitChoices(Root, name, font, TacSimLogButton.Look.Segment, 3f, pick);
        }

        internal RectTransform Root { get; }

        internal void Show(IReadOnlyList<TacSimKitChoice> choices, string on) => _choices.Show(choices, on);

        /// <returns>The left end.</returns>
        internal float LayOut(float right, float y)
        {
            float wide = _choices.LayOut(Inset, PartHeight, Pad, Gap) + Inset;
            TacSimKitChoices.Place(Root, right - wide, y, wide, Height);
            return right - wide;
        }
    }

    /// <summary>
    /// A pill with a chevron that opens a list of choices under it. The list lies over everything of the window, and a press beside it only
    /// closes it.
    /// </summary>
    internal sealed class TacSimKitChooser
    {
        internal const float RowHeight = 32f;
        private const float Chevron = 14f, ChevronGap = 8f, MostWords = 220f, Pad = 10f, Check = 14f, AsideGap = 24f, Edge = 4f, UnderPill = 4f;
        /// <summary>From its middle to each edge of what takes the presses beside the list. No screen is as large.</summary>
        private const float Beyond = 8000f;

        private sealed class Row
        {
            public TacSimLogButton Button;
            public Text Aside;
            public Image Mark;
        }

        private readonly string _name;
        private readonly Font _font;
        private readonly Action<string> _pick;
        private readonly TacSimLogButton _pill;
        private readonly Image _chevron;
        private readonly RectTransform _list, _panel;
        private readonly Canvas _canvas;
        private readonly Dictionary<string, Row> _rows = new Dictionary<string, Row>();
        private readonly List<Row> _shown = new List<Row>();
        private bool _isOpen;
        private float _holdsUntil = float.MinValue;

        internal TacSimKitChooser(Transform parent, string name, Font font, Action<string> pick)
        {
            _name = name;
            _font = font;
            _pick = pick;
            Root = TacSimKitChoices.Root(parent, $"{name}_Box");
            _pill = new TacSimLogButton(Root, name, font, string.Empty, 13, FontStyle.Normal, TacSimLogButton.Look.Pill, TacSimKitPills.Radius, TextAnchor.MiddleLeft);
            _pill.Button.onClick.AddListener(() =>
            {
                if (IsOpen) Leave();
                else Open();
            });
            _chevron = TacSimPanelShapes.Put(_pill.Root, TacSimPanelShape.ChevronDown, Chevron, TacSimPalette.TextSecondary);

            _list = TacSimBarParts.Box(Root, $"{name}_List");
            _list.anchorMin = _list.anchorMax = _list.pivot = Vector2.up;
            _canvas = _list.gameObject.AddComponent<Canvas>();
            _canvas.vertexColorAlwaysGammaSpace = true;
            _list.gameObject.AddComponent<GraphicRaycaster>();
            var frame = _list.gameObject.AddComponent<TacSimKitChooserFrame>();
            frame.On = Follow;
            frame.Gone = () => _isOpen = false;
            // First, so that the rows lie over it.
            var beside = TacSimBarParts.Box(_list, $"{name}_Beside");
            TacSimBarParts.Place(beside, Vector2.up, Vector2.up, new Vector2(-Beyond, -Beyond), new Vector2(Beyond, Beyond));
            beside.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            var closes = beside.gameObject.AddComponent<Button>();
            closes.targetGraphic = beside.GetComponent<Image>();
            closes.onClick.AddListener(() => Leave());
            _panel = TacSimLogPanel.Framed(_list, $"{name}_Panel", 4f, TacSimPalette.PanelSolid, TacSimPalette.ControlBorder);
            TacSimKitWords.Switch(_list, false);
        }

        internal RectTransform Root { get; }
        internal bool IsOpen => _isOpen && Root.gameObject.activeInHierarchy;

        /// <param name="on">The id of the one that is chosen. Its words stand on the pill.</param>
        internal void Show(IReadOnlyList<TacSimKitChoice> choices, string on)
        {
            _shown.Clear();
            string says = string.Empty;
            foreach (var choice in choices)
            {
                if (!_rows.TryGetValue(choice.Id, out var row)) _rows.Add(choice.Id, row = Make(choice.Id));
                bool isOn = choice.Id == on, off = !string.IsNullOrEmpty(choice.WhyOff);
                if (isOn) says = choice.Words;
                if (row.Button.Word.text != choice.Words) row.Button.Say(choice.Words);
                if (row.Aside.text != (choice.Behind ?? string.Empty)) row.Aside.text = choice.Behind ?? string.Empty;
                if (row.Button.Off != off) row.Button.Off = off;
                TacSimKitWords.Switch(row.Mark, isOn);
                TacSimKitWords.Switch(row.Button.Root, true);
                _shown.Add(row);
            }
            foreach (var row in _rows.Values)
                if (!_shown.Contains(row)) TacSimKitWords.Switch(row.Button.Root, false);
            if (_says != says) _pill.Say(_says = says, MostWords);
            if (_shown.Count == 0) Leave();
        }

        private string _says = string.Empty;

        /// <returns>The left end.</returns>
        internal float LayOut(float right, float y)
        {
            float words = _pill.WordWidth, wide = TacSimKitPills.Pad + words + ChevronGap + Chevron + TacSimKitPills.Pad;
            TacSimKitChoices.Place(Root, right - wide, y, wide, TacSimKitPills.Height);
            TacSimPanelColumn.Stand(_pill.Root, 0f, 0f, wide, TacSimKitPills.Height);
            var word = _pill.Word.rectTransform;
            if (word.offsetMin.x != TacSimKitPills.Pad) word.offsetMin = new Vector2(TacSimKitPills.Pad, 0f);
            TacSimPanelColumn.Stand(_chevron.rectTransform, TacSimKitPills.Pad + words + ChevronGap, (TacSimKitPills.Height - Chevron) / 2f, Chevron, Chevron);

            float names = 0f, asides = 0f;
            foreach (var row in _shown)
            {
                names = Mathf.Max(names, row.Button.WordWidth);
                asides = Mathf.Max(asides, row.Aside.text.Length == 0 ? 0f : AsideGap + Mathf.Ceil(row.Aside.preferredWidth));
            }
            float left = Pad + Check + ChevronGap, across = Mathf.Max(wide, 2f * Edge + left + names + asides + Pad), rowWide = across - 2f * Edge;
            TacSimKitChoices.Place(_list, wide - across, TacSimKitPills.Height + UnderPill, across, 2f * Edge + RowHeight * _shown.Count);
            TacSimPanelColumn.Stand(_panel, 0f, 0f, across, 2f * Edge + RowHeight * _shown.Count);
            for (int i = 0; i < _shown.Count; i++)
            {
                var row = _shown[i];
                TacSimPanelColumn.Stand(row.Button.Root, Edge, Edge + i * RowHeight, rowWide, RowHeight);
                if (row.Button.Word.rectTransform.offsetMin.x != left) row.Button.Word.rectTransform.offsetMin = new Vector2(left, 0f);
                TacSimPanelColumn.Stand(row.Mark.rectTransform, Pad, (RowHeight - Check) / 2f, Check, Check);
                if (row.Aside.rectTransform.offsetMax.x != -Pad) TacSimBarParts.Place(row.Aside.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, new Vector2(-Pad, 0f));
            }
            return right - wide;
        }

        private Row Make(string id)
        {
            var button = new TacSimLogButton(_panel, $"{_name}_{id}", _font, string.Empty, 13, FontStyle.Normal, TacSimLogButton.Look.Row, 3f, TextAnchor.MiddleLeft);
            button.Button.onClick.AddListener(() =>
            {
                Leave();
                _pick?.Invoke(id);
            });
            return new Row
            {
                Button = button,
                Aside = TacSimBarParts.Word(button.Root, _font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted),
                Mark = TacSimPanelShapes.Put(button.Root, TacSimPanelShape.Check, Check, TacSimPalette.Cyan),
            };
        }

        internal void Open()
        {
            if (_shown.Count == 0) return;
            _isOpen = true;
            _pill.IsOn = true;
            TacSimKitWords.Switch(_panel, true);
            TacSimKitWords.Switch(_list, true);
            Rise();
        }

        /// <summary>The engine takes an order only while the canvas is on the screen. It is the next one over that of the window.</summary>
        private void Rise()
        {
            int under = 0;
            for (var at = Root.parent; at != null; at = at.parent)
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
            _pill.IsOn = false;
            TacSimKitWords.Switch(_panel, false);
            // The second press of a quick hand would fall on what lies under the list, such as a button that sells.
            if (was) _holdsUntil = Time.unscaledTime + TacSimKitDesk.HoldSeconds;
            Follow();
            return was;
        }

        /// <summary>In each frame while the list, or what takes the presses in its place, is on the screen.</summary>
        internal void Follow()
        {
            if (_isOpen || Time.unscaledTime < _holdsUntil) return;
            _pill.IsOn = false;
            TacSimKitWords.Switch(_list, false);
        }
    }

    /// <summary>Tells a chooser of each frame, and that its window went away.</summary>
    internal sealed class TacSimKitChooserFrame : MonoBehaviour
    {
        internal Action On, Gone;

        private void LateUpdate() => On?.Invoke();
        // It may switch nothing on or off here: its window is on the way out itself.
        private void OnDisable() => Gone?.Invoke();
    }
}
