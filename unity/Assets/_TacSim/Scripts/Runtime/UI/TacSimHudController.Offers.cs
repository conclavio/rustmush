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
        private PanelOffers _offers;
        private TacSimKitDesk _offerDesk;
        private TacSimOfferPanel _offerPanel;
        private (bool isOpen, float room) _offersDrawnFor;

        /// <summary>Offers of the person stand in the open talk.</summary>
        public bool IsModalOfferRowVisible => VisibleModalOfferCount > 0;
        public int VisibleModalOfferCount => IsDetailModalOpen ? Talks.Offers.Count : 0;
        public bool IsChatOfferBarVisible => _offerPanel != null && _offerPanel.IsVisible;
        /// <summary>The rows of the offers in the log as they read now, or the one line of the low log.</summary>
        internal IReadOnlyList<string> ChatOfferTextsForTests => _offerPanel.Shown;
        internal IReadOnlyList<TacSimOfferButton> ChatOffersForTests => _offerPanel.Standing;
        internal IReadOnlyList<string> ModalOfferTextsForTests => Talks.OfferTexts;

        /// <summary>Presses the button of a row. A button that is off takes no press.</summary>
        public bool ClickChatOfferForTests(int index) => ClickOffer(_offerPanel.Rows.ButtonOf, _offerPanel.WithButton.ElementAtOrDefault(index));

        public bool TriggerModalOfferButtonForTests(int modalSlotIdx = 0) => ClickOffer(Talks.ButtonOfOffer, Talks.Offers.ElementAtOrDefault(modalSlotIdx));

        private static bool ClickOffer(Func<string, TacSimKitButton> buttonOf, TacSimOfferButton offer)
        {
            var button = offer == null ? null : buttonOf(offer.Id)?.Button;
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
            Talks?.Follow();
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
            if (OpenTalkName != null) Talks.Panel.Redraw();
            // The button that waited can have gone from both places.
            if (!_offerPanel.WithButton.Concat(IsDetailModalOpen ? Talks.Offers : Array.Empty<TacSimOfferButton>()).Any(offer => _offerDesk.IsArmed(offer.ForKit()))) _offerDesk.Disarm();
        }

        /// <summary>The offers of this person, at most as many as stand in the log.</summary>
        internal IReadOnlyList<TacSimOfferButton> OffersOf(string name) => _offerPanel == null || string.IsNullOrWhiteSpace(name) ? new List<TacSimOfferButton>()
            : _offerPanel.Standing.Where(offer => offer.From != null && NpcNamesMatch(PrimaryObjectName(offer.From), PrimaryObjectName(name))).Take(TacSimOfferPanel.Few).ToList();

        internal TacSimKitRow RowOfOffer(TacSimOfferButton offer) => _offerPanel.RowOf(offer);
    }
}
