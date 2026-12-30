using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// What is offered to the player (`panel.offers`), in the log and in the window of a talk. Both draw the same rows, and one desk
    /// knows which offer waits for its second press and which was sent.
    /// </summary>
    public sealed partial class TacSimHudController
    {
        private RectTransform _modalViewportRect;
        private RectTransform _modalOfferRow;
        private TacSimKitRows _modalOfferRows;
        private TacSimKitLine _modalOfferWhy;
        private List<TacSimOfferButton> _modalOffers = new List<TacSimOfferButton>();
        private PanelOffers _offers;
        private TacSimKitDesk _offerDesk;
        private TacSimOfferPanel _offerPanel;
        private (bool isOpen, float room) _offersDrawnFor;

        /// <summary>Between the window's edge and the offers in it, inside their box, and from there to the words over it.</summary>
        private const float ModalOfferSide = 20f, ModalOfferPad = 10f, ModalOfferGap = 8f;
        private const float ModalOfferWidth = 740f;

        public bool IsModalOfferRowVisible => _modalOfferRow != null && _modalOfferRow.gameObject.activeSelf;
        public int VisibleModalOfferCount => _modalOffers.Count;
        public bool IsChatOfferBarVisible => _offerPanel != null && _offerPanel.IsVisible;
        /// <summary>The rows of the offers in the log as they read now, or the one line of the low log.</summary>
        internal IReadOnlyList<string> ChatOfferTextsForTests => _offerPanel.Shown;
        internal IReadOnlyList<TacSimOfferButton> ChatOffersForTests => _offerPanel.Standing;
        internal IReadOnlyList<string> ModalOfferTextsForTests => _modalOfferRows.Shown;

        /// <summary>Presses the button of a row. A button that is off takes no press.</summary>
        public bool ClickChatOfferForTests(int index) => ClickOffer(_offerPanel.Rows, _offerPanel.WithButton.ElementAtOrDefault(index));

        public bool TriggerModalOfferButtonForTests(int modalSlotIdx = 0) => ClickOffer(_modalOfferRows, _modalOffers.ElementAtOrDefault(modalSlotIdx));

        private static bool ClickOffer(TacSimKitRows rows, TacSimOfferButton offer)
        {
            var button = offer == null ? null : rows.ButtonOf(offer.Id)?.Button;
            if (button == null || !button.interactable) return false;
            button.onClick.Invoke();
            return true;
        }

        public void DismissChatOffersForTests() => DismissOffers(_offerPanel.Standing.Select(offer => offer.Id).ToList());

        private void BuildOffers(RectTransform slot)
        {
            // An offer that nobody sees keeps no first press.
            _offerDesk = new TacSimKitDesk(SendCommand, () => WhyNothingGoes, () => slot.gameObject.activeInHierarchy || IsModalOfferRowVisible);
            _offerPanel = new TacSimOfferPanel(slot, _uiFont, _offerDesk, DismissOffers, ShowLog, DrawOffers, TimeLeftOf);
            _offerDesk.OnChanged += DrawOffers;
        }

        private void BuildModalOffers()
        {
            _modalOfferRow = TacSimBarParts.Box(_modalPanel.transform, "ModalOfferActionBar");
            var fill = _modalOfferRow.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplySlotChrome(fill, TacSimPalette.PanelSolid);
            fill.GetComponent<TacSimChrome>().Wear(new TacSimSkin(TacSimPalette.PanelSolid, TacSimPalette.Track));
            _modalOfferWhy = new TacSimKitLine(_modalOfferRow, _uiFont);
            _modalOfferWhy.Root.anchoredPosition = new Vector2(ModalOfferPad, -ModalOfferPad);
            var rows = TacSimBarParts.Box(_modalOfferRow, "Rows");
            rows.anchorMin = rows.anchorMax = rows.pivot = Vector2.up;
            _modalOfferRows = new TacSimKitRows(rows, _uiFont, _offerDesk, TacSimKitRowForm.Card);
            _modalOfferRow.gameObject.SetActive(false);
        }

        partial void ResetOffers()
        {
            _offers?.Clear();
            if (_offerPanel == null) return;
            _offerPanel.Forget();
            _offerDesk.Forget();
            DrawOffers();
        }

        partial void FollowOffers()
        {
            if (_offerPanel == null) return;
            // Without a row on the screen nobody else looks whether the connection is there.
            _offerDesk.Tick();
            if (_offersDrawnFor.isOpen != IsLogOpen || Mathf.Abs(_offersDrawnFor.room - OfferRoom) > 0.5f || _offerPanel.HasTimeMoved()) DrawOffers();
        }

        private string TimeLeftOf(JsonNode ends) =>
            TacSimOfferTime.Left(ends, _boundWs?.ServerNow, _boundTradeState?.Rigs.Clock.Now, TacSimIcRate.Now);

        /// <summary>Draws a row for each offer that stands, and drops the first press of one that is over.</summary>
        public void ShowOffers(PanelOffers offers)
        {
            _offers = offers;
            if (_offerPanel == null) return;
            _offerPanel.Hear(TacSimOffers.Of(offers), offers.Standing.Select(offer => offer.Str("id", string.Empty)).ToList());
            DrawOffers();
        }

        /// <summary>Takes these offers away, each until it has another id. Nothing is declined.</summary>
        private void DismissOffers(IReadOnlyList<string> ids) => _offers?.Dismiss(ids);

        internal void DrawOffers()
        {
            if (_offerPanel == null) return;
            _offersDrawnFor = (IsLogOpen, OfferRoom);
            SetOfferHeight(_offerPanel.Draw(IsLogOpen, OfferRoom));
            RefreshModalOfferRow();
        }

        /// <summary>The offers of the person that the open window talks with, over the line that the player says to them.</summary>
        private void RefreshModalOfferRow()
        {
            if (_modalOfferRow == null) return;
            _modalOffers = OpenTalkName is string name && !string.IsNullOrWhiteSpace(name)
                ? _offerPanel.Standing.Where(offer => offer.From != null && NpcNamesMatch(PrimaryObjectName(offer.From), PrimaryObjectName(name)))
                    .Take(TacSimOfferPanel.Few).ToList()
                : new List<TacSimOfferButton>();
            bool show = _modalOffers.Count > 0;
            _modalOfferRow.gameObject.SetActive(show);
            float height = 0f;
            if (show)
            {
                const float inner = ModalOfferWidth - 2f * ModalOfferPad;
                float y = ModalOfferPad, why = _modalOfferWhy.Show(_offerDesk.WhyNot, TacSimKitLine.Tone.Reason, inner);
                if (why > 0f) y += why + ModalOfferGap;
                float rows = _modalOfferRows.Draw(_modalOffers.Select(_offerPanel.RowOf).ToList(), inner);
                TacSimKitWords.Stand((RectTransform)_modalOfferRow.Find("Rows"), ModalOfferPad, y, inner, rows);
                height = y + rows + ModalOfferPad;
            }
            else _modalOfferRows.Draw(Array.Empty<TacSimKitRow>(), 0f);
            var foot = new Vector2(0f, _modalViewportRect.anchorMin.y);
            TacSimBarParts.Place(_modalOfferRow, foot, new Vector2(1f, foot.y), new Vector2(ModalOfferSide, 2f), new Vector2(-ModalOfferSide, 2f + height));
            _modalViewportRect.offsetMin = new Vector2(_modalViewportRect.offsetMin.x, ModalOfferGap + (show ? 2f + height : 0f));
            // The button that waited can have gone from both places.
            if (!_offerPanel.WithButton.Concat(_modalOffers).Any(offer => _offerDesk.IsArmed(offer.ForKit()))) _offerDesk.Disarm();
        }
    }
}
