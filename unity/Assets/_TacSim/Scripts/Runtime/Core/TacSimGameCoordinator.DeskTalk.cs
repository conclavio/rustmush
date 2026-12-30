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

        /// <summary>Whether [E] at this person would open the page that stands in the side panel now: their quest, or the talk with them.</summary>
        private bool IsOpenAlready(WorldInteractable wi) =>
            wi != null && wi.kind == InteractableKind.NpcActor && !wi.isRemotePlayer && Hud != null &&
            Hud.IsPanelOpenWith(HasQuestAct(wi.actorId) ? TacSimHudController.QuestPanelName : TacSimHudController.TalkPanelName, wi.actorId);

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
