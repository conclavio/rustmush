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
        /// <summary>The same for where the player trades now: ashore the port, and aboard the one where the ship lies.</summary>
        internal Dictionary<string, (TacSimHoldNote Note, string Port)> CargoOfTheQuests() => _boundTradeState == null
            ? new Dictionary<string, (TacSimHoldNote Note, string Port)>()
            : CargoOfTheQuests(_boundTradeState.ActiveVenue.Length > 0 ? _boundTradeState.ActiveVenue : _boundTradeState.PlanningPort);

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
                    string port = PortOf(objective.SalePort);
                    if (port.Length == 0) yield break;
                    if (port != here) yield return (objective.Commodity, TacSimHoldNote.SellThere, port);
                    // What was aboard before the quest does not count, so its sale is no act of the quest.
                    else if (!TacSimQuestProgress.IsBuying(step) || progress.Have + progress.Pending > 0) yield return (objective.Commodity, TacSimHoldNote.SellsHere, port);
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
