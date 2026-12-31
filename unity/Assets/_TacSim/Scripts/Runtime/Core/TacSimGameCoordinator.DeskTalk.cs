using System;
using System.Collections.Generic;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Core
{
    /// <summary>The people behind the counters: when they come before their desk, and the way from them to it.</summary>
    public sealed partial class TacSimGameCoordinator
    {
        /// <summary>A quest of this person can be taken or handed in now, and [E] opens it.</summary>
        private bool HasQuestAct(string npcId)
        {
            var mark = StationWorld != null ? StationWorld.GetNpcQuestMarker(npcId) : null;
            return mark != null &&
                (string.Equals(mark.Marker, "turn_in", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(mark.Marker, "available", StringComparison.OrdinalIgnoreCase)) &&
                Hud?.QuestJournal != null && Hud.QuestJournal.HasQuestForNpc(npcId);
        }

        /// <summary>Whether [E] would open what stands in the side panel now: the quest of this person, the talk with them, or the text of a thing.</summary>
        private bool IsOpenAlready(WorldInteractable wi)
        {
            if (wi == null || Hud == null) return false;
            // The desk of the Co-op has a panel of its own.
            if (wi.kind != InteractableKind.NpcActor)
                return ThingOf(wi) == CoopDeskKey ? Hud.CoopPanel != null && Hud.CoopPanel.IsOpen : Hud.Talks != null && Hud.Talks.Shows(ThingOf(wi));
            if (wi.isRemotePlayer) return false;
            // The page of a quest that was just handed in is about this person too, and [E] opens the next one that is ready.
            return HasQuestAct(wi.actorId) ? Hud.IsPanelOpenWith(TacSimHudController.QuestPanelName, wi.actorId) && Hud.QuestJournal.IsPageOfOpenQuest
                : Hud.IsPanelOpenWith(TacSimHudController.TalkPanelName, wi.actorId);
        }

        private const string Lock = "lock", Bay = "bay";

        /// <summary>What the panel knows a thing by, or null for one that opens no panel of its own.</summary>
        private static string ThingOf(WorldInteractable wi)
        {
            switch (wi.kind)
            {
                case InteractableKind.RoomDetailPlaque: return $"look:{wi.thingName}:{wi.promptTitle}:{wi.commandOrKey}";
                case InteractableKind.StationServiceDesk: return wi.commandOrKey;
                case InteractableKind.AirlockDisembark: return Lock;
                case InteractableKind.VehicleBayRig: return Bay;
                default: return null;
            }
        }

        /// <summary>
        /// This person has something for the player that their desk has not: a quest, or the license and the rig that the tracked
        /// quest asks for, which are to be had in Rosalind's talk window.
        /// </summary>
        private bool HasSomethingForPlayer(WorldInteractable who) =>
            HasQuestAct(who.actorId) || ShouldShowRosalindProspectorPrep(who.commandOrKey, Hud?.QuestJournal != null && Hud.QuestJournal.WantsFitOut, null);

        private void ShowFocus()
        {
            if (Player != null) Hud?.SetFocusedInteractable(Player.FocusedInteractable, Player.TalkPartner);
        }

        /// <summary>What a person keeps: the shops that the server names, and every other desk where they stand.</summary>
        private List<TacSimShop> CountersOf(string npcId)
        {
            var counters = Hud.ShopsOfKeeper(npcId);
            if (StationWorld == null) return counters;
            foreach (var desk in StationWorld.DesksOf(npcId))
            {
                if (!counters.Exists(shop => TacSimShops.Desk + shop.Id == desk.commandOrKey))
                    counters.Add(new TacSimShop { Name = desk.promptTitle, DeskCommand = desk.commandOrKey });
            }
            return counters;
        }

        private void OpenCounter(TacSimShop counter)
        {
            if (counter.DeskCommand == null)
            {
                OpenShop(counter);
                return;
            }
            Hud.CloseDetailModal();
            OpenServiceDeskModal(counter.DeskCommand);
        }
    }
}
