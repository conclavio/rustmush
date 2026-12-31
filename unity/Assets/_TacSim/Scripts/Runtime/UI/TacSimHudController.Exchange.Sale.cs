using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The old Exchange: the cards of the board.</summary>
    public sealed partial class TacSimHudController
    {
        private sealed class PooledListingCard
        {
            public GameObject Root;
            public Image Background;
            public Image IconFrame;
            public Image IconImage;
            public Text Description;
            public Button ActionButton;
            public Image ActionButtonBg;
            public Text ActionButtonLabel;
            public Button DecButton;
            public Button IncButton;
            public Button MaxButton;
            public Text QtyStepText;
            public Action OnActionClick;
            public Action OnDecClick;
            public Action OnIncClick;
            public Action OnMaxClick;
        }

        private readonly List<PooledListingCard> _listingCardPool = new List<PooledListingCard>();

        /// <summary>Why a purchase of so many units cannot work, or nothing.</summary>
        private string WhyNoPurchase(MarketListingRow ask, int quantity, long unitMinor)
        {
            int? room = _boundTradeState.RoomFor(ask.GoodCode);
            if (!(room < quantity)) return _boundTradeState.ShortText(unitMinor * quantity);
            var good = _boundTradeState.FindGoodByNameOrCode(ask.GoodCode);
            return room == 0 && good?.Stowage != "stow.propellant" && good?.Stowage != "stow.provisions"
                ? "HOLD FULL"
                : $"Room for {TacSimFeedWords.Amount(room.Value, good?.LedgerUnit)}";
        }

        public int GetListingEffectiveQuantityForTests(ulong listingId)
        {
            if (_boundTradeState == null) return 1;
            if (_listingRowQuantities.TryGetValue(listingId, out int custom) && custom > 0)
                return custom;
            int quest = TryResolveShopNeed(out var need, out _)
                ? QuestRowQuantity(_boundTradeState.Listings.Find(r => r.ListingId == listingId), need)
                : 0;
            return Mathf.Max(1, quest > 0 ? quest : _boundTradeState.SelectedTradeQuantity);
        }

        public void StepListingQuantityForTests(ulong listingId, int delta)
        {
            if (_boundTradeState == null) return;
            var row = _boundTradeState.Listings.Find(r => r.ListingId == listingId);
            int maxQty = ComputeMaxStepperQuantity(row);
            int cur = GetListingEffectiveQuantityForTests(listingId);
            int next = Mathf.Clamp(cur + delta, 1, Mathf.Max(1, maxQty));
            _listingRowQuantities[listingId] = next;
            _lastListingsSignature = null;
            RebuildListingCards();
        }

        public void SetListingMaxQuantityForTests(ulong listingId)
        {
            if (_boundTradeState == null) return;
            var row = _boundTradeState.Listings.Find(r => r.ListingId == listingId);
            int maxQty = ComputeMaxStepperQuantity(row);
            _listingRowQuantities[listingId] = Mathf.Max(1, maxQty);
            _lastListingsSignature = null;
            RebuildListingCards();
        }

        private int ComputeMaxStepperQuantity(MarketListingRow row)
        {
            if (row == null || _boundTradeState == null) return 1;
            if (!row.IsWantedBid)
            {
                int maxUnits = row.Quantity > 0 ? row.Quantity : 1;
                if (_boundTradeState.RoomFor(row.GoodCode) is int room && room > 0) maxUnits = Mathf.Min(maxUnits, room);
                long unitMinor = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : (long)Math.Round(row.UnitPriceMajor * 100m);
                // Review B-199: 0 credits with a known balance clamps stepper max to 1 instead of full listing stock.
                if (_boundTradeState.HasCreditBalance && unitMinor > 0)
                {
                    int afford = (int)Math.Min(int.MaxValue, Math.Max(0L, _boundTradeState.CreditsMinor) / unitMinor);
                    maxUnits = Mathf.Min(maxUnits, Mathf.Max(1, afford));
                }
                return Mathf.Max(1, maxUnits);
            }
            return Mathf.Max(1, Mathf.Min(_boundTradeState.SellableInto(row) ?? 0, row.Quantity));
        }

        private PooledListingCard GetOrCreatePooledListingCard(int index)
        {
            while (_listingCardPool.Count <= index)
            {
                var card = CreatePanel(_listingsContentRoot, $"PooledListingCard_{_listingCardPool.Count}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.06f, 0.12f, 0.18f, 0.94f));
                var cardRt = card.GetComponent<RectTransform>();
                cardRt.pivot = new Vector2(0.5f, 1f);
                cardRt.sizeDelta = new Vector2(0f, 58f);
                var cardLe = card.AddComponent<LayoutElement>();
                cardLe.minHeight = 58f;
                cardLe.preferredHeight = 58f;
                cardLe.flexibleHeight = 0f;

                var slot = new PooledListingCard
                {
                    Root = card,
                    Background = card.GetComponent<Image>()
                };

                // IMPORTANT: Create primary ActionButton FIRST in child order so GetComponentInChildren<Button>(true)
                // always resolves the BUY / SELL / HOLD FULL button (preserving U-M12 test invariants).
                slot.ActionButton = CreateButton(card.transform, "BUY", new Color(0.14f, 0.52f, 0.36f), () => slot.OnActionClick?.Invoke());
                SetRect(slot.ActionButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-128f, 8f), new Vector2(-8f, -8f));
                slot.ActionButtonBg = slot.ActionButton.GetComponent<Image>();
                slot.ActionButtonLabel = slot.ActionButton.GetComponentInChildren<Text>();
                if (slot.ActionButtonLabel != null)
                {
                    slot.ActionButtonLabel.fontSize = 11;
                    slot.ActionButtonLabel.resizeTextForBestFit = true;
                    slot.ActionButtonLabel.resizeTextMinSize = 9;
                    slot.ActionButtonLabel.resizeTextMaxSize = 12;
                }

                // Inline WoW / Starfield per-row amount stepper: [- ] [ qty ] [ + ] [MAX]
                slot.DecButton = CreateButton(card.transform, "-", new Color(0.13f, 0.24f, 0.36f), () => slot.OnDecClick?.Invoke());
                slot.DecButton.name = "QtyDecBtn";
                SetRect(slot.DecButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-246f, 12f), new Vector2(-222f, -12f));

                var qtyWell = CreatePanel(card.transform, "QtyWell", new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-220f, 12f), new Vector2(-186f, -12f), new Color(0.03f, 0.07f, 0.11f, 0.96f));
                TacSimUiTheme.ApplyInputChrome(qtyWell.GetComponent<Image>(), qtyWell.GetComponent<Image>().color);
                slot.QtyStepText = CreateText(qtyWell.transform, "1", 12, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.92f, 0.98f, 1f));
                SetRect(slot.QtyStepText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

                slot.IncButton = CreateButton(card.transform, "+", new Color(0.13f, 0.24f, 0.36f), () => slot.OnIncClick?.Invoke());
                slot.IncButton.name = "QtyIncBtn";
                SetRect(slot.IncButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-184f, 12f), new Vector2(-160f, -12f));

                slot.MaxButton = CreateButton(card.transform, "M", new Color(0.16f, 0.32f, 0.44f), () => slot.OnMaxClick?.Invoke());
                slot.MaxButton.name = "QtyMaxBtn";
                SetRect(slot.MaxButton.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-158f, 12f), new Vector2(-132f, -12f));
                var maxLbl = slot.MaxButton.GetComponentInChildren<Text>();
                if (maxLbl != null) maxLbl.fontSize = 10;

                // Framed commodity icon (`Item Frame.png` + Kalamona Sci-Fi Icon)
                var iconFrameGo = CreatePanel(card.transform, "IconFrame", new Vector2(0f, 0.5f), new Vector2(0f, 0.5f), new Vector2(8f, -20f), new Vector2(48f, 20f), new Color(0.09f, 0.17f, 0.26f, 0.96f));
                slot.IconFrame = iconFrameGo.GetComponent<Image>();
                TacSimUiTheme.ApplyItemFrameChrome(slot.IconFrame, slot.IconFrame.color);
                slot.IconFrame.raycastTarget = false;
                var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
                iconGo.transform.SetParent(iconFrameGo.transform, false);
                slot.IconImage = iconGo.GetComponent<Image>();
                slot.IconImage.raycastTarget = false;
                SetRect(slot.IconImage.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 4f), new Vector2(-4f, -4f));

                var txt = CreateText(card.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.MiddleLeft, Color.white);
                txt.supportRichText = true;
                txt.resizeTextForBestFit = true;
                txt.resizeTextMinSize = 9;
                txt.resizeTextMaxSize = txt.fontSize;
                SetRect(txt.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(56f, 2f), new Vector2(-252f, -2f));
                slot.Description = txt;

                card.SetActive(false);
                _listingCardPool.Add(slot);
            }
            return _listingCardPool[index];
        }

        /// <summary>Behind the rows of the whole port, a line with a button for each shop with bids that are not listed there. Returns the height they take.</summary>
        private float DrawFoldedShops(List<IGrouping<string, MarketListingRow>> folded, List<MarketListingRow> listed)
        {
            const float height = 42f;
            for (int i = 0; i < folded.Count; i++)
            {
                if (i == _foldedShopRows.Count)
                {
                    var made = CreatePanel(_listingsContentRoot, "FoldedShopRow", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero, new Color(0.13f, 0.10f, 0.06f, 0.94f));
                    var le = made.AddComponent<LayoutElement>();
                    le.minHeight = le.preferredHeight = height;
                    le.flexibleHeight = 0f;
                    var words = CreateText(made.transform, string.Empty, 14, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.96f, 0.88f, 0.70f));
                    SetRect(words.rectTransform, Vector2.zero, Vector2.one, new Vector2(12f, 0f), new Vector2(-136f, 0f));
                    var open = CreateButton(made.transform, "OPEN SHOP", new Color(0.16f, 0.42f, 0.58f), () => { });
                    SetRect(open.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-126f, 4f), new Vector2(-6f, -4f));
                    _foldedShopRows.Add(made);
                }
                var shop = _boundTradeState.ShopNamed(folded[i].Key);
                var row = _foldedShopRows[i];
                row.GetComponentInChildren<Text>(true).text = MushProtocol.EscapeUnityRichText(TacSimShops.FoldLine(
                    shop, folded[i].Count(), listed.Exists(one => one.IsWantedBid && one.Shop == shop.Id), _boundTradeState.NextAfterListingId.HasValue));
                var button = row.GetComponentInChildren<Button>(true);
                button.onClick.RemoveAllListeners();
                button.onClick.AddListener(() => ShowShop(shop.Id));
                row.transform.SetAsLastSibling();
                row.SetActive(true);
            }
            return folded.Count * (height + 6f);
        }

        private bool IsBidForTheHold(MarketListingRow row) =>
            row.IsWantedBid && row.IsFunded && row.Quantity > 0 &&
            TacSimTradeAndShipState.UnitsOf(_boundTradeState.CargoLots, !string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName, lot => lot.Quantity) > 0;

        partial void ForgetOldSale()
        {
            _listingCardPool.Clear();
        }

        partial void DrawOldSale(BoardDraw d)
        {
            bool IsOfTheQuest(MarketListingRow row) =>
                d.hasQuestNeed ? d.questNeed.MatchesListing(row, _boundTradeState) || IsRestockAsk(row, d.showSailJump)
                : d.hasRefitPrep ? !d.refitReadiness.Ready && IsRefitClearBid(row, d.refitReadiness)
                : d.hasPreExpRestock && IsRestockAsk(row, true);
            // While there are pages to come, the window does not say that a shop has nothing.
            if (d.shop != null && _boundTradeState.Listings.Count > 0 && _boundTradeState.NextAfterListingId.HasValue && !d.listings.Exists(d.IsShown))
            {
                for (int i = 0; i < _listingCardPool.Count; i++)
                    _listingCardPool[i].Root.SetActive(false);
                bool hasFailed = _boundTradeState.FurtherPageNotice != null;
                _emptyListingsText.text = hasFailed ? "The rest of the board was not read." : "Reading the rest of the board...";
                _emptyListingsRow.SetActive(true);
                float moreHeight = DrawLoadMoreRow(d.contentRt, hasFailed);
                if (d.contentRt != null)
                {
                    d.contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 74f + moreHeight);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(d.contentRt);
                }
                return;
            }

            if (d.totalListingCount == 0 && d.folded.Count == 0)
            {
                for (int i = 0; i < _listingCardPool.Count; i++)
                    _listingCardPool[i].Root.SetActive(false);
                _loadMoreListingsRow.SetActive(false);

                string safePortHint = MushProtocol.EscapeUnityRichText(_boundTradeState.AboardDockedPortHint.Length > 0 ? _boundTradeState.PortHereName : string.Empty);
                string boardNotice = _boundTradeState.BoardNotice;
                _emptyListingsText.text = boardNotice != null
                    ? MushProtocol.EscapeUnityRichText(boardNotice)
                    : d.shop != null && _boundTradeState.Listings.Count > 0
                    ? "This shop sells and buys nothing now."
                    : _boundTradeState.IsOnPad
                    ? $"You are on the pad at <b>{safePortHint}</b>. There is no market here."
                    : !string.IsNullOrEmpty(safePortHint)
                    ? $"You are aboard your hull at <b>{safePortHint}</b> — step ashore (<b>+ship/leave</b>) to trade on the port exchange."
                    : _boundTradeState.ActiveVenue.Length > 0
                    ? "Nothing is for sale."
                    : "No cached listings yet — visit a port exchange/chandlery or click <b>REFRESH BOARD</b>.";
                _emptyListingsRow.SetActive(true);
                if (d.contentRt != null)
                {
                    d.contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 74f);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(d.contentRt);
                }
                return;
            }

            int count = d.totalListingCount;
            // First the rows of the quest, then the bids for what is in the hold, and then the rest as the server sent it.
            var visibleListings = d.listings
                .Where(d.IsShown)
                .OrderBy(row => IsOfTheQuest(row) ? 0 : IsBidForTheHold(row) ? 1 : 2)
                .ToList();

            int visibleCount = visibleListings.Count;
            VisibleExchangeListingCardCount = visibleCount;
            if (visibleCount == 0 && d.folded.Count == 0)
            {
                for (int i = 0; i < _listingCardPool.Count; i++)
                    _listingCardPool[i].Root.SetActive(false);
                _loadMoreListingsRow.SetActive(false);
                if (_exchangeSearchQuery.Length > 0 || _exchangeOnlyInHold || _exchangeOnlyProfitable)
                {
                    _emptyListingsText.text = $"No listings match the current search/filter ({d.totalListingCount} total at this desk) — clear the filter bar to show all.";
                }
                else
                {
                    _emptyListingsText.text = _exchangeListingFilter == ExchangeListingFilter.BuyAsks
                        ? "No <b>BUY (ASK)</b> listings at this desk — click <b>ALL</b> or <b>SELL</b> to view bids."
                        : "No <b>SELL (BID)</b> listings at this desk — click <b>ALL</b> or <b>BUY</b> to view asks.";
                }
                _emptyListingsRow.SetActive(true);
                if (d.contentRt != null)
                {
                    d.contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 74f);
                    LayoutRebuilder.ForceRebuildLayoutImmediate(d.contentRt);
                }
                return;
            }

            _emptyListingsRow.SetActive(false);
            for (int i = 0; i < visibleCount; i++)
            {
                var row = visibleListings[i];
                if (i == 0) FirstExchangeListingIdSnapshot = row.ListingId;
                var good = _boundTradeState.FindGoodByNameOrCode(row.GoodCode);
                var slot = GetOrCreatePooledListingCard(i);
                bool isTradeMatch = d.hasQuestNeed && d.questNeed.MatchesListing(row, _boundTradeState);
                bool isRestockAsk = !isTradeMatch && IsRestockAsk(row, d.allowRestockAsks);
                bool isRefitClear = d.hasRefitPrep && IsRefitClearBid(row, d.refitReadiness);
                bool isQuestMatch = isTradeMatch || isRestockAsk || isRefitClear;
                if (isQuestMatch) HighlightedQuestListingCount++;

                slot.Root.name = $"Listing_{row.ListingId}";
                slot.Background.color = isQuestMatch
                    ? new Color(0.24f, 0.19f, 0.06f, 0.96f)
                    : (row.IsWantedBid
                        ? new Color(0.13f, 0.10f, 0.06f, 0.94f)
                        : new Color(0.06f, 0.12f, 0.18f, 0.94f));

                if (slot.IconImage != null)
                {
                    var itemIcon = TacSimUiTheme.GetCommodityIcon(!string.IsNullOrEmpty(row.GoodCode) ? row.GoodCode : row.ItemName, out var iconTint);
                    slot.IconImage.sprite = itemIcon;
                    slot.IconImage.color = iconTint;
                }

                bool hasRowOverride = _listingRowQuantities.TryGetValue(row.ListingId, out int rowStepQty) && rowStepQty > 0;
                int questQty = isTradeMatch ? QuestRowQuantity(row, d.questNeed) : 0;
                int desiredQty = row.SoldWhole ? row.Quantity : hasRowOverride ? rowStepQty : Mathf.Max(1, questQty > 0 ? questQty : _boundTradeState.SelectedTradeQuantity);
                bool useMaxMode = !row.SoldWhole && !hasRowOverride && _boundTradeState.SelectedSellAll;
                long unitMinor = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : (long)Math.Round(row.UnitPriceMajor * 100m);

                int ownedQty = Math.Max(
                    _boundTradeState.GetHoldCommodityQuantity(row.GoodCode),
                    _boundTradeState.GetHoldCommodityQuantity(row.ItemName));

                int? room = !row.IsWantedBid ? _boundTradeState.RoomFor(row.GoodCode) : null;
                int buyQty = !row.IsWantedBid
                    ? Mathf.Min(row.Quantity, useMaxMode ? room ?? row.Quantity : desiredQty)
                    : 0;
                bool sellAll = row.IsWantedBid && useMaxMode;
                int maxSellQty = row.IsWantedBid ? ComputeMaxStepperQuantity(row) : 0;
                int sellQty = row.IsWantedBid ? Mathf.Clamp(desiredQty, 1, maxSellQty) : 0;

                // Only a purchase for the quest counts for its step, and what is aboard may be older: the row states both numbers.
                string questTag = !isTradeMatch || row.IsWantedBid ? "[QUEST]"
                    : ownedQty > 0 ? $"[QUEST: {d.questNeed.TargetQuantity}, {ownedQty} aboard]"
                    : $"[QUEST: {d.questNeed.TargetQuantity} more needed]";
                string questPrefix = isRefitClear
                    ? "<color=#FFDD44><b>[REFIT CLEAR]</b></color> "
                    : (isRestockAsk
                        ? "<color=#FFDD44><b>[RESTOCK]</b></color> "
                        : (isTradeMatch ? $"<color=#FFDD44><b>{questTag}</b></color> " : string.Empty));
                string badge = row.IsWantedBid ? $"<color=#FFBB55>[BID #{row.ListingId}]</color>" : $"<color=#55DDFF>[ASK #{row.ListingId}]</color>";
                string measureInfo = string.Empty;
                if (good != null && good.Stowage == "stow.bulk")
                    measureInfo = $" <color=#7799B5>({good.VolumeLPerUnit / 1000f:0.0} m³/t)</color>";
                else if (good != null && good.Stowage == "stow.propellant")
                    measureInfo = " <color=#DDA055>(tank)</color>";
                else if (good != null && good.Stowage == "stow.provisions")
                    measureInfo = " <color=#B599EE>(stores)</color>";

                string rawVendor = string.IsNullOrEmpty(row.VendorName) ? row.Venue : row.VendorName;
                var rowShop = d.shop == null ? _boundTradeState.ShopNamed(row.Shop) : null;
                string vendorClause = MushProtocol.EscapeUnityRichText(rowShop != null ? $"{rawVendor} · {rowShop.Place}" : rawVendor);
                string itemName = row.ItemName ?? string.Empty;
                // The quest has its own name for some goods: its propellant is reaction mass on the board.
                if (isTradeMatch && QuestTradeNeed.NormalizeGoodSlug(itemName) != d.questNeed.CommoditySlug)
                    itemName = $"{d.questNeed.CommoditySlug.Replace('_', ' ')} ({itemName})";
                string safeItem = MushProtocol.EscapeUnityRichText(itemName.ToUpperInvariant());
                string safePrice = MushProtocol.EscapeUnityRichText(row.UnitPriceText);

                string ownedBadge = ownedQty > 0
                    ? $"  <color=#55EEFF><b>[Owned: {ownedQty}]</b></color>"
                    : "  <color=#6E8799>[Owned: 0]</color>";

                string askGuidance = string.Empty;
                if (!row.IsWantedBid)
                {
                    string venueForHint = !string.IsNullOrEmpty(_boundTradeState.ActiveVenue) ? _boundTradeState.ActiveVenue : row.Venue;
                    string marginHint = _boundTradeState.FormatBulletinResaleHint(venueForHint, row.GoodCode, row.UnitPriceMinor);
                    if (!string.IsNullOrEmpty(marginHint))
                        askGuidance += $"  <color=#66EEAA>{MushProtocol.EscapeUnityRichText(marginHint)}</color>";
                    if (buyQty > 1 && _boundTradeState.TryComputeAskResaleProfit(venueForHint, row, buyQty, out long projProfitMinor, out _) && projProfitMinor > 0)
                        askGuidance += $"  <color=#66EEAA>[Est. +{projProfitMinor / 100.0:0}cr total, before fuel]</color>";
                    if (room.HasValue)
                    {
                        askGuidance += buyQty > room
                            ? $"  <color=#FFAA55>(Fits: {room} · Tight)</color>"
                            : $"  <color=#88CCDD>(Fits: {room})</color>";
                    }
                    if (unitMinor > 0 && buyQty > 0 && _boundTradeState.CreditsMinor >= 0 &&
                        !string.Equals(_boundTradeState.CreditsText, "— cr", StringComparison.Ordinal))
                    {
                        long lineCostMinor = unitMinor * (long)buyQty;
                        if (lineCostMinor > _boundTradeState.CreditsMinor)
                        {
                            long shortMinor = lineCostMinor - _boundTradeState.CreditsMinor;
                            askGuidance += $"  <color=#FF8877>[Short {shortMinor / 100.0:0}cr]</color>";
                        }
                    }
                }
                else if (ownedQty > 0 && _boundTradeState.IsShipDockedHere)
                {
                    // The cost is the hold's, so a sale from the locker shows no profit.
                    int previewSellQty = sellAll ? maxSellQty : sellQty;
                    if (_boundTradeState.TryComputeBidProfitPreview(row, previewSellQty, out long grossMinor, out long netProfitMinor, out string costSrc, out bool hasBasis))
                    {
                        if (!hasBasis)
                            askGuidance += "  <color=#AABBCC>[Cost unknown]</color>";
                        else if (string.Equals(costSrc, "mined", StringComparison.OrdinalIgnoreCase))
                            askGuidance += $"  <color=#66EEAA>[Mined: +{grossMinor / 100.0:0}cr net]</color>";
                        else if (netProfitMinor > 0)
                            askGuidance += $"  <color=#66EEAA>[Est. +{netProfitMinor / 100.0:0}cr profit]</color>";
                        else if (netProfitMinor < 0)
                            askGuidance += $"  <color=#FF8877>[Est. -{Math.Abs(netProfitMinor) / 100.0:0}cr loss]</color>";
                        else
                            askGuidance += "  <color=#AABBCC>[Break-even]</color>";
                    }
                }
                string lotNote = row.IsWantedBid && !row.IsFunded
                    ? "  <color=#CC8877>(unfunded)</color>"
                    : row.SoldWhole ? "  <color=#FFCC66>(sold whole)</color>" : string.Empty;
                slot.Description.text = $"{questPrefix}{badge} <b>{safeItem}</b>{measureInfo}{ownedBadge}\n<b>{(row.QuantityUnknown ? TacSimFeedWords.Unknown : row.Quantity.ToString(CultureInfo.InvariantCulture))}</b> × <color=#77FFBB>{safePrice}</color> <color=#99B8CC>[{vendorClause}]</color>{askGuidance}{lotNote}";
                if (i == 0) FirstExchangeListingTextSnapshot = slot.Description.text;

                ulong capturedId = row.ListingId;
                slot.OnDecClick = () => StepListingQuantityForTests(capturedId, -1);
                slot.OnIncClick = () => StepListingQuantityForTests(capturedId, +1);
                slot.OnMaxClick = () => SetListingMaxQuantityForTests(capturedId);
                slot.DecButton.interactable = slot.IncButton.interactable = slot.MaxButton.interactable = !row.SoldWhole;

                if (!row.IsWantedBid)
                {
                    bool canBuy = row.Quantity > 0 && buyQty > 0 && unitMinor > 0;
                    string whyNot = canBuy ? WhyNoPurchase(row, buyQty, unitMinor) : string.Empty;
                    if (whyNot.Length > 0) canBuy = false;
                    var capturedRow = row;
                    int capturedQty = buyQty;
                    bool capturedMaxFit = useMaxMode;

                    if (slot.QtyStepText != null)
                        slot.QtyStepText.text = useMaxMode ? (buyQty > 0 ? buyQty.ToString() : "0") : desiredQty.ToString();

                    string costSuffix = unitMinor > 0 ? $"\n({(unitMinor * (long)buyQty / 100.0):0}cr)" : string.Empty;

                    slot.ActionButtonLabel.text = !canBuy
                        ? whyNot.Length > 0 ? whyNot : (row.QuantityUnknown || unitMinor <= 0 ? "UNKNOWN" : row.Quantity <= 0 ? "SOLD OUT" : "HOLD FULL")
                        : $"BUY {buyQty}{costSuffix}";
                    ApplyButtonNormalColor(slot.ActionButton, canBuy ? new Color(0.14f, 0.52f, 0.36f) : new Color(0.25f, 0.25f, 0.28f));
                    string buyCmd = canBuy ? _boundTradeState.FormatOneClickAtomicBuyCommand(row.ListingId, buyQty, unitMinor) : null;
                    string buyTotal = FormatTotal(unitMinor * buyQty);
                    var buyLabel = slot.ActionButtonLabel;
                    if (canBuy && IsTradeOut(buyCmd))
                    {
                        canBuy = false;
                        buyLabel.text = SentLabel;
                    }
                    slot.ActionButton.interactable = canBuy;
                    _twice.RedrawnToPay(buyCmd, buyTotal, buyLabel);
                    slot.OnActionClick = canBuy
                        ? (Action)(() =>
                        {
                            if (!_twice.PressToPay(buyCmd, buyTotal, buyLabel)) return;
                            OnMarketBuyRequested?.Invoke(capturedRow, capturedQty, capturedMaxFit);
                            NoteTradeSent(buyCmd);
                            RefreshTradeTerminal();
                        })
                        : null;
                }
                else
                {
                    if (slot.QtyStepText != null)
                        slot.QtyStepText.text = sellAll ? "ALL" : sellQty.ToString();
                    string revSuffix = string.Empty;
                    int? sellable = _boundTradeState.SellableInto(row);
                    bool canSell = row.IsFunded && sellable.HasValue;
                    if (unitMinor > 0)
                    {
                        if (sellAll && sellable > 0)
                        {
                            revSuffix = $"\n(+{(unitMinor * (long)maxSellQty / 100.0):0}cr)";
                        }
                        else if (!sellAll)
                        {
                            revSuffix = $"\n(+{(unitMinor * (long)sellQty / 100.0):0}cr)";
                        }
                    }
                    string btnLbl = row.QuantityUnknown ? "UNKNOWN" : !row.IsFunded ? "UNFUNDED" : !canSell ? "NO SHIP HERE" : (sellAll ? $"SELL ALL{revSuffix}" : $"SELL {sellQty}{revSuffix}");
                    var capturedRow = row;
                    if (canSell && IsTradeOut(TacSimTradeAndShipState.SellCommandFor(row, sellQty, sellAll)))
                    {
                        canSell = false;
                        btnLbl = SentLabel;
                    }
                    slot.ActionButtonLabel.text = btnLbl;
                    ApplyButtonNormalColor(slot.ActionButton, canSell ? new Color(0.56f, 0.36f, 0.12f) : new Color(0.25f, 0.25f, 0.28f));
                    slot.ActionButton.interactable = canSell;
                    slot.OnActionClick = canSell
                        ? (Action)(() => Sell(capturedRow, sellQty, sellAll))
                        : null;
                }

                if (!slot.Root.activeSelf) slot.Root.SetActive(true);
            }

            for (int i = visibleCount; i < _listingCardPool.Count; i++)
            {
                if (_listingCardPool[i].Root.activeSelf)
                    _listingCardPool[i].Root.SetActive(false);
            }

            bool showLoadMore = _boundTradeState.NextAfterListingId.HasValue;
            float foldedHeight = DrawFoldedShops(d.folded, visibleListings);
            float loadMoreHeight = DrawLoadMoreRow(d.contentRt, showLoadMore);

            if (d.contentRt != null)
            {
                // A board that may be out of date says so above its rows.
                string stale = _boundTradeState.BoardNotice;
                if (stale != null)
                {
                    _emptyListingsText.text = MushProtocol.EscapeUnityRichText(stale);
                    _emptyListingsRow.SetActive(true);
                    _emptyListingsRow.transform.SetAsFirstSibling();
                }
                float computedHeight = 16f + (stale != null ? 64f : 0f) + visibleCount * 58f + Math.Max(0, visibleCount - 1) * 6f + foldedHeight + loadMoreHeight;
                d.contentRt.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, computedHeight);
                LayoutRebuilder.ForceRebuildLayoutImmediate(d.contentRt);
            }
            if (_listingsScrollbar != null && _listingsViewportRect != null && d.contentRt != null)
            {
                float vpH = _listingsViewportRect.rect.height > 1f ? _listingsViewportRect.rect.height : 350f;
                float ctH = Math.Max(vpH, d.contentRt.sizeDelta.y);
                _listingsScrollbar.size = Mathf.Clamp(vpH / ctH, 0.12f, 1f);
            }
        }
    }
}
