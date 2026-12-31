using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// What is offered to the player, between the lines of the log and its input (board Frame-place): a head, two offers and a pill for
    /// the others, which opens the whole list in place. While the log is low there is one line instead, without an act. The deed of an
    /// offer and the reason of one that is shut stand in its row, so nothing of them goes into the log.
    /// </summary>
    internal sealed class TacSimOfferPanel
    {
        /// <summary>How many stand there while the list is not open.</summary>
        internal const int Few = 2;
        private const float Side = 12f, Top = 9f, Foot = 10f, Gap = 8f, HeadHeight = 17f;
        /// <summary>The height of the one line of the low log.</summary>
        internal const float LineHeight = 43f;
        /// <summary>So much more on each side takes the mouse, and is left for a line around a button.</summary>
        private const float Reach = 4f;
        /// <summary>Below this there is no place for one offer, and the line stands there.</summary>
        internal const float LeastRoom = Top + HeadHeight + Gap + TacSimKitRows.CardRow + Foot;

        private readonly RectTransform _slot;
        private readonly TacSimKitDesk _desk;
        private readonly Func<JsonNode, string> _timeLeft;
        private readonly RectTransform _root, _block, _line;
        private readonly Text _head, _lineHead, _kinds;
        private readonly Button _hide;
        private readonly TacSimOfferPill _more, _show;
        private readonly TacSimKitLine _why;
        private readonly RectTransform _view, _content;
        private readonly ScrollRect _scroll;
        private readonly TacSimKitRows _rows;
        private string _drawnTimes = string.Empty;
        private string _broughtUp;
        private float _nextLook;

        /// <param name="slot">The place in the log that the offers fill, over its whole width.</param>
        /// <param name="hide">Takes these offers away, by their ids.</param>
        /// <param name="showLog">Makes the log high.</param>
        /// <param name="redraw">Lays the log out again: the offers need more room, or less.</param>
        /// <param name="timeLeft">The words for the end of an offer, or empty.</param>
        public TacSimOfferPanel(RectTransform slot, Font font, TacSimKitDesk desk, Action<IReadOnlyList<string>> hide, Action showLog, Action redraw, Func<JsonNode, string> timeLeft)
        {
            _slot = slot;
            _desk = desk;
            _timeLeft = timeLeft;
            _root = TacSimBarParts.Box(slot, "ChatOfferActionBar");
            var rule = TacSimBarParts.Box(_root, "Rule").gameObject.AddComponent<Image>();
            rule.color = TacSimPalette.Raised(0.30f);
            rule.raycastTarget = false;
            TacSimBarParts.Place(rule.rectTransform, Vector2.up, Vector2.one, new Vector2(1f, -1f), new Vector2(-1f, 0f));

            _block = Whole("OfferBlock");
            _head = Label(_block);
            _hide = TacSimBarParts.Flat(_block, "OffersHide", () =>
            {
                // It moves with the rows, and what it hides does not come back.
                if (!desk.IsHeld) hide(Standing.Select(offer => offer.Id).ToList());
            });
            var word = TacSimBarParts.Word(_hide.transform, font, "Hide", 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextMuted);
            var cross = TacSimBarParts.Word(_hide.transform, font, "×", 15, FontStyle.Normal, TextAnchor.MiddleRight, TacSimPalette.TextMuted);
            _hideWidth = 6f + Mathf.Ceil(word.preferredWidth) + 6f + Mathf.Ceil(cross.preferredWidth) + 6f;
            foreach (var one in new[] { word, cross })
                TacSimBarParts.Place(one.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, 0f));
            _why = new TacSimKitLine(_block, font);

            _view = TacSimBarParts.Box(_block, "OfferView");
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            _content = TacSimBarParts.Box(_view, "OfferRows");
            _content.anchorMin = _content.anchorMax = _content.pivot = Vector2.up;
            _scroll = TacSimKitScroll.Make(_view, _content);
            var into = TacSimBarParts.Box(_content, "Rows");
            into.anchorMin = into.anchorMax = into.pivot = Vector2.up;
            into.anchoredPosition = new Vector2(Reach, 0f);
            _rows = new TacSimKitRows(into, font, desk, TacSimKitRowForm.Card);
            _more = new TacSimOfferPill(_block, "OffersMore", font, () =>
            {
                IsWhole = !IsWhole;
                _scroll.content.anchoredPosition = Vector2.zero;
                redraw();
            });

            _line = Whole("OfferLine");
            _lineHead = Label(_line);
            _kinds = TacSimBarParts.Word(_line, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _show = new TacSimOfferPill(_line, "OffersShow", font, () =>
            {
                showLog();
                redraw();
            });
            _show.Says("Show");
            _root.gameObject.SetActive(false);

            RectTransform Whole(string name)
            {
                var part = TacSimBarParts.Box(_root, name);
                TacSimBarParts.Place(part, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
                return part;
            }
            Text Label(RectTransform on)
            {
                var text = TacSimBarParts.Word(on, font, string.Empty, 11, FontStyle.Bold, TextAnchor.MiddleLeft, TacSimPalette.TextSecondary);
                TacSimFonts.Wear(text, TacSimFace.Label);
                return text;
            }
        }

        private readonly float _hideWidth;

        /// <summary>The offers that can be drawn now, the newest first.</summary>
        public IReadOnlyList<TacSimOfferButton> Standing { get; private set; } = Array.Empty<TacSimOfferButton>();

        /// <summary>The whole list is open.</summary>
        internal bool IsWhole { get; private set; }

        internal bool IsVisible => _root.gameObject.activeSelf;

        internal TacSimKitRows Rows => _rows;

        /// <summary>The offers that have a button now.</summary>
        internal IEnumerable<TacSimOfferButton> WithButton { get; private set; } = Enumerable.Empty<TacSimOfferButton>();

        /// <summary>What stands there: a row for each offer, or the one line.</summary>
        internal IReadOnlyList<string> Shown =>
            !IsVisible ? Array.Empty<string>() : _line.gameObject.activeSelf ? new[] { $"{_lineHead.text}: {_kinds.text}" } : _rows.Shown;

        /// <summary>A new list. An offer that is gone is no more on its way.</summary>
        /// <param name="ids">All that the server still has on offer, also one whose row is not here yet.</param>
        public void Hear(IReadOnlyList<TacSimOfferButton> offers, ICollection<string> ids)
        {
            var before = _ids;
            _ids = new List<string>(ids);
            // The first ones come where no button was.
            if (Standing.Count > 0 && !Standing.Select(offer => offer.Id).SequenceEqual(offers.Select(offer => offer.Id))) _desk.RowsMoved();
            Standing = offers;
            foreach (string gone in before.Where(id => !_ids.Contains(id))) _desk.WasRead(gone);
        }

        private List<string> _ids = new List<string>();

        /// <summary>Another character plays.</summary>
        public void Forget()
        {
            IsWhole = false;
            Standing = Array.Empty<TacSimOfferButton>();
            _ids.Clear();
        }

        /// <summary>The row of an offer, here and in the window of a talk.</summary>
        internal TacSimKitRow RowOf(TacSimOfferButton offer) => new TacSimKitRow
        {
            Key = offer.Id, Name = offer.Title, Second = offer.Detail, SecondEnd = _timeLeft(offer.Ends), Mark = offer.Mark, Act = offer.ForKit(),
        };

        private string Times() => string.Join("\n", Standing.Select(offer => _timeLeft(offer.Ends)));

        /// <summary>Whether a time that stands there reads otherwise by now. It looks once in a second.</summary>
        internal bool HasTimeMoved()
        {
            if (Standing.Count == 0 || Time.unscaledTime < _nextLook) return false;
            _nextLook = Time.unscaledTime + 1f;
            return Times() != _drawnTimes;
        }

        /// <summary>Draws all of it.</summary>
        /// <param name="isOpen">Whether the log is high. In the low one there is no room for a row.</param>
        /// <param name="room">How high it may be.</param>
        /// <returns>How high it is, and 0 while nothing is offered.</returns>
        public float Draw(bool isOpen, float room)
        {
            _drawnTimes = Times();
            bool any = Standing.Count > 0, isLine = !isOpen || room < LeastRoom;
            if (isLine || Standing.Count <= Few) IsWhole = false;
            WithButton = !any || isLine ? Enumerable.Empty<TacSimOfferButton>() : IsWhole ? Standing : Standing.Take(Few).ToList();
            _root.gameObject.SetActive(any);
            // A row that nobody sees keeps no wait for a second press on the screen.
            if (!any || isLine) _rows.Draw(Array.Empty<TacSimKitRow>(), 0f);
            if (!any) return 0f;

            // The slot is not as wide as the log, and the line over the offers is.
            var log = _slot.parent as RectTransform;
            TacSimBarParts.Place(_root, Vector2.zero, Vector2.one, new Vector2(-_slot.offsetMin.x, 0f), new Vector2(-_slot.offsetMax.x, 0f));
            float width = log != null && log.rect.width > 1f ? log.rect.width : TacSimFrameLayout.ColumnWidth;
            _block.gameObject.SetActive(!isLine);
            _line.gameObject.SetActive(isLine);
            string head = $"Offers · {Standing.Count}";
            return isLine ? DrawLine(head, width) : DrawBlock(head, width, room);
        }

        private float DrawLine(string head, float width)
        {
            const float pill = TacSimOfferPill.Height;
            _lineHead.text = head;
            float at = Side + Mathf.Ceil(_lineHead.preferredWidth) + Gap;
            TacSimKitWords.Stand(_lineHead.rectTransform, Side, 9f, at - Gap - Side, pill);
            float right = width - Side - _show.Width;
            TacSimKitWords.Stand(_show.Root, right, 9f, _show.Width, pill);
            float room = Mathf.Max(0f, right - Gap - at);
            _kinds.text = TacSimKitWords.Cut(KindsLine(Standing), room, words =>
            {
                _kinds.text = words;
                return Mathf.Ceil(_kinds.preferredWidth);
            });
            TacSimKitWords.Stand(_kinds.rectTransform, at, 9f, room, pill);
            return LineHeight;
        }

        private float DrawBlock(string head, float width, float room)
        {
            float inner = width - 2f * Side;
            _head.text = head;
            TacSimKitWords.Stand(_head.rectTransform, Side, Top, inner - _hideWidth, HeadHeight);
            // Its box is larger than its words, so that it is easy to hit.
            TacSimKitWords.Stand((RectTransform)_hide.transform, width - Side + 6f - _hideWidth, Top - 4f, _hideWidth, HeadHeight + 8f);
            float y = Top + HeadHeight + Gap;
            float why = _why.Show(_desk.WhyNot, TacSimKitLine.Tone.Reason, inner);
            _why.Root.anchoredPosition = new Vector2(Side, -y);
            if (why > 0f) y += why + Gap;

            float high = _rows.Draw(WithButton.Select(RowOf).ToList(), inner);
            int others = Standing.Count - Few;
            float after = Foot + (others > 0 ? Gap + TacSimOfferPill.Height : 0f);
            float seen = Mathf.Min(high, Mathf.Max(TacSimKitRows.CardRow, room - y - after));
            TacSimKitWords.Stand(_view, Side - Reach, y, inner + 2f * Reach + 4f, seen);
            TacSimKitScroll.Fit(_scroll, inner + 2f * Reach, high, seen);
            SeeTheArmed(high, seen);
            y += seen;

            _more.Root.gameObject.SetActive(others > 0);
            if (others > 0)
            {
                _more.Says(IsWhole ? "Show fewer" : others == 1 ? "1 more offer" : $"{others} more offers");
                TacSimKitWords.Stand(_more.Root, Side, y + Gap, _more.Width, TacSimOfferPill.Height);
            }
            return y + after;
        }

        /// <summary>The deed comes under the row, and can be below what the pane shows. It is brought up once, and the player can scroll on.</summary>
        private void SeeTheArmed(float high, float seen)
        {
            var armed = _rows.Armed;
            if (armed is { } row && row.Key != _broughtUp && row.Top + row.Height - _scroll.content.anchoredPosition.y > seen)
                TacSimKitScroll.ScrollTo(_scroll, row.Top + row.Height - seen, high, seen);
            _broughtUp = armed?.Key;
        }

        /// <summary>
        /// The kinds of the offers, the newest first: "Passage", "Hire and Survey", or "Passage, Quote and 5 more", where the 5 are of
        /// neither kind.
        /// </summary>
        internal static string KindsLine(IReadOnlyList<TacSimOfferButton> offers)
        {
            var kinds = offers.Select(offer => offer.Kind).Distinct().ToList();
            if (kinds.Count <= 2) return string.Join(" and ", kinds);
            return $"{kinds[0]}, {kinds[1]} and {offers.Count(offer => offer.Kind != kinds[0] && offer.Kind != kinds[1])} more";
        }
    }

    /// <summary>A small round button that opens something in place.</summary>
    internal sealed class TacSimOfferPill
    {
        internal const float Height = 26f;
        private readonly Text _word;

        internal TacSimOfferPill(Transform parent, string name, Font font, Action press)
        {
            Root = TacSimBarParts.Box(parent, name);
            var fill = Root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(fill, TacSimPalette.PanelSolid);
            TacSimChrome.Put(fill, TacSimChrome.Kind.Button, TacSimPalette.PanelSolid, Height / 2f);
            var button = Root.gameObject.AddComponent<Button>();
            button.targetGraphic = fill;
            // The mesh has the color under the mouse, and the engine's own tint would go over all of it.
            button.colors = new ColorBlock
            {
                normalColor = Color.white, highlightedColor = Color.white, pressedColor = Color.white, selectedColor = Color.white, disabledColor = Color.white,
                colorMultiplier = 1f,
            };
            button.onClick.AddListener(() => press());
            _word = TacSimBarParts.Word(Root, font, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleCenter, TacSimPalette.CyanLight);
            TacSimBarParts.Place(_word.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            Root.gameObject.AddComponent<TacSimOfferPillTouch>().Wear(false);
        }

        internal RectTransform Root { get; }
        internal float Width { get; private set; }

        internal void Says(string words)
        {
            _word.text = words;
            Width = Mathf.Ceil(_word.preferredWidth) + 20f;
        }
    }

    /// <summary>Lights the pill under the mouse.</summary>
    internal sealed class TacSimOfferPillTouch : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public void OnPointerEnter(PointerEventData eventData) => Wear(true);
        public void OnPointerExit(PointerEventData eventData) => Wear(false);
        // One that goes away under the mouse hears of no exit.
        private void OnDisable() => Wear(false);

        internal void Wear(bool over) => GetComponent<TacSimChrome>()
            .Wear(new TacSimSkin(over ? TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.12f) : new Color(0f, 0f, 0f, 0f), TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.40f)));
    }
}
