using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Character;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Core
{
    /// <summary>What E opens: a talk, a thing, a desk.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        private void HandleWorldInteractable(WorldInteractable wi)
        {
            if (wi == null) return;
            switch (wi.kind)
            {
                case InteractableKind.RoomDetailPlaque:
                    if (_ws != null && _ws.IsConnected &&
                        !string.IsNullOrEmpty(wi.commandOrKey) &&
                        wi.commandOrKey.StartsWith("look ", StringComparison.OrdinalIgnoreCase) &&
                        MushProtocol.TryValidateSafeKeywordOrName(wi.commandOrKey.Substring(5), out string safePlaqueKw))
                    {
                        FlushPendingRoomMovesBeforeAction();
                        _ws.SendLine($"look {safePlaqueKw}");
                    }
                    string safePlaqueTitle = MushProtocol.EscapeUnityRichText((wi.promptTitle ?? string.Empty).ToUpperInvariant());
                    string safePlaqueBody = string.IsNullOrEmpty(wi.detailBody)
                        ? "Inspecting..."
                        : MushProtocol.EscapeUnityRichText(wi.detailBody);
                    Hud.ShowDetailModal(safePlaqueTitle, safePlaqueBody);
                    break;

                case InteractableKind.NpcActor:
                {
                    if (HasQuestAct(wi.actorId))
                    {
                        Audio?.PlayUiClick();
                        Hud.QuestJournal.OpenNpcQuestDialog(wi.actorId);
                    }
                    else
                    {
                        OpenNpcConversationModal(wi);
                    }
                    break;
                }

                case InteractableKind.StationServiceDesk:
                    OpenServiceDeskModal(wi.commandOrKey);
                    break;

                case InteractableKind.AirlockBoard:
                    ExecutePlayerCommand("+ship/board");
                    break;

                case InteractableKind.AirlockDisembark:
                    {
                        string blockReason = ResolveWorldInteractableBlockReason(wi);
                        if (blockReason == TacSimPadRule.LockReason)
                        {
                            ShowSealedLock();
                            break;
                        }
                        if (!string.IsNullOrEmpty(blockReason))
                        {
                            Hud?.FloatingCallouts?.ShowCallout(blockReason, new Color(1f, 0.36f, 0.28f, 1f), 1.6f);
                            break;
                        }
                        ExecutePlayerCommand("+ship/leave");
                    }
                    break;

                case InteractableKind.BridgeHelmSeat:
                    SitAtBridgeHelm();
                    break;

                case InteractableKind.SimulatorPodBoard:
                    {
                        string simBlockReason = ResolveWorldInteractableBlockReason(wi);
                        if (!string.IsNullOrEmpty(simBlockReason))
                        {
                            Hud?.FloatingCallouts?.ShowCallout(simBlockReason, new Color(1f, 0.36f, 0.28f, 1f), 1.6f);
                            break;
                        }
                        ExecutePlayerCommand("board");
                    }
                    break;

                case InteractableKind.VehicleBayRig:
                    {
                        string bayQuestBanner = string.Empty;
                        var bayActions = new List<(string, Action)>();
                        var bayRigOrders = new List<(string Label, string Order)>();
                        QuestSurfaceMiningStatus bayMining = default;
                        bool hasBayQuest = Hud?.QuestJournal != null &&
                                           Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out bayMining);
                        if (hasBayQuest)
                        {
                            var trackedBay = Hud.QuestJournal.GetTrackedActiveQuest();
                            int stepNo = TacSimQuestJournal.GuidedStepNumber(trackedBay?.Key);
                            int holdOre = TradeState != null ? TradeState.GetHoldCommodityQuantity(bayMining.TargetOreSlug) : -1;
                            string retPortId = null;
                            string retPortLabel = null;
                            if (bayMining.MineDone)
                            {
                                if (Hud.QuestJournal.TryGetActiveDestinationPort(out var destPort))
                                {
                                    retPortId = destPort.PortId;
                                    retPortLabel = destPort.PortLabel;
                                }
                                else
                                {
                                    retPortId = TacSimQuestJournal.InferStationPortFromRoomEntry(trackedBay?.NextRoomEntry) ?? "ceres";
                                    retPortLabel = TacSimQuestJournal.FormatPortDisplayName(retPortId);
                                }
                            }
                            bayQuestBanner = FormatVehicleBayQuestBannerMarkup(bayMining, holdOre, retPortId, retPortLabel, stepNo, Hud.QuestJournal.PrepLine(bayMining)) + "\n\n";
                            if (Hud.QuestJournal.TryGetPadAct(out var padAct))
                            {
                                string padCmd = padAct.AtHelm ? "action:goto_bridge" : padAct.Command;
                                if (padAct.Command.Length > 0)
                                {
                                    string padLabel = $"[Q] {padAct.Label} ({padAct.Command})";
                                    bayRigOrders.Add((padLabel, padAct.Command));
                                    bayActions.Add((padLabel, () =>
                                    {
                                        Hud.CloseDetailModal(cancelServerRequest: false);
                                        ExecutePlayerCommand(padCmd);
                                    }));
                                }
                                bayActions.Add(("Ground Chart", () => ExecutePlayerCommand("+chart/ground")));
                            }
                            else if (bayMining.MineDone)
                            {
                                bool oreStowed = holdOre > 0 || !bayMining.RecoverRig;
                                if (oreStowed)
                                {
                                    if (trackedBay != null && trackedBay.CanFinishNow && !string.IsNullOrEmpty(trackedBay.FinishCmd))
                                    {
                                        string finishCmd = trackedBay.FinishCmd;
                                        bayActions.Add(("Turn In Now (?)", () =>
                                        {
                                            Hud.CloseDetailModal(cancelServerRequest: false);
                                            ExecutePlayerCommand(finishCmd);
                                        }));
                                    }
                                    bool bayPlanBlocked = SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive);
                                    if (!bayPlanBlocked && !string.IsNullOrEmpty(retPortId))
                                    {
                                        string capPortId = retPortId;
                                        bayActions.Add(($"Return to {retPortLabel} (+ship/plan {capPortId})", () => ExecutePlayerCommand(TacSimPassages.Command(TradeState, "+ship/plan", capPortId))));
                                    }
                                    bool bayAshoreBlocked = bayPlanBlocked || (TradeState != null && TradeState.HasActiveVoyage);
                                    if (!bayAshoreBlocked && trackedBay != null && (trackedBay.CanFinishNow || trackedBay.ReadyToFinish))
                                    {
                                        bayActions.Add(("Step Ashore (+ship/leave)", () =>
                                        {
                                            Hud.CloseDetailModal(cancelServerRequest: false);
                                            ExecutePlayerCommand("+ship/leave");
                                        }));
                                    }
                                    if (bayMining.RecoverRig)
                                        bayActions.Add(($"Recover Rig ({TacSimRecoverRig.Command})", () => ExecutePlayerCommand(TacSimRecoverRig.Command)));
                                }
                                else
                                {
                                    bayActions.Add(($"Recover Rig First ({TacSimRecoverRig.Command})", () => ExecutePlayerCommand(TacSimRecoverRig.Command)));
                                    bool bayPlanBlocked = SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive);
                                    if (!bayPlanBlocked && !string.IsNullOrEmpty(retPortId))
                                    {
                                        string capPortId = retPortId;
                                        bayActions.Add(($"Return to {retPortLabel} (+ship/plan {capPortId})", () => ExecutePlayerCommand(TacSimPassages.Command(TradeState, "+ship/plan", capPortId))));
                                    }
                                }
                            }
                            else
                            {
                                if (Hud.QuestJournal.TryGetStowageAwareSuggestedCommand(trackedBay, out string nextLabel, out string nextCmd))
                                    bayActions.Add(($"[Q] {nextLabel} ({nextCmd})", () => ExecutePlayerCommand(nextCmd)));
                                bayActions.Add(("Ground Chart", () => ExecutePlayerCommand("+chart/ground")));
                            }
                        }
                        // The rig drives out only onto a pad, and a license and a lease are for a station.
                        bool bayOnPad = TradeState != null && TradeState.IsOnPad;
                        if (bayOnPad)
                        {
                            if (!TradeState.Rigs.NoneAboard)
                            {
                                const string launch = "Launch Down Stern Ramp";
                                bayRigOrders.Add((launch, ResolveSurfaceCommand("surface:launch", SurfaceStage != null ? SurfaceStage.AddressedRigSlot : 1)));
                                bayActions.Add((launch, () => GivePanelCommand("surface:launch")));
                            }
                        }
                        else if (TradeState == null || !TradeState.IsAwayOrCleared)
                        {
                            bayActions.Add((TacSimDetailLicense.Buy, () => Hud.DetailLicense.Press()));
                            bayActions.Add(("Lease Surface Rig", () => Hud.QuoteThenGo("+tv/lease")));
                        }
                        bayActions.Add(("Return to Hold", () => ExecutePlayerCommand("+tv/bay out")));
                        Hud.ShowDetailModal(
                            "DRAY-P VEHICLE BAY — PROSPECTOR RIG CRADLE",
                            bayQuestBanner + (bayOnPad
                                ? $"You are on the pad at <b>{MushProtocol.EscapeUnityRichText(TradeState.ShipPortName)}</b>. Launch your prospecting rig down the stern ramp:"
                                : "Your prospecting rig drives down the stern ramp at a landing site (`Occator Rim`, `Rheasilvia`, `Ahuna Flank`)."),
                            bayActions);
                        // The window stays open while the rig begins something else.
                        foreach (var (label, order) in bayRigOrders) Hud.RigProgress.Watch(Hud.DetailModalButton(label), () => order);
                    }
                    break;

                default:
                    {
                        string defBlockReason = ResolveWorldInteractableBlockReason(wi);
                        if (!string.IsNullOrEmpty(defBlockReason))
                        {
                            Hud?.FloatingCallouts?.ShowCallout(defBlockReason, new Color(1f, 0.36f, 0.28f, 1f), 1.6f);
                            break;
                        }
                        if (!string.IsNullOrEmpty(wi.commandOrKey))
                            ExecutePlayerCommand(wi.commandOrKey);
                    }
                    break;
            }
        }

        private void OpenNpcConversationModal(WorldInteractable wi)
        {
            Player?.TriggerEmote(CharacterEmoteKind.Wave, 1.8f);
            if (StationWorld != null)
            {
                if (!string.IsNullOrEmpty(wi.actorId))
                    StationWorld.TriggerActorEmote(wi.actorId, CharacterEmoteKind.Talk, 2.4f);
                else if (!string.IsNullOrEmpty(wi.commandOrKey))
                    StationWorld.TriggerActorEmote(wi.commandOrKey, CharacterEmoteKind.Talk, 2.4f);
            }
            bool hasValidName = MushProtocol.TryValidateSafeKeywordOrName(wi.commandOrKey, out string name);
            string displayName = hasValidName ? name : (wi.commandOrKey ?? string.Empty);
            string safeName = MushProtocol.EscapeUnityRichText(displayName);
            string roleNote = !string.IsNullOrWhiteSpace(wi.detailBody)
                ? $"<color=#88CCEE>{MushProtocol.EscapeUnityRichText(wi.detailBody)}</color>\n"
                : string.Empty;

            var topics = new List<(string, Action)>();
            string questStatusNote = string.Empty;
            if (!string.IsNullOrEmpty(wi.actorId) && Hud?.QuestJournal != null && Hud.QuestJournal.HasQuestForNpc(wi.actorId))
            {
                var qMarker = StationWorld?.GetNpcQuestMarker(wi.actorId);
                string sym = qMarker != null && !string.IsNullOrEmpty(qMarker.Symbol) ? qMarker.Symbol : "!";
                string npcIdCapture = wi.actorId;
                topics.Add(($"[{sym}] Open Quest Dialog", () =>
                {
                    Hud.CloseDetailModal(cancelServerRequest: false);
                    Hud.QuestJournal.OpenNpcQuestDialog(npcIdCapture);
                }));

                var activeForNpc = Hud.QuestJournal.FindActiveQuestForNpc(wi.actorId, displayName);
                if (activeForNpc != null)
                {
                    if (Hud.QuestJournal.IsQuestRigRecoveryRequired(activeForNpc))
                    {
                        questStatusNote = $"<color=#FF7766><b>[RECOVER RIG FIRST]</b> Stow mined ore ({TacSimRecoverRig.Command}) before turning in.</color>\n";
                        topics.Add(($"[!] Recover Rig ({TacSimRecoverRig.Command})", () =>
                        {
                            Hud.CloseDetailModal(cancelServerRequest: false);
                            ExecutePlayerCommand(TacSimRecoverRig.Command);
                        }));
                    }
                    else
                    {
                        var qsb = new System.Text.StringBuilder(160);
                        bool addedQuestActionTopic = false;
                        if (Hud.QuestJournal.TryGetQuestHoldReadinessSummary(activeForNpc, out string holdSum, out bool holdOk))
                        {
                            string holdCol = holdOk ? "#55EE99" : "#FFD166";
                            qsb.Append($"<color={holdCol}><b>{MushProtocol.EscapeUnityRichText(holdSum)}</b></color>\n");
                            if (!activeForNpc.CanFinishNow &&
                                !activeForNpc.ReadyToFinish &&
                                Hud.QuestJournal.TryGetSuggestedCommand(activeForNpc, out _, out string refitCmd) &&
                                refitCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
                            {
                                addedQuestActionTopic = true;
                                if (!holdOk)
                                {
                                    topics.Add(("[!] Clear Hold at Exchange (+market/list)", () =>
                                    {
                                        Hud.CloseDetailModal(cancelServerRequest: false);
                                        ExecutePlayerCommand("ui:open_exchange");
                                    }));
                                }
                                else
                                {
                                    topics.Add(("[Q] Show the Co-op Yard", () =>
                                    {
                                        Hud.CloseDetailModal(cancelServerRequest: false);
                                        ExecutePlayerCommand("ui:open_yard");
                                    }));
                                }
                            }
                        }
                        if (!activeForNpc.CanFinishNow &&
                            !activeForNpc.ReadyToFinish &&
                            !Hud.QuestJournal.IsQuestAtDestinationPort(activeForNpc) &&
                            Hud.QuestJournal.TryGetQuestPreflightReadinessSummary(activeForNpc, out string pfSum, out bool pfStocked))
                        {
                            string pfCol = TacSimQuestJournal.PreflightColorHex(pfSum);
                            qsb.Append($"<color={pfCol}><b>{MushProtocol.EscapeUnityRichText(pfSum)}</b></color>\n");
                            if (!pfStocked && Hud.QuestJournal.TryGetOriginPortRestockNeed(activeForNpc, out var restockNeed))
                            {
                                addedQuestActionTopic = true;
                                topics.Add(($"[!] Open Exchange (Restock {restockNeed.CommoditySlug})", () =>
                                {
                                    Hud.CloseDetailModal(cancelServerRequest: false);
                                    ExecutePlayerCommand("ui:open_exchange");
                                }));
                            }
                        }
                        if (!addedQuestActionTopic &&
                            !activeForNpc.CanFinishNow &&
                            !activeForNpc.ReadyToFinish &&
                            Hud.QuestJournal.TryGetNpcQuestQuickAction(activeForNpc, out var modalActionKind, out string modalSailId, out string modalSailLabel))
                        {
                            if (modalActionKind == TacSimQuestJournal.NpcQuestQuickActionKind.CoopEnroll)
                            {
                                topics.Add(("[Q] Open Co-op Desk (+coop)", () =>
                                {
                                    Hud.CloseDetailModal(cancelServerRequest: false);
                                    ExecutePlayerCommand("ui:open_coop_enrol");
                                }));
                            }
                            else if (modalActionKind == TacSimQuestJournal.NpcQuestQuickActionKind.ExchangeBuy)
                            {
                                topics.Add(("[!] Open Exchange (+market/list)", () =>
                                {
                                    Hud.CloseDetailModal(cancelServerRequest: false);
                                    ExecutePlayerCommand("ui:open_exchange");
                                }));
                            }
                            else if (modalActionKind == TacSimQuestJournal.NpcQuestQuickActionKind.DestSell)
                            {
                                topics.Add(("[Q] Sell at Exchange (+market/list)", () =>
                                {
                                    Hud.CloseDetailModal(cancelServerRequest: false);
                                    ExecutePlayerCommand("ui:open_exchange");
                                }));
                            }
                            else if (modalActionKind == TacSimQuestJournal.NpcQuestQuickActionKind.SailPlan)
                            {
                                string sailPortCap = modalSailId;
                                topics.Add(($"[Q] Sailing Plan → {modalSailLabel} (+ship/plan {sailPortCap})", () =>
                                {
                                    Hud.CloseDetailModal(cancelServerRequest: false);
                                    if (TradeState != null) TradeState.SelectedDestinationPort = sailPortCap;
                                    ExecutePlayerCommand("ui:open_sailing");
                                }));
                            }
                        }
                        questStatusNote = qsb.ToString();
                    }
                }
            }
            if (hasValidName)
            {
                // Direct 1-click vendor shop integration: interacting with a merchant NPC offers
                // immediate 1-click buy buttons for their key/quest goods plus a direct shop shortcut
                // so players never have to hunt for a separate console or type +market/accept.
                // The server says who keeps which shop. The names here are for an older one.
                var shops = Hud.ShopsOfKeeper(wi.actorId);
                string vendorShopTitle = string.Empty;
                string[] vendorGoods = Array.Empty<string>();
                var questRow = Hud.QuestRow(shops.Count > 0 ? shops[0].Id : null);
                bool isQuestElsewhere = questRow != null && !shops.Exists(shop => shop.Id == questRow.Shop);
                if (shops.Count > 0 && isQuestElsewhere)
                {
                    var other = TradeState.ShopNamed(questRow.Shop);
                    questStatusNote += $"<color=#FFDD44>{MushProtocol.EscapeUnityRichText(TacSimShops.QuestLine(questRow, other))}</color>\n";
                    topics.Add(($"[Q] Open shop: {other.Name}", () => OpenShop(other)));
                }
                if (shops.Count > 0 || ((TradeState == null || TradeState.Shops.Count == 0) && TryResolveVendorShopInfo(displayName, out vendorShopTitle, out vendorGoods)))
                {
                    var vendorRows = TradeState == null ? new List<MarketListingRow>()
                        : shops.Count == 0 ? TradeState.Listings
                        : TradeState.Listings.FindAll(row => shops.Exists(shop => shop.Id == row.Shop));
                    if (shops.Count > 0) vendorGoods = vendorRows.Where(row => !row.IsWantedBid).Select(row => row.GoodCode).Distinct().ToArray();
                    bool questWantsSellHere = false;
                    int suggestedShopQty = 0;
                    string questGoodSlug = string.Empty;
                    if (Hud?.QuestJournal != null && TradeState != null && !isQuestElsewhere &&
                        Hud.QuestJournal.TryResolveContextualTradeNeed(TradeState, out var vqNeed, out _, shops.Count > 0 ? shops[0].Id : null) &&
                        !vqNeed.CountsElsewhere(TradeState))
                    {
                        questGoodSlug = vqNeed.CommoditySlug ?? string.Empty;
                        questWantsSellHere = vqNeed.WantsSell && !vqNeed.WantsBuy;
                        if (vqNeed.WantsBuy)
                            suggestedShopQty = Mathf.Max(1, vqNeed.StillNeeded(TradeState));
                    }

                    // Surface up to 2 direct 1-click SELL buttons when the pilot holds cargo a local Bid buys
                    // (prioritizing active quest delivery cargo so turning up at Stickney/Ceres is 1-click!).
                    if (TradeState != null && TradeState.Listings.Count > 0)
                    {
                        int addedDirectSells = 0;
                        var shownSellGoods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        var sellCandidates = new List<string>(4);
                        if (!string.IsNullOrEmpty(questGoodSlug) && questWantsSellHere)
                            sellCandidates.Add(questGoodSlug);
                        if (TradeState.CargoLots != null)
                        {
                            for (int c = 0; c < TradeState.CargoLots.Count; c++)
                            {
                                var lot = TradeState.CargoLots[c];
                                if (lot == null || lot.Quantity <= 0 || string.IsNullOrEmpty(lot.GoodId)) continue;
                                string lotSlug = lot.GoodId.Trim().ToLowerInvariant();
                                if (lotSlug.Contains(":")) lotSlug = lotSlug.Substring(lotSlug.LastIndexOf(':') + 1);
                                if (!string.IsNullOrEmpty(lotSlug) && !sellCandidates.Contains(lotSlug))
                                    sellCandidates.Add(lotSlug);
                            }
                        }
                        for (int s = 0; s < sellCandidates.Count && addedDirectSells < 2; s++)
                        {
                            string slug = sellCandidates[s];
                            if (shownSellGoods.Contains(slug)) continue;
                            int heldQty = TradeState.GetHoldCommodityQuantity(slug);
                            if (heldQty <= 0) continue;
                            MarketListingRow bidRow = FindBestVendorBidListing(vendorRows, slug);
                            if (bidRow == null || bidRow.Quantity <= 0) continue;
                            shownSellGoods.Add(slug);

                            int sellQty = Mathf.Min(heldQty, bidRow.Quantity);
                            if (sellQty <= 0) continue;
                            long unitMinor = bidRow.UnitPriceMinor > 0
                                ? bidRow.UnitPriceMinor
                                : (long)Math.Round(bidRow.UnitPriceMajor * 100m);
                            string totalRevTxt = unitMinor > 0
                                ? $"+{(unitMinor * (long)sellQty / 100.0):0.00}cr"
                                : bidRow.UnitPriceText;
                            string itemLbl = (bidRow.ItemName ?? slug).ToUpperInvariant();
                            bool isQuestSell = !string.IsNullOrEmpty(questGoodSlug) &&
                                               questWantsSellHere &&
                                               string.Equals(slug, questGoodSlug, StringComparison.OrdinalIgnoreCase);
                            string tag = isQuestSell ? "[QUEST SELL] " : "[SELL] ";
                            var capturedBid = bidRow;
                            int capturedSellQty = sellQty;
                            topics.Add(($"{tag}{capturedSellQty} {itemLbl} ({totalRevTxt})", () =>
                            {
                                Hud.TradeOnSecondPress(TacSimTradeAndShipState.SellCommandFor(capturedBid, capturedSellQty, false),
                                    $"Press again to sell {capturedSellQty} {itemLbl} for {totalRevTxt}.",
                                    () => HandleMarketSellRequested(capturedBid, capturedSellQty, sellAll: false));
                            }));
                            addedDirectSells++;
                        }
                    }

                    // Surface up to 2 direct 1-click BUY buttons right inside the vendor modal when live asks are known.
                    if (TradeState != null && TradeState.Listings.Count > 0 && !questWantsSellHere)
                    {
                        int addedDirectBuys = 0;
                        var shownGoods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        // Prioritize active quest commodity if sold by this vendor/room, then the vendor's featured goods.
                        var candidateGoods = new List<string>(4);
                        if (!string.IsNullOrEmpty(questGoodSlug))
                            candidateGoods.Add(questGoodSlug);
                        for (int g = 0; g < vendorGoods.Length; g++)
                        {
                            if (!candidateGoods.Contains(vendorGoods[g]))
                                candidateGoods.Add(vendorGoods[g]);
                        }
                        // Wave 175: Resolve what the next voyage takes once so both quest fuel/stores
                        // top-ups AND fuel-safe commercial cargo buys protect the pilot's corridor burn!
                        int routeNeedFuelT = 0;
                        int routeNeedStoresD = 0;
                        if (Hud != null)
                        {
                            string questPort = Hud.QuestJournal != null && Hud.QuestJournal.TryGetActiveDestinationPort(out var qDestForVendor) ? qDestForVendor.PortId : null;
                            var voyage = TradeState.Passages.To(TradeState.Passages.Bound(questPort));
                            routeNeedFuelT = TradeState.FuelForVoyage(voyage) ?? 0;
                            routeNeedStoresD = voyage.StoresNeededDays ?? 0;
                        }
                        long vendorFuelReserveMinor = TradeState.EstimateRouteSupplyReserveMinor(routeNeedFuelT, routeNeedStoresD);

                        for (int g = 0; g < candidateGoods.Count && addedDirectBuys < 2; g++)
                        {
                            string slug = candidateGoods[g];
                            if (shownGoods.Contains(slug)) continue;
                            MarketListingRow askRow = FindBestVendorAskListing(vendorRows, slug, displayName);
                            if (askRow == null || askRow.Quantity <= 0) continue;
                            shownGoods.Add(slug);

                            bool isQuestGood = !string.IsNullOrEmpty(questGoodSlug) &&
                                               string.Equals(slug, questGoodSlug, StringComparison.OrdinalIgnoreCase);
                            bool isPropellant = string.Equals(slug, "propellant", StringComparison.OrdinalIgnoreCase);
                            bool isProvisions = string.Equals(slug, "provisions", StringComparison.OrdinalIgnoreCase);
                            int baseTarget = isQuestGood && suggestedShopQty > 0
                                ? suggestedShopQty
                                : DefaultQuickBuyQtyForGood(slug);
                            bool routeBoosted = false;
                            if (isPropellant && routeNeedFuelT > 0)
                            {
                                if (isQuestGood && suggestedShopQty > 0)
                                {
                                    // Both are what is still missing aboard.
                                    int routeMissing = routeNeedFuelT - Mathf.Max(0, TradeState.TankTonnes);
                                    routeBoosted = routeMissing > suggestedShopQty;
                                    baseTarget = Mathf.Max(suggestedShopQty, routeMissing);
                                }
                                else
                                {
                                    baseTarget = Mathf.Max(baseTarget, routeNeedFuelT);
                                }
                            }
                            else if (isProvisions && routeNeedStoresD > 0)
                            {
                                if (isQuestGood && suggestedShopQty > 0)
                                {
                                    int routeMissing = routeNeedStoresD - Mathf.Max(0, TradeState.StoresCrewDays);
                                    routeBoosted = routeMissing > suggestedShopQty;
                                    baseTarget = Mathf.Max(suggestedShopQty, routeMissing);
                                }
                                else
                                {
                                    baseTarget = Mathf.Max(baseTarget, routeNeedStoresD);
                                }
                            }

                            int buyQty = TradeState.ComputeFuelSafeVendorQuickBuyQty(
                                askRow,
                                slug,
                                baseTarget,
                                isQuestGood && suggestedShopQty > 0,
                                vendorFuelReserveMinor,
                                out bool isTopUp,
                                out bool capacityFull,
                                out bool fuelReserveApplied);
                            if (buyQty <= 0 || capacityFull) continue;

                            long unitMinor = askRow.UnitPriceMinor > 0
                                ? askRow.UnitPriceMinor
                                : (long)Math.Round(askRow.UnitPriceMajor * 100m);
                            string totalCostTxt = unitMinor > 0
                                ? $"{(unitMinor * (long)buyQty / 100.0):0.00}cr"
                                : askRow.UnitPriceText;
                            string itemLbl = (askRow.ItemName ?? slug).ToUpperInvariant();
                            string tag = routeBoosted
                                ? "[QUEST + ROUTE] "
                                : (isQuestGood ? "[QUEST BUY] " : (isTopUp ? "[TOP UP] +" : "[BUY] "));
                            string reserveTag = fuelReserveApplied ? " · fuel reserved" : string.Empty;
                            var capturedAsk = askRow;
                            int capturedBuyQty = buyQty;
                            topics.Add(($"{tag}{capturedBuyQty} {itemLbl}{reserveTag} ({totalCostTxt})", () =>
                            {
                                Hud.TradeOnSecondPress(TradeState.FormatOneClickAtomicBuyCommand(capturedAsk.ListingId, capturedBuyQty, unitMinor),
                                    $"Press again to pay {totalCostTxt} for {capturedBuyQty} {itemLbl}.",
                                    () => HandleMarketBuyRequested(capturedAsk, capturedBuyQty, maxFit: false));
                            }));
                            addedDirectBuys++;
                        }
                    }

                    string capturedShopTitle = vendorShopTitle;
                    var defaultShopFilter = questWantsSellHere
                        ? TacSimHudController.ExchangeListingFilter.SellBids
                        : TacSimHudController.ExchangeListingFilter.BuyAsks;
                    int capturedSuggestedQty = suggestedShopQty;
                    if (shops.Count == 0)
                    {
                        topics.Add(($"[SHOP] Buy & Sell — {capturedShopTitle}", () =>
                        {
                            OpenVendorShop(capturedShopTitle, defaultShopFilter, capturedSuggestedQty);
                        }));
                    }
                    foreach (var shop in shops)
                    {
                        int suggestedQty = shop.Id == questRow?.Shop ? capturedSuggestedQty : 0;
                        topics.Add((shop.OpenLabel, () => OpenShop(shop, suggestedQty)));
                    }
                }
                // Before the desks are added: the name of the desk of the Registry has the word too.
                bool alreadyHasCoopAction = topics.Exists(t =>
                    !string.IsNullOrEmpty(t.Item1) &&
                    t.Item1.IndexOf("Co-op", StringComparison.OrdinalIgnoreCase) >= 0);
                foreach (var counter in CountersOf(wi.actorId))
                {
                    // Of an older server the shop has its button above.
                    if (counter.DeskCommand != null && vendorShopTitle.Length == 0) topics.Add((counter.OpenLabel, () => OpenCounter(counter)));
                }

                if (name.IndexOf("Ilse", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    bool hasShipHull = TradeState != null && !string.IsNullOrEmpty(TradeState.ShipHullId);
                    if (!hasShipHull && !alreadyHasCoopAction)
                    {
                        topics.Insert(0, ("[CHARTER DRAY SHIP] Enroll Co-op Dray", () =>
                        {
                            Hud.CloseDetailModal(cancelServerRequest: false);
                            ExecutePlayerCommand("ui:open_coop_enrol");
                        }));
                    }
                    topics.Add(("How do I enrol a Dray?", () => ExecutePlayerCommand($"say {name}, how do I enrol for a Co-op Dray?")));
                    topics.Add(("Explain the lay & buyout", () => ExecutePlayerCommand($"say {name}, how do the lay and buyout work?")));
                    topics.Add(("Check my statement", () => ExecutePlayerCommand($"say {name}, can you check where my Co-op statement stands?")));
                }
                else if (name.IndexOf("Qureshi", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    bool hasPreMineQuest = Hud?.QuestJournal != null &&
                        Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var qMining) &&
                        !qMining.MineDone;
                    if (Hud?.QuestJournal != null)
                        hasPreMineQuest |= Hud.QuestJournal.Wants(TacSimQuestJournal.LicenseStep) || Hud.QuestJournal.Wants(TacSimQuestJournal.RigStep);
                    if (ShouldShowRosalindProspectorPrep(name, hasPreMineQuest, ShipInterior?.LoadedUnitId))
                    {
                        topics.Add((TacSimDetailLicense.Buy, () => Hud.DetailLicense.Press()));
                        topics.Add(("[PROSPECTING] Lease Surface Rig", () => Hud.QuoteThenGo("+tv/lease")));
                        topics.Add(("[PROSPECTING] Ground Chart", () => ExecutePlayerCommand("+chart/ground")));
                    }
                    topics.Add(("Ask about volatiles & fuel", () => ExecutePlayerCommand($"say {name}, what are Occator's volatiles and reaction mass lines looking like?")));
                    topics.Add(("Ask about survey work", () => ExecutePlayerCommand($"say {name}, what survey commissions is Occator running?")));
                }
                else if (name.IndexOf("Margit", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Søndergaard", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    topics.Add(("Ask about concentrate & alloy", () => ExecutePlayerCommand($"say {name}, how are the concentrate ask and Freeport Works alloy bid looking?")));
                    topics.Add(("Which claims consign here?", () => ExecutePlayerCommand($"say {name}, which Belt claims consigned the concentrate on the board?")));
                }
                else if (name.IndexOf("Dov", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    topics.Add(("Ask about provisions cases", () => ExecutePlayerCommand($"say {name}, how many cases of provisions do I need for Stickney?")));
                    topics.Add(("Ask about bunkering schedule", () => ExecutePlayerCommand($"say {name}, how do I put reaction mass on my loading schedule?")));
                }
                else if (name.IndexOf("Zabala", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    topics.Add(("What do you pay for a sound part?", () => ExecutePlayerCommand($"say {name}, what do you pay for a sound part?")));
                    topics.Add(("Which rounds fit my rig?", () => ExecutePlayerCommand($"say {name}, which rounds fit my rig?")));
                }
                else if (name.IndexOf("Halvorsen", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    topics.Add(("Ask about Clearing & +credit", () => ExecutePlayerCommand($"say {name}, how does Ceres Clearing handle pilot accounts?")));
                    topics.Add(("What is dry money?", () => ExecutePlayerCommand($"say {name}, what do people mean by dry money versus wet money?")));
                }
                else if (name.IndexOf("Mbatha", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    topics.Add(("Ask about hull valuation", () => ExecutePlayerCommand($"say {name}, how does Tycho Mutual value a Dray on the board?")));
                    topics.Add(("Ask about Re-float Program", () => ExecutePlayerCommand($"say {name}, how does the Re-float Program work?")));
                }
                else if (name.IndexOf("Petrossian", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    topics.Add(("Ask about bunks & crew calls", () => ExecutePlayerCommand($"say {name}, any bunks open or runs on the job board tonight?")));
                    topics.Add(("Who's in port?", () => ExecutePlayerCommand($"say {name}, who got back to port last?")));
                }
                else
                {
                    topics.Add(("Ask about First Captain hulls", () => ExecutePlayerCommand($"say {name}, how do I charter a Co-op Dray?")));
                    topics.Add(("Ask about Stickney & Kirkwood lane", () => ExecutePlayerCommand($"say {name}, how is the lane to Stickney looking?")));
                }
            }

            Hud.ShowDetailModal(
                safeName.ToUpperInvariant(),
                $"{roleNote}{questStatusNote}Speak directly with <b>{safeName}</b>. Type a question below or choose a quick topic:",
                topics,
                npcName: hasValidName ? name : null);
        }

        private bool IsStep6RigRecoveryRequired()
        {
            return Hud?.QuestJournal != null &&
                   TradeState != null &&
                   !string.IsNullOrEmpty(TradeState.ShipHullId) &&
                   Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var mining) &&
                   mining.RecoverRig &&
                   TradeState.GetHoldCommodityQuantity(mining.TargetOreSlug) == 0;
        }

        public static bool ShouldShowRosalindProspectorPrep(
            string npcName,
            bool hasActivePreMineQuest,
            string loadedShipUnitId)
        {
            if (string.IsNullOrEmpty(npcName)) return false;
            bool isRosalind = npcName.IndexOf("Qureshi", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              npcName.IndexOf("Rosalind", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isRosalind) return false;
            if (hasActivePreMineQuest) return true;
            return !string.IsNullOrEmpty(loadedShipUnitId) &&
                   loadedShipUnitId.IndexOf("dray_p", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static string FormatVehicleBayQuestBannerMarkup(
            QuestSurfaceMiningStatus mining,
            int holdOreQty = -1,
            string returnPortId = null,
            string returnPortLabel = null,
            int guidedStep = 0,
            string prepLine = null)
        {
            string scanMark = mining.ScanDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
            string soundMark = mining.SoundDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
            string mineMark = mining.MineDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
            string stepTag = TacSimQuestJournal.StepSuffix(guidedStep);
            bool needsRigRecovery = mining.RecoverRig && holdOreQty == 0;
            bool oreHoldReady = mining.MineDone && holdOreQty > 0;
            string headerTag;
            if (oreHoldReady)
                headerTag = $"<color=#55EE99><b>[ORE HOLD READY]{stepTag} {MushProtocol.EscapeUnityRichText(mining.QuestTitle)}</b></color>";
            else if (needsRigRecovery)
                headerTag = $"<color=#FF7766><b>[RECOVER RIG FIRST]{stepTag} {MushProtocol.EscapeUnityRichText(mining.QuestTitle)}</b></color>";
            else
                headerTag = $"<color=#FFDD44><b>[QUEST]{stepTag} {MushProtocol.EscapeUnityRichText(mining.QuestTitle)}</b></color>";

            string oreName = (mining.TargetOreSlug ?? string.Empty).Replace('_', ' ');
            string holdColor = needsRigRecovery ? "#FF9988" : (oreHoldReady ? "#66FFAA" : "#FFEE88");
            string holdLine = holdOreQty >= 0
                ? $"\n<color={holdColor}>Hold: {holdOreQty}t {MushProtocol.EscapeUnityRichText(oreName)}</color>"
                : string.Empty;
            string returnLine = mining.MineDone && holdOreQty != 0 && !string.IsNullOrEmpty(returnPortId)
                ? $"\n<color=#66FFAA><b>Return:</b> {MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(returnPortLabel) ? returnPortId : returnPortLabel)} (+ship/plan {MushProtocol.EscapeUnityRichText(returnPortId)})</color>"
                : string.Empty;
            return $"{headerTag}\n" +
                   $"{scanMark} Scan Site   {soundMark} Sound Pocket   {mineMark} Mine {MushProtocol.EscapeUnityRichText(mining.TargetOreSlug)}" +
                   $"{holdLine}{returnLine}\n" +
                   $"<color=#77DDFF>{MushProtocol.EscapeUnityRichText(prepLine ?? mining.FormatPrepHintLine())}</color>";
        }

        public static string FormatRefitHoldCheckMarkup(QuestRefitHoldReadiness refit)
        {
            if (refit.Ready)
            {
                return $"<color=#55EE99><b>[HOLD CLEAR]</b> Cargo: 0t  |  Stores: {refit.ProvisionsDays}d  |  Tank: {refit.PropellantTonnes}t</color>";
            }
            string cargoStatus = refit.CargoEmpty ? "0t [OK]" : $"{refit.CargoTonnes}t [CLEAR]";
            return $"<color=#FFCC44><b>[CLEAR HOLD FIRST]</b> Cargo: {cargoStatus}  |  Stores: {refit.ProvisionsDays}d OK  |  Tank: {refit.PropellantTonnes}t OK</color>";
        }

        /// <summary>The lock on a landing pad opens for nobody. It says where the work is instead.</summary>
        private void ShowSealedLock()
        {
            bool hasBay = Hud.ShipHasBay();
            void Go(string where)
            {
                Hud.CloseDetailModal(cancelServerRequest: false);
                ExecutePlayerCommand(where);
            }
            var ways = new List<(string, Action)>();
            if (hasBay) ways.Add(("Go to Vehicle Bay", () => Go("action:goto_bay")));
            ways.Add(("Go to Bridge", () => Go("action:goto_bridge")));
            Hud.ShowDetailModal(TacSimPadRule.LockTitle, MushProtocol.EscapeUnityRichText(TacSimPadRule.LockLine(TradeState.ShipPortName, hasBay)), ways);
        }

        /// <summary>The license and the lease before a flight to a landing site. Each of the two buttons asks for a second press.</summary>
        private void ShowFitOut()
        {
            var actions = new List<(string, Action)> { (TacSimDetailLicense.Buy, () => Hud.DetailLicense.Press()) };
            if (TradeState?.IsBayEmpty == true || Hud.QuestJournal?.Wants(TacSimQuestJournal.RigStep) == true)
                actions.Add(("Lease Surface Rig", () => Hud.QuoteThenGo("+tv/lease")));
            Hud.ShowDetailModal(
                "PROSPECTING LICENSE & RIG LEASE",
                "You need both to work a landing site. A license can be bought anywhere. A rig is leased in the Exchange Hall, into the bay of your docked ship.",
                actions);
        }

        private void OpenServiceDeskModal(string deskKey)
        {
            Audio?.PlayUiClick();
            Player?.TriggerEmote(CharacterEmoteKind.Interact, 1.5f);
            switch (deskKey)
            {
                case "desk:coop":
                    ShowCoopEnrolPrompt();
                    break;

                case "desk:exchange":
                    OpenVisualTradeTerminal("FREEPORT COMMODITY EXCHANGE", openSailingTab: false);
                    break;

                case "desk:chandlery":
                    OpenVisualTradeTerminal("CO-OP CHANDLERY & OCCATOR BUNKERING", openSailingTab: false);
                    break;

                case "desk:dockmaster":
                    OpenVisualTradeTerminal("DOCKMASTER — SAILING PLANS & CLEARANCES", openSailingTab: true);
                    break;

                case "desk:refit":
                    {
                        string refitQuestBanner = string.Empty;
                        if (Hud?.QuestJournal != null &&
                            Hud.QuestJournal.TryGetActiveCoopAction(out string rqTitle, out string rqLbl, out string rqCmd) &&
                            rqCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
                        {
                            refitQuestBanner = $"<color=#FFDD44><b>[QUEST] {MushProtocol.EscapeUnityRichText(rqLbl.ToUpperInvariant())} — {MushProtocol.EscapeUnityRichText(rqTitle)}</b></color>\n";
                            if (Hud.QuestJournal.TryGetRefitHoldReadiness(TradeState, out var refitReadiness))
                            {
                                refitQuestBanner += FormatRefitHoldCheckMarkup(refitReadiness) + "\n";
                            }
                            refitQuestBanner += "\n";
                        }
                        Hud.ShowDetailModal(
                            "STICKNEY YARD REFIT & SERVICE DESK",
                            $"{refitQuestBanner}Refit a chartered Dray into a <b>Dray-P Prospector</b> (a vehicle bay aft of a smaller hold), inspect Stickney yard works, or review rig status (Occator terrain rigs are leased at Ceres Freeport Exchange):",
                            new List<(string, Action)>
                            {
                                ("Show the Co-op Yard", () => ExecutePlayerCommand("ui:open_yard")),
                                ("Inspect Works", OpenIndustryDesk),
                                ("Rig Status (+tv)", () => ExecutePlayerCommand("+tv")),
                                ("Check Ship Status (+ship)", () => ExecutePlayerCommand("+ship"))
                            });
                    }
                    break;

                case "desk:sim_lobby":
                    if (ArenaStage != null) ArenaStage.IsShipSimBay = false;
                    RequestPortTradeRefresh();
                    Hud.Overlays?.ShowArenaLobbyModal(true);
                    break;

                case "desk:ship_sim":
                    OpenOnboardShipSimModal();
                    break;

                case "desk:ship_hold":
                    OpenShipHoldManifestModal();
                    break;

                case "desk:ship_log":
                    OpenCrewShipLogModal();
                    break;

                case string shopDesk when shopDesk.StartsWith(TacSimShops.Desk, StringComparison.Ordinal):
                    OpenVisualTradeTerminal("PORT EXCHANGE & SHIP LOGISTICS", openSailingTab: false, shopDesk.Substring(TacSimShops.Desk.Length));
                    break;

                default:
                    ExecutePlayerCommand(deskKey);
                    break;
            }
        }

        private void OpenShipHoldManifestModal()
        {
            string hullName = TradeState != null && !string.IsNullOrEmpty(TradeState.ShipHullName)
                ? TradeState.ShipHullName
                : "Active Vessel";
            string safeHull = MushProtocol.EscapeUnityRichText(hullName);
            var sb = new System.Text.StringBuilder(320);
            sb.Append($"<color=#77EECC><b>{safeHull.ToUpperInvariant()} — CARGO HOLD MANIFEST</b></color>\n");
            if (TradeState != null)
            {
                sb.Append($"Cargo Mass: <b>{TradeState.HoldMassText}</b>  ·  Volume: <b>{TradeState.HoldVolumeText}</b>\n");
                sb.Append($"Reaction Tank: <b>{TradeState.TankText}</b>  ·  Crew Stores: <b>{TradeState.StoresText}</b>\n");
                if (TradeState.CargoLots != null && TradeState.CargoLots.Count > 0)
                {
                    sb.Append("\n<b>Stowed Cargo Lots:</b>");
                    for (int i = 0; i < TradeState.CargoLots.Count && i < 8; i++)
                    {
                        var lot = TradeState.CargoLots[i];
                        string lotLabel = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(lot.Label) ? lot.GoodId : lot.Label);
                        sb.Append($"\n  • {lotLabel}: <b>{lot.Quantity}</b>");
                    }
                }
                else
                {
                    sb.Append("\n<color=#88AABB>Cargo hold is currently empty.</color>");
                }
            }
            var actions = new List<(string, Action)>
            {
                ("Audit Hold (+ship/hold)", () => ExecutePlayerCommand("+ship/hold")),
                ("Ship Status (+ship)", () => ExecutePlayerCommand("+ship")),
                ("Walk to Engineering Sim Bay", () =>
                {
                    Hud?.CloseDetailModal(cancelServerRequest: false);
                    ExecutePlayerCommand("ui:goto_engineering");
                }),
                ("Walk to Bridge", () =>
                {
                    Hud?.CloseDetailModal(cancelServerRequest: false);
                    PlotShipWayfinderRoute("bridge", autoWalk: true);
                })
            };
            Hud?.ShowDetailModal("CARGO HOLD MANIFEST CONSOLE", sb.ToString(), actions);
        }

        private void OpenCrewShipLogModal()
        {
            string hullName = TradeState != null && !string.IsNullOrEmpty(TradeState.ShipHullName)
                ? TradeState.ShipHullName
                : "Active Vessel";
            string safeHull = MushProtocol.EscapeUnityRichText(hullName);
            var sb = new System.Text.StringBuilder(380);
            sb.Append($"<color=#77EECC><b>{safeHull.ToUpperInvariant()} — CREW QUARTERS LOG & TOURNAMENT JOURNAL</b></color>\n");
            if (TradeState != null)
                sb.Append($"<b>{MushProtocol.EscapeUnityRichText(TradeState.VoyageLine)}</b>\n");
            if (ArenaStage != null && ArenaStage.TournamentDrills != null && ArenaStage.TournamentDrills.Count > 0)
            {
                sb.Append("\n<color=#FFCC55><b>Co-op Async Sim Tournament Standing:</b></color>");
                for (int i = 0; i < ArenaStage.TournamentDrills.Count; i++)
                {
                    var d = ArenaStage.TournamentDrills[i];
                    string title = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(d.Title) ? d.Id : d.Title);
                    string pb = d.MyBestScore > 0 ? $"<color=#77FFAA>Rank #{d.MyBestRank} ({d.MyBestScore} pts)</color>" : "<color=#88AABB>Not flown</color>";
                    sb.Append($"\n  • {title}: {pb}");
                }
            }
            else
            {
                sb.Append("\n<color=#88AABB>Head down to Engineering during transit to post verified Co-op Async Sim Tournament runs.</color>");
            }
            var actions = new List<(string, Action)>
            {
                ("Voyage Orders (+ship/orders)", () => ExecutePlayerCommand("+ship/orders")),
                ("Async Leaderboard (SIM TOURNAMENT)", () => ExecutePlayerCommand("sim tournament")),
                ("Walk to Engineering Sim Bay", () =>
                {
                    Hud?.CloseDetailModal(cancelServerRequest: false);
                    ExecutePlayerCommand("ui:goto_engineering");
                }),
                ("Walk to Bridge", () =>
                {
                    Hud?.CloseDetailModal(cancelServerRequest: false);
                    PlotShipWayfinderRoute("bridge", autoWalk: true);
                })
            };
            Hud?.ShowDetailModal("CREW QUARTERS — SHIP LOG & TOURNAMENT DESK", sb.ToString(), actions);
        }

        private static bool TryResolveVendorShopInfo(string npcName, out string shopTitle, out string[] preferredGoods)
        {
            shopTitle = string.Empty;
            preferredGoods = Array.Empty<string>();
            if (string.IsNullOrWhiteSpace(npcName)) return false;

            if (npcName.IndexOf("Dov", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Akintola", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "CO-OP CHANDLERY (DOV AKINTOLA)";
                preferredGoods = new[] { "provisions" };
                return true;
            }
            if (npcName.IndexOf("Rosalind", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Qureshi", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "OCCATOR BUNKERING (ROSALIND QURESHI-MBEKI)";
                preferredGoods = new[] { "propellant", "volatiles" };
                return true;
            }
            if (npcName.IndexOf("Margit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Søndergaard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Sondergaard", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "FREEPORT EXCHANGE (MARGIT SØNDERGAARD-ACHEBE)";
                preferredGoods = new[] { "metals", "propellant" };
                return true;
            }
            if (npcName.IndexOf("Jonas", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Achterberg", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "KASEI METALS (JONAS ACHTERBERG-NKEMELU)";
                preferredGoods = new[] { "propellant", "structural_alloys" };
                return true;
            }
            if (npcName.IndexOf("Wren", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Castillo", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "STICKNEY YARDS SERVICE (WREN CASTILLO-HAUGEN)";
                preferredGoods = new[] { "industrial_parts", "carbon_ore" };
                return true;
            }
            if (npcName.IndexOf("Okonkwo", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "YARD COMMISSARY (OKONKWO)";
                preferredGoods = new[] { "provisions" };
                return true;
            }
            return false;
        }

        private static int DefaultQuickBuyQtyForGood(string slug)
        {
            switch ((slug ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "provisions": return 30;
                case "propellant": return 70;
                case "metals": return 60;
                case "industrial_parts": return 35;
                default: return 10;
            }
        }

        /// <summary>Closes the talk window and says so when the person it is with is not in the room.</summary>
        private void EndTalkWhenGone(string talksWith)
        {
            if (HasPerson(_lastRoomView, talksWith)) return;
            Hud.CloseDetailModal();
            Hud.AppendLogLine(TacSimLogLine.OnTheWay($"{MushProtocol.EscapeUnityRichText(talksWith)} is no longer here."));
        }

        private static bool HasPerson(MushRoomView rv, string name) =>
            rv != null && !string.IsNullOrEmpty(name) &&
            rv.Contents.Exists(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
