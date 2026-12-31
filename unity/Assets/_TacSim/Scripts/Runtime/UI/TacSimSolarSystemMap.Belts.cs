using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The old belts: their rows in the list, their words in the card, the filter, the autopilot and the license.</summary>
    public sealed partial class TacSimSolarSystemMap
    {
        public enum OrbitalClusterZoneFilter
        {
            All = 0,
            Core = 1,
            Frontier = 2
        }

        public string SelectedClusterId { get; private set; } = string.Empty;
        public OrbitalClusterZoneFilter ClusterZoneFilter { get; private set; } = OrbitalClusterZoneFilter.All;
        public int VisibleClusterCountSnapshot => _cachedClusters.Count;
        public string BestBeltClusterIdSnapshot { get; private set; } = string.Empty;
        public string BestBeltRecommendationSnapshot { get; private set; } = string.Empty;
        public string ClusterZoneButtonLabelSnapshot => _clusterZoneBtnLbl != null ? _clusterZoneBtnLbl.text : string.Empty;
        public string OrbitalClustersSummarySnapshot { get; private set; } = string.Empty;
        public bool IsClusterAutopilotVisible => _clusterAutopilotBtn != null && _clusterAutopilotBtn.gameObject.activeSelf;
        public bool IsClusterAutopilotInteractable => _clusterAutopilotBtn != null && _clusterAutopilotBtn.gameObject.activeSelf && _clusterAutopilotBtn.interactable;
        public string ClusterAutopilotButtonLabelSnapshot => _clusterAutopilotBtnLbl != null ? _clusterAutopilotBtnLbl.text : string.Empty;
        public bool TriggerClusterAutopilotForTests()
        {
            if (_clusterAutopilotBtn == null || !_clusterAutopilotBtn.gameObject.activeSelf || !_clusterAutopilotBtn.interactable)
                return false;
            _clusterAutopilotBtn.onClick.Invoke();
            return true;
        }
        /// <summary>Review T-15: Selects the top-ranked cluster and invokes the live Belt Autopilot button.</summary>
        public bool TriggerBestBeltAutopilotForTests()
        {
            if (_cachedClusters.Count == 0) return false;
            SelectOrbitalCluster(_cachedClusters[0].ClusterId);
            return TriggerClusterAutopilotForTests();
        }
        public void SetClusterZoneFilter(OrbitalClusterZoneFilter filter)
        {
            ClusterZoneFilter = filter;
            RebuildSidebarList();
            RefreshSelectedDossier();
        }
        public OrbitalClusterZoneFilter CycleClusterZoneFilter()
        {
            var next = (OrbitalClusterZoneFilter)(((int)ClusterZoneFilter + 1) % 3);
            SetClusterZoneFilter(next);
            return ClusterZoneFilter;
        }
        public string ClusterLicenseStatusSnapshot { get; private set; } = string.Empty;
        public bool IsClusterLicenseButtonVisible => _clusterLicenseBtn != null && _clusterLicenseBtn.gameObject.activeSelf;
        public bool IsClusterLicenseButtonInteractable => _clusterLicenseBtn != null && _clusterLicenseBtn.gameObject.activeSelf && _clusterLicenseBtn.interactable;
        public string ClusterLicenseButtonLabelSnapshot => _clusterLicenseBtnLbl != null ? _clusterLicenseBtnLbl.text : string.Empty;
        public bool IsClusterLicenseArmed => _license != null && _license.Act != null && _twice.IsArmed(_license.Act.Command, _license.Act.Names);
        public bool TriggerClusterLicenseForTests() => TriggerClusterLicenseAction();

        private Button _clusterZoneBtn;
        private Image _clusterZoneBtnImg;
        private Text _clusterZoneBtnLbl;
        private Button _clusterAutopilotBtn;
        private Image _clusterAutopilotBtnImg;
        private Text _clusterAutopilotBtnLbl;
        private string _activeClusterAutopilotCmd = string.Empty;
        private Button _clusterLicenseBtn;
        private TacSimActButton _license;
        private Text _clusterLicenseBtnLbl;
        /// <summary>The second press of BUY LICENSE.</summary>
        private readonly TacSimSecondPress _twice = new TacSimSecondPress();
        private readonly List<TacSimTradeAndShipState.OrbitalMiningClusterSummary> _allClusters = new List<TacSimTradeAndShipState.OrbitalMiningClusterSummary>();
        private readonly List<TacSimTradeAndShipState.OrbitalMiningClusterSummary> _cachedClusters = new List<TacSimTradeAndShipState.OrbitalMiningClusterSummary>();

        private void BuildOldBelts(GameObject actRow2)
        {
            _clusterZoneBtn = CreateButton(actRow2.transform, "BELTS: ALL", new Color(0.16f, 0.34f, 0.44f), () => CycleClusterZoneFilter());
            _clusterZoneBtnImg = _clusterZoneBtn.GetComponent<Image>();
            _clusterZoneBtnLbl = _clusterZoneBtn.GetComponentInChildren<Text>();
            _clusterZoneBtn.gameObject.SetActive(false);
            _clusterAutopilotBtn = CreateButton(actRow2.transform, "BELT AUTOPILOT", new Color(0.42f, 0.32f, 0.12f), () => TriggerSelectedClusterAutopilot());
            _clusterAutopilotBtnImg = _clusterAutopilotBtn.GetComponent<Image>();
            _clusterAutopilotBtnLbl = _clusterAutopilotBtn.GetComponentInChildren<Text>();
            _clusterAutopilotBtn.gameObject.SetActive(false);

            _clusterLicenseBtn = CreateButton(actRow2.transform, "CHECK LICENSE", new Color(0.18f, 0.42f, 0.52f), () => TriggerClusterLicenseAction());
            _license = new TacSimActButton(_clusterLicenseBtn, _twice, () => _boundTradeState?.Charter.License ?? PortSectionView.Loading, command =>
            {
                OnCommandRequested?.Invoke(command);
                _boundTradeState?.Charter.AskLicense();
            });
            _clusterLicenseBtnLbl = _clusterLicenseBtn.GetComponentInChildren<Text>();
            _clusterLicenseBtn.gameObject.SetActive(false);
        }

        private void DrawOldBelts()
        {
            // 3. Wave MR + NP: Orbital Asteroid Mining Clusters with zone risk filter, syndicate risk flag, and Best-Belt recommender
            _allClusters.Clear();
            _cachedClusters.Clear();
            OrbitalClustersSummarySnapshot = string.Empty;
            BestBeltClusterIdSnapshot = string.Empty;
            BestBeltRecommendationSnapshot = string.Empty;
            int coreCount = 0;
            int frontierCount = 0;
            if (_boundTradeState != null)
            {
                var all = _boundTradeState.EvaluateOrbitalMiningClusters(
                    CurrentFrame?.Vantage?.Body ?? CurrentFrame?.Vantage?.Port,
                    CurrentFrame?.Routes);
                _allClusters.AddRange(all);
                for (int ci = 0; ci < all.Count; ci++)
                {
                    var cl = all[ci];
                    bool isCore = string.Equals(cl.Zone, "Core", StringComparison.OrdinalIgnoreCase);
                    if (isCore) coreCount++;
                    else frontierCount++;

                    bool matchesZone = ClusterZoneFilter == OrbitalClusterZoneFilter.All ||
                        (ClusterZoneFilter == OrbitalClusterZoneFilter.Core && isCore) ||
                        (ClusterZoneFilter == OrbitalClusterZoneFilter.Frontier && !isCore);
                    if (matchesZone)
                        _cachedClusters.Add(cl);
                }

                if (!string.IsNullOrEmpty(SelectedClusterId))
                {
                    bool stillVisible = false;
                    for (int i = 0; i < _cachedClusters.Count; i++)
                    {
                        if (string.Equals(_cachedClusters[i].ClusterId, SelectedClusterId, StringComparison.OrdinalIgnoreCase))
                        {
                            stillVisible = true;
                            break;
                        }
                    }
                    if (!stillVisible) SelectedClusterId = string.Empty;
                }

                if (_cachedClusters.Count > 0)
                {
                    var best = _cachedClusters[0];
                    BestBeltClusterIdSnapshot = best.ClusterId;
                    long bestCrPerT = (long)Math.Round(best.TopBidMinor / 100.0);
                    long bestHoldCr = (long)Math.Round(best.EstFullHoldMinor / 100.0);
                    string riskTag = best.IsSyndicateHeld
                        ? " · [SYNDICATE RISK]"
                        : (string.Equals(best.Zone, "Core", StringComparison.OrdinalIgnoreCase) ? " · [SAFE COMMONS]" : string.Empty);
                    BestBeltRecommendationSnapshot =
                        $"BEST BELT: {best.Label} ({best.Zone} · {best.TopOreLabel} {bestCrPerT:0}cr/t @ {best.BestPortLabel} · ~{bestHoldCr:0}cr / {best.FreeHoldTonnes}t free){riskTag}";
                }

                var cSb = new StringBuilder(256);
                for (int ci = 0; ci < _cachedClusters.Count; ci++)
                {
                    var cl = _cachedClusters[ci];
                    long crPerT = (long)Math.Round(cl.TopBidMinor / 100.0);
                    long holdCr = (long)Math.Round(cl.EstFullHoldMinor / 100.0);
                    string riskSuffix = cl.IsSyndicateHeld ? " · [SYNDICATE RISK]" : string.Empty;
                    string line = $"[BELT] {cl.Label} ({cl.Zone} · {cl.RockComposition} · {cl.TopOreLabel} {crPerT:0}cr/t · ~{holdCr:0}cr hold){riskSuffix}";
                    if (ci > 0) cSb.Append(" | ");
                    cSb.Append(line);
                    bool isSelCl = string.Equals(SelectedClusterId, cl.ClusterId, StringComparison.OrdinalIgnoreCase);
                    Color clCol = isSelCl
                        ? new Color(0.58f, 0.42f, 0.12f)
                        : (cl.HasMType ? new Color(0.28f, 0.22f, 0.10f) : new Color(0.12f, 0.20f, 0.26f));
                    string capturedId = cl.ClusterId;
                    var cBtn = CreateButton(_routeListRoot, line, clCol, () => SelectOrbitalCluster(capturedId));
                    var cLe = cBtn.gameObject.AddComponent<LayoutElement>();
                    cLe.minHeight = 28f;
                    cLe.preferredHeight = 28f;
                }
                OrbitalClustersSummarySnapshot = cSb.ToString();
            }
            if (_clusterZoneBtn != null)
            {
                bool showZone = _allClusters.Count > 0;
                _clusterZoneBtn.gameObject.SetActive(showZone);
                if (showZone && _clusterZoneBtnLbl != null)
                {
                    _clusterZoneBtnLbl.text = ClusterZoneFilter == OrbitalClusterZoneFilter.Core
                        ? $"BELTS: CORE ({coreCount})"
                        : (ClusterZoneFilter == OrbitalClusterZoneFilter.Frontier
                            ? $"BELTS: FRONTIER ({frontierCount})"
                            : $"BELTS: ALL ({_allClusters.Count})");
                }
                if (_clusterZoneBtnImg != null)
                {
                    _clusterZoneBtnImg.color = ClusterZoneFilter == OrbitalClusterZoneFilter.Core
                        ? new Color(0.14f, 0.48f, 0.36f)
                        : (ClusterZoneFilter == OrbitalClusterZoneFilter.Frontier
                            ? new Color(0.54f, 0.34f, 0.12f)
                            : new Color(0.16f, 0.34f, 0.44f));
                }
            }
            RefreshClusterAutopilotButton();
        }

        public void SelectOrbitalCluster(string clusterId)
        {
            _focusAwaitsFrame = null;
            _routePicked = true;
            SelectedClusterId = (clusterId ?? string.Empty).Trim().ToLowerInvariant();
            if (!string.IsNullOrEmpty(SelectedClusterId))
            {
                for (int i = 0; i < _cachedClusters.Count; i++)
                {
                    if (string.Equals(_cachedClusters[i].ClusterId, SelectedClusterId, StringComparison.OrdinalIgnoreCase))
                    {
                        SelectedBodyId = _cachedClusters[i].AnchorBody;
                        SelectedPortId = string.Empty;
                        break;
                    }
                }
            }
            RebuildSidebarList();
            RefreshSelectedDossier();
            RedrawOrreryTexture();
        }

        private bool IsShipDockedForClusterAutopilot() =>
            _boundTradeState != null &&
            !string.IsNullOrEmpty(_boundTradeState.ShipDockedPort) &&
            !_boundTradeState.HasActiveVoyage;

        /// <summary>The server's chart for a player who is aboard can name a port where the ship is not.</summary>
        private bool IsShipAtVantagePort() =>
            _boundTradeState != null &&
            string.Equals(
                TacSimTradeAndShipState.FormatArrivalPortDisplayName(_boundTradeState.ShipDockedPort),
                TacSimTradeAndShipState.FormatArrivalPortDisplayName(CurrentFrame.Vantage.Port),
                StringComparison.OrdinalIgnoreCase);

        private void RefreshClusterAutopilotButton()
        {
            if (_clusterAutopilotBtn == null) return;
            _activeClusterAutopilotCmd = string.Empty;
            if (_cachedClusters.Count == 0)
            {
                _clusterAutopilotBtn.gameObject.SetActive(false);
                return;
            }
            var target = _cachedClusters[0];
            if (!string.IsNullOrEmpty(SelectedClusterId))
            {
                for (int i = 0; i < _cachedClusters.Count; i++)
                {
                    if (string.Equals(_cachedClusters[i].ClusterId, SelectedClusterId, StringComparison.OrdinalIgnoreCase))
                    {
                        target = _cachedClusters[i];
                        break;
                    }
                }
            }
            bool hullWrecked = _boundSpaceStage != null && _boundSpaceStage.IsHullWrecked;
            bool dockingActive = _boundSpaceStage != null && _boundSpaceStage.IsDockingActive;
            bool docked = IsShipDockedForClusterAutopilot();
            bool underway = _boundTradeState != null && _boundTradeState.HasActiveVoyage;
            // The server takes no autopilot from a berth or on a passage to a port (B-144): its row says so.
            TacSimOrderButton.Show(_clusterAutopilotBtn, _boundSpaceStage, target.AutopilotCommand, keepPlace: true);
            bool canAutopilot = _clusterAutopilotBtn.interactable;
            _activeClusterAutopilotCmd = canAutopilot ? target.AutopilotCommand : string.Empty;
            _clusterAutopilotBtn.gameObject.SetActive(true);
            if (_clusterAutopilotBtnLbl != null)
            {
                _clusterAutopilotBtnLbl.text = hullWrecked
                    ? "BELT: HULL WRECKED"
                    : dockingActive
                        ? "BELT: DOCKING"
                        : underway
                            ? "BELT: UNDER WAY"
                            : docked
                                ? "BELT: UNDOCK FIRST"
                                : $"AUTOPILOT: {target.Label.ToUpperInvariant()}";
            }
            if (_clusterAutopilotBtnImg != null)
            {
                _clusterAutopilotBtnImg.color = canAutopilot
                    ? new Color(0.56f, 0.42f, 0.12f)
                    : new Color(0.24f, 0.22f, 0.20f);
            }
            RefreshClusterLicenseReadiness();
        }

        private PortSectionView LicenseView => _boundTradeState?.Charter.License ?? PortSectionView.Loading;

        /// <summary>Draws the license again when the feed has brought it.</summary>
        public void ReadLicense()
        {
            if (!IsOpen) return;
            string was = ClusterLicenseStatusSnapshot;
            RefreshClusterLicenseReadiness();
            if (was != ClusterLicenseStatusSnapshot) RefreshSelectedDossier();
        }

        private void RefreshClusterLicenseReadiness()
        {
            ClusterLicenseStatusSnapshot = string.Empty;
            // One that is in force needs no button here. The character sheet has it.
            var row = LicenseView.Data;
            _license?.Show(_cachedClusters.Count == 0 || row == null || row.Str("status") == "in_force" ? null : TacSimTreasury.LicenseAct(row));
            if (_cachedClusters.Count == 0) return;
            string line = _license != null ? _license.Line : string.Empty;
            ClusterLicenseStatusSnapshot = TacSimTreasury.LicenseLine(LicenseView) + (line.Length > 0 ? $" — {line}" : string.Empty);
        }

        public bool TriggerClusterLicenseAction() => _license.Press(RefreshSelectedDossier);

        public bool TriggerSelectedClusterAutopilot()
        {
            // The press answers the label. If the ship or the list changed since, the label is drawn again and nothing is sent.
            string shown = _activeClusterAutopilotCmd;
            RefreshClusterAutopilotButton();
            if (!IsClusterAutopilotVisible || !IsClusterAutopilotInteractable || string.IsNullOrEmpty(shown) || shown != _activeClusterAutopilotCmd)
                return false;
            OnCommandRequested?.Invoke(shown);
            return true;
        }

        private string OldBeltText()
        {
            string clusterDossierBlock = string.Empty;
            if (!string.IsNullOrEmpty(SelectedClusterId))
            {
                for (int ci = 0; ci < _cachedClusters.Count; ci++)
                {
                    var cl = _cachedClusters[ci];
                    if (!string.Equals(cl.ClusterId, SelectedClusterId, StringComparison.OrdinalIgnoreCase)) continue;
                    long crPerT = (long)Math.Round(cl.TopBidMinor / 100.0);
                    long holdCr = (long)Math.Round(cl.EstFullHoldMinor / 100.0);
                    string dockNote = IsShipDockedForClusterAutopilot()
                        ? " <color=#FFBB55>(Undock first to autopilot)</color>"
                        : $" <color=#55EE99>({MushProtocol.EscapeUnityRichText(cl.AutopilotCommand)})</color>";
                    string licLine = string.Empty;
                    RefreshClusterLicenseReadiness();
                    if (!string.IsNullOrEmpty(ClusterLicenseStatusSnapshot))
                    {
                        var may = LicenseView.Data != null && LicenseView.Data["authorized"].Kind == JsonKind.Bool ? LicenseView.Data.Bool("authorized") : (bool?)null;
                        string licColor = may == null ? "#88CCEE" : may == true ? "#55EE99" : "#FF7766";
                        licLine = $"<color={licColor}><b>Prospecting {MushProtocol.EscapeUnityRichText(ClusterLicenseStatusSnapshot)}</b></color>\n";
                    }
                    clusterDossierBlock =
                        $"<color=#FFDD55><b>[ORBITAL CLUSTER] {MushProtocol.EscapeUnityRichText(cl.Label.ToUpperInvariant())}</b></color> ({MushProtocol.EscapeUnityRichText(cl.Zone)} · {MushProtocol.EscapeUnityRichText(cl.TenureSummary)} · Rocks {MushProtocol.EscapeUnityRichText(cl.RockComposition)})\n" +
                        $"<color=#66EECC><b>Top Ore:</b></color> {MushProtocol.EscapeUnityRichText(cl.TopOreLabel)} <b>{crPerT:0}cr/t</b> @ {MushProtocol.EscapeUnityRichText(cl.BestPortLabel)} · Full Hold ({cl.FreeHoldTonnes}t): ~<b>{holdCr:0}cr</b>{dockNote}\n" +
                        licLine;
                    break;
                }
            }
            return clusterDossierBlock;
        }
    }
}
