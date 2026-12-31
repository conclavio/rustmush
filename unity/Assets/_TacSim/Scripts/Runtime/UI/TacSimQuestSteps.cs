using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What the row of a step shows. All of it is plain text, and the words of the server are whole.</summary>
    internal sealed class TacSimQuestRow
    {
        public string Id, Title, Instructions;
        /// <summary>From 1.</summary>
        public int Number;
        public TacSimStepState State;
        /// <summary>Where it is done, and whether a press on that shows the way there. <see cref="Note"/> says how far it is.</summary>
        public string Place, Note;
        public bool IsWay;
        /// <summary>`25 of 60 t sold, payment settling...`, or empty.</summary>
        public string Count;
        /// <summary>What it costs, and in small letters what comes on top of that.</summary>
        public string Price, PriceUnder;
        public TacSimAct Act;
        /// <summary>What the server said against the act, or null.</summary>
        public string Refused;
        /// <summary>What to know of it now, and whether that is in the way.</summary>
        public string Hint;
        public bool IsInTheWay;
        /// <summary>Its instructions stand there.</summary>
        public bool IsOpen;
    }

    /// <summary>
    /// The steps of a quest on its page (boards Quest and Offer-tour): a row for each, with its badge, its place, how far it is, and
    /// the act that brings it on. A press on a row opens its instructions. All rows are drawn at once, and their sizes are set here.
    /// </summary>
    internal sealed class TacSimQuestSteps
    {
        private const float Badge = 22f, Gap = 12f, Air = 8f, Left = Badge + Gap, ActWidth = 104f, ActHeight = TacSimKitButton.Wide, More = 14f, LineGap = 4f, Inset = 10f;

        private readonly Font _font;
        private readonly TacSimKitDesk _desk;
        private readonly Action<string> _open, _goTo;
        private readonly List<Row> _rows = new List<Row>();
        private readonly Image _last;

        /// <param name="open">A row was pressed: it opens or closes.</param>
        /// <param name="goTo">The place of a row was pressed.</param>
        internal TacSimQuestSteps(Transform parent, Font font, TacSimKitDesk desk, Action<string> open, Action<string> goTo)
        {
            _font = font;
            _desk = desk;
            _open = open;
            _goTo = goTo;
            Root = TacSimBarParts.Box(parent, "QuestSteps");
            _last = TacSimPanelColumn.Hairline(Root);
        }

        internal RectTransform Root { get; }

        /// <returns>The height of all rows.</returns>
        internal float Draw(IReadOnlyList<TacSimQuestRow> rows, float width, TacSimLinesOf linesOf)
        {
            while (_rows.Count < rows.Count) _rows.Add(new Row(this, _rows.Count));
            float y = 0f;
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].Root.gameObject.SetActive(i < rows.Count);
                if (i >= rows.Count)
                {
                    _rows[i].Act.Show(null);
                    continue;
                }
                float high = _rows[i].Draw(rows[i], width, linesOf);
                // By its corner: the panel looks from there where the button of the row lies.
                _rows[i].Root.anchoredPosition = new Vector2(0f, -y);
                _rows[i].Root.sizeDelta = new Vector2(width, high);
                y += high;
            }
            TacSimPanelColumn.Stand(_last.rectTransform, 0f, y, width, 1f);
            return y + 1f;
        }

        /// <summary>The color of a badge: of its line and its number.</summary>
        internal static Color InkOf(TacSimStepState state) => state switch
        {
            TacSimStepState.Next => TacSimPalette.Amber,
            TacSimStepState.Ready => TacSimPalette.Green,
            TacSimStepState.Recorded => TacSimPalette.Green,
            TacSimStepState.Checking => TacSimPalette.Text,
            TacSimStepState.Blocked => TacSimPalette.Red,
            _ => TacSimPalette.Raised(0.50f),
        };

        internal static string WordOf(TacSimStepState state) => state switch
        {
            TacSimStepState.Recorded => "Recorded",
            TacSimStepState.Ready => "Ready",
            TacSimStepState.Checking => "Checking...",
            _ => string.Empty,
        };

        private sealed class Row
        {
            private readonly TacSimQuestSteps _on;
            private readonly Image _rule, _fill, _ring, _check, _under, _side, _more;
            private readonly Button _toggle, _place, _moreButton;
            private readonly TacSimPanelText _number, _title, _placeWords, _note, _count, _word, _price, _priceUnder, _instructions;
            private readonly List<TacSimKitLine> _lines = new List<TacSimKitLine>();
            private TacSimQuestRow _row;
            private float _down;

            internal RectTransform Root { get; }
            internal TacSimKitButton Act { get; }

            internal Row(TacSimQuestSteps on, int at)
            {
                _on = on;
                Root = TacSimBarParts.Box(on.Root, $"Step{at}");
                Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
                _rule = TacSimPanelColumn.Hairline(Root);
                // It lies under all that stands in the row, so that a press beside a button or a place opens the row.
                _toggle = TacSimBarParts.Flat(Root, "StepOpen", () => _on._open(_row.Id));
                _title = new TacSimPanelText(_toggle.transform, on._font, 15, 20f, TacSimFace.Strong, TacSimPalette.Text);
                _fill = TacSimPanelShapes.Put(Root, TacSimPanelShape.Disc, Badge, TacSimPalette.Green);
                _ring = TacSimPanelShapes.Put(Root, TacSimPanelShape.ThinRing, Badge, TacSimPalette.Amber);
                _check = TacSimPanelShapes.Put(Root, TacSimPanelShape.Check, Badge, TacSimPalette.OnGreen);
                _number = new TacSimPanelText(Root, on._font, 12, 16f, TacSimFace.Readout, TacSimPalette.Text);
                _place = TacSimBarParts.Flat(Root, "StepPlace", () => _on._goTo(_row.Id));
                _placeWords = Small(_place.transform);
                _under = TacSimPanelColumn.Hairline(_place.transform, TacSimPalette.Cyan);
                _note = Small(Root);
                _count = new TacSimPanelText(Root, on._font, 12, 17f, TacSimFace.Number, TacSimPalette.Text);
                _word = new TacSimPanelText(Root, on._font, 12, 17f, TacSimFace.Number, TacSimPalette.Text);
                _price = new TacSimPanelText(Root, on._font, 14, 19f, TacSimFace.Number, TacSimPalette.Text);
                _priceUnder = new TacSimPanelText(Root, on._font, 11, 14f, TacSimFace.Number, TacSimPalette.TextMuted);
                _instructions = new TacSimPanelText(Root, on._font, 13, 19f, TacSimFace.Body, TacSimPalette.TextSecondary);
                _side = TacSimPanelColumn.Hairline(Root);
                _moreButton = TacSimBarParts.Flat(Root, "StepMore", () => _on._open(_row.Id));
                _more = TacSimPanelShapes.Put(_moreButton.transform, TacSimPanelShape.ChevronDown, More, TacSimPalette.TextMuted);
                Act = new TacSimKitButton(Root, "StepAct", on._font, on._desk, ActHeight, ownLine: false, half: true);
            }

            private TacSimPanelText Small(Transform parent) => new TacSimPanelText(parent, _on._font, 13, 18f, TacSimFace.Body, TacSimPalette.TextMuted);

            private static bool Say(TacSimPanelText text, string words, Color ink)
            {
                bool any = !string.IsNullOrEmpty(words);
                text.Text.gameObject.SetActive(any);
                text.Say(words, ink);
                return any;
            }

            /// <returns>Its height, with the line over it.</returns>
            internal float Draw(TacSimQuestRow row, float width, TacSimLinesOf linesOf)
            {
                _row = row;
                TacSimPanelColumn.Stand(_rule.rectTransform, 0f, 0f, width, 1f);
                const float top = 1f + Air;
                bool canOpen = !string.IsNullOrEmpty(row.Instructions);

                // The right end first: the rest has what that leaves.
                bool acts = row.Act != null && row.Act.Offered;
                float act = acts ? Mathf.Clamp(Act.WidthFor(row.Act), ActWidth, width * 0.4f) : 0f;
                bool worded = Say(_word, WordOf(row.State), row.State == TacSimStepState.Checking ? TacSimPalette.Text : TacSimPalette.Green);
                bool priced = Say(_price, worded ? null : row.Price, TacSimPalette.Text), more = Say(_priceUnder, priced ? row.PriceUnder : null, TacSimPalette.TextMuted);
                float price = priced ? Mathf.Max(_price.Width, more ? _priceUnder.Width : 0f) : 0f;
                float right = worded ? _word.Width : act + price + (acts && priced ? Gap : 0f);
                bool wide = canOpen && right <= 0f;
                if (wide) right = 26f;
                float room = width - Left - (right > 0f ? right + Gap : 0f);

                // The middle: title, place with its distance, and what is counted. It stands in the middle of a higher right end, mostly where it did.
                float rightHigh = acts ? ActHeight : priced ? 19f + (more ? 14f : 0f) : 0f, high = 0f;
                for (int i = 0; i < 2; i++)
                {
                    float at = LayMiddle(row, top + _down, room, canOpen && !wide, linesOf);
                    high = Mathf.Max(at, Mathf.Max(rightHigh, Badge));
                    float down = Mathf.Floor((high - at) / 2f);
                    if (down == _down) break;
                    _down = down;
                }

                float middle = top + high / 2f;
                float end = width;
                Act.Show(acts ? row.Act : null);
                if (acts)
                {
                    end -= act;
                    Act.LayOut(act);
                    var place = new Vector2(end, -Mathf.Floor(middle - ActHeight / 2f));
                    if (Act.Root.anchoredPosition != place) Act.Root.anchoredPosition = place;
                    end -= Gap;
                }
                if (priced)
                {
                    float y = Mathf.Floor(middle - (19f + (more ? 14f : 0f)) / 2f);
                    _price.LayOutLine(end - _price.Width, y, atRight: true);
                    if (more) _priceUnder.LayOutLine(end - _priceUnder.Width, y + 19f, atRight: true);
                }
                if (worded) _word.LayOutLine(width - _word.Width, Mathf.Floor(middle - 8.5f), atRight: true);
                if (wide) LayMore(width - 26f, Mathf.Floor(middle - 13f), 26f, 26f);
                _moreButton.gameObject.SetActive(canOpen);
                _more.sprite = TacSimPanelShapes.Of(row.IsOpen ? TacSimPanelShape.ChevronUp : TacSimPanelShape.ChevronDown);
                LayBadge(row, Mathf.Floor(middle - Badge / 2f));

                _toggle.interactable = canOpen;
                float below = LayBelow(row, top + high, width, linesOf);
                TacSimPanelColumn.Stand((RectTransform)_toggle.transform, 0f, 1f, width, Air + high + (below > 0f ? 0f : Air));
                return top + high + below + Air;
            }

            private float LayMiddle(TacSimQuestRow row, float top, float room, bool opens, TacSimLinesOf linesOf)
            {
                _title.Say(row.Title, TacSimPalette.Text);
                // The words of the title hang in the button, which begins under the line.
                float at = _title.LayOut(Left, top - 1f, room, linesOf);
                at = LayPlace(row, at, top, room, opens, linesOf);
                if (Say(_count, row.Count, TacSimPalette.Text)) at += 2f + _count.LayOut(Left, top + at + 2f, room, linesOf);
                return at;
            }

            /// <summary>The place, the distance and the sign that opens the row, one after another, on as many lines as they need.</summary>
            private float LayPlace(TacSimQuestRow row, float at, float top, float room, bool opens, TacSimLinesOf linesOf)
            {
                bool placed = Say(_placeWords, row.Place, row.IsWay ? TacSimPalette.Cyan : TacSimPalette.TextMuted), noted = Say(_note, row.Note, TacSimPalette.TextMuted);
                _place.gameObject.SetActive(placed);
                if (!placed && !noted)
                {
                    // Alone it stands behind the title, when that leaves it the room.
                    if (!opens) return at;
                    bool fits = at < 21f && _title.Width + 4f + More <= room;
                    LayMore(Left + (fits ? _title.Width + 4f : 0f), top + (fits ? 1f : at + 1f), More, 18f);
                    return fits ? at : at + 19f;
                }
                float x = 0f, y = top + at + 1f, lines = 18f;
                void Flow(float need, float gap)
                {
                    if (x > 0f && x + gap + need > room)
                    {
                        x = 0f;
                        y += 18f;
                        lines += 18f;
                    }
                    else if (x > 0f) x += gap;
                }
                if (placed)
                {
                    float need = _placeWords.Width;
                    bool one = need <= room;
                    float high = one ? _placeWords.LayOutLine(0f, 0f) : _placeWords.LayOut(0f, 0f, room, linesOf);
                    TacSimPanelColumn.Stand((RectTransform)_place.transform, Left, y, one ? need : room, high);
                    _place.interactable = _place.targetGraphic.raycastTarget = row.IsWay;
                    _under.gameObject.SetActive(row.IsWay);
                    TacSimPanelColumn.Stand(_under.rectTransform, 0f, high - 2f, one ? need : room, 1f);
                    y += high - 18f;
                    lines += high - 18f;
                    x = one ? need : room;
                }
                if (noted)
                {
                    Flow(_note.Width, 5f);
                    _note.LayOutLine(Left + x, y);
                    x += _note.Width;
                }
                if (opens)
                {
                    Flow(More, 3f);
                    LayMore(Left + x, y, More, 18f);
                }
                return at + 1f + lines;
            }

            private void LayMore(float x, float y, float wide, float high)
            {
                TacSimPanelColumn.Stand((RectTransform)_moreButton.transform, x, y, wide, high);
                TacSimPanelColumn.Stand(_more.rectTransform, Mathf.Floor((wide - More) / 2f), Mathf.Floor((high - More) / 2f), More, More);
            }

            private void LayBadge(TacSimQuestRow row, float y)
            {
                var ink = InkOf(row.State);
                bool done = row.State == TacSimStepState.Recorded, ready = row.State == TacSimStepState.Ready, checks = row.State == TacSimStepState.Checking;
                _fill.gameObject.SetActive(done || ready);
                _fill.color = done ? TacSimPalette.Green : TacSimPalette.OnPanel(TacSimPalette.Green, 0.14f);
                _check.gameObject.SetActive(done);
                _ring.gameObject.SetActive(!done);
                _ring.sprite = TacSimPanelShapes.Of(checks ? TacSimPanelShape.ThinDashedRing : TacSimPanelShape.ThinRing);
                _ring.color = ink;
                foreach (var part in new[] { _fill, _ring, _check }) TacSimPanelColumn.Stand(part.rectTransform, 0f, y, Badge, Badge);
                bool numbered = Say(_number, done || checks ? null : row.Number.ToString(System.Globalization.CultureInfo.InvariantCulture), row.State == TacSimStepState.Open ? TacSimPalette.TextSecondary : ink);
                if (numbered) _number.LayOutLine(Mathf.Floor((Badge - _number.Width) / 2f), y + 3f);
            }

            /// <summary>What belongs to the act, then what to know now, then the instructions.</summary>
            private float LayBelow(TacSimQuestRow row, float from, float width, TacSimLinesOf linesOf)
            {
                float y = from, room = width - Left;
                int used = 0;
                void Line(string says, TacSimKitLine.Tone tone)
                {
                    if (string.IsNullOrEmpty(says)) return;
                    if (used == _lines.Count) _lines.Add(new TacSimKitLine(Root, _on._font));
                    var line = _lines[used++];
                    float high = line.Show(says, tone, room);
                    line.Root.anchoredPosition = new Vector2(Left, -y - LineGap);
                    y += LineGap + high;
                }
                Line(row.Refused, TacSimKitLine.Tone.Refused);
                // Why nothing can be sent at all is said once, by the panel.
                if (Act.Line != _on._desk.WhyNot) Line(Act.Line, Act.State == TacSimKitState.Armed ? TacSimKitLine.Tone.Deed : TacSimKitLine.Tone.Reason);
                Line(row.Hint, row.IsInTheWay ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason);
                for (int i = used; i < _lines.Count; i++) _lines[i].Show(null, TacSimKitLine.Tone.Quiet, 0f);

                bool open = Say(_instructions, row.IsOpen ? row.Instructions : null, TacSimPalette.TextSecondary);
                _side.gameObject.SetActive(open);
                if (open)
                {
                    float high = _instructions.LayOut(Left + 2f + Inset, y + LineGap, room - 2f - Inset, linesOf);
                    TacSimPanelColumn.Stand(_side.rectTransform, Left, y + LineGap, 2f, high);
                    _side.color = row.State == TacSimStepState.Next ? TacSimPalette.Amber : TacSimPalette.QuietRule;
                    y += LineGap + high;
                }
                return y - from;
            }
        }
    }

    /// <summary>A line of the page that opens what stands under it, such as the introduction of a quest in hand.</summary>
    internal sealed class TacSimQuestFold
    {
        internal const float Height = 30f;
        private const float More = 14f;
        private readonly TacSimPanelText _words;
        private readonly Image _more;

        internal TacSimQuestFold(Transform parent, Font font, Action press)
        {
            var button = TacSimBarParts.Flat(parent, "QuestFold", press);
            Root = (RectTransform)button.transform;
            _words = new TacSimPanelText(Root, font, 14, 20f, TacSimFace.Strong, TacSimPalette.TextSecondary);
            _more = TacSimPanelShapes.Put(Root, TacSimPanelShape.ChevronDown, More, TacSimPalette.TextMuted);
        }

        internal RectTransform Root { get; }

        internal void Draw(string says, bool isOpen, float width)
        {
            _words.Say(says, TacSimPalette.TextSecondary);
            _words.LayOutLine(0f, (Height - 20f) / 2f);
            _more.sprite = TacSimPanelShapes.Of(isOpen ? TacSimPanelShape.ChevronUp : TacSimPanelShape.ChevronDown);
            TacSimPanelColumn.Stand(_more.rectTransform, width - 6f - More, (Height - More) / 2f, More, More);
        }
    }
}
