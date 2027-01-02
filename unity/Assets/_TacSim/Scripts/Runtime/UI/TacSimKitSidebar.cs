using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>A row of a sidebar: a section of the desk, or a link to another window.</summary>
    internal readonly struct TacSimKitSideRow
    {
        internal readonly string Id, Words;
        /// <summary>How many things the section lists. Null while nobody has said it, and where there is nothing to count. It is never 0 for that.</summary>
        internal readonly int? Count;
        /// <summary>The next step of the quest is in there.</summary>
        internal readonly bool IsOfQuest;
        /// <summary>It opens another window, and is never the one that is open.</summary>
        internal readonly bool IsLink;

        internal TacSimKitSideRow(string id, string words, int? count = null, bool isOfQuest = false, bool isLink = false) => (Id, Words, Count, IsOfQuest, IsLink) = (id, words, count, isOfQuest, isLink);
    }

    /// <summary>Some rows under a label, or without one where the sidebar is short.</summary>
    internal sealed class TacSimKitSideGroup
    {
        internal readonly string Label;
        internal readonly IReadOnlyList<TacSimKitSideRow> Rows;

        internal TacSimKitSideGroup(string label, params TacSimKitSideRow[] rows) => (Label, Rows) = (label, rows);
    }

    /// <summary>
    /// The sidebar of a desk with many sections: their names in groups, each with how much is in it. It does not scroll. A row keeps its button by
    /// its id, so that it stays the same one under the mouse, whatever the counts do.
    /// </summary>
    internal sealed class TacSimKitSidebar
    {
        internal const float Width = 180f, RowHeight = 32f;
        /// <summary>The name of a row in the scene, with its id behind it.</summary>
        internal const string RowName = "Side_";
        private const float LabelHigh = 14f, OverLabel = 16f, UnderLabel = 5f, Pad = 10f, Diamond = 7f, DiamondGap = 7f, Chevron = 15f, Gap = 8f;

        private sealed class Row
        {
            public RectTransform Root;
            public Button Button;
            public TacSimChrome Chrome;
            public Text Words, Count;
            public Image Diamond, Chevron;
            public TacSimKitSideRow Shows;
            public bool IsOn, IsOver, IsHeld;
        }

        private readonly Font _font;
        private readonly Action<string> _pick;
        private readonly List<Text> _labels = new List<Text>();
        private readonly Dictionary<string, Row> _rows = new Dictionary<string, Row>();
        private readonly List<string> _says = new List<string>();

        /// <param name="pick">A press on a row, by its id. What is open then is for the owner to say.</param>
        internal TacSimKitSidebar(Transform parent, string name, Font font, Action<string> pick)
        {
            (_font, _pick) = (font, pick);
            Root = TacSimKitChoices.Root(parent, name);
        }

        internal RectTransform Root { get; }
        /// <summary>Each label and each row as it reads, a line each. The one that is open has its name in brackets.</summary>
        internal string Shown => string.Join("\n", _says);
        /// <summary>What stands at the right end of a row: how much is in it, or empty. Null for a row that is not there.</summary>
        internal string CountOf(string id) => _rows.TryGetValue(id, out var row) && row.Root.gameObject.activeSelf ? row.Count.gameObject.activeSelf ? row.Count.text : string.Empty : null;
        internal Button ButtonOf(string id) => _rows.TryGetValue(id, out var row) && row.Root.gameObject.activeSelf ? row.Button : null;

        /// <param name="on">The id of the one that is open.</param>
        /// <returns>The height of all of it.</returns>
        internal float Show(IReadOnlyList<TacSimKitSideGroup> groups, string on)
        {
            _says.Clear();
            float y = 0f;
            for (int i = 0; i < groups.Count; i++)
            {
                if (i > 0) y += OverLabel;
                bool isNamed = !string.IsNullOrEmpty(groups[i].Label);
                if (i == _labels.Count)
                {
                    var made = TacSimBarParts.Word(Root, _font, string.Empty, 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextMuted);
                    TacSimFonts.Wear(made, TacSimFace.Label);
                    _labels.Add(made);
                }
                var label = _labels[i];
                TacSimKitWords.Switch(label, isNamed);
                if (isNamed)
                {
                    label.text = groups[i].Label.ToUpperInvariant();
                    TacSimPanelColumn.Stand(label.rectTransform, Pad, y, Width - 2f * Pad, LabelHigh);
                    _says.Add(groups[i].Label);
                    y += LabelHigh + UnderLabel;
                }
                foreach (var shows in groups[i].Rows)
                {
                    if (!_rows.TryGetValue(shows.Id, out var row)) _rows.Add(shows.Id, row = Make(shows.Id));
                    Write(row, shows, shows.Id == on && !shows.IsLink);
                    TacSimPanelColumn.Stand(row.Root, 0f, y, Width, RowHeight);
                    _says.Add($"{(shows.IsOfQuest ? "◆ " : string.Empty)}{(row.IsOn ? $"[{shows.Words}]" : shows.Words)}{(shows.Count is { } count ? $" {count.ToString(CultureInfo.InvariantCulture)}" : string.Empty)}{(shows.IsLink ? " >" : string.Empty)}");
                    y += RowHeight;
                }
            }
            for (int i = groups.Count; i < _labels.Count; i++) TacSimKitWords.Switch(_labels[i], false);
            foreach (var row in _rows)
                if (!groups.Any(group => group.Rows.Any(one => one.Id == row.Key))) TacSimKitWords.Switch(row.Value.Root, false);
            var size = new Vector2(Width, y);
            if (Root.sizeDelta != size) Root.sizeDelta = size;
            return y;
        }

        private Row Make(string id)
        {
            var row = new Row { Root = TacSimBarParts.Box(Root, RowName + id) };
            var fill = row.Root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(fill, TacSimPalette.PanelSolid);
            row.Chrome = TacSimChrome.Put(fill, TacSimChrome.Kind.Button, TacSimPalette.PanelSolid, 4f);
            row.Button = row.Root.gameObject.AddComponent<Button>();
            row.Button.targetGraphic = fill;
            row.Button.colors = new ColorBlock { normalColor = Color.white, highlightedColor = Color.white, pressedColor = Color.white, selectedColor = Color.white, disabledColor = Color.white, colorMultiplier = 1f };
            row.Button.onClick.AddListener(() => _pick(id));
            row.Root.gameObject.AddComponent<TacSimLogTouch>().On = (over, held) =>
            {
                (row.IsOver, row.IsHeld) = (over, held);
                Paint(row);
            };
            row.Words = TacSimBarParts.Word(row.Root, _font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            row.Count = TacSimBarParts.Word(row.Root, _font, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted);
            TacSimFonts.Wear(row.Count, TacSimFace.Number);
            row.Diamond = TacSimBarParts.Box(row.Root, "Diamond").gameObject.AddComponent<Image>();
            row.Diamond.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            row.Diamond.color = TacSimPalette.Amber;
            row.Diamond.raycastTarget = false;
            row.Chevron = TacSimPanelShapes.Put(row.Root, TacSimPanelShape.ChevronRight, Chevron, TacSimPalette.Cyan);
            return row;
        }

        private static void Write(Row row, TacSimKitSideRow shows, bool isOn)
        {
            (row.Shows, row.IsOn) = (shows, isOn);
            TacSimKitWords.Switch(row.Root, true);
            TacSimKitWords.Switch(row.Diamond, shows.IsOfQuest);
            TacSimKitWords.Switch(row.Chevron, shows.IsLink);
            TacSimKitWords.Switch(row.Count, shows.Count != null);
            TacSimFonts.Wear(row.Words, isOn ? TacSimFace.Strong : TacSimFace.Body);
            row.Count.text = shows.Count?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
            float left = Pad + (shows.IsOfQuest ? Diamond + DiamondGap : 0f), count = shows.Count == null ? 0f : Mathf.Ceil(row.Count.preferredWidth), right = Width - Pad - (shows.IsLink ? Chevron : count);
            TacSimPanelColumn.Stand(row.Diamond.rectTransform, Pad, (RowHeight - Diamond) / 2f, Diamond, Diamond);
            TacSimPanelColumn.Stand(row.Chevron.rectTransform, Width - Pad - Chevron, (RowHeight - Chevron) / 2f, Chevron, Chevron);
            TacSimPanelColumn.Stand(row.Count.rectTransform, Width - Pad - count, 0f, count, RowHeight);
            float room = right - (shows.IsLink || shows.Count != null ? Gap : 0f) - left;
            row.Words.text = TacSimKitWords.Cut(shows.Words, room, words =>
            {
                row.Words.text = words;
                return Mathf.Ceil(row.Words.preferredWidth);
            });
            TacSimPanelColumn.Stand(row.Words.rectTransform, left, 0f, room, RowHeight);
            Paint(row);
        }

        private static void Paint(Row row)
        {
            var clear = TacSimBarParts.Clear;
            row.Chrome.Wear(new TacSimSkin(row.IsHeld ? TacSimPalette.Raised(0.22f) : row.IsOn ? TacSimPalette.SelectedFill : row.IsOver ? TacSimPalette.Raised(0.10f) : clear, clear));
            row.Words.color = row.Shows.IsLink ? row.IsOver ? TacSimPalette.CyanLight : TacSimPalette.Cyan : row.IsOn || row.IsOver ? TacSimPalette.Text : TacSimPalette.TextSecondary;
            row.Chevron.color = row.Words.color;
            row.Count.color = row.IsOn ? TacSimPalette.Text : TacSimPalette.TextMuted;
        }
    }
}
