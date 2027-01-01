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
    /// A pill with a chevron that opens a list of choices under it (<see cref="TacSimKitMenu"/>). The list lies over everything of the window,
    /// and a press beside it only closes it.
    /// </summary>
    internal sealed class TacSimKitChooser
    {
        internal const float RowHeight = TacSimKitMenu.RowHeight;
        private const float Chevron = 14f, ChevronGap = 8f, MostWords = 220f, UnderPill = 4f;

        private readonly TacSimLogButton _pill;
        private readonly Image _chevron;
        private readonly TacSimKitMenu _menu;
        private string _says = string.Empty;

        internal TacSimKitChooser(Transform parent, string name, Font font, Action<string> pick)
        {
            Root = TacSimKitChoices.Root(parent, $"{name}_Box");
            _pill = new TacSimLogButton(Root, name, font, string.Empty, 13, FontStyle.Normal, TacSimLogButton.Look.Pill, TacSimKitPills.Radius, TextAnchor.MiddleLeft);
            _pill.Button.onClick.AddListener(() =>
            {
                if (IsOpen) Leave();
                else Open();
            });
            _chevron = TacSimPanelShapes.Put(_pill.Root, TacSimPanelShape.ChevronDown, Chevron, TacSimPalette.TextSecondary);
            _menu = new TacSimKitMenu(Root, name, font, pick);
            _menu.OnLeft += () => _pill.IsOn = false;
        }

        internal RectTransform Root { get; }
        internal bool IsOpen => _menu.IsOpen;

        /// <param name="on">The id of the one that is chosen. Its words stand on the pill.</param>
        internal void Show(IReadOnlyList<TacSimKitChoice> choices, string on)
        {
            _menu.Write(choices, on);
            string says = string.Empty;
            foreach (var choice in choices)
                if (choice.Id == on) says = choice.Words;
            if (_says != says) _pill.Say(_says = says, MostWords);
            if (_menu.Count == 0) Leave();
        }

        /// <returns>The left end.</returns>
        internal float LayOut(float right, float y)
        {
            float words = _pill.WordWidth, wide = TacSimKitPills.Pad + words + ChevronGap + Chevron + TacSimKitPills.Pad;
            TacSimKitChoices.Place(Root, right - wide, y, wide, TacSimKitPills.Height);
            TacSimPanelColumn.Stand(_pill.Root, 0f, 0f, wide, TacSimKitPills.Height);
            var word = _pill.Word.rectTransform;
            if (word.offsetMin.x != TacSimKitPills.Pad) word.offsetMin = new Vector2(TacSimKitPills.Pad, 0f);
            TacSimPanelColumn.Stand(_chevron.rectTransform, TacSimKitPills.Pad + words + ChevronGap, (TacSimKitPills.Height - Chevron) / 2f, Chevron, Chevron);
            var size = _menu.LayOut(wide);
            _menu.Stand(wide - size.x, TacSimKitPills.Height + UnderPill, size);
            return right - wide;
        }

        internal void Open()
        {
            if (_menu.Count == 0) return;
            _pill.IsOn = true;
            _menu.Open();
        }

        /// <summary>Closes the list, for Esc too.</summary>
        /// <returns>False when it was not open.</returns>
        internal bool Leave() => _menu.Leave();

        /// <summary>In each frame while the list, or what takes the presses in its place, is on the screen.</summary>
        internal void Follow() => _menu.Follow();
    }
}
