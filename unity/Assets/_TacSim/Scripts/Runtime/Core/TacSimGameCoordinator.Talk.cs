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
            // It would only be opened again, and what was said in it would be gone.
            if (wi == null || IsOpenAlready(wi)) return;
            switch (wi.kind)
            {
                case InteractableKind.RoomDetailPlaque:
                    ShowPlaque(wi);
                    break;

                case InteractableKind.NpcActor:
                    // With another player one talks in the log. Their frame has a page, a look and a mail.
                    if (wi.isRemotePlayer) Player?.SelectTarget(wi);
                    else if (HasQuestAct(wi.actorId))
                    {
                        Audio?.PlayUiClick();
                        Hud.QuestJournal.OpenNpcQuestDialog(wi.actorId);
                    }
                    else OpenNpcConversationModal(wi);
                    break;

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
                    ShowVehicleBay();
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

        /// <summary>The key F, and Talk in the frame of the target.</summary>
        private void PressTalkTo(WorldInteractable who)
        {
            if (who != null && !who.isRemotePlayer && !Hud.IsPanelOpenWith(TacSimHudController.TalkPanelName, who.actorId)) OpenNpcConversationModal(who);
        }

        private void OpenNpcConversationModal(WorldInteractable wi)
        {
            Player?.TriggerEmote(CharacterEmoteKind.Wave, 1.8f);
            string who = !string.IsNullOrEmpty(wi.actorId) ? wi.actorId : wi.commandOrKey;
            if (StationWorld != null && !string.IsNullOrEmpty(who)) StationWorld.TriggerActorEmote(who, CharacterEmoteKind.Talk, 2.4f);
            // The figure can be built anew while they talk, so nothing here holds on to it.
            string id = wi.actorId, name = TacSimNearby.NameOf(wi);
            Hud.OpenTalk(id, name, wi.detailBody, () => GroupsOf(id, name));
        }

        // ---- What a person has for the player -----------------------------------------------------------------

        private static TacSimAct Does(string id, string label, Action act, TacSimKitKind kind = TacSimKitKind.Normal) => new TacSimAct { Id = id, Label = label, Local = act, Kind = kind };

        /// <summary>One that sends a line. When the server's list has it, the button asks for a second press.</summary>
        private static TacSimAct Sends(string id, string label, string command, TacSimKitKind kind = TacSimKitKind.Normal, Action after = null) => new TacSimAct
        {
            Id = id, Label = label, Command = command, Names = TacSimServerAct.Of(command)?.Says, GoesOnce = true, Kind = kind, After = after,
        };

        private TacSimTalkGroups GroupsOf(string id, string name)
        {
            var groups = new TacSimTalkGroups();
            AddNextStep(groups, id, name);
            AddKeeper(groups, id, name);
            if (string.Equals(name, TacSimTalkTopics.Ilse, StringComparison.OrdinalIgnoreCase)) AddEnrollment(groups);
            bool wantsMining = Hud.QuestJournal != null && (Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var mining) && !mining.MineDone ||
                Hud.QuestJournal.Wants(TacSimQuestJournal.LicenseStep) || Hud.QuestJournal.Wants(TacSimQuestJournal.RigStep));
            if (ShouldShowRosalindProspectorPrep(name, wantsMining, ShipInterior?.LoadedUnitId))
            {
                Hud.AddLicenseAndRig(groups, rig: true);
                groups.Pairs.Add(GroundChart());
            }
            return groups;
        }

        private TacSimAct GroundChart() => Does("ground-chart", "Ground chart", () => ExecutePlayerCommand("ui:ground_chart"));

        /// <summary>What the quest in hand waits for that the row of this person shows. An offer waits for nothing but the player.</summary>
        private void AddNextStep(TacSimTalkGroups groups, string id, string name)
        {
            string shown = Hud.QuestJournal?.RowOf(id, name)?.Id;
            var quest = string.IsNullOrEmpty(shown) ? null : Hud.QuestJournal.LatestPanel.Active.Find(one => one.Key == shown);
            if (quest == null) return;
            var (_, act, does) = NextStepWith(quest);
            if (act != null) groups.Next = Does("quest:next", does, act.Local, TacSimKitKind.Quest);
        }

        private const string EnrollStep = "Enroll a ship at the Co-op desk";

        private void AddEnrollment(TacSimTalkGroups groups)
        {
            groups.Feeds |= TacSimPanelFeeds.Charter;
            if (Hud.CanEnrollShip && groups.Next?.Label != EnrollStep) groups.Pairs.Add(Does("enroll", "Enroll a ship", () => ExecutePlayerCommand("ui:open_coop_enrol")));
        }

        /// <summary>
        /// The counter and the shops of a keeper. The server says who keeps which shop. The names here are for an older one, which says
        /// nothing of shops.
        /// </summary>
        private void AddKeeper(TacSimTalkGroups groups, string id, string name)
        {
            var shops = Hud.ShopsOfKeeper(id);
            var questRow = Hud.QuestRow(shops.Count > 0 ? shops[0].Id : null);
            bool isElsewhere = shops.Count > 0 && questRow != null && !shops.Exists(shop => shop.Id == questRow.Shop);
            if (isElsewhere)
            {
                var other = TradeState.ShopNamed(questRow.Shop);
                groups.Goods = TacSimShops.QuestLine(TradeState, questRow, other);
                groups.Next = Does($"shop:{other.Id}", other.OpenLabel, () => OpenShop(other), TacSimKitKind.Quest);
            }
            string oldName = null;
            string[] goods = null;
            bool isOld = shops.Count == 0 && (TradeState == null || TradeState.Shops.Count == 0) && TryResolveVendorShopInfo(name, out oldName, out _, out goods);
            if (shops.Count > 0 || isOld)
            {
                var rows = TradeState == null ? new List<MarketListingRow>() : isOld ? TradeState.Listings : TradeState.Listings.FindAll(row => shops.Exists(shop => shop.Id == row.Shop));
                var counter = new TacSimCounter
                {
                    Trade = TradeState, Rows = rows, Player = _ws?.ActiveCharacter?.Name, Ask = Hud.AskForTrade, NotForTheRun = row => Hud.QuestJournal?.NotForTheRun(row), Goods = goods ?? rows.Where(row => !row.IsWantedBid).Select(row => row.GoodCode).Distinct().ToArray(),
                };
                if (!isElsewhere) (counter.QuestGood, counter.QuestSells, counter.QuestAmount) = Hud.QuestOfTheCounter(rows, shops.Count > 0 ? shops[0].Id : null);
                if (TradeState != null)
                {
                    string questPort = Hud.QuestJournal != null && Hud.QuestJournal.TryGetActiveDestinationPort(out var bound) ? bound.PortId : null;
                    var voyage = TradeState.Passages.To(TradeState.Passages.Bound(questPort));
                    counter.FuelNeeded = TradeState.FuelForVoyage(voyage) ?? 0;
                    counter.StoresNeeded = voyage.StoresNeededDays ?? 0;
                }
                counter.AddTo(groups);
                if (isOld)
                {
                    var view = counter.QuestSells ? TacSimTradeView.Wanted : TacSimTradeView.ForSale;
                    int amount = counter.QuestAmount;
                    groups.Pairs.Add(Does("shop:old", $"Open shop: {oldName}", () => OpenTerminal(TradeTerminalTab.Exchange, view: view, lot: amount)));
                }
                foreach (var shop in shops)
                {
                    int amount = shop.Id == questRow?.Shop ? counter.QuestAmount : 0;
                    groups.Pairs.Add(Does($"shop:{shop.Id}", shop.OpenLabel, () => OpenShop(shop, amount)));
                }
            }
            // Of an older server the shop has its button above.
            foreach (var desk in CountersOf(id).Where(desk => desk.DeskCommand != null && !isOld))
                groups.Pairs.Add(Does($"desk:{desk.DeskCommand}", desk.OpenLabel, () => OpenCounter(desk)));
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
            if (!string.Equals(npcName?.Trim(), TacSimTalkTopics.Rosalind, StringComparison.OrdinalIgnoreCase)) return false;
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
            // A quest that only scans and sounds asks for no ore.
            if (!mining.HasMineStep) holdOreQty = -1;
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
                   $"{scanMark} Scan Site   {soundMark} Sound Pocket{(mining.HasMineStep ? $"   {mineMark} Mine {MushProtocol.EscapeUnityRichText(mining.TargetOreSlug)}" : string.Empty)}" +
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

        // ---- Things and small desks ---------------------------------------------------------------------------

        private string RoomLine => _lastRoomView?.Name ?? string.Empty;

        private void ShowPlaque(WorldInteractable wi)
        {
            string looked = null;
            if (_ws != null && _ws.IsConnected && (wi.commandOrKey ?? string.Empty).StartsWith("look ", StringComparison.OrdinalIgnoreCase) &&
                MushProtocol.TryValidateSafeKeywordOrName(wi.commandOrKey.Substring(5), out string keyword))
            {
                looked = $"look {keyword}";
                FlushPendingRoomMovesBeforeAction();
                _ws.SendLine(looked);
            }
            string words = MushProtocol.EscapeUnityRichText(wi.detailBody ?? string.Empty);
            Hud.ShowThing(new TacSimThing
            {
                Id = ThingOf(wi), Title = string.IsNullOrEmpty(wi.thingName) ? TacSimNearby.Plain(wi.promptTitle) : wi.thingName, Line = RoomLine, Words = () => words, Looked = looked,
            });
        }

        /// <summary>An act that walks somewhere, or leaves: the panel is about this place, so it closes first.</summary>
        private TacSimAct Goes(string id, string label, Action act, TacSimKitKind kind = TacSimKitKind.Normal) => Does(id, label, () =>
        {
            Hud.CloseDetailModal();
            act();
        }, kind);

        /// <summary>An act of a desk that the server answers with lines, which stand under its text.</summary>
        private TacSimAct Answers(string label, string command) => Sends($"ask:{command}", label, command, after: () => Hud.Talks.Asked(label, command));

        private TacSimAct GoesToSimBay() => Goes("to-sim", "Walk to Engineering Sim Bay", () => ExecutePlayerCommand("ui:goto_engineering"));
        private TacSimAct GoesToBridge() => Goes("to-bridge", "Walk to Bridge", () => PlotShipWayfinderRoute("bridge", autoWalk: true));

        /// <summary>The lock on a landing pad opens for nobody. It says where the work is instead.</summary>
        private void ShowSealedLock() => Hud.ShowThing(new TacSimThing
        {
            Id = Lock, Title = TacSimPadRule.LockTitle, Line = RoomLine,
            Words = () => MushProtocol.EscapeUnityRichText(TacSimPadRule.LockLine(TradeState.ShipPortName, Hud.ShipHasBay())),
            Acts = () =>
            {
                var groups = new TacSimTalkGroups();
                if (Hud.ShipHasBay()) groups.Pairs.Add(Goes("to-bay", "Go to Vehicle Bay", () => ExecutePlayerCommand("action:goto_bay")));
                groups.Pairs.Add(Goes("to-bridge", "Go to Bridge", () => ExecutePlayerCommand("action:goto_bridge")));
                return groups;
            },
        });

        /// <summary>The license and the lease before a flight to a landing site.</summary>
        private void ShowFitOut() => Hud.ShowThing(new TacSimThing
        {
            Id = TacSimQuestJournal.OpenFitOut, IsDesk = true, Title = "Prospecting license and rig lease", Line = RoomLine,
            Words = () => "You need both to work a landing site. A license can be bought anywhere. A rig is leased in the Exchange Hall, into the bay of your docked ship.",
            Acts = () =>
            {
                var groups = new TacSimTalkGroups();
                Hud.AddLicenseAndRig(groups, rig: TradeState?.IsBayEmpty == true || Hud.QuestJournal?.Wants(TacSimQuestJournal.RigStep) == true);
                return groups;
            },
        });

        private void ShowVehicleBay() => Hud.ShowThing(new TacSimThing { Id = Bay, Title = "Vehicle bay", Line = RoomLine, Words = BayWords, Acts = BayActs });

        /// <summary>The port where the ore of the quest is wanted, or null.</summary>
        private (string Id, string Label) BayReturn(QuestSurfaceMiningStatus mining)
        {
            if (!mining.MineDone) return default;
            if (Hud.QuestJournal.TryGetActiveDestinationPort(out var port)) return (port.PortId, port.PortLabel);
            string id = TacSimQuestJournal.InferStationPortFromRoomEntry(Hud.QuestJournal.GetTrackedActiveQuest()?.NextRoomEntry) ?? "ceres";
            return (id, TacSimQuestJournal.FormatPortDisplayName(id));
        }

        private int OreInHold(QuestSurfaceMiningStatus mining) => TradeState != null ? TradeState.GetHoldCommodityQuantity(mining.TargetOreSlug) : -1;

        private string BayWords()
        {
            string quest = string.Empty;
            if (Hud.QuestJournal != null && Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var mining))
            {
                var (port, label) = BayReturn(mining);
                int step = TacSimQuestJournal.GuidedStepNumber(Hud.QuestJournal.GetTrackedActiveQuest()?.Key);
                quest = FormatVehicleBayQuestBannerMarkup(mining, OreInHold(mining), port, label, step, Hud.QuestJournal.PrepLine(mining)) + "\n\n";
            }
            return quest + (TradeState != null && TradeState.IsOnPad
                ? $"You are on the pad at <b>{MushProtocol.EscapeUnityRichText(TradeState.ShipPortName)}</b>. Launch your prospecting rig down the stern ramp:"
                : "Your prospecting rig drives down the stern ramp at a landing site (Occator Rim, Rheasilvia, Ahuna Flank).");
        }

        private TacSimTalkGroups BayActs()
        {
            var groups = new TacSimTalkGroups();
            if (Hud.QuestJournal != null && Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var mining)) AddBayQuest(groups, mining);
            // The rig drives out only onto a pad, and a license and a lease are for a station.
            if (TradeState != null && TradeState.IsOnPad)
            {
                string order = ResolveSurfaceCommand("surface:launch", SurfaceStage != null ? SurfaceStage.AddressedRigSlot : 1);
                if (!TradeState.Rigs.NoneAboard)
                    groups.Pairs.Add(Hud.UnlessTheRigIsBusy(Does("bay:launch", "Launch down the stern ramp", () => GivePanelCommand("surface:launch")), order));
                var inBay = TradeState.Rigs.IsKnown ? TradeState.Rigs.Rigs.Where(rig => rig.InBay && rig.Slot >= 1 && rig.Slot <= 4).Select(rig => rig.Slot).ToList() : null;
                if (TradeState.Rigs.AnyOnSite && TradeState.SiteOfShip.Length > 0) groups.Pairs.Add(Does("bay:show_rig", "Show the rig", () => ExecutePlayerCommand(TacSimGround.ShowRig)));
                if (inBay == null || inBay.Count > 0) groups.Mind = new TacSimMindLaunch { Slots = inBay, UnlessBusy = (act, rigOrder) => Hud.UnlessTheRigIsBusy(act, rigOrder) };
            }
            else if (TradeState == null || !TradeState.IsAwayOrCleared)
            {
                Hud.AddLicenseAndRig(groups, rig: true);
                // The quest waits for one of them, which has its price and its second press here already.
                string wanted = Hud.QuestJournal == null ? null : Hud.QuestJournal.Wants(TacSimQuestJournal.LicenseStep, tracked: true) ? TacSimPortActs.LicenseId
                    : Hud.QuestJournal.Wants(TacSimQuestJournal.RigStep, tracked: true) ? TacSimPortActs.LeaseId : null;
                if (groups.Next == null && groups.Desk.Find(act => act.Id == wanted) is { } step) step.Kind = TacSimKitKind.Quest;
            }
            groups.Pairs.Add(Sends("bay:out", "Return to the hold", "+tv/bay out"));
            return groups;
        }

        /// <summary>What the mining quest wants done in the bay: on the pad, on the way home, or before the flight.</summary>
        private void AddBayQuest(TacSimTalkGroups groups, QuestSurfaceMiningStatus mining)
        {
            var journal = Hud.QuestJournal;
            var tracked = journal.GetTrackedActiveQuest();
            if (journal.TryGetPadAct(out var pad))
            {
                if (pad.Command.Length > 0)
                    groups.Next = Hud.UnlessTheRigIsBusy(pad.AtHelm ? Goes("bay:pad", pad.Said, () => ExecutePlayerCommand("action:goto_bridge"), TacSimKitKind.Quest)
                        : QuestOrder("bay:pad", pad.Said, pad.Command, closes: true), pad.Command);
                groups.Pairs.Add(GroundChart());
                return;
            }
            if (!mining.MineDone)
            {
                groups.Next = NextBeforeMining(tracked);
                groups.Pairs.Add(GroundChart());
                return;
            }
            bool isStowed = OreInHold(mining) > 0 || !mining.RecoverRig;
            bool isHeld = SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive);
            if (isStowed && tracked != null && tracked.CanFinishNow && !string.IsNullOrEmpty(tracked.FinishCmd))
                groups.Next = Goes("bay:turn-in", "Turn in", () => journal.OpenQuestDialogByKey(tracked.Key), TacSimKitKind.Quest);
            if (mining.RecoverRig)
            {
                var recover = Hud.UnlessTheRigIsBusy(Sends("bay:recover", "Recover rig", TacSimRecoverRig.Command, isStowed ? TacSimKitKind.Normal : TacSimKitKind.Quest));
                if (isStowed) groups.Pairs.Add(recover);
                else groups.Next = recover;
            }
            var (port, portLabel) = BayReturn(mining);
            if (!isHeld && !string.IsNullOrEmpty(port))
                // The hour of the arrival can be picked on the sailing desk, so the line is made at the press.
                groups.Pairs.Add(Hud.WhyNothingGoes == null
                    ? Does("bay:return", $"Return to {portLabel}", () => ExecutePlayerCommand(TacSimPassages.Command(TradeState, "+ship/plan", port)))
                    : TacSimAct.Off($"Return to {portLabel}", null));
            if (isStowed && !isHeld && !(TradeState != null && TradeState.HasActiveVoyage) && tracked != null && (tracked.CanFinishNow || tracked.ReadyToFinish))
                groups.Pairs.Add(Sends("bay:ashore", "Step ashore", "+ship/leave", after: () => Hud.CloseDetailModal()));
        }

        /// <summary>
        /// What the mining quest waits for before the rig can work, as in a talk: a desk of the port opens. Only the way to the site and an
        /// order for the rig go out from here. A line that only lists goods or a price would leave the panel as it is.
        /// </summary>
        private TacSimAct NextBeforeMining(MushActiveQuest tracked)
        {
            if (!Hud.QuestJournal.TryGetStowageAwareSuggestedCommand(tracked, out string label, out string command)) return null;
            if (command.StartsWith("+ship/plan ", StringComparison.Ordinal) || command.StartsWith("+tv/", StringComparison.Ordinal))
                return QuestOrder("bay:next", label, command, closes: false);
            var (_, act, does) = NextStepWith(tracked);
            if (act != null) return Goes("bay:next", does, act.Local, TacSimKitKind.Quest);
            return command.StartsWith("+market/", StringComparison.Ordinal) ? Goes("bay:next", "Fuel and stores at the Exchange", () => ExecutePlayerCommand("ui:open_exchange"), TacSimKitKind.Quest) : null;
        }

        /// <summary>The next step of a quest: a line for the server, or something that the client does by itself.</summary>
        private TacSimAct QuestOrder(string id, string label, string command, bool closes) => IsOfTheClient(command)
            ? Goes(id, label, () => ExecutePlayerCommand(command), TacSimKitKind.Quest)
            : Sends(id, label, command, TacSimKitKind.Quest, closes ? () => Hud.CloseDetailModal() : (Action)null);

        private void OpenServiceDeskModal(string deskKey)
        {
            Audio?.PlayUiClick();
            Player?.TriggerEmote(CharacterEmoteKind.Interact, 1.5f);
            switch (deskKey)
            {
                case "desk:coop":
                    OpenCoopDesk();
                    break;

                case "desk:exchange":
                    OpenTerminal(TradeTerminalTab.Exchange);
                    break;

                case "desk:chandlery":
                    OpenTerminal(TradeTerminalTab.Exchange);
                    break;

                case "desk:dockmaster":
                    OpenSailing(TacSimSailingPage.Departure);
                    break;

                case "desk:refit":
                    ShowRefitDesk();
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
                    OpenTerminal(TradeTerminalTab.Exchange, shopDesk.Substring(TacSimShops.Desk.Length));
                    break;

                default:
                    ExecutePlayerCommand(deskKey);
                    break;
            }
        }

        private void ShowRefitDesk() => Hud.ShowThing(new TacSimThing
        {
            Id = "desk:refit", IsDesk = true, Title = "Refit and service desk", Line = RoomLine,
            Words = () =>
            {
                string quest = string.Empty;
                if (Hud.QuestJournal != null && Hud.QuestJournal.TryGetActiveCoopAction(out string title, out string label, out string command) &&
                    command.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
                {
                    quest = $"<color=#FFDD44><b>[QUEST] {MushProtocol.EscapeUnityRichText(label.ToUpperInvariant())} — {MushProtocol.EscapeUnityRichText(title)}</b></color>\n";
                    if (Hud.QuestJournal.TryGetRefitHoldReadiness(TradeState, out var readiness)) quest += FormatRefitHoldCheckMarkup(readiness) + "\n";
                    quest += "\n";
                }
                return quest + "Refit a chartered Dray into a <b>Dray-P Prospector</b> (a vehicle bay aft of a smaller hold), inspect Stickney yard works, or review rig status (Occator terrain rigs are leased at Ceres Freeport Exchange):";
            },
            Acts = () =>
            {
                var groups = new TacSimTalkGroups();
                groups.Pairs.AddRange(new[]
                {
                    Does("yard", "Show the Co-op yard", () => ExecutePlayerCommand("ui:open_yard")), Does("works", "Inspect works", () => OpenIndustryDesk(null)),
                    Answers("Rig status", "+tv"), Answers("Check ship status", "+ship"),
                });
                return groups;
            },
        });

        private string ShipLine => TradeState != null && !string.IsNullOrEmpty(TradeState.ShipHullName) ? TradeState.ShipHullName : "Active vessel";

        private void OpenShipHoldManifestModal() => Hud?.ShowThing(new TacSimThing
        {
            Id = "desk:ship_hold", IsDesk = true, Title = "Cargo hold", Line = ShipLine,
            Words = () =>
            {
                if (TradeState == null) return string.Empty;
                var sb = new System.Text.StringBuilder(320);
                sb.Append($"Cargo Mass: <b>{TradeState.HoldMassText}</b>  ·  Volume: <b>{TradeState.HoldVolumeText}</b>\n");
                sb.Append($"Reaction Tank: <b>{TradeState.TankText}</b>  ·  Crew Stores: <b>{TradeState.StoresText}</b>\n");
                if (TradeState.CargoLots == null || TradeState.CargoLots.Count == 0) return sb.Append("\nCargo hold is currently empty.").ToString();
                sb.Append("\n<b>Stowed Cargo Lots:</b>");
                foreach (var lot in TradeState.CargoLots)
                    sb.Append($"\n  • {MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(lot.Label) ? lot.GoodId : lot.Label)}: <b>{lot.Quantity}</b>");
                return sb.ToString();
            },
            Acts = () =>
            {
                var groups = new TacSimTalkGroups();
                groups.Pairs.AddRange(new[] { Answers("Audit hold", "+ship/hold"), Answers("Ship status", "+ship"), GoesToSimBay(), GoesToBridge() });
                return groups;
            },
        });

        private void OpenCrewShipLogModal() => Hud?.ShowThing(new TacSimThing
        {
            Id = "desk:ship_log", IsDesk = true, Title = "Crew quarters", Line = $"{ShipLine} · Ship log and tournament",
            Words = () =>
            {
                var sb = new System.Text.StringBuilder(380);
                if (TradeState != null) sb.Append($"<b>{MushProtocol.EscapeUnityRichText(TradeState.VoyageLine)}</b>\n");
                if (ArenaStage == null || ArenaStage.TournamentDrills == null || ArenaStage.TournamentDrills.Count == 0)
                    return sb.Append("\nHead down to Engineering during transit to post verified Co-op Async Sim Tournament runs.").ToString();
                sb.Append("\n<b>Co-op Async Sim Tournament Standing:</b>");
                foreach (var drill in ArenaStage.TournamentDrills)
                    sb.Append($"\n  • {MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(drill.Title) ? drill.Id : drill.Title)}: {(drill.MyBestScore > 0 ? $"Rank #{drill.MyBestRank} ({drill.MyBestScore} pts)" : "Not flown")}");
                return sb.ToString();
            },
            Acts = () =>
            {
                var groups = new TacSimTalkGroups();
                groups.Pairs.AddRange(new[] { Answers("Voyage orders", "+ship/orders"), Answers("Async leaderboard", "sim tournament"), GoesToSimBay(), GoesToBridge() });
                return groups;
            },
        });

        /// <summary>For a server that says nothing of shops: what the people of the counters keep, by their whole names.</summary>
        private static bool TryResolveVendorShopInfo(string npcName, out string shop, out string title, out string[] goods)
        {
            (shop, goods) = (npcName ?? string.Empty).Trim() switch
            {
                "Dov Akintola" => ("Co-op Chandlery", new[] { "provisions" }),
                TacSimTalkTopics.Rosalind => ("Occator Bunkering", new[] { "propellant", "volatiles" }),
                "Margit Søndergaard-Achebe" => ("Freeport Exchange", new[] { "metals", "propellant" }),
                "Jonas Achterberg-Nkemelu" => ("Kasei Metals", new[] { "propellant", "structural_alloys" }),
                "Wren Castillo-Haugen" => ("Stickney Yards Service", new[] { "industrial_parts", "carbon_ore" }),
                "Hanne Okonkwo-Steyn" => ("Yard Commissary", new[] { "provisions" }),
                _ => ((string)null, Array.Empty<string>()),
            };
            title = shop == null ? string.Empty : $"{shop} ({npcName.Trim()})".ToUpperInvariant();
            return shop != null;
        }

        /// <summary>Closes the talk window when the person it is with is not in the room.</summary>
        /// <param name="says">The person has left, and not the player.</param>
        private void EndTalkWhenGone(string talksWith, bool says)
        {
            if (HasPerson(_lastRoomView, talksWith)) return;
            Hud.CloseDetailModal();
            if (says) Hud.AppendLogLine(TacSimLogLine.OnTheWay($"{MushProtocol.EscapeUnityRichText(talksWith)} is no longer here."));
        }

        private static bool HasPerson(MushRoomView rv, string name) =>
            rv != null && !string.IsNullOrEmpty(name) &&
            rv.Contents.Exists(o => string.Equals(o.Name, name, StringComparison.OrdinalIgnoreCase));
    }
}
