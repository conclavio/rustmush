using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// What the old Exchange still shows of the quest and of the trip, until For sale has a view of its own: the marks in its rows, and the supplies
    /// with one button. It goes with the old board (`TacSimHudController.Exchange.cs`).
    /// </summary>
    public sealed partial class TacSimHudController
    {
        private const float OldTopUpHeight = 60f;
        private RectTransform _oldTopUp;
        private TacSimKitButton _oldTopUpButton;

        partial void BuildOldQuest()
        {
            _oldTopUp = TacSimBarParts.Box(_oldBoard, "OldTopUp");
            _oldTopUp.anchorMin = _oldTopUp.anchorMax = _oldTopUp.pivot = Vector2.up;
            _oldTopUp.sizeDelta = new Vector2(700f, OldTopUpHeight);
            _oldTopUpButton = new TacSimKitButton(_oldTopUp, "OldTopUpAct", _uiFont, TripDesk, TacSimKitButton.Wide) { Fills = false };
        }

        partial void DrawOldQuest(BoardDraw d)
        {
            d.hasQuestNeed = TryResolveShopNeed(out d.questNeed, out _);
            d.showSailJump = d.hasQuestNeed && TryResolveExchangeHaulDestination(d.questNeed, out _);
            d.hasRefitPrep = !d.hasQuestNeed && QuestJournal != null && QuestJournal.TryGetRefitHoldReadiness(_boundTradeState, out d.refitReadiness);
            d.hasPreExpRestock = !d.hasQuestNeed && !d.hasRefitPrep && TryResolveRestock(QuestJournal?.GetTrackedActiveQuest(), out _);
            d.allowRestockAsks = d.showSailJump || d.hasPreExpRestock;
            d.questTradesHere = d.hasQuestNeed && !d.showSailJump && _boundTradeState.Listings.Exists(row => d.questNeed.MatchesListing(row, _boundTradeState));
        }

        partial void DrawOldTopUp(BoardDraw d)
        {
            var act = Exchange.View == TacSimTradeView.ForSale ? TacSimTradeTrip.Of(this)?.TopUp : null;
            _oldTopUpButton.Show(act, _oldTopUp.sizeDelta.x);
            TacSimKitWords.Switch(_oldTopUp, act != null);
            if (act == null) return;
            _oldTopUp.anchoredPosition = new Vector2(0f, d.bannerCursorTop);
            d.bannerCursorTop -= OldTopUpHeight + 4f;
        }

        /// <summary>What the old list reads of the supplies, so that it is drawn anew when they change.</summary>
        private void ResolveExchangeRouteNeeds(out string destCode, out string destLabel, out int needFuelT, out int needStoresD)
        {
            var trip = TacSimTradeTrip.Of(this);
            destCode = trip?.TopUp is { } act ? $"{act.Label} {act.Command} {act.IsOut}" : string.Empty;
            destLabel = trip?.Name ?? string.Empty;
            (needFuelT, needStoresD) = (trip?.FuelMissing ?? 0, trip?.StoresMissing ?? 0);
        }
    }
}
