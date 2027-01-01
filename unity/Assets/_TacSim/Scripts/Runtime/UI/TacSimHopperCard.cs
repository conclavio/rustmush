using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// What the picked rig carries: how full its hopper is, and each kind in it with what it is worth, as the server says it. Five rows, and then it scrolls under
    /// its head. A load that the server does not sort has one row and no worth.
    /// </summary>
    internal sealed class TacSimHopperCard : ITacSimGroundCard
    {
        internal const string Name = "GroundHopper", BarName = "HopperBar";
        internal const float Head = 30f, RowHigh = 24f;
        internal const int MostRows = 5;
        private const float Side = 14f, Over = 4f, Under = 6f, Gap = 10f, BarHigh = 4f, LeastBar = 30f, MostBar = 70f, TextLine = 18f, ScrollSide = 10f;

        internal readonly struct Row
        {
            internal readonly string What, Kind, Amount, Worth;
            internal Row(string what, string kind, string amount, string worth) => (What, Kind, Amount, Worth) = (what, kind, amount, worth);
        }

        private sealed class View
        {
            internal RectTransform Root;
            internal Text What, Kind, Amount, Worth;
        }

        private readonly TacSimGround _ground;
        private readonly Font _font;
        private readonly RectTransform _root, _view, _content;
        private readonly CanvasGroup _fade;
        private readonly ScrollRect _scroll;
        private readonly Text _label, _load, _worth;
        private readonly Image _track, _fill, _rule;
        private readonly List<View> _views = new List<View>();
        private List<Row> _rows = new List<Row>();
        private string _of;

        internal TacSimHopperCard(TacSimGround ground, Font font)
        {
            (_ground, _font) = (ground, font);
            _root = TacSimLogPanel.Framed(ground.Into(TacSimGroundPlace.Hopper), Name, 6f, TacSimPalette.PanelFill, TacSimPalette.Hairline);
            _fade = _root.gameObject.AddComponent<CanvasGroup>();
            _label = Word(_root, 11, TacSimPalette.TextMuted, TacSimFace.Label);
            _label.text = "HOPPER";
            _load = Word(_root, 13, TacSimPalette.Text, TacSimFace.Number);
            _worth = Word(_root, 12, TacSimPalette.TextSecondary, TacSimFace.Body, TextAnchor.MiddleRight);
            (_track, _fill, _rule) = (Box(_root, "HopperTrack", TacSimPalette.Track), Box(_root, BarName, TacSimPalette.TextSecondary), Box(_root, "Rule", TacSimPalette.Hairline));
            _view = TacSimBarParts.Box(_root, "HopperView");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimKitChoices.Root(_view, "HopperRows");
            _scroll = TacSimKitScroll.Make(_view, _content);
            TacSimKitWords.Switch(_root, false);
        }

        private Text Word(Transform on, int size, Color ink, TacSimFace face, TextAnchor align = TextAnchor.MiddleLeft)
        {
            var text = TacSimBarParts.Word(on, _font, string.Empty, size, TacSimFonts.IsBold(face) ? FontStyle.Bold : FontStyle.Normal, align, ink);
            TacSimFonts.Wear(text, face);
            return text;
        }

        private static Image Box(Transform on, string name, Color ink)
        {
            var image = TacSimBarParts.Box(on, name).gameObject.AddComponent<Image>();
            (image.color, image.raycastTarget) = (ink, false);
            return image;
        }

        private static string Credits(long worth) => string.Format(CultureInfo.InvariantCulture, "{0:#,0} cr", worth);

        /// <summary>By worth, as the server sends them. Without a worth a kind has none, and never 0.</summary>
        internal static List<Row> RowsOf(TacSimSiteView.Rig rig)
        {
            if (rig == null) return new List<Row>();
            if (rig.Contents is { Count: > 0 } contents)
                return contents.OrderByDescending(row => row.Worth).Select(row =>
                {
                    var (what, amount) = Split(row);
                    return new Row(what, row.IsFind ? "find" : row.IsPrize ? "prize" : string.Empty, amount, row.Worth > 0 ? Credits(row.Worth) : string.Empty);
                }).ToList();
            // Which ore it is the server does not say then.
            return rig.HopperKg > 0 ? new List<Row> { new Row("ore", string.Empty, $"{TacSimGroundWords.Tonnes(rig.HopperKg.Value)} t", string.Empty) } : new List<Row>();
        }

        /// <summary>The amount stands in a column of its own. Of a good that this build does not know the unit, both stand together as they came.</summary>
        private static (string What, string Amount) Split(TacSimHopperRow row)
        {
            string amount = TacSimReference.HasGood(row.Good) ? TacSimFeedWords.Amount(row.Quantity, TacSimReference.Text("goods", row.Good, "unit")) : string.Empty;
            return amount.Length > 0 && row.Words.StartsWith(amount + " ", System.StringComparison.Ordinal) ? (row.Words.Substring(amount.Length + 1), amount) : (row.Words, string.Empty);
        }

        public bool Grows => false;
        public float High(float width) => HighOf(MostRows);
        public float Least(float width) => HighOf(1);

        private float HighOf(int most)
        {
            int count = RowsOf(_ground.Rig).Count;
            return count == 0 ? 0f : Head + Over + Mathf.Min(count, most) * RowHigh + Under;
        }

        public void Draw(Rect at)
        {
            var rig = _ground.Rig;
            _rows = RowsOf(rig);
            TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
            _fade.alpha = _ground.Refused != null ? TacSimKitRows.OldAlpha : 1f;
            DrawHead(rig, at.width);

            float seen = at.height - Head - Over - Under, whole = _rows.Count * RowHigh, right = at.width - Side - (whole > seen + 0.5f ? ScrollSide : 0f);
            TacSimKitWords.Stand(_view, 0f, Head + Over, at.width, seen);
            while (_views.Count < _rows.Count) _views.Add(Make());
            for (int i = 0; i < _views.Count; i++)
            {
                TacSimKitWords.Switch(_views[i].Root, i < _rows.Count);
                if (i < _rows.Count) Write(_views[i], _rows[i]);
            }
            var there = _views.Take(_rows.Count).ToList();
            float worths = there.Max(view => WidthOf(view.Worth)), amounts = there.Max(view => WidthOf(view.Amount)), amountEnd = right - (worths > 0f ? worths + Gap + 6f : 0f);
            for (int i = 0; i < there.Count; i++)
            {
                var view = there[i];
                TacSimKitWords.Stand(view.Root, 0f, i * RowHigh, at.width, RowHigh);
                TacSimKitWords.Stand(view.Worth.rectTransform, right - worths, 0f, worths, RowHigh);
                TacSimKitWords.Stand(view.Amount.rectTransform, amountEnd - amounts, 0f, amounts, RowHigh);
                float kind = WidthOf(view.Kind), room = amountEnd - amounts - Gap - Side - (kind > 0f ? kind + 7f : 0f);
                view.What.text = TacSimKitWords.Cut(_rows[i].What, room, words =>
                {
                    view.What.text = words;
                    return WidthOf(view.What);
                });
                float wide = WidthOf(view.What);
                TacSimKitWords.Stand(view.What.rectTransform, Side, 0f, wide, RowHigh);
                TacSimKitWords.Stand(view.Kind.rectTransform, Side + wide + 7f, 0f, kind, RowHigh);
            }
            TacSimKitScroll.Fit(_scroll, at.width, whole, seen);
            string of = $"{_ground.Slot}";
            if (_of != of) TacSimKitScroll.ScrollTo(_scroll, 0f, whole, seen);
            _of = of;
        }

        private static float WidthOf(Text text) => text.text.Length == 0 ? 0f : Mathf.Ceil(text.preferredWidth);

        private View Make()
        {
            var view = new View { Root = TacSimKitChoices.Root(_content, "HopperRow") };
            view.What = Word(view.Root, 13, TacSimPalette.Text, TacSimFace.Body);
            view.Kind = Word(view.Root, 12, TacSimPalette.TextMuted, TacSimFace.Body);
            view.Amount = Word(view.Root, 13, TacSimPalette.Text, TacSimFace.Number, TextAnchor.MiddleRight);
            view.Worth = Word(view.Root, 13, TacSimPalette.Text, TacSimFace.Number, TextAnchor.MiddleRight);
            return view;
        }

        private static void Write(View view, Row row) => (view.What.text, view.Kind.text, view.Amount.text, view.Worth.text) = (row.What, row.Kind, row.Amount, row.Worth);

        private void DrawHead(TacSimSiteView.Rig rig, float width)
        {
            _load.text = TacSimGroundWords.Hopper(rig);
            _worth.text = rig?.WorthCr > 0 ? $"by worth · {Credits(rig.WorthCr.Value)}" : _rows.Any(row => row.Worth.Length > 0) ? "by worth" : string.Empty;
            float label = WidthOf(_label), load = WidthOf(_load), worth = WidthOf(_worth), x = Side;
            TacSimKitWords.Stand(_label.rectTransform, x, (Head - TextLine) / 2f, label, TextLine);
            x += label + Gap;
            TacSimKitWords.Stand(_load.rectTransform, x, (Head - TextLine) / 2f, load, TextLine);
            x += load + Gap;
            TacSimKitWords.Stand(_worth.rectTransform, width - Side - worth, (Head - TextLine) / 2f, worth, TextLine);
            float bar = Mathf.Min(MostBar, width - Side - (worth > 0f ? worth + Gap : 0f) - x);
            bool hasBar = bar >= LeastBar && rig?.HopperKg != null && rig.CapacityKg > 0;
            float full = hasBar ? Mathf.Round(bar * Mathf.Clamp01(rig.HopperKg.Value / (float)rig.CapacityKg.Value)) : 0f;
            TacSimKitWords.Switch(_track, hasBar);
            TacSimKitWords.Switch(_fill, full > 0f);
            TacSimKitWords.Stand(_track.rectTransform, x, (Head - BarHigh) / 2f, bar, BarHigh);
            TacSimKitWords.Stand(_fill.rectTransform, x, (Head - BarHigh) / 2f, full, BarHigh);
            TacSimKitWords.Stand(_rule.rectTransform, 1f, Head, width - 2f, 1f);
        }

        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);
        public void Follow() { }
        public bool Leaves() => false;
        public void Reset() => _of = null;

        public string Words => string.Join("\n", new[] { string.Join(" | ", new[] { $"Hopper {_load.text}", _worth.text }.Where(words => words.Length > 0)) }
            .Concat(_rows.Select(row => string.Join(" | ", new[] { row.What, row.Kind, row.Amount, row.Worth }.Where(words => words.Length > 0)))));
    }
}
