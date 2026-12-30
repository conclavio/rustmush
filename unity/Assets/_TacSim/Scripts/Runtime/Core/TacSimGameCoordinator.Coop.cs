using System;
using System.Collections.Generic;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Core
{
    /// <summary>The desk of the Co-op charter.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        private static int _hullNameRollCounter;

        private static string SuggestUniqueHullName()
        {
            string[] prefixes = { "Drift", "Quiet", "Cinder", "Pale", "Copper", "Vesta", "Tether", "Iron" };
            string[] nouns = { "Lantern", "Kestrel", "Barge", "Moth", "Spindle", "Compass", "Anchor", "Cairn" };
            int step = System.Threading.Interlocked.Increment(ref _hullNameRollCounter);
            int seed = ((Environment.TickCount & 0x7FFFF) + step * 137) & int.MaxValue;
            return $"{prefixes[seed % prefixes.Length]} {nouns[(seed / 13) % nouns.Length]} {(seed % 89) + 10}";
        }

        public static string FormatCoopReadyTurnInBannerMarkup(MushActiveQuest active, bool needsRigRecovery = false)
        {
            if (active == null || (!active.CanFinishNow && !active.ReadyToFinish))
                return string.Empty;
            int step = TacSimQuestJournal.GuidedStepNumber(active.Key);
            string stepTag = TacSimQuestJournal.StepSuffix(step);
            string safeTitle = MushProtocol.EscapeUnityRichText(active.Title);
            if (needsRigRecovery)
            {
                return $"<color=#FF7766><b>[RECOVER RIG FIRST]{stepTag} {safeTitle}</b></color> — Stow mined ore ({TacSimRecoverRig.Command}) before turning in\n\n";
            }
            string safeNpc = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(active.TurnInName) ? "quest contact" : active.TurnInName);
            if (active.CanFinishNow && !string.IsNullOrEmpty(active.FinishCmd))
            {
                return $"<color=#55EE99><b>[QUEST READY]{stepTag} {safeTitle}</b></color> — Ready to turn in to <b>{safeNpc}</b> here\n\n";
            }
            string roomPart = string.IsNullOrEmpty(active.NextRoomName)
                ? string.Empty
                : $" ({MushProtocol.EscapeUnityRichText(active.NextRoomName)})";
            return $"<color=#FFDD44><b>[QUEST READY]{stepTag} {safeTitle}</b></color> — Return to <b>{safeNpc}</b>{roomPart}\n\n";
        }

        private void ShowCoopEnrolPrompt()
        {
            string suggested = SuggestUniqueHullName();
            string questBanner = string.Empty;
            var actions = new List<(string, Action)>();
            bool questWantsEnroll = false;
            if (Hud?.QuestJournal != null &&
                Hud.QuestJournal.TryGetActiveCoopAction(out string qTitle, out string qLbl, out string qCmd))
            {
                questWantsEnroll = !string.IsNullOrEmpty(qCmd) && qCmd.StartsWith("+coop/enroll", StringComparison.OrdinalIgnoreCase);
                questBanner = $"<color=#FFDD44><b>[QUEST] {MushProtocol.EscapeUnityRichText(qLbl.ToUpperInvariant())} — {MushProtocol.EscapeUnityRichText(qTitle)}</b></color>\n";
                if (Hud.QuestJournal.TryGetRefitHoldReadiness(TradeState, out var refitReadiness))
                {
                    questBanner += FormatRefitHoldCheckMarkup(refitReadiness) + "\n";
                }
                questBanner += "\n";
            }
            else if (Hud?.QuestJournal != null)
            {
                var readyActive = Hud.QuestJournal.GetTrackedActiveQuest();
                if (readyActive != null && (readyActive.CanFinishNow || readyActive.ReadyToFinish))
                {
                    bool needsRigRecovery =
                        Hud.QuestJournal.TryGetQuestHoldReadinessSummary(readyActive, out string holdSum, out _) &&
                        holdSum.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
                    questBanner = FormatCoopReadyTurnInBannerMarkup(readyActive, needsRigRecovery);
                    if (needsRigRecovery)
                    {
                        actions.Add(($"Recover Rig ({TacSimRecoverRig.Command})", () => ExecutePlayerCommand(TacSimRecoverRig.Command)));
                    }
                    else if (readyActive.CanFinishNow && !string.IsNullOrEmpty(readyActive.FinishCmd))
                    {
                        string finishCmd = readyActive.FinishCmd;
                        actions.Add(("Turn In Quest (?)", () => ExecutePlayerCommand(finishCmd)));
                    }
                    else
                    {
                        string destLabel = string.IsNullOrEmpty(readyActive.NextRoomName) ? "Objective" : readyActive.NextRoomName;
                        actions.Add(($"Wayfinder -> {destLabel}", () => Hud.QuestJournal.TriggerTrackerWayfinder()));
                    }
                }
            }

            bool hasCharterHull = TradeState != null && !string.IsNullOrEmpty(TradeState.ShipHullId);
            string charterBlock;
            if (hasCharterHull && !questWantsEnroll)
            {
                string hullLabel = !string.IsNullOrWhiteSpace(TradeState.ShipHullName)
                    ? TradeState.ShipHullName
                    : $"Hull {TradeState.ShipHullId}";
                string safeHull = MushProtocol.EscapeUnityRichText(hullLabel);
                charterBlock =
                    $"<color=#66EEAA><b>Active Charter: {safeHull}</b></color> · Fuel {TradeState.TankTonnes}/{TradeState.TankLimitTonnes}t · Stores {TradeState.StoresCrewDays}d · Hold {TradeState.HoldMassTonnes}/{TradeState.HoldMassLimitTonnes}t\n\n";
                actions.Add(("Open Exchange (Fuel & Cargo)", () => ExecutePlayerCommand("ui:open_exchange")));
                if (string.IsNullOrEmpty(TradeState.AboardDockedPortHint))
                {
                    actions.Add(("Board Ship (+ship/board)", () =>
                    {
                        Hud.CloseDetailModal(cancelServerRequest: false);
                        ExecutePlayerCommand("+ship/board");
                    }));
                }
                else
                {
                    actions.Add(("Sailing Plan", () => ExecutePlayerCommand("ui:open_sailing")));
                }
            }
            else
            {
                charterBlock = string.Empty;
                actions.Add(("Roll Name", () => Hud.SetModalInputValue(SuggestUniqueHullName())));
            }

            actions.Add(("Read Terms (+coop)", () => ExecutePlayerCommand("+coop")));
            actions.Add((TacSimCoopOffer.SignOn, () => Hud.CoopOffer.Press()));
            actions.Add(("Show the Co-op Yard", () => ExecutePlayerCommand("ui:open_yard")));
            Hud.ShowDetailModal(
                "CO-OP FIRST CAPTAIN DESK",
                $"{questBanner}{charterBlock}",
                actions,
                commandPrefix: TacSimCoopOffer.SignOnCommand,
                defaultInputValue: suggested,
                questAction: questWantsEnroll ? TacSimCoopOffer.SignOn : null);
            Hud.CoopOffer.Open($"{questBanner}{charterBlock}");
        }
    }
}
