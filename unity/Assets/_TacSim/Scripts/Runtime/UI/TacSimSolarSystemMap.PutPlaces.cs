using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>The ports and the sites of the solar chart, and the ways in that older tests take to them. Each of these reads the side with all news drawn.</summary>
    public sealed partial class TacSimSolarSystemMap
    {
        partial void PutPlaces() => PlacesView = new TacSimChartPlaces(this);

        /// <summary>The side of the ports, drawn with all news.</summary>
        internal TacSimChartPlaces Places
        {
            get
            {
                Read(TacSimChartTab.Places);
                return PlacesView as TacSimChartPlaces;
            }
        }

        /// <summary>The button of this act in the card, or null.</summary>
        internal TacSimKitButton ButtonOf(string id) => Places?.Card.Frame.ButtonOf(id);

        private bool Press(TacSimAct act)
        {
            var button = act == null ? null : ButtonOf(act.Id);
            if (button == null || !button.Button.interactable) return false;
            Desk.Press(act);
            return true;
        }

        // ---- The departure ------------------------------------------------------------------------------------------

        public string DepartButtonLabelSnapshot => ButtonOf(TacSimChartActs.DepartId)?.Says ?? Places?.Acts?.Depart.Label ?? string.Empty;
        public bool IsDepartButtonInteractable => ButtonOf(TacSimChartActs.DepartId)?.Button.interactable == true;

        /// <summary>A press on `Queue depart`. The first one asks, and the second one files it.</summary>
        public void DispatchQueueDepart() => Press(Places?.Acts?.Depart);

        /// <summary>Opens the sailing plan with the picked place as the trip.</summary>
        public void DispatchOpenSailingPlan() => OpenSailingPlan(Picked.Port);

        // ---- What the flight takes ----------------------------------------------------------------------------------

        public string InlineFixButtonLabelSnapshot => Places?.Acts?.Supplies is { } act ? ButtonOf(act.Id)?.Says ?? string.Empty : string.Empty;
        public bool HasInlineTurnaroundFix => Places?.Acts?.Supplies is { } act && ButtonOf(act.Id) != null;
        public bool TriggerInlineTurnaroundFix() => Press(Places?.Acts?.Supplies);
        public string PreflightDrawerSnapshot => Places is { } places ? string.Join(" | ", new[] { places.Card.Fuel, places.Card.Provisions, places.Card.Cargo }.Where(line => line.Length > 0)) : string.Empty;
        public bool PreflightFuelReady => Places?.Card.IsFuelShort == false;
        public bool PreflightStoresReady => Places?.Card.AreProvisionsShort == false;

        // ---- The quest ----------------------------------------------------------------------------------------------

        public string QuestDestinationPortId => Places?.Quest?.Port ?? string.Empty;
        public string QuestDestinationPortLabel => Places?.Quest?.Name ?? string.Empty;
        /// <summary>The body where the quest wants ore mined, or nothing.</summary>
        public string QuestMiningBodyId => GroundChartQuestHighlighted ? TacSimChartGoal.Of(Hud, _questJournal, CurrentFrame).Body ?? string.Empty : string.Empty;
        public bool GroundChartQuestHighlighted => Places?.Quest?.IsMining == true;
        public bool IsArrivedAtQuestDestination => Places?.Quest?.IsArrived == true;

        /// <summary>Picks the place of the quest. While its rig still stands on the ground, this brings the rig home first.</summary>
        public bool FocusQuestDestinationPort()
        {
            var quest = Places?.Quest;
            if (quest == null || quest.Port == null && !quest.NeedsRig) return false;
            if (quest.NeedsRig) Send(TacSimRecoverRig.Command);
            else FocusPort(quest.Port);
            return true;
        }

        // ---- The rows -----------------------------------------------------------------------------------------------

        /// <summary>The first row, and all of them, a line each: its cells with ` | ` between them.</summary>
        public string FirstSidebarRouteLabelSnapshot => Places?.List.Table.Shown.FirstOrDefault() ?? string.Empty;
        public string SidebarRoutesSummarySnapshot => Places is { } places ? string.Join("\n", places.List.Table.Shown) : string.Empty;
    }
}
