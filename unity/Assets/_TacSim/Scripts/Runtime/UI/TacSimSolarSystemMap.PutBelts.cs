using System;

namespace TacSim.UI
{
    /// <summary>The belts of the solar chart, and the ways to them from outside.</summary>
    public sealed partial class TacSimSolarSystemMap
    {
        partial void PutBelts() => BeltsView = new TacSimChartBelts(this);

        /// <summary>As it is now: news is drawn late, and only the open side is.</summary>
        internal TacSimChartBelts Belts => (TacSimChartBelts)Read(TacSimChartTab.Belts);

        public void SelectOrbitalCluster(string clusterId) => Pick(pick => pick.PickBelt(clusterId));

        /// <summary>The belt that is picked, or nothing. It stays the one while the filter hides its row: its card stands there and names it.</summary>
        public string SelectedClusterId => Picked.Belt ?? string.Empty;

        public void SetClusterZoneFilter(OrbitalClusterZoneFilter filter)
        {
            ClusterZoneFilter = filter;
            Show(TacSimChartTab.Belts);
            Draw();
        }

        public OrbitalClusterZoneFilter CycleClusterZoneFilter()
        {
            SetClusterZoneFilter((OrbitalClusterZoneFilter)(((int)ClusterZoneFilter + 1) % Enum.GetValues(typeof(OrbitalClusterZoneFilter)).Length));
            return ClusterZoneFilter;
        }

        public string ClusterZoneButtonLabelSnapshot => ClusterZoneFilter.ToString();
        public int VisibleClusterCountSnapshot => Belts.Rows.Count;
        /// <summary>The rows of the table, a line each.</summary>
        public string OrbitalClustersSummarySnapshot => string.Join("\n", Belts.Rows);

        // The act that takes the ship there: out of a berth it undocks, and in free flight it sets the autopilot.
        public string ClusterAutopilotButtonLabelSnapshot => Belts.WayThere?.Says ?? string.Empty;
        public bool IsClusterAutopilotVisible => Belts.WayThere != null;
        public bool IsClusterAutopilotInteractable => CanPress(Belts.WayThere);
        /// <summary>One press on it. The first one asks.</summary>
        /// <returns>Whether it went out.</returns>
        public bool TriggerSelectedClusterAutopilot() => Goes(Belts.WayThere);

        public string ClusterLicenseStatusSnapshot => Belts.LicenseWords;
        public bool IsClusterLicenseButtonVisible => Belts.License != null;
        public bool IsClusterLicenseButtonInteractable => CanPress(Belts.License);
        public string ClusterLicenseButtonLabelSnapshot => Belts.License?.Says ?? string.Empty;
        public bool IsClusterLicenseArmed => Belts.License?.State == TacSimKitState.Armed;
        /// <summary>The same for the license.</summary>
        public bool TriggerClusterLicenseAction() => Goes(Belts.License);

        private static bool CanPress(TacSimKitButton button) => button != null && button.Button.interactable;

        private bool Goes(TacSimKitButton button)
        {
            if (!CanPress(button)) return false;
            bool asked = button.State == TacSimKitState.Armed;
            button.Button.onClick.Invoke();
            Settle();
            return asked && button.State != TacSimKitState.Armed;
        }
    }
}
