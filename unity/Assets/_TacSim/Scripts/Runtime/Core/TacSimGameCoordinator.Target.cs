using System;
using TacSim.Character;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Core
{
    /// <summary>The frame of what the player looks at while they walk.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        private void SyncTargetFrameForInteractable(WorldInteractable wi)
        {
            if (Hud?.UnitFrames == null) return;
            if (ActiveStage != TacSimActiveStage.StationWalk && ActiveStage != TacSimActiveStage.ShipInteriorWalk)
            {
                TargetRing?.ClearTarget();
                return;
            }
            if (wi == null || !wi.isActiveAndEnabled)
            {
                TargetRing?.ClearTarget();
                Hud.UnitFrames.ClearTarget();
                return;
            }

            TargetRing?.SetTarget(wi);

            float distM = Player != null
                ? Vector3.Distance(Player.transform.position, wi.transform.position)
                : 0f;
            bool inRange = distM <= wi.maxInteractDistance || TacSimDeskTalk.IsInReach(wi, ThirdPersonPlayerController.EyeAt(Player.transform.position));
            // At a desk whose person has something for the player, [E] talks to them.
            bool usesByKey = Player == null || !wi.People.Contains(Player.FocusedInteractable);
            float rangeFrac = Mathf.Clamp01(1f - (distM / 28f));

            if (wi.kind == InteractableKind.NpcActor)
            {
                // A target from the next desk is in reach, and [E] is for the desk here.
                string key = Player?.FocusedInteractable == null || Player.FocusedInteractable == wi ? "[E] " : string.Empty;
                string rawName = !string.IsNullOrEmpty(wi.commandOrKey)
                    ? wi.commandOrKey
                    : (wi.promptTitle ?? "Actor").Replace("Talk to ", string.Empty);
                string safeName = MushProtocol.TryValidateSafeKeywordOrName(rawName, out string validName) ? validName : string.Empty;
                string lookCmd = !string.IsNullOrEmpty(safeName) ? $"look {safeName}" : "look";

                if (wi.isRemotePlayer)
                {
                    Hud.UnitFrames.SetTarget(
                        "PILOT",
                        new Color(0.14f, 0.56f, 0.72f, 0.96f),
                        rawName,
                        !string.IsNullOrEmpty(wi.promptSubtitle) ? wi.promptSubtitle : "Online Pilot",
                        inRange ? 1f : rangeFrac,
                        inRange ? $"{distM:0.0}m — IN RANGE" : $"{distM:0.0}m — PILOT",
                        new Color(0.24f, 0.78f, 0.94f, 0.95f),
                        "PAGE",
                        () => Hud.PrefillChatInput(!string.IsNullOrEmpty(safeName) ? $"page {safeName}=" : "page "),
                        "LOOK",
                        () => ExecutePlayerCommand(lookCmd),
                        "MAIL",
                        () => Hud.SocialModal?.OpenComposeMailTo(safeName));
                    return;
                }

                MushNpcQuestMarker qm = null;
                int extraQuestCount = 0;
                if (Hud.QuestJournal != null)
                    Hud.QuestJournal.TryGetNpcRoomQuestMarker(wi.actorId, rawName, out qm, out extraQuestCount);

                if (qm != null && !qm.IsQuestMarker)
                {
                    // A passenger or a person for hire: the server's line, and no quest.
                    Hud.UnitFrames.SetTarget(
                        $"[{qm.Symbol}]",
                        qm.IsPassenger ? new Color(0.14f, 0.58f, 0.34f, 0.98f) : new Color(0.12f, 0.46f, 0.62f, 0.98f),
                        rawName,
                        qm.QuestTitle,
                        inRange ? 1f : rangeFrac,
                        inRange ? $"{distM:0.0}m — {key}TALK" : $"{distM:0.0}m — WALK CLOSER",
                        qm.IsPassenger ? new Color(0.22f, 0.84f, 0.48f, 0.95f) : new Color(0.32f, 0.78f, 0.94f, 0.95f),
                        "TALK",
                        () => OpenNpcConversationModal(wi),
                        qm.IsPassenger ? "ASK FARE" : "CREW TERMS",
                        () => Hud.SendServiceMark(qm),
                        "LOOK",
                        () => ExecutePlayerCommand(lookCmd));
                    return;
                }
                if (qm != null)
                {
                    string openNpcId = !string.IsNullOrEmpty(qm.NpcId) ? qm.NpcId : wi.actorId;
                    int stepNo = TacSimQuestJournal.GuidedStepNumber(qm.QuestKey);
                    string stepSuffix = TacSimQuestJournal.StepSuffix(stepNo);
                    string moreSuffix = extraQuestCount > 0 ? $" (+{extraQuestCount} more)" : string.Empty;
                    bool isTurnIn = string.Equals(qm.Marker, "turn_in", StringComparison.OrdinalIgnoreCase);
                    bool isAvailable = string.Equals(qm.Marker, "available", StringComparison.OrdinalIgnoreCase);
                    string qTitle = !string.IsNullOrEmpty(qm.QuestTitle) ? qm.QuestTitle : "Quest";
                    bool isRecoverRig = isTurnIn &&
                                        IsStep6RigRecoveryRequired() &&
                                        (string.IsNullOrEmpty(qm.QuestKey) ||
                                         qm.QuestKey.IndexOf("surface_mining", StringComparison.OrdinalIgnoreCase) >= 0);

                    if (isRecoverRig)
                    {
                        Hud.UnitFrames.SetTarget(
                            "[!]",
                            new Color(0.68f, 0.22f, 0.20f, 0.98f),
                            rawName,
                            $"Recover Rig First: {qTitle}{stepSuffix}{moreSuffix}",
                            inRange ? 1f : rangeFrac,
                            $"RECOVER RIG ({TacSimRecoverRig.Command})",
                            new Color(1.0f, 0.47f, 0.40f, 0.96f),
                            "RECOVER RIG",
                            () => ExecutePlayerCommand(TacSimRecoverRig.Command),
                            "TALK",
                            () => OpenNpcConversationModal(wi),
                            "LOOK",
                            () => ExecutePlayerCommand(lookCmd));
                        return;
                    }
                    if (isTurnIn)
                    {
                        Hud.UnitFrames.SetTarget(
                            "[?]",
                            new Color(0.14f, 0.58f, 0.34f, 0.98f),
                            rawName,
                            $"Turn In: {qTitle}{stepSuffix}{moreSuffix}",
                            inRange ? 1f : rangeFrac,
                            inRange ? $"{distM:0.0}m — {key}TURN IN" : $"{distM:0.0}m — WALK CLOSER",
                            new Color(0.22f, 0.84f, 0.48f, 0.95f),
                            "TURN IN",
                            () =>
                            {
                                if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                    HandleWorldInteractable(wi);
                            },
                            "TALK",
                            () => OpenNpcConversationModal(wi),
                            "LOOK",
                            () => ExecutePlayerCommand(lookCmd));
                        return;
                    }
                    if (isAvailable)
                    {
                        Hud.UnitFrames.SetTarget(
                            "[!]",
                            new Color(0.72f, 0.50f, 0.12f, 0.98f),
                            rawName,
                            $"Offer: {qTitle}{stepSuffix}{moreSuffix}",
                            inRange ? 1f : rangeFrac,
                            inRange ? $"{distM:0.0}m — {key}QUEST" : $"{distM:0.0}m — WALK CLOSER",
                            new Color(0.94f, 0.74f, 0.22f, 0.95f),
                            "QUEST",
                            () =>
                            {
                                if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                    HandleWorldInteractable(wi);
                            },
                            "TALK",
                            () => OpenNpcConversationModal(wi),
                            "LOOK",
                            () => ExecutePlayerCommand(lookCmd));
                        return;
                    }
                    var activeForNpc = Hud.QuestJournal.FindActiveQuestForNpc(openNpcId, rawName);
                    QuestTradeNeed npcRestockNeed = default;
                    bool hasNpcRestock = activeForNpc != null &&
                                         !activeForNpc.CanFinishNow &&
                                         !activeForNpc.ReadyToFinish &&
                                         Hud.QuestJournal.TryGetQuestPreflightReadinessSummary(activeForNpc, out _, out bool npcPfStocked) &&
                                         !npcPfStocked &&
                                         Hud.QuestJournal.TryGetOriginPortRestockNeed(activeForNpc, out npcRestockNeed);
                    if (hasNpcRestock)
                    {
                        Hud.UnitFrames.SetTarget(
                            "[!]",
                            new Color(0.68f, 0.46f, 0.10f, 0.98f),
                            rawName,
                            $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                            inRange ? 1f : rangeFrac,
                            $"RESTOCK {npcRestockNeed.CommoditySlug.ToUpperInvariant()} — {npcRestockNeed.RoomName}",
                            new Color(0.96f, 0.78f, 0.28f, 0.96f),
                            "TALK",
                            () => OpenNpcConversationModal(wi),
                            "EXCHANGE",
                            () => ExecutePlayerCommand("ui:open_exchange"),
                            "QUEST",
                            () =>
                            {
                                if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                    Hud?.QuestJournal?.ToggleOpen();
                            });
                        return;
                    }
                    string npcRefitCmd = string.Empty;
                    bool npcRefitReady = false;
                    bool hasNpcRefit = activeForNpc != null &&
                                       !activeForNpc.CanFinishNow &&
                                       !activeForNpc.ReadyToFinish &&
                                       Hud.QuestJournal.TryGetSuggestedCommand(activeForNpc, out _, out npcRefitCmd) &&
                                       npcRefitCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase) &&
                                       Hud.QuestJournal.TryGetQuestHoldReadinessSummary(activeForNpc, out _, out npcRefitReady);
                    if (hasNpcRefit)
                    {
                        if (!npcRefitReady)
                        {
                            Hud.UnitFrames.SetTarget(
                                "[!]",
                                new Color(0.68f, 0.46f, 0.10f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                "CLEAR HOLD — SELL CARGO & STORES",
                                new Color(0.96f, 0.78f, 0.28f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "EXCHANGE",
                                () => ExecutePlayerCommand("ui:open_exchange"),
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                        }
                        else
                        {
                            Hud.UnitFrames.SetTarget(
                                "[Q]",
                                new Color(0.14f, 0.58f, 0.34f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                "HOLD CLEAR",
                                new Color(0.22f, 0.84f, 0.48f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "YARD",
                                () => ExecutePlayerCommand("ui:open_yard"),
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                        }
                        return;
                    }
                    TacSimQuestJournal.NpcQuestQuickActionKind npcQuickKind = TacSimQuestJournal.NpcQuestQuickActionKind.None;
                    string npcSailPortId = string.Empty;
                    string npcSailPortLabel = string.Empty;
                    if (activeForNpc != null &&
                        !activeForNpc.CanFinishNow &&
                        !activeForNpc.ReadyToFinish &&
                        Hud.QuestJournal.TryGetNpcQuestQuickAction(activeForNpc, out npcQuickKind, out npcSailPortId, out npcSailPortLabel))
                    {
                        if (npcQuickKind == TacSimQuestJournal.NpcQuestQuickActionKind.CoopEnroll)
                        {
                            Hud.UnitFrames.SetTarget(
                                "[Q]",
                                new Color(0.14f, 0.58f, 0.34f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                "ENROLL CO-OP (+coop)",
                                new Color(0.22f, 0.84f, 0.48f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "CO-OP",
                                () => ExecutePlayerCommand("ui:open_coop_enrol"),
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                            return;
                        }
                        if (npcQuickKind == TacSimQuestJournal.NpcQuestQuickActionKind.ExchangeBuy)
                        {
                            Hud.UnitFrames.SetTarget(
                                "[!]",
                                new Color(0.68f, 0.46f, 0.10f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                "BUY CARGO / SUPPLIES — EXCHANGE",
                                new Color(0.96f, 0.78f, 0.28f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "EXCHANGE",
                                () => ExecutePlayerCommand("ui:open_exchange"),
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                            return;
                        }
                        if (npcQuickKind == TacSimQuestJournal.NpcQuestQuickActionKind.DestSell)
                        {
                            Hud.UnitFrames.SetTarget(
                                "[Q]",
                                new Color(0.14f, 0.58f, 0.34f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                "SELL CARGO AT EXCHANGE",
                                new Color(0.22f, 0.84f, 0.48f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "SELL",
                                () => ExecutePlayerCommand("ui:open_exchange"),
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                            return;
                        }
                        if (npcQuickKind == TacSimQuestJournal.NpcQuestQuickActionKind.SailPlan)
                        {
                            string sailIdCapture = npcSailPortId;
                            Hud.UnitFrames.SetTarget(
                                "[Q]",
                                new Color(0.14f, 0.58f, 0.34f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                $"SAIL TO {npcSailPortLabel.ToUpperInvariant()} (+ship/plan {sailIdCapture})",
                                new Color(0.22f, 0.84f, 0.48f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "SAIL",
                                () =>
                                {
                                    if (TradeState != null) TradeState.SelectedDestinationPort = sailIdCapture;
                                    ExecutePlayerCommand("ui:open_sailing");
                                },
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                            return;
                        }
                    }
                    Hud.UnitFrames.SetTarget(
                        "[?]",
                        new Color(0.28f, 0.38f, 0.50f, 0.96f),
                        rawName,
                        $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                        inRange ? 1f : rangeFrac,
                        inRange ? $"{distM:0.0}m — {key}TALK" : $"{distM:0.0}m — WALK CLOSER",
                        new Color(0.46f, 0.68f, 0.86f, 0.95f),
                        "TALK",
                        () => OpenNpcConversationModal(wi),
                        "QUEST",
                        () =>
                        {
                            if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                Hud?.QuestJournal?.ToggleOpen();
                        },
                        "LOOK",
                        () => ExecutePlayerCommand(lookCmd));
                    return;
                }

                Hud.UnitFrames.SetTarget(
                    "NPC",
                    new Color(0.18f, 0.54f, 0.36f, 0.96f),
                    rawName,
                    !string.IsNullOrEmpty(wi.promptSubtitle) ? wi.promptSubtitle : "Station Cast",
                    inRange ? 1f : rangeFrac,
                    inRange ? $"{distM:0.0}m — {key}TALK" : $"{distM:0.0}m — WALK CLOSER",
                    new Color(0.24f, 0.78f, 0.52f, 0.95f),
                    "TALK",
                    () => HandleWorldInteractable(wi),
                    "LOOK",
                    () => ExecutePlayerCommand(lookCmd),
                    "SAY",
                    () =>
                    {
                        if (!string.IsNullOrEmpty(safeName))
                            Hud.PrefillAddressToNpc(safeName);
                        else
                            Hud.PrefillChatInput("say ");
                    });
                return;
            }

            string crest = wi.kind == InteractableKind.AirlockBoard || wi.kind == InteractableKind.AirlockDisembark
                ? "AIRLK"
                : (wi.kind == InteractableKind.BridgeHelmSeat ? "HELM" : "TERM");
            Color crestCol = new Color(0.22f, 0.44f, 0.62f, 0.96f);
            string blockedReason = ResolveWorldInteractableBlockReason(wi);
            bool useBlocked = !string.IsNullOrEmpty(blockedReason);
            Hud.UnitFrames.SetTarget(
                crest,
                useBlocked ? new Color(0.66f, 0.16f, 0.14f, 0.96f) : crestCol,
                wi.promptTitle ?? "Target",
                wi.promptSubtitle ?? string.Empty,
                useBlocked ? 0f : (inRange ? 1.0f : rangeFrac),
                useBlocked ? blockedReason : (inRange ? $"{distM:0.0}m — {(usesByKey ? "PRESS [E]" : "IN REACH")}" : $"{distM:0.0}m — WALK CLOSER"),
                useBlocked ? new Color(0.84f, 0.24f, 0.22f, 0.95f) : new Color(0.86f, 0.68f, 0.24f, 0.95f),
                usesByKey ? "[E] USE" : "USE",
                () => HandleWorldInteractable(wi),
                "LOOK",
                () => ExecutePlayerCommand("look"),
                action1Interactable: !useBlocked,
                action2Interactable: true);
        }

        private string ResolveWorldInteractableBlockReason(WorldInteractable wi)
        {
            if (wi == null) return string.Empty;
            bool hullWrecked = SpaceStage != null && SpaceStage.IsHullWrecked;
            bool dockingActive = SpaceStage != null && SpaceStage.IsDockingActive;
            bool voyageActive = TradeState != null && TradeState.HasActiveVoyage;
            if (wi.kind == InteractableKind.AirlockDisembark)
            {
                if (hullWrecked) return "HULL WRECKED — AIRLOCK LOCKED";
                if (dockingActive) return "6-DOF DOCKING — AIRLOCK LOCKED";
                if (voyageActive) return "UNDER WAY — AIRLOCK SEALED";
                if (TradeState != null && TradeState.IsOnPad) return TacSimPadRule.LockReason;
            }
            if (ActiveStage == TacSimActiveStage.ShipInteriorWalk &&
                (wi.kind == InteractableKind.SimulatorPodBoard ||
                 string.Equals(wi.commandOrKey, "ui:open_sim", StringComparison.OrdinalIgnoreCase)))
            {
                if (hullWrecked) return "HULL WRECKED — SIM BAY OFFLINE";
                if (dockingActive) return "6-DOF DOCKING — SIM BAY LOCKED";
            }
            return string.Empty;
        }
    }
}
