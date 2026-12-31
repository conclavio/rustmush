using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>The quest of a person, as one row of a talk or of a desk.</summary>
    public sealed partial class TacSimQuestJournal
    {
        /// <summary>
        /// The most urgent quest that this person gives or takes in, and how many more there are. Null when there is none. Its button opens
        /// the page of this same quest, which has the acts and their terms. While a rig is out that has to come home first, the row has that order too.
        /// </summary>
        internal TacSimPanelQuest RowOf(string npcId, string npcName)
        {
            if (LatestPanel == null) return null;
            bool IsThem(string id, string name) => !string.IsNullOrEmpty(npcId) && id == npcId || TacSimHudController.NpcNamesMatch(name, npcName);
            var marks = RoomMarkers.Where(mark => mark != null && mark.IsQuestMarker && IsThem(mark.NpcId, mark.NpcName)).OrderBy(TacSimHudController.NpcQuestMarkerPriority).ToList();
            var mark = marks.FirstOrDefault();
            if (mark != null && string.IsNullOrEmpty(npcId)) npcId = mark.NpcId;
            var offers = LatestPanel.Available.FindAll(quest => IsThem(quest.GiverId, quest.GiverName));
            var inHand = LatestPanel.Active.FindAll(quest => IsThem(quest.TurnInId, quest.TurnInName) || IsThem(quest.GiverId, quest.GiverName));
            var active = inHand.Find(quest => quest.CanFinishNow || quest.ReadyToFinish) ?? inHand.FirstOrDefault();
            var offer = offers.FirstOrDefault();
            if (mark == null && offer == null && active == null) return null;

            var ready = ReadinessOf(active);
            bool rigFirst = ready?.IsRigFirst == true;
            bool turnsIn = !rigFirst && (IsMark(mark, "turn_in") || active != null && (active.CanFinishNow || active.ReadyToFinish));
            bool isOffer = !turnsIn && !rigFirst && offer != null;
            string key = isOffer ? offer.Key : active?.Key ?? mark?.QuestKey, title = isOffer ? offer.Title : active?.Title;
            // The mark can be here before the quest is.
            if (string.IsNullOrEmpty(title)) title = mark?.QuestTitle;
            if (string.IsNullOrEmpty(title)) title = "A quest";

            int step = GuidedStepNumber(key);
            var keys = new HashSet<string>(marks.Select(one => one.QuestKey).Concat(offers.Select(quest => quest.Key)).Concat(inHand.Select(quest => quest.Key)).Where(one => !string.IsNullOrEmpty(one)));
            var line = new List<string> { step > 0 ? $"Guided tour, step {step} of {TourSteps}" : "Optional" };
            if (isOffer || active == null && IsMark(mark, "available")) line.Add("Quest offered");
            else if (active == null || IsThem(active.TurnInId, active.TurnInName)) line.Add("Turn in here");
            else if (!string.IsNullOrEmpty(active.TurnInName)) line.Add($"Turn in to {active.TurnInName}");
            if (keys.Count > 1) line.Add($"{keys.Count - 1} more");
            string id = npcId;
            return new TacSimPanelQuest
            {
                Id = key, Title = title, Line = string.Join(" · ", line),
                Mark = turnsIn ? TacSimMark.TurnIn : isOffer || active == null ? TacSimMark.Offer : TacSimMark.InHand,
                Ready = isOffer ? null : ready?.Words, IsReadyShort = !isOffer && ready is { IsShort: true },
                Open = new TacSimAct
                {
                    Id = $"quest:{key}:open", Label = "Open quest", Kind = TacSimKitKind.Way, Local = () =>
                    {
                        if (!OpenNpcQuestDialog(id, key)) OpenQuestDialogByKey(key);
                    },
                },
                // Nothing else of the quest goes on before the rig is home.
                Next = !rigFirst ? null : new TacSimAct { Id = $"quest:{key}:recover", Label = "Recover rig", Kind = TacSimKitKind.Quest, Command = TacSimRecoverRig.Command, GoesOnce = true },
            };
        }

        private static bool IsMark(MushNpcQuestMarker mark, string kind) => mark != null && string.Equals(mark.Marker, kind, StringComparison.OrdinalIgnoreCase);
    }
}
