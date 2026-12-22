using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A list of any length in the Content Studio window: a masked scroll view with a filter box. It
    /// makes only the buttons that fit in the view, and gives each one another row as the list scrolls.
    /// </summary>
    internal sealed class TacSimStudioScrollList
    {
        private const float RowHeight = 24f;
        private const float RowPitch = 26f;
        // The view has no height until the canvas was laid out once.
        private const float HeightBeforeLayout = 480f;

        private static readonly Color SelectedColor = new Color(0.18f, 0.36f, 0.50f);
        private static readonly Color RowColor = new Color(0.09f, 0.13f, 0.20f);

        private sealed class Row
        {
            public string Id;
            public Button Button;
            public Image Back;
            public Text Label;
        }

        private readonly RectTransform _view;
        private readonly RectTransform _content;
        private readonly Func<Transform, Action, Button> _createRow;
        private readonly Action<string> _onPick;
        private readonly List<Row> _rows = new List<Row>();
        private readonly List<(string id, string label)> _shown = new List<(string id, string label)>();
        private IReadOnlyList<(string id, string label)> _items = Array.Empty<(string id, string label)>();
        private string _subject;
        private string _selectedId;

        public InputField Filter { get; }

        public TacSimStudioScrollList(GameObject view, InputField filter, Func<Transform, Action, Button> createRow, Action<string> onPick)
        {
            Filter = filter;
            _createRow = createRow;
            _onPick = onPick;
            _view = view.GetComponent<RectTransform>();
            view.AddComponent<RectMask2D>();

            var rows = new GameObject("Rows");
            rows.transform.SetParent(view.transform, false);
            _content = rows.AddComponent<RectTransform>();
            _content.anchorMin = new Vector2(0f, 1f);
            _content.anchorMax = new Vector2(1f, 1f);
            _content.pivot = new Vector2(0.5f, 1f);
            _content.anchoredPosition = Vector2.zero;

            var scroll = view.AddComponent<ScrollRect>();
            scroll.viewport = _view;
            scroll.content = _content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 28f;
            // Unity raises this when the view changes size too, so a resized window gets its rows.
            scroll.onValueChanged.AddListener(_ => PlaceRows());
            filter.onValueChanged.AddListener(_ =>
            {
                ScrollTo(0f);
                ApplyFilter();
            });
        }

        /// <param name="subject">What the list is of. Another subject starts at the top with an empty filter.</param>
        public void Show(string subject, IReadOnlyList<(string id, string label)> items, string selectedId)
        {
            bool moved = !string.Equals(selectedId, _selectedId, StringComparison.Ordinal);
            _items = items;
            _selectedId = selectedId;
            if (!string.Equals(subject, _subject, StringComparison.Ordinal))
            {
                _subject = subject;
                Filter.SetTextWithoutNotify(string.Empty);
                ScrollTo(0f);
                moved = true;
            }
            ApplyFilter();
            if (moved) ScrollToSelected();
        }

        private float ViewHeight => _view.rect.height >= RowPitch ? _view.rect.height : HeightBeforeLayout;

        private void ApplyFilter()
        {
            string wanted = Filter.text.Trim();
            _shown.Clear();
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].label.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    _items[i].id.IndexOf(wanted, StringComparison.OrdinalIgnoreCase) >= 0)
                    _shown.Add(_items[i]);
            }
            if (Filter.placeholder is Text hint) hint.text = $"Filter {_items.Count} row(s)...";
            _content.sizeDelta = new Vector2(0f, _shown.Count * RowPitch);
            ScrollTo(_content.anchoredPosition.y);
            PlaceRows();
        }

        private void ScrollTo(float top)
        {
            float last = Mathf.Max(0f, _content.sizeDelta.y - ViewHeight);
            _content.anchoredPosition = new Vector2(0f, Mathf.Clamp(top, 0f, last));
        }

        private void ScrollToSelected()
        {
            int at = _shown.FindIndex(row => string.Equals(row.id, _selectedId, StringComparison.Ordinal));
            if (at < 0) return;
            float top = _content.anchoredPosition.y;
            if (at * RowPitch < top) ScrollTo(at * RowPitch);
            else if ((at + 1) * RowPitch > top + ViewHeight) ScrollTo((at + 1) * RowPitch - ViewHeight);
            PlaceRows();
        }

        private void PlaceRows()
        {
            int first = Mathf.Max(0, Mathf.FloorToInt(_content.anchoredPosition.y / RowPitch));
            int fit = Mathf.CeilToInt(ViewHeight / RowPitch) + 1;
            while (_rows.Count < Mathf.Min(fit, _shown.Count)) _rows.Add(CreateRow());
            for (int i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                int at = first + i;
                bool used = i < fit && at < _shown.Count;
                row.Button.gameObject.SetActive(used);
                if (!used) continue;
                row.Id = _shown[at].id;
                row.Label.text = _shown[at].label;
                row.Back.color = string.Equals(row.Id, _selectedId, StringComparison.Ordinal) ? SelectedColor : RowColor;
                var rect = row.Button.GetComponent<RectTransform>();
                rect.anchorMin = new Vector2(0f, 1f);
                rect.anchorMax = new Vector2(1f, 1f);
                rect.offsetMin = new Vector2(0f, -at * RowPitch - RowHeight);
                rect.offsetMax = new Vector2(0f, -at * RowPitch);
            }
        }

        private Row CreateRow()
        {
            var row = new Row();
            row.Button = _createRow(_content, () => _onPick(row.Id));
            row.Back = row.Button.GetComponent<Image>();
            row.Label = row.Button.GetComponentInChildren<Text>();
            row.Label.alignment = TextAnchor.MiddleLeft;
            row.Label.fontSize = 11;
            return row;
        }
    }
}
