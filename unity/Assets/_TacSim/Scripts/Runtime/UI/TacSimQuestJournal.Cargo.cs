using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>Which goods in the hold the quests of the player want, and where.</summary>
    public sealed partial class TacSimQuestJournal
    {
        /// <summary>Where the hold is sold now: at the port where the ship lies and the player is, ashore or aboard. Nothing while she is elsewhere, cleared to leave or at sea.</summary>
        private string PortOfTrade => _boundTradeState == null || _boundTradeState.IsHoldOutOfReach ? string.Empty : _boundTradeState.PlanningPort;

        /// <summary>
        /// What the notes in the hold say now. The band over the hold is about one step, so its word goes before that of
        /// another quest that wants the same good. What stays aboard is another question (<see cref="CargoToKeep"/>).
        /// </summary>
        internal Dictionary<string, (TacSimHoldNote Note, string Port)> CargoOfTheQuests()
        {
            var wants = CargoOfTheQuests(PortOfTrade);
            var step = WorksStepNow;
            if ((step == null || TacSimQuestProgress.IsWorksBusy(step)) && _boundTradeState != null && TryResolveContextualTradeNeed(_boundTradeState, out var need, out _)) step = need.Step;
            if (step?.Objective != null)
                foreach (var (good, note, port) in WantsOf(step, PortOf(PortOfTrade))) wants[TacSimTradeAndShipState.CanonicalCargoGoodSlug(good)] = (note, port);
            return wants;
        }

        /// <summary>
        /// What the open steps of all quests want of the goods in the hold, by the code of the good, with the port where it is sold or where
        /// the works is. It goes by the typed fields of each step alone. Where two steps want the same good, the one that keeps it aboard counts.
        /// </summary>
        /// <param name="portHere">The port where the player trades now, or nothing at sea: then nothing is sold here.</param>
        internal Dictionary<string, (TacSimHoldNote Note, string Port)> CargoOfTheQuests(string portHere)
        {
            var wants = new Dictionary<string, (TacSimHoldNote Note, string Port)>(StringComparer.Ordinal);
            string here = PortOf(portHere);
            foreach (var step in (LatestPanel?.Active ?? new List<MushActiveQuest>()).Where(quest => quest != null).SelectMany(quest => quest.Checkpoints))
            {
                if (step.Checked || step.LiveReady || step.Objective == null) continue;
                foreach (var (good, note, port) in WantsOf(step, here))
                {
                    string code = TacSimTradeAndShipState.CanonicalCargoGoodSlug(good);
                    if (code.Length > 0 && (!wants.TryGetValue(code, out var other) || note < other.Note)) wants[code] = (note, port);
                }
            }
            return wants;
        }

        private static string PortOf(string port) => string.IsNullOrWhiteSpace(port) ? string.Empty : TacSimTradeAndShipState.ResolveCanonicalVenuePortId(port);

        private static IEnumerable<(string Good, TacSimHoldNote Note, string Port)> WantsOf(MushQuestCheckpoint step, string here)
        {
            var (objective, progress) = (step.Objective, step.Progress);
            switch (objective.Kind)
            {
                case "trade":
                case "market_sale":
                    // Nothing more is wanted when all of it is sold. Of a run that still buys, the count is that of the purchase.
                    if (progress != null && progress.Left == 0 && !TacSimQuestProgress.IsBuying(step)) yield break;
                    // What was aboard before the quest does not count, at whatever port it is sold: the quest wants nothing of it.
                    if (TacSimQuestProgress.IsBuying(step) && progress.Have + progress.Pending == 0) yield break;
                    string port = PortOf(objective.SalePort);
                    if (port.Length > 0) yield return (objective.Commodity, port != here ? TacSimHoldNote.SellThere : TacSimHoldNote.SellsHere, port);
                    break;
                case TacSimQuestProgress.WorksStep:
                    // An order that is booked can still lack goods. With all runs ordered and supplied the works needs nothing more.
                    if (progress != null && progress.Left == 0 && progress.Stage != "supply") yield break;
                    var recipe = TacSimReference.RecipesOf("works").Find(one => one.Id == objective.Recipe);
                    if (recipe == null) yield break;
                    foreach (var (good, _) in recipe.Inputs) yield return (good, TacSimHoldNote.TheWorksNeedsIt, PortOf(objective.Market));
                    break;
            }
        }
    }
}
