using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What is offered to the player, beside the log and in the talk window.</summary>
    public sealed partial class TacSimHudController
    {
        // The bar with what is offered to the player (`panel.offers`). It has room for two; a list that is longer says how many
        // more there are, and they come up when these are taken or dismissed.
        private const int MaxChatOfferChips = 2;
        private Text _chatOfferTag;
        private Text _modalOfferTag;
        private GameObject _chatOfferRow;
        private RectTransform _modalViewportRect;
        private GameObject _modalOfferRow;
        private readonly List<Button> _modalOfferButtons = new List<Button>();
        private readonly List<int> _modalOfferSlotIndices = new List<int>();
        public bool IsModalOfferRowVisible => _modalOfferRow != null && _modalOfferRow.activeSelf;
        public int VisibleModalOfferCount { get; private set; }
        private readonly List<Button> _chatOfferButtons = new List<Button>();
        private Button _chatOfferDismissBtn;
        private PanelOffers _offers;
        private List<TacSimOfferButton> _activeChatOffers = new List<TacSimOfferButton>();
        private readonly TacSimSecondPress _offerPress = new TacSimSecondPress();

        public bool IsChatOfferBarVisible => _chatOfferRow != null && _chatOfferRow.activeSelf;
        /// <summary>The buttons on the bar, as they read now.</summary>
        internal IReadOnlyList<string> ChatOfferTextsForTests =>
            _chatOfferButtons.Where(button => button.gameObject.activeSelf).Select(button => button.GetComponentInChildren<Text>().text).ToList();
        internal IReadOnlyList<TacSimOfferButton> ChatOffersForTests => _activeChatOffers;
        public bool ClickChatOfferForTests(int index)
        {
            if (index < 0 || index >= _chatOfferButtons.Count || _chatOfferButtons[index] == null || !_chatOfferButtons[index].gameObject.activeSelf)
                return false;
            _chatOfferButtons[index].onClick.Invoke();
            return true;
        }
        public void DismissChatOffersForTests()
        {
            _chatOfferDismissBtn.onClick.Invoke();
        }

        private void BuildOffers(RectTransform slot)
        {
            // Chat Offer Bar (auto-hidden when no actionable offer is present)
            _chatOfferRow = CreatePanel(slot, "ChatOfferActionBar", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(10f, 62f), new Vector2(-10f, 86f), new Color(0.04f, 0.16f, 0.15f, 0.95f));
            var offerHlg = _chatOfferRow.AddComponent<HorizontalLayoutGroup>();
            offerHlg.spacing = 4f;
            offerHlg.padding = new RectOffset(5, 4, 2, 2);
            offerHlg.childControlWidth = true;
            offerHlg.childControlHeight = true;
            offerHlg.childForceExpandWidth = false;
            var offerTag = _chatOfferTag = CreateText(_chatOfferRow.transform, "OFFER:", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.98f, 0.72f));
            var offerTagLe = offerTag.gameObject.AddComponent<LayoutElement>();
            offerTagLe.preferredWidth = 42f;
            offerTagLe.flexibleWidth = 0f;
            _chatOfferButtons.Clear();
            for (int c = 0; c < MaxChatOfferChips; c++)
            {
                int slotIdx = c;
                var offerBtn = CreateButton(_chatOfferRow.transform, "Accept", new Color(0.11f, 0.44f, 0.30f, 0.98f), () => PressOffer(slotIdx));
                var le = offerBtn.gameObject.AddComponent<LayoutElement>();
                le.flexibleWidth = 1f;
                le.minWidth = 72f;
                var lbl = offerBtn.GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.fontSize = 10;
                    TacSimFonts.Dress(lbl, FontStyle.Bold);
                    lbl.resizeTextForBestFit = true;
                    lbl.resizeTextMinSize = 8;
                    lbl.resizeTextMaxSize = 11;
                }
                offerBtn.gameObject.SetActive(false);
                _chatOfferButtons.Add(offerBtn);
            }
            _chatOfferDismissBtn = CreateButton(_chatOfferRow.transform, "X", new Color(0.24f, 0.14f, 0.16f, 0.94f), () => DismissOffers());
            var dismissLe = _chatOfferDismissBtn.gameObject.AddComponent<LayoutElement>();
            dismissLe.preferredWidth = 22f;
            dismissLe.flexibleWidth = 0f;
            var dismissLbl = _chatOfferDismissBtn.GetComponentInChildren<Text>();
            if (dismissLbl != null)
            {
                dismissLbl.fontSize = 10;
                TacSimFonts.Dress(dismissLbl, FontStyle.Bold);
                dismissLbl.color = new Color(0.95f, 0.74f, 0.74f);
            }
            _chatOfferRow.SetActive(false);
        }

        private void BuildModalOffers()
        {
            _modalOfferRow = CreatePanel(_modalPanel.transform, "ModalOfferActionBar", new Vector2(0f, 0.28f), new Vector2(1f, 0.355f), new Vector2(20f, 2f), new Vector2(-20f, -2f), new Color(0.04f, 0.16f, 0.15f, 0.96f));
            var modalOfferHlg = _modalOfferRow.AddComponent<HorizontalLayoutGroup>();
            modalOfferHlg.spacing = 6f;
            modalOfferHlg.padding = new RectOffset(8, 8, 3, 3);
            modalOfferHlg.childControlWidth = true;
            modalOfferHlg.childControlHeight = true;
            modalOfferHlg.childForceExpandWidth = false;
            var modalOfferTag = _modalOfferTag = CreateText(_modalOfferRow.transform, "OFFER:", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.42f, 0.98f, 0.72f));
            var modalTagLe = modalOfferTag.gameObject.AddComponent<LayoutElement>();
            modalTagLe.minWidth = 48f;
            modalTagLe.preferredWidth = 48f;
            modalTagLe.flexibleWidth = 0f;
            _modalOfferButtons.Clear();
            _modalOfferSlotIndices.Clear();
            for (int i = 0; i < MaxChatOfferChips; i++)
            {
                int modalIdx = i;
                var mBtn = CreateButton(_modalOfferRow.transform, "Accept", new Color(0.11f, 0.44f, 0.30f, 0.98f), () => HandleModalOfferClicked(modalIdx));
                var mLbl = mBtn.GetComponentInChildren<Text>();
                if (mLbl != null)
                {
                    mLbl.fontSize = 12;
                    mLbl.resizeTextForBestFit = true;
                    mLbl.resizeTextMinSize = 9;
                    mLbl.resizeTextMaxSize = 12;
                }
                var mLe = mBtn.gameObject.AddComponent<LayoutElement>();
                mLe.flexibleWidth = 1f;
                mBtn.gameObject.SetActive(false);
                _modalOfferButtons.Add(mBtn);
            }
            _modalOfferRow.SetActive(false);
        }

        partial void ResetOffers()
        {
            _offers?.Clear();
        }

        /// <summary>Draws a button for each offer that stands, and drops the first press of one that is over.</summary>
        public void ShowOffers(PanelOffers offers)
        {
            _offers = offers;
            _activeChatOffers = TacSimOffers.Of(offers);
            if (!_activeChatOffers.Exists(offer => _offerPress.IsArmed(offer.Command, offer.Names))) _offerPress.Disarm();
            RefreshChatOfferBarVisuals();
        }

        /// <summary>Takes the offers on the bar away, each until it has another id.</summary>
        private void DismissOffers() => _offers?.Dismiss(_activeChatOffers.Take(MaxChatOfferChips).Select(offer => offer.Id).ToList());

        /// <summary>Sends the server's line of the offer. One that costs money names it first and waits for a second press (Q-53-7).</summary>
        private void PressOffer(int at)
        {
            if (at < 0 || at >= _activeChatOffers.Count) return;
            var offer = _activeChatOffers[at];
            // The bar has room for one short line on each button, so the log has the reason and the figures whole.
            if (!offer.Gate.Interactable)
            {
                ShowTradeNote($"{offer.Label}: {offer.Gate.Reason}", asks: true);
                return;
            }
            if (offer.Twice && !_offerPress.Press(offer.Command, offer.Names, _ => RefreshChatOfferBarVisuals()))
            {
                ShowTradeNote($"Press again to send: {offer.Names} ({offer.Command})", asks: true);
                return;
            }
            OnCommandSubmitted?.Invoke(offer.Command);
        }

        private void HandleModalOfferClicked(int modalSlotIdx)
        {
            if (modalSlotIdx < 0 || modalSlotIdx >= _modalOfferSlotIndices.Count) return;
            PressOffer(_modalOfferSlotIndices[modalSlotIdx]);
        }

        public bool TriggerModalOfferButtonForTests(int modalSlotIdx = 0)
        {
            if (modalSlotIdx < 0 || modalSlotIdx >= _modalOfferSlotIndices.Count) return false;
            HandleModalOfferClicked(modalSlotIdx);
            return true;
        }

        /// <summary>Draws the buttons of a row. A closed gate shows its reason, and a first press what the second one does.</summary>
        private void DrawOffers(IReadOnlyList<Button> buttons, IReadOnlyList<TacSimOfferButton> offers, Text tag, int more)
        {
            tag.text = more > 0 ? $"OFFER +{more}:" : "OFFER:";
            for (int i = 0; i < buttons.Count; i++)
            {
                bool active = i < offers.Count;
                buttons[i].gameObject.SetActive(active);
                if (!active) continue;
                var offer = offers[i];
                bool open = offer.Gate.Interactable;
                // A closed one takes a click too, and says its reason in the log.
                var label = buttons[i].GetComponentInChildren<Text>();
                label.color = open ? Color.white : new Color(0.62f, 0.66f, 0.70f);
                label.supportRichText = false;
                label.text = !open && offer.Gate.Reason != null ? $"{offer.Label}: {offer.Gate.Reason}"
                    : _offerPress.IsArmed(offer.Command, offer.Names) ? $"CONFIRM: {offer.Names}" : offer.Label;
            }
        }

        private void RefreshModalOfferRow()
        {
            VisibleModalOfferCount = 0;
            _modalOfferSlotIndices.Clear();
            if (_modalOfferRow == null) return;
            bool modalOpenForNpc = _modalPanel != null && _modalPanel.activeSelf && !string.IsNullOrWhiteSpace(_activeNpcTargetName);
            if (modalOpenForNpc)
            {
                for (int i = 0; i < _activeChatOffers.Count && _modalOfferSlotIndices.Count < _modalOfferButtons.Count; i++)
                {
                    string from = _activeChatOffers[i].From;
                    if (from != null && NpcNamesMatch(PrimaryObjectName(from), PrimaryObjectName(_activeNpcTargetName))) _modalOfferSlotIndices.Add(i);
                }
            }
            VisibleModalOfferCount = _modalOfferSlotIndices.Count;
            bool show = VisibleModalOfferCount > 0;
            _modalOfferRow.SetActive(show);
            DrawOffers(_modalOfferButtons, _modalOfferSlotIndices.Select(at => _activeChatOffers[at]).ToList(), _modalOfferTag, 0);
            if (_modalViewportRect != null)
                _modalViewportRect.anchorMin = new Vector2(0f, show ? 0.365f : 0.28f);
        }

        private void RefreshChatOfferBarVisuals()
        {
            if (_chatOfferRow == null) return;
            int visibleCount = Math.Min(MaxChatOfferChips, _activeChatOffers.Count);
            bool show = visibleCount > 0;
            _chatOfferRow.SetActive(show);
            DrawOffers(_chatOfferButtons, _activeChatOffers.Take(MaxChatOfferChips).ToList(), _chatOfferTag, _activeChatOffers.Count - visibleCount);
            RefreshCommsBottomBarLayout();
            RefreshModalOfferRow();
        }
    }
}
