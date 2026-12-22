// Procedural UGUI Visual Solar Corridor Map, Cross-Port Trade Arbitrage Matrix,
// and 4x4 Mining Site Claim Block (A-P) Heatmap view mounted inside
// TacSimContentStudioModal's Corridor tab (Content Studio PR 8).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public enum CorridorVisualMode
    {
        Map = 0,
        Arbitrage = 1,
        Claims = 2
    }

    public sealed class TacSimCorridorView
    {
        private const int MaxTiles = 16;

        private readonly GameObject _root;
        private readonly Font _font;
        private readonly Action<JsonNode, string> _onCommitDoc;
        private readonly Action<string> _onSelectEntry;
        private readonly Action _onSwitchToForm;

        private Text _headerText;
        private Text _telemetryText;
        private Text _detailText;
        private Transform _gridArea;

        private readonly List<Button> _tiles = new List<Button>();
        private readonly List<Image> _tileImages = new List<Image>();
        private readonly List<Text> _tileLabels = new List<Text>();
        private readonly List<string> _tileKeys = new List<string>();

        private JsonNode _doc;
        private string _selectedEntryId = string.Empty;
        private ContentStudioCatalog _catalog;

        public GameObject Root => _root;
        public CorridorVisualMode ActiveMode { get; private set; } = CorridorVisualMode.Map;
        public string SelectedVoyageHullId { get; private set; } = "dray";
        public int VoyageHoldFillPct { get; private set; } = 100;
        public double VoyageFuelCostMultiplier { get; private set; } = 1.0;
        public int SolvencyHorizonDays { get; private set; } = 30;
        public int SolvencyDemandFillPct { get; private set; } = 50;
        public int ActiveTileCount { get; private set; }
        public string TelemetryText => _telemetryText != null ? _telemetryText.text : string.Empty;
        public StudioRelayNetworkReport LastRelayReport { get; private set; }
        public StudioRelayCoverageAuditReport LastRelayCoverageAudit { get; private set; }
        public TacSimRelayCoverageAuditModel.StudioRelayCoverageReadinessReport LastRelayCoverageReadiness { get; private set; }
        public TacSimHardwareRelayModel.StudioRelayFailoverReport LastRelayFailover { get; private set; }
        public TacSimHardwareRelayModel.StudioCatalogRelayHardwareEcosystemReport LastCatalogRelayHardwareEcosystem { get; private set; }
        public string SelectedFailoverNodeId { get; private set; } = string.Empty;
        public StudioOuterBodiesReport LastOuterBodiesReport { get; private set; }
        public StudioOuterBodiesAuditReport LastOuterBodiesAudit { get; private set; }
        public StudioOuterBodiesReadinessReport LastOuterBodiesReadiness { get; private set; }
        public StudioOptimalTransitWindow LastOuterBodiesWindow { get; private set; }
        public StudioOuterTransferMatrixReport LastOuterTransferMatrix { get; private set; }
        public StudioPortStorefrontEconomicsReport LastStorefrontEconomics { get; private set; }
        public TacSimStorefrontEconomicsModel.StudioPortSolvencyReport LastSolvencyStress { get; private set; }
        public TacSimStorefrontEconomicsModel.StudioPortSolvencyStabilizationReport LastSolvencyStabilization { get; private set; }
        public TacSimStorefrontEconomicsModel.StudioPortStorefrontReadinessReport LastStorefrontReadiness { get; private set; }
        public StudioCorridorVoyageReport LastVoyageReport { get; private set; }
        public StudioCorridorTradeLoopReport LastTradeLoopReport { get; private set; }
        public StudioFleetTradeAssignmentMatrix LastFleetTradeMatrix { get; private set; }
        public TacSimCorridorArbitrageModel.StudioCorridorArbitrageStabilityReport LastArbitrageStability { get; private set; }
        public StudioCorridorNetworkAuditReport LastNetworkAudit { get; private set; }
        public TacSimCorridorNetworkAuditModel.StudioCorridorServiceReadinessReport LastServiceReadiness { get; private set; }
        public StudioRegionBiomeAuditReport LastRegionBiomeAudit { get; private set; }
        public TacSimRegionBiomeAuditModel.StudioCatalogRegionAtlasReport LastRegionAtlas { get; private set; }
        public StudioOuterExpeditionPlan LastOuterMiningCircuit { get; private set; }

        public TacSimCorridorView(
            Transform parent,
            Font font,
            Action<JsonNode, string> onCommitDoc,
            Action<string> onSelectEntry,
            Action onSwitchToForm)
        {
            _font = font;
            _onCommitDoc = onCommitDoc;
            _onSelectEntry = onSelectEntry;
            _onSwitchToForm = onSwitchToForm;
            _root = CreatePanel(parent, "CorridorVisualView", Vector2.zero, Vector2.one, new Vector2(8f, 8f), new Vector2(-8f, -8f), Color.clear);
            BuildUi();
            _root.SetActive(false);
        }

        public void SetVisible(bool visible)
        {
            if (_root != null) _root.SetActive(visible);
        }

        public void SetMode(CorridorVisualMode mode)
        {
            ActiveMode = mode;
            RenderCurrentMode();
        }

        public void SetVoyageHull(string hullId)
        {
            SelectedVoyageHullId = string.IsNullOrEmpty(hullId) ? "dray" : hullId;
            if (ActiveMode == CorridorVisualMode.Arbitrage) RenderCurrentMode();
        }

        public void SetVoyageSensitivity(int holdFillPct, double fuelCostMultiplier)
        {
            VoyageHoldFillPct = Math.Max(10, Math.Min(100, holdFillPct));
            VoyageFuelCostMultiplier = Math.Round(Math.Max(0.25, Math.Min(4.0, fuelCostMultiplier)), 2, MidpointRounding.AwayFromZero);
            if (ActiveMode == CorridorVisualMode.Arbitrage) RenderCurrentMode();
        }

        public bool TriggerUpsertTradeLeg(
            string buyPortId,
            string sellPortId,
            string goodId,
            double askCr,
            double bidCr,
            int stockQty = 100,
            int bidIntake = 80)
        {
            if (_doc == null) return false;
            var next = TacSimCorridorVoyageModel.UpsertCorridorTradeLeg(
                _doc, buyPortId, sellPortId, goodId, askCr, bidCr, out bool applied, stockQty, bidIntake);
            if (!applied) return false;
            _onCommitDoc?.Invoke(next, $"Balanced trade leg {goodId}: {buyPortId} ({askCr:0.##} cr) -> {sellPortId} ({bidCr:0.##} cr).");
            return true;
        }

        public bool TriggerSeedBestBackhaulLeg(string goodId = "industrial_parts", double baseAskCr = 180.0, double targetMarginPct = 35.0)
        {
            if (_doc == null) return false;
            var voyage = LastVoyageReport ?? TacSimCorridorVoyageModel.Simulate(
                _doc, _catalog?.Goods, SelectedVoyageHullId, VoyageHoldFillPct, VoyageFuelCostMultiplier);
            var loops = TacSimCorridorVoyageModel.PlanTradeLoops(voyage);
            if (loops.DeadheadRoutes.Count == 0) return false;
            var top = loops.DeadheadRoutes[0];
            var next = TacSimCorridorVoyageModel.SeedBackhaulReturnLeg(_doc, top, out bool applied, goodId, baseAskCr, targetMarginPct);
            if (!applied) return false;
            _onCommitDoc?.Invoke(next, $"Seeded backhaul leg {goodId}: {top.Leg.SellPortId} -> {top.Leg.BuyPortId}.");
            return true;
        }

        public void Refresh(JsonNode doc, string selectedEntryId, ContentStudioCatalog catalog)
        {
            _doc = doc;
            _selectedEntryId = selectedEntryId ?? string.Empty;
            _catalog = catalog ?? ContentStudioCatalog.Empty();
            RenderCurrentMode();
        }

        public void CycleClaimBlock(string blockId)
        {
            if (_doc == null || string.IsNullOrEmpty(blockId)) return;
            string portId = ResolveMiningSitePortId();
            if (string.IsNullOrEmpty(portId)) return;
            var next = TacSimCorridorArbitrageModel.CycleClaimBlockTenure(_doc, portId, blockId);
            _onCommitDoc?.Invoke(next, $"Cycled claim block {blockId} tenure on {portId}.");
        }

        public void TriggerFixPortInvertedSpreads()
        {
            if (_doc == null || string.IsNullOrEmpty(_selectedEntryId)) return;
            var next = TacSimStorefrontEconomicsModel.RepairPortInvertedSpreads(_doc, _selectedEntryId, 10.0, out int fixedCount);
            if (fixedCount > 0)
                _onCommitDoc?.Invoke(next, $"Repaired {fixedCount} inverted storefront spread(s) on {_selectedEntryId}.");
        }

        public StudioStorefrontRepairReport TriggerRepairPortStorefrontIssues()
        {
            if (_doc == null || string.IsNullOrEmpty(_selectedEntryId)) return new StudioStorefrontRepairReport();
            var next = TacSimStorefrontEconomicsModel.RepairPortStorefrontIssues(_doc, _selectedEntryId, _catalog?.Goods, out var report, 10.0, 100);
            if (report.TotalFixed > 0)
                _onCommitDoc?.Invoke(next, $"Healed {report.TotalFixed} storefront issue(s) on {_selectedEntryId} ({report.FixedSpreads} spreads, {report.SeededStock} stock, {report.RepairedPrices} prices).");
            return report;
        }

        public void SetSolvencyStressParams(int horizonDays, int demandFillPct)
        {
            SolvencyHorizonDays = Math.Max(1, Math.Min(365, horizonDays));
            SolvencyDemandFillPct = Math.Max(10, Math.Min(100, demandFillPct));
            if (ActiveMode == CorridorVisualMode.Map) RenderCurrentMode();
        }

        public TacSimStorefrontEconomicsModel.StudioPortSolvencyStabilizationReport TriggerStabilizePortSolvency(int safetyMarginPct = 20)
        {
            if (_doc == null || string.IsNullOrEmpty(_selectedEntryId))
                return new TacSimStorefrontEconomicsModel.StudioPortSolvencyStabilizationReport();
            var next = TacSimStorefrontEconomicsModel.StabilizePortSolvency(
                _doc,
                _selectedEntryId,
                _catalog?.Goods,
                out var report,
                SolvencyHorizonDays,
                SolvencyDemandFillPct,
                safetyMarginPct);
            LastSolvencyStabilization = report;
            if (report.VendorsStabilized > 0)
            {
                _onCommitDoc?.Invoke(
                    next,
                    $"Stabilized {report.VendorsStabilized} vendor(s) on {_selectedEntryId} ({report.RestockBidsAdded} restock bid(s), +{report.TotalCapitalInjectedCr} cr capital).");
            }
            return report;
        }

        public TacSimStorefrontEconomicsModel.StudioPortStorefrontFullHealResult TriggerHealPortStorefrontFull()
        {
            if (_doc == null || string.IsNullOrEmpty(_selectedEntryId))
                return new TacSimStorefrontEconomicsModel.StudioPortStorefrontFullHealResult();
            var res = TacSimStorefrontEconomicsModel.HealPortStorefrontFull(
                _doc,
                _selectedEntryId,
                _catalog?.Goods,
                SolvencyHorizonDays,
                SolvencyDemandFillPct);
            if (res.Changed)
            {
                _onCommitDoc?.Invoke(
                    res.Doc,
                    $"Healed port economy on {_selectedEntryId} ({res.TotalActions} action(s): Grade {res.BeforeGrade} {res.BeforeScore}% -> Grade {res.AfterGrade} {res.AfterScore}%).");
            }
            return res;
        }

        public string TriggerStampStorefrontPreset(string presetId)
        {
            return TriggerStampStorefrontPreset(_selectedEntryId, presetId);
        }

        public string TriggerStampStorefrontPreset(string portId, string presetId)
        {
            if (_doc == null || string.IsNullOrEmpty(portId)) return string.Empty;
            var next = TacSimStorefrontEconomicsModel.StampStorefrontVendorPreset(_doc, portId, presetId, out string createdOrgId);
            if (string.IsNullOrEmpty(createdOrgId)) return string.Empty;
            _onCommitDoc?.Invoke(next, $"Stamped storefront preset '{presetId}' as org '{createdOrgId}' on port {portId}.");
            return createdOrgId;
        }

        public void TriggerSymmetrizeRoutes()
        {
            if (_doc == null) return;
            var next = TacSimCorridorNetworkAuditModel.SymmetrizeAsymmetricRoutes(_doc, out int fixedCount);
            if (fixedCount > 0)
                _onCommitDoc?.Invoke(next, $"Symmetrized {fixedCount} asymmetric corridor route pair(s).");
        }

        public TacSimCorridorNetworkAuditModel.StudioCorridorServiceHealResult TriggerHealCorridorServices()
        {
            if (_doc == null) return new TacSimCorridorNetworkAuditModel.StudioCorridorServiceHealResult();
            var next = TacSimCorridorNetworkAuditModel.HealNetworkServices(_doc, out var res);
            if (res.Healed)
            {
                _onCommitDoc?.Invoke(
                    next,
                    $"Healed corridor services (+{res.ReturnRoutesAdded} return route(s), +{res.EssentialSuppliesAdded} essential supply line(s), {res.HubsRecapitalized} hub(s) recapitalized, {res.AsymmetricFixed} route pair(s) symmetrized).");
            }
            return res;
        }

        private bool TryResolveSelectedPortDef(out string portId, out JsonNode portDef)
        {
            portId = string.Empty;
            portDef = null;
            if (_doc == null || !_doc["entries"].IsObject || string.IsNullOrEmpty(_selectedEntryId)) return false;
            var entry = _doc["entries"][_selectedEntryId];
            if (!entry.IsObject || !string.Equals(entry.Str("kind", string.Empty), "port", StringComparison.Ordinal) || !entry["def"].IsObject)
                return false;
            portId = _selectedEntryId;
            portDef = entry["def"];
            return true;
        }

        public void TriggerAddPortOrg(PortOrgDraft org = null)
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.AddPortOrg(portDef, org);
            _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Added organization to port {portId}.");
        }

        public void TriggerDuplicatePortOrg(int index)
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.DuplicatePortOrg(portDef, index);
            if (!ReferenceEquals(nextDef, portDef))
                _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Duplicated organization #{index + 1} on port {portId}.");
        }

        public void TriggerRemovePortOrg(int index)
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.RemovePortOrg(portDef, index);
            if (!ReferenceEquals(nextDef, portDef))
                _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Removed organization #{index + 1} from port {portId}.");
        }

        public void TriggerAddPortVendor()
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.AddPortVendor(portDef, portId);
            _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Added vendor storefront to port {portId}.");
        }

        public void TriggerDuplicatePortVendor(int index)
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.DuplicatePortVendor(portDef, index);
            if (!ReferenceEquals(nextDef, portDef))
                _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Duplicated vendor #{index + 1} on port {portId}.");
        }

        public void TriggerRemovePortVendor(int index)
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.RemovePortVendor(portDef, index);
            if (!ReferenceEquals(nextDef, portDef))
                _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Removed vendor #{index + 1} from port {portId}.");
        }

        public void TriggerAddVendorAsk(int vendorIndex, string good, double priceMajor)
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.AddVendorAsk(portDef, vendorIndex, good, priceMajor);
            if (!ReferenceEquals(nextDef, portDef))
                _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Added vendor ask ({good}) on port {portId}.");
        }

        public void TriggerRemoveVendorAsk(int vendorIndex, int askIndex)
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.RemoveVendorAsk(portDef, vendorIndex, askIndex);
            if (!ReferenceEquals(nextDef, portDef))
                _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Removed vendor ask #{askIndex + 1} on port {portId}.");
        }

        public void TriggerAddVendorBid(int vendorIndex, string good, double priceMajor, int intake)
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.AddVendorBid(portDef, vendorIndex, good, priceMajor, intake);
            if (!ReferenceEquals(nextDef, portDef))
                _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Added vendor bid ({good}) on port {portId}.");
        }

        public void TriggerRemoveVendorBid(int vendorIndex, int bidIndex)
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.RemoveVendorBid(portDef, vendorIndex, bidIndex);
            if (!ReferenceEquals(nextDef, portDef))
                _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Removed vendor bid #{bidIndex + 1} on port {portId}.");
        }

        public void TriggerAddVendorMill(int vendorIndex, string ore, string into, int ratioOre = 5, int ratioProduct = 2, int batchT = 20, int perIcDayT = 40)
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.AddVendorMill(portDef, vendorIndex, ore, into, ratioOre, ratioProduct, batchT, perIcDayT);
            if (!ReferenceEquals(nextDef, portDef))
                _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Added vendor mill ({ore} -> {into}) on port {portId}.");
        }

        public void TriggerRemoveVendorMill(int vendorIndex, int millIndex)
        {
            if (!TryResolveSelectedPortDef(out string portId, out var portDef)) return;
            var nextDef = TacSimContentStudioModel.RemoveVendorMill(portDef, vendorIndex, millIndex);
            if (!ReferenceEquals(nextDef, portDef))
                _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, portId, nextDef), $"Removed vendor mill #{millIndex + 1} on port {portId}.");
        }

        private string ResolveMiningSitePortId()
        {
            if (_doc == null || !_doc["entries"].IsObject) return string.Empty;
            if (!string.IsNullOrEmpty(_selectedEntryId))
            {
                var cur = _doc["entries"][_selectedEntryId];
                if (cur.IsObject && cur.Str("kind", string.Empty) == "port" && cur["def"]["site"].IsObject)
                    return _selectedEntryId;
            }
            foreach (var kv in _doc["entries"].AsObject())
            {
                if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "port" && kv.Value["def"]["site"].IsObject)
                    return kv.Key;
            }
            return string.Empty;
        }

        private void RenderCurrentMode()
        {
            if (_doc == null || !_doc.IsObject)
            {
                _headerText.text = "Solar Corridor & Trade Studio";
                _telemetryText.text = "Load lane/ceres_phobos.json to inspect ports, routes, arbitrage, and mining claims.";
                _detailText.text = string.Empty;
                HideTiles();
                return;
            }

            if (ActiveMode == CorridorVisualMode.Map) RenderMap();
            else if (ActiveMode == CorridorVisualMode.Arbitrage) RenderArbitrage();
            else RenderClaims();
        }

        private void RenderMap()
        {
            if (TryFindRelayNetworkDef(out var relayDef))
            {
                LastOuterBodiesReport = null;
                LastOuterBodiesAudit = null;
                LastOuterBodiesWindow = null;
                LastOuterTransferMatrix = null;
                LastRegionBiomeAudit = null;
                LastRegionAtlas = null;
                RenderRelayNetwork(relayDef);
                return;
            }
            LastRelayReport = null;
            LastRelayFailover = null;
            if (TryFindRegionDef(out var regionId, out var regionDef))
            {
                LastOuterBodiesReport = null;
                LastOuterBodiesAudit = null;
                LastOuterBodiesWindow = null;
                LastOuterTransferMatrix = null;
                RenderRegionBiome(regionId, regionDef);
                return;
            }
            LastRegionBiomeAudit = null;
            LastRegionAtlas = null;
            var map = TacSimCorridorArbitrageModel.BuildCorridorMapSummary(_doc);
            if (map.Ports.Count == 0 && map.Routes.Count == 0)
            {
                var outer = TacSimOuterBodiesModel.Analyze(_doc);
                if (outer.Bodies.Count > 0)
                {
                    RenderOuterBodies(outer);
                    return;
                }
            }
            LastOuterBodiesReport = null;
            LastOuterBodiesAudit = null;
            LastOuterBodiesWindow = null;
            int hubs = 0, sites = 0;
            for (int i = 0; i < map.Ports.Count; i++)
                if (map.Ports[i].IsMiningSite) sites++; else hubs++;

            _headerText.text = $"Solar Corridor Ports & Routes  ({hubs} hubs, {sites} mining sites, {map.Routes.Count} routes)";
            LastNetworkAudit = TacSimCorridorNetworkAuditModel.Audit(_doc);
            LastServiceReadiness = TacSimCorridorNetworkAuditModel.AnalyzeServiceReadiness(_doc);
            var tel = new StringBuilder();
            tel.AppendLine($"Trade Hubs: {hubs}  |  Surface Mining Sites: {sites}  |  Orbital Routes: {map.Routes.Count}  |  Org Capital: {LastNetworkAudit.TotalCorridorCapitalCr} cr  |  Reachable: {LastNetworkAudit.ReachablePortCount}/{LastNetworkAudit.PortCount}");
            tel.AppendLine($"Service Readiness: Grade {LastServiceReadiness.ReadinessGrade} ({LastServiceReadiness.ReadinessScore}%)  |  Fuel {LastServiceReadiness.FuelCoveragePct.ToString("0.#", CultureInfo.InvariantCulture)}%  |  Provisions {LastServiceReadiness.ProvisionsCoveragePct.ToString("0.#", CultureInfo.InvariantCulture)}%  |  Symmetry {LastServiceReadiness.RouteSymmetryPct.ToString("0.#", CultureInfo.InvariantCulture)}% ({LastServiceReadiness.OneWayLegs.Count} one-way)");
            int shownRoutes = Math.Min(3, map.Routes.Count);
            for (int i = 0; i < shownRoutes; i++)
            {
                var r = map.Routes[i];
                if (i > 0) tel.Append("  |  ");
                tel.Append($"{r.From} -> {r.To} ({r.DurationDays:0.#}d, haz {r.MaxHazard})");
            }
            _telemetryText.text = tel.ToString();
            LastStorefrontEconomics = null;
            LastSolvencyStress = null;
            LastStorefrontReadiness = null;
            if (!string.IsNullOrEmpty(_selectedEntryId) && _doc["entries"][_selectedEntryId].IsObject && _doc["entries"][_selectedEntryId].Str("kind", string.Empty) == "port")
            {
                var portDef = _doc["entries"][_selectedEntryId]["def"];
                LastStorefrontReadiness = TacSimStorefrontEconomicsModel.AnalyzePortReadiness(
                    portDef, _catalog.Goods, SolvencyHorizonDays, SolvencyDemandFillPct);
                LastStorefrontEconomics = LastStorefrontReadiness.Economics;
                LastSolvencyStress = LastStorefrontReadiness.Solvency;
                if (LastStorefrontEconomics.Vendors.Count > 0)
                {
                    _telemetryText.text += $"\nStorefronts ({LastStorefrontEconomics.Venue} · Readiness {LastStorefrontReadiness.Grade} {LastStorefrontReadiness.ReadinessScore}%): Stock {LastStorefrontEconomics.TotalStockValuationCr:0} cr | Mill {LastStorefrontEconomics.TotalDailyMillProfitCr:+#;-#;0} cr/d | Loops {LastStorefrontEconomics.SamePortArbitrageGoods.Count} | Solvency {SolvencyHorizonDays}d@{SolvencyDemandFillPct}%: {LastSolvencyStress.SolvencyHealthScore}% ({LastSolvencyStress.TotalNetDailyCashflowCr:+#;-#;0} cr/d)";
                }
            }

            int count = Math.Min(map.Ports.Count, MaxTiles);
            EnsureTiles(count);
            ActiveTileCount = count;
            int cols = Math.Max(1, Math.Min(4, count));
            int rows = Math.Max(1, (count + cols - 1) / cols);
            float w = 1f / cols;
            float h = 1f / rows;

            for (int i = 0; i < _tiles.Count; i++)
            {
                bool vis = i < count;
                _tiles[i].gameObject.SetActive(vis);
                if (!vis) continue;
                var p = map.Ports[i];
                int col = i % cols;
                int row = i / cols;
                float y1 = 1f - row * h;
                float y0 = Math.Max(0f, y1 - h);
                SetRect(_tiles[i].GetComponent<RectTransform>(), new Vector2(col * w, y0), new Vector2((col + 1) * w, y1), new Vector2(4f, 4f), new Vector2(-4f, -4f));
                _tileKeys[i] = p.PortId;
                bool sel = string.Equals(p.PortId, _selectedEntryId, StringComparison.Ordinal);
                _tileImages[i].color = sel
                    ? new Color(0.18f, 0.44f, 0.62f)
                    : p.IsMiningSite ? new Color(0.12f, 0.30f, 0.20f) : new Color(0.10f, 0.18f, 0.30f);
                _tileLabels[i].text = $"{p.Venue}\n{(p.IsMiningSite ? "Mining Site" : $"{p.VendorCount} vendors")}";
            }

            _detailText.text = "Click any port or mining site tile to select it. Switch to Arbitrage or Claims A-P above.";
        }

        private bool TryFindRelayNetworkDef(out JsonNode relayDef)
        {
            relayDef = null;
            if (_doc == null || !_doc["entries"].IsObject) return false;
            foreach (var kv in _doc["entries"].AsObject())
            {
                if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "relay_network" && kv.Value["def"].IsObject)
                {
                    relayDef = kv.Value["def"];
                    return true;
                }
            }
            return false;
        }

        private void RenderRelayNetwork(JsonNode relayDef)
        {
            var report = TacSimHardwareRelayModel.AnalyzeRelayNetwork(relayDef);
            LastRelayReport = report;
            var covReadiness = TacSimRelayCoverageAuditModel.AnalyzeReadiness(relayDef, _catalog?.Stations);
            LastRelayCoverageReadiness = covReadiness;
            var covAudit = covReadiness.Audit;
            LastRelayCoverageAudit = covAudit;
            var failover = TacSimHardwareRelayModel.SimulateRelayFailover(relayDef, SelectedFailoverNodeId);
            LastRelayFailover = failover;
            string relayPackId = _doc != null && _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_relay") : "active_relay";
            LastCatalogRelayHardwareEcosystem = TacSimHardwareRelayModel.AuditCatalogRelayHardwareEcosystem(new[]
            {
                new TacSimHardwareRelayModel.StudioRelayHardwareEcosystemPackInput
                {
                    PackId = string.IsNullOrEmpty(relayPackId) ? "active_relay" : relayPackId,
                    Doc = _doc,
                },
            }, _catalog?.Goods);
            _headerText.text = $"Entanglement Relay Network — {report.OperatorName} ({report.Nodes.Count} nodes, {report.Links.Count} pairs · Resilience {failover.ResilienceScore}% {failover.Grade})";
            string failoverSuffix = failover.SelectedScenario != null
                ? $"\nFailover ({failover.SelectedScenario.FailedNodeId}): {failover.SelectedScenario.SurvivingReachablePairs}/{failover.SelectedScenario.MaxRemainingPairs} pairs ({failover.SelectedScenario.PairRetentionPct:0.#}%) | BW {failover.SelectedScenario.BandwidthRetentionPct:0.#}% | Isolated {failover.SelectedScenario.IsolatedSurvivors}"
                : string.Empty;
            string covReadinessSuffix =
                $"  |  Coverage Readiness {covReadiness.ReadinessGrade} ({covReadiness.ReadinessScore}% · Stations {covReadiness.CoveredStationCount}/{covReadiness.TotalCatalogStations}, Rooms {covReadiness.RoomCoveragePct:0.#}%)";
            _telemetryText.text =
                $"Total Capacity: {report.TotalBandwidth:0.#} u/s  |  Covered Rooms: {report.TotalCoveredRooms} across {report.DistinctStations} stations  |  Coverage Parity: {covAudit.CoverageScore}% ({covAudit.UncoveredRoomCount} dead-zones, {covAudit.OrphanRefCount} orphans)" +
                covReadinessSuffix +
                (!string.IsNullOrEmpty(report.SinglePointOfFailureNode) ? $"  |  Hub SPOF: {report.SinglePointOfFailureNode}" : string.Empty) +
                failoverSuffix +
                $"\n{LastCatalogRelayHardwareEcosystem.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";

            int count = Math.Min(report.Nodes.Count, MaxTiles);
            EnsureTiles(count);
            ActiveTileCount = count;
            int cols = Math.Max(1, Math.Min(4, count));
            int rows = Math.Max(1, (count + cols - 1) / cols);
            float w = 1f / cols;
            float h = 1f / rows;
            for (int i = 0; i < _tiles.Count; i++)
            {
                bool vis = i < count;
                _tiles[i].gameObject.SetActive(vis);
                if (!vis) continue;
                var nd = report.Nodes[i];
                int col = i % cols;
                int row = i / cols;
                float y1 = 1f - row * h;
                float y0 = Math.Max(0f, y1 - h);
                SetRect(_tiles[i].GetComponent<RectTransform>(), new Vector2(col * w, y0), new Vector2((col + 1) * w, y1), new Vector2(4f, 4f), new Vector2(-4f, -4f));
                _tileKeys[i] = nd.Id;
                _tileImages[i].color = nd.IsIsolated
                    ? new Color(0.45f, 0.14f, 0.16f)
                    : nd.IsHub ? new Color(0.16f, 0.36f, 0.56f) : new Color(0.12f, 0.30f, 0.22f);
                _tileLabels[i].text = $"{nd.Id}{(nd.IsHub ? " [HUB]" : string.Empty)}\n{nd.CoveredRoomCount} rooms | {nd.TotalBandwidth:0.#} u/s";
            }
            _detailText.text = covAudit.Findings.Count > 0
                ? $"[{covAudit.Findings[0].Code}] {covAudit.Findings[0].Message}"
                : (report.Warnings.Count > 0
                    ? string.Join("\n", report.Warnings)
                    : "All relay endpoints connected with valid station room coverage.");
        }

        public int TriggerSyncRelayCoverage()
        {
            if (_doc == null) return 0;
            var next = TacSimRelayCoverageAuditModel.SyncCoverage(_doc, _catalog?.Stations, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Synced {fixedCount} relay station coverage ref(s).");
            return fixedCount;
        }

        public TacSimRelayCoverageAuditModel.StudioRelayCoverageHealResult TriggerHealRelayCoverage()
        {
            if (_doc == null)
            {
                return new TacSimRelayCoverageAuditModel.StudioRelayCoverageHealResult
                {
                    Summary = "No active relay network document.",
                };
            }
            var next = TacSimRelayCoverageAuditModel.HealCoverage(_doc, _catalog?.Stations, out var res);
            if (res.Healed) _onCommitDoc?.Invoke(next, res.Summary);
            return res;
        }

        public void SetFailoverNode(string nodeId)
        {
            SelectedFailoverNodeId = nodeId != null ? nodeId.Trim() : string.Empty;
            if (ActiveMode == CorridorVisualMode.Map) RenderCurrentMode();
        }

        public int TriggerHardenRelayRedundancy(int defaultCapacity = 8)
        {
            if (_doc == null) return 0;
            var next = TacSimHardwareRelayModel.HardenRelayRedundancyPack(_doc, out int addedPairs, defaultCapacity);
            if (addedPairs > 0)
                _onCommitDoc?.Invoke(next, $"Added {addedPairs} redundant entanglement ring pair(s) to harden relay failover resilience.");
            return addedPairs;
        }

        private bool TryFindRegionDef(out string regionId, out JsonNode regionDef)
        {
            regionId = string.Empty;
            regionDef = null;
            if (_doc == null || !_doc["entries"].IsObject) return false;
            foreach (var kv in _doc["entries"].AsObject())
            {
                if (kv.Value.IsObject && kv.Value.Str("kind", string.Empty) == "region" && kv.Value["def"].IsObject)
                {
                    var d = kv.Value["def"];
                    if (d["background"].IsObject)
                    {
                        regionId = kv.Key;
                        regionDef = d;
                        return true;
                    }
                }
            }
            return false;
        }

        private void RenderRegionBiome(string regionId, JsonNode regionDef)
        {
            var summary = TacSimStationProseLinterModel.AnalyzeRegionBiome(regionDef);
            var audit = TacSimStationProseLinterModel.AuditRegionBiome(regionDef);
            LastRegionBiomeAudit = audit;
            LastRegionAtlas = TacSimRegionBiomeAuditModel.AuditCatalogRegionAtlas(new[]
            {
                new TacSimRegionBiomeAuditModel.StudioRegionAtlasPackInput
                {
                    PackId = string.IsNullOrEmpty(regionId) ? "region.active" : regionId,
                    Doc = _doc,
                },
            });
            _headerText.text = $"Region Biome & Theme Studio — {summary.Name} ({regionId})";
            _telemetryText.text =
                $"Body: {(string.IsNullOrEmpty(summary.Body) ? "unset" : summary.Body)}  |  Extent: {summary.WidthM:0}x{summary.HeightM:0}m ({audit.GridCols}x{audit.GridRows} cells)  |  Surface: {summary.Surface}  |  Relief: {summary.ReliefCm}cm / {summary.ReliefPeriodCm}cm ({audit.ReliefGradePct:0.#}%)  |  Biome Health: {audit.BiomeScore}%\n{LastRegionAtlas.Summary}";

            EnsureTiles(4);
            ActiveTileCount = 4;
            string[] keys = { "extent", "surface", "theme", "audit" };
            string[] labels =
            {
                $"Extent & Grid\n{summary.WidthM:0}x{summary.HeightM:0}m ({audit.GridCols}x{audit.GridRows})",
                $"Surface & Relief\n{summary.Surface} | {summary.ReliefCm}cm ({audit.ReliefGradePct:0.#}%)",
                $"Theme Rules\n{summary.ThemeName} ({summary.BannedTerms.Count} banned)",
                $"Biome Health\n{audit.BiomeScore}% ({audit.ErrorCount} err / {audit.WarningCount} warn)",
            };
            Color[] colors =
            {
                new Color(0.14f, 0.28f, 0.44f),
                new Color(0.24f, 0.28f, 0.16f),
                new Color(0.22f, 0.18f, 0.36f),
                audit.ErrorCount > 0 ? new Color(0.45f, 0.14f, 0.16f) : new Color(0.12f, 0.32f, 0.22f),
            };
            for (int i = 0; i < _tiles.Count; i++)
            {
                bool vis = i < 4;
                _tiles[i].gameObject.SetActive(vis);
                if (!vis) continue;
                SetRect(_tiles[i].GetComponent<RectTransform>(), new Vector2(i * 0.25f, 0.15f), new Vector2((i + 1) * 0.25f, 0.85f), new Vector2(4f, 4f), new Vector2(-4f, -4f));
                _tileKeys[i] = keys[i];
                _tileImages[i].color = colors[i];
                _tileLabels[i].text = labels[i];
            }
            _detailText.text = audit.Findings.Count > 0
                ? $"[{audit.Findings[0].Code}] {audit.Findings[0].Message}"
                : $"Region biome & 2350 theme guardrails healthy ({summary.BannedTerms.Count} banned terms).";
        }

        public int TriggerNormalizeRegionBiome()
        {
            if (_doc == null) return 0;
            var next = TacSimStationProseLinterModel.NormalizeRegionBiomeBounds(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Normalized {fixedCount} region biome / theme field(s).");
            return fixedCount;
        }

        private void RenderOuterBodies(StudioOuterBodiesReport report)
        {
            LastOuterBodiesReport = report;
            LastOuterBodiesAudit = TacSimOuterBodiesModel.AuditOuterBodies(_doc);
            LastOuterBodiesReadiness = TacSimOuterBodiesModel.AnalyzeOuterBodiesReadiness(_doc);
            LastOuterBodiesWindow = null;
            LastOuterTransferMatrix = report.Bodies.Count >= 2
                ? TacSimOuterBodiesModel.ComputeOuterTransferMatrix(
                    _doc,
                    string.IsNullOrEmpty(_selectedEntryId) ? report.Bodies[0].Id : _selectedEntryId,
                    0.0,
                    500.0)
                : null;
            LastOuterMiningCircuit = report.Bodies.Count >= 2
                ? TacSimOuterBodiesModel.PlanFrontierMiningCircuit(
                    _doc,
                    string.IsNullOrEmpty(_selectedEntryId) ? report.Bodies[0].Id : _selectedEntryId,
                    0.0,
                    500.0,
                    3)
                : null;
            _headerText.text = $"Outer Bodies Orbital Ephemeris  ({report.PlanetCount} planets, {report.MoonCount} moons, {report.ClusterCount} clusters)";
            var tel = new StringBuilder();
            tel.Append($"Bodies: {report.Bodies.Count}  |  Frontier Clusters: {report.FrontierClusterCount}  |  Health: {LastOuterBodiesAudit.HealthScore}%  |  Readiness: Grade {LastOuterBodiesReadiness.ReadinessGrade} ({LastOuterBodiesReadiness.ReadinessScore}%, {LastOuterBodiesReadiness.CoveredOreFamilies.Count}/4 ores, {LastOuterBodiesReadiness.CoveredSpectralClasses.Count}/3 spectrals)");
            if (LastOuterTransferMatrix != null)
            {
                tel.Append($"  |  Reachable: {LastOuterTransferMatrix.WithinDrayTankCount}/{LastOuterTransferMatrix.TotalDestinations} on 80t tank");
            }
            if (report.Bodies.Count >= 2)
            {
                var byId = TacSimOuterBodiesModel.IndexBodiesById(report.Bodies);
                var fromBody = report.Bodies[0];
                var toBody = report.Bodies[report.Bodies.Count - 1];
                var est = TacSimOuterBodiesModel.ComputeFlipBurnTransit(fromBody, toBody, 0.0, 500.0, byId);
                LastOuterBodiesWindow = TacSimOuterBodiesModel.FindOptimalTransitWindow(fromBody, toBody, 0.0, 0.0, 500.0, byId);
                tel.Append($"  |  Span {est.FromId}->{est.ToId}: {est.DistanceAu:0.##} AU ({est.DurationDays:0.#}d, {est.DrayPropellantNeedT:0.#}t Dray)  |  Best Window: +{LastOuterBodiesWindow.BestDayOffset:0.#}d ({LastOuterBodiesWindow.MinDurationDays:0.#}d)");
            }
            _telemetryText.text = tel.ToString();
            LastStorefrontEconomics = null;

            int count = Math.Min(report.Bodies.Count, MaxTiles);
            EnsureTiles(count);
            ActiveTileCount = count;
            int cols = Math.Max(1, Math.Min(4, count));
            int rows = Math.Max(1, (count + cols - 1) / cols);
            float w = 1f / cols;
            float h = 1f / rows;
            for (int i = 0; i < _tiles.Count; i++)
            {
                bool vis = i < count;
                _tiles[i].gameObject.SetActive(vis);
                if (!vis) continue;
                var b = report.Bodies[i];
                int col = i % cols;
                int row = i / cols;
                float y1 = 1f - row * h;
                float y0 = Math.Max(0f, y1 - h);
                SetRect(_tiles[i].GetComponent<RectTransform>(), new Vector2(col * w, y0), new Vector2((col + 1) * w, y1), new Vector2(4f, 4f), new Vector2(-4f, -4f));
                _tileKeys[i] = b.Id;
                _tileImages[i].color = b.OuterKind == "planet"
                    ? new Color(0.12f, 0.30f, 0.46f)
                    : b.OuterKind == "moon" ? new Color(0.24f, 0.20f, 0.42f) : new Color(0.36f, 0.26f, 0.12f);
                _tileLabels[i].text = $"{b.Id}\n{b.HeliocentricAu:0.##} AU | {b.PeriodDays:0.#}d";
            }
            _detailText.text = LastOuterBodiesAudit.Findings.Count > 0
                ? $"[{LastOuterBodiesAudit.Findings[0].Code}] {LastOuterBodiesAudit.Findings[0].Message}"
                : (report.Warnings.Count > 0
                    ? string.Join("\n", report.Warnings)
                    : "All outer body ephemeris tables and cluster ore profiles passed checks.");
        }

        public StudioOuterBodiesRepairReport TriggerRepairOuterBodies()
        {
            if (_doc == null) return new StudioOuterBodiesRepairReport();
            var next = TacSimOuterBodiesModel.RepairMetadata(_doc, out var report);
            if (report.FixedCount > 0)
                _onCommitDoc?.Invoke(next, $"Normalized {report.FixedCount} outer body ephemeris / cluster field(s).");
            return report;
        }

        public StudioOuterBodiesHealResult TriggerHealOuterBodiesPack()
        {
            if (_doc == null) return new StudioOuterBodiesHealResult();
            var next = TacSimOuterBodiesModel.HealOuterBodiesPack(_doc, out var result);
            if (result.TotalChanges > 0)
                _onCommitDoc?.Invoke(next, $"Healed outer bodies pack ({result.TotalChanges} repair(s): Grade {result.BeforeReadiness.ReadinessGrade} -> {result.AfterReadiness.ReadinessGrade}).");
            return result;
        }

        public StudioOuterExpeditionPlan PlanCustomOuterExpedition(
            IReadOnlyList<string> waypoints,
            double startDayOffset = 0.0,
            double accelMg = 500.0)
        {
            if (_doc == null) return new StudioOuterExpeditionPlan();
            LastOuterMiningCircuit = TacSimOuterBodiesModel.PlanOuterExpedition(_doc, waypoints, startDayOffset, accelMg);
            return LastOuterMiningCircuit;
        }

        public string TriggerAddOuterBody(
            string preferredId = "",
            string outerKind = "asteroid_cluster",
            string parent = null,
            double orbitAu = 0.0)
        {
            if (_doc == null) return string.Empty;
            var next = TacSimOuterBodiesModel.AddOuterBody(_doc, out string createdId, preferredId, outerKind, parent, orbitAu);
            if (string.IsNullOrEmpty(createdId)) return string.Empty;
            _onCommitDoc?.Invoke(next, $"Added outer body {createdId} ({outerKind}).");
            _onSelectEntry?.Invoke(createdId);
            return createdId;
        }

        public string TriggerStampOuterBodyPreset(string presetId)
        {
            if (_doc == null) return string.Empty;
            var next = TacSimOuterBodiesModel.StampOuterBodyPreset(_doc, presetId, out string createdId);
            if (string.IsNullOrEmpty(createdId)) return string.Empty;
            _onCommitDoc?.Invoke(next, $"Stamped outer body preset {presetId} as {createdId}.");
            _onSelectEntry?.Invoke(createdId);
            return createdId;
        }

        public string TriggerDuplicateOuterBody(string sourceId = "")
        {
            if (_doc == null) return string.Empty;
            string id = string.IsNullOrEmpty(sourceId) ? _selectedEntryId : sourceId;
            var next = TacSimOuterBodiesModel.DuplicateOuterBody(_doc, id, out string createdId);
            if (string.IsNullOrEmpty(createdId)) return string.Empty;
            _onCommitDoc?.Invoke(next, $"Duplicated outer body {id} -> {createdId}.");
            _onSelectEntry?.Invoke(createdId);
            return createdId;
        }

        public bool TriggerRemoveOuterBody(string bodyId, out string error)
        {
            error = string.Empty;
            if (_doc == null)
            {
                error = "No outer bodies document loaded.";
                return false;
            }
            string id = string.IsNullOrEmpty(bodyId) ? _selectedEntryId : bodyId;
            var next = TacSimOuterBodiesModel.RemoveOuterBody(_doc, id, out error);
            if (!string.IsNullOrEmpty(error) || ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Removed outer body {id}.");
            return true;
        }

        public bool TriggerUpdateOuterBody(
            string bodyId,
            string outerKind = null,
            string parent = null,
            double? orbitAu = null,
            double? periodDays = null,
            double? phaseDegAtEpoch = null,
            double? radiusKm = null,
            double? surfaceMg = null,
            bool recalcKeplerPeriod = false,
            string zone = null)
        {
            if (_doc == null) return false;
            string id = string.IsNullOrEmpty(bodyId) ? _selectedEntryId : bodyId;
            if (string.IsNullOrEmpty(id)) return false;
            var next = TacSimOuterBodiesModel.UpdateOuterBodyMetadata(
                _doc,
                id,
                zone: zone,
                outerKind: outerKind,
                parent: parent,
                orbitAu: orbitAu,
                periodDays: periodDays,
                phaseDegAtEpoch: phaseDegAtEpoch,
                radiusKm: radiusKm,
                surfaceMg: surfaceMg,
                recalcKeplerPeriod: recalcKeplerPeriod);
            _onCommitDoc?.Invoke(next, $"Updated outer body {id}.");
            return true;
        }

        public TacSimCorridorArbitrageModel.StudioCorridorArbitrageStabilityReport RunArbitrageStabilityAudit(
            TacSimCorridorArbitrageModel.StudioCorridorArbitrageStabilityOptions options = null)
        {
            LastArbitrageStability = TacSimCorridorArbitrageModel.AuditArbitrageStability(
                _doc,
                _catalog != null ? _catalog.Goods : null,
                options);
            return LastArbitrageStability;
        }

        public TacSimCorridorArbitrageModel.StudioCorridorArbitrageStabilizeResult TriggerAutoStabilizeArbitrage(
            TacSimCorridorArbitrageModel.StudioCorridorArbitrageStabilityOptions options = null)
        {
            if (_doc == null) return null;
            var res = TacSimCorridorArbitrageModel.StabilizeArbitrage(
                _doc,
                _catalog != null ? _catalog.Goods : null,
                options);
            LastArbitrageStability = res.AfterReport;
            if (res.Changed && res.Doc != null)
            {
                _doc = res.Doc;
                _onCommitDoc?.Invoke(res.Doc, $"Auto-stabilized corridor arbitrage ({res.FixesApplied} fix(es), Grade {res.AfterReport.Grade} {res.AfterReport.Score}%).");
                if (ActiveMode == CorridorVisualMode.Arbitrage) RenderCurrentMode();
            }
            return res;
        }

        private void RenderArbitrage()
        {
            var rows = TacSimCorridorArbitrageModel.ComputeCorridorArbitrage(_doc, _catalog.Goods);
            LastArbitrageStability = TacSimCorridorArbitrageModel.AuditArbitrageStability(_doc, _catalog.Goods);
            LastVoyageReport = TacSimCorridorVoyageModel.Simulate(
                _doc,
                _catalog.Goods,
                SelectedVoyageHullId,
                VoyageHoldFillPct,
                VoyageFuelCostMultiplier);
            LastTradeLoopReport = TacSimCorridorVoyageModel.PlanTradeLoops(LastVoyageReport);
            LastFleetTradeMatrix = TacSimCorridorVoyageModel.BuildFleetTradeAssignmentMatrix(
                _doc,
                _catalog.Goods,
                VoyageHoldFillPct,
                VoyageFuelCostMultiplier);
            int loops = LastArbitrageStability != null ? LastArbitrageStability.IntraPortLoopCount : 0;

            string stabTag = LastArbitrageStability != null
                ? $" | Stability {LastArbitrageStability.Grade} ({LastArbitrageStability.Score}%)"
                : string.Empty;
            _headerText.text = $"Cross-Port Trade Arbitrage Matrix  ({rows.Count} priced commodities | Hull: {LastVoyageReport.HullLabel}{stabTag})";
            string mismatchNote = LastVoyageReport.IncompatibleLegCount > 0
                ? $" | Hold mismatches: {LastVoyageReport.IncompatibleLegCount}"
                : string.Empty;
            string sensNote = $" | Fill {LastVoyageReport.HoldFillPct}% | Fuel {LastVoyageReport.FuelCostMultiplier:0.0}x | Profitable {LastVoyageReport.ProfitableLegCount}/{LastVoyageReport.Legs.Count} | Loops: {LastTradeLoopReport.RoundTripCount} RT, {LastTradeLoopReport.TriangularLoopCount} Tri (2-Way {LastTradeLoopReport.TwoWayBalanceScore}%)";
            _telemetryText.text = loops > 0
                ? $"WARNING: {loops} same-port arbitrage loop(s) detected! Check vendor ask/bid spreads.{mismatchNote}{sensNote}"
                : rows.Count > 0
                    ? $"Top Route: {rows[0].GoodLabel} ({rows[0].BuyVenue} -> {rows[0].SellVenue}) +{rows[0].FullHoldProfitCr} cr / {rows[0].HoldShipLabel}{mismatchNote}{sensNote}"
                    : "No overlapping vendor asks and bids in this corridor document.";

            int count = Math.Min(rows.Count, 8);
            EnsureTiles(count);
            ActiveTileCount = count;
            int cols = 2;
            int rCount = Math.Max(1, (count + 1) / 2);
            float w = 0.5f;
            float h = 1f / rCount;

            for (int i = 0; i < _tiles.Count; i++)
            {
                bool vis = i < count;
                _tiles[i].gameObject.SetActive(vis);
                if (!vis) continue;
                var r = rows[i];
                int col = i % cols;
                int row = i / cols;
                float y1 = 1f - row * h;
                float y0 = Math.Max(0f, y1 - h);
                SetRect(_tiles[i].GetComponent<RectTransform>(), new Vector2(col * w, y0), new Vector2((col + 1) * w, y1), new Vector2(4f, 4f), new Vector2(-4f, -4f));
                _tileKeys[i] = r.BuyPortId;
                _tileImages[i].color = r.IsSamePortLoop
                    ? new Color(0.46f, 0.14f, 0.16f)
                    : r.FullHoldProfitCr > 0 ? new Color(0.12f, 0.30f, 0.22f) : new Color(0.22f, 0.16f, 0.16f);
                string loopTag = r.IsSamePortLoop ? " [LOOP]" : string.Empty;
                _tileLabels[i].text = $"{r.GoodLabel}{loopTag}\n{r.BuyVenue} {r.AskPriceCr:0} -> {r.SellVenue} {r.BidPriceCr:0} (+{r.FullHoldProfitCr} cr)";
            }

            _detailText.text = "Click any commodity card to jump to its buy port.";
        }

        private void RenderClaims()
        {
            string portId = ResolveMiningSitePortId();
            if (string.IsNullOrEmpty(portId))
            {
                _headerText.text = "4x4 Mining Site Claim Block Heatmap";
                _telemetryText.text = "No mining site port found in this document.";
                _detailText.text = string.Empty;
                HideTiles();
                return;
            }

            var portDef = _doc["entries"][portId]["def"];
            var blocks = TacSimCorridorArbitrageModel.ExtractClaimBlocks(portDef);
            int openCnt = 0, comCnt = 0, heldCnt = 0;
            for (int i = 0; i < blocks.Count; i++)
            {
                if (blocks[i].Tenure == "held") heldCnt++;
                else if (blocks[i].Tenure == "commons") comCnt++;
                else openCnt++;
            }

            _headerText.text = $"4x4 Mining Site Claim Heatmap  ({portDef["site"].Str("name", portId)})";
            _telemetryText.text = $"Port: {portId}  |  Open: {openCnt}  |  Commons: {comCnt}  |  Held: {heldCnt}";

            EnsureTiles(blocks.Count);
            ActiveTileCount = blocks.Count;
            float w = 0.25f;
            float h = 0.25f;

            for (int i = 0; i < _tiles.Count; i++)
            {
                bool vis = i < blocks.Count;
                _tiles[i].gameObject.SetActive(vis);
                if (!vis) continue;
                var b = blocks[i];
                int col = i % 4;
                int row = i / 4;
                float y1 = 1f - row * h;
                float y0 = Math.Max(0f, y1 - h);
                SetRect(_tiles[i].GetComponent<RectTransform>(), new Vector2(col * w, y0), new Vector2((col + 1) * w, y1), new Vector2(3f, 3f), new Vector2(-3f, -3f));
                _tileKeys[i] = b.Id;
                _tileImages[i].color = b.Tenure == "held"
                    ? new Color(0.42f, 0.30f, 0.10f)
                    : b.Tenure == "commons" ? new Color(0.14f, 0.28f, 0.44f) : new Color(0.12f, 0.32f, 0.20f);
                _tileLabels[i].text = $"Block {b.Id}\n{b.Tenure} ({b.WorkedPct}%)";
            }

            _detailText.text = "Click any block A-P above to cycle tenure (open -> commons -> held) and stage to Workspace.";
        }

        private void BuildUi()
        {
            _headerText = CreateText(_root.transform, "Solar Corridor Studio", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.88f, 0.94f, 1f));
            SetRect(_headerText.rectTransform, new Vector2(0f, 1f), new Vector2(0.56f, 1f), new Vector2(0f, -24f), Vector2.zero);

            AddModeButton(_root.transform, "Map", 0.57f, 0.67f, () => SetMode(CorridorVisualMode.Map));
            AddModeButton(_root.transform, "Arbitrage", 0.68f, 0.79f, () => SetMode(CorridorVisualMode.Arbitrage));
            AddModeButton(_root.transform, "Claims A-P", 0.80f, 0.90f, () => SetMode(CorridorVisualMode.Claims));
            AddModeButton(_root.transform, "Form", 0.91f, 1.00f, () => _onSwitchToForm?.Invoke());

            var telBg = CreatePanel(_root.transform, "CorridorTelemetry", new Vector2(0f, 0.78f), new Vector2(1f, 1f), new Vector2(0f, 2f), new Vector2(0f, -28f), new Color(0.03f, 0.06f, 0.11f, 0.96f), TacSimUiTheme.ChromeKind.Input);
            _telemetryText = CreateText(telBg.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.76f, 0.92f, 0.96f));
            SetRect(_telemetryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 4f), new Vector2(-8f, -4f));

            var gridBg = CreatePanel(_root.transform, "CorridorGrid", new Vector2(0f, 0.14f), new Vector2(1f, 0.77f), Vector2.zero, Vector2.zero, new Color(0.02f, 0.05f, 0.09f, 0.98f), TacSimUiTheme.ChromeKind.Card);
            _gridArea = CreatePanel(gridBg.transform, "Tiles", Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -6f), Color.clear).transform;

            var detBg = CreatePanel(_root.transform, "CorridorDetail", new Vector2(0f, 0f), new Vector2(1f, 0.13f), Vector2.zero, Vector2.zero, new Color(0.04f, 0.07f, 0.12f, 0.95f), TacSimUiTheme.ChromeKind.Input);
            _detailText = CreateText(detBg.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.82f, 0.88f, 0.96f));
            SetRect(_detailText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 2f), new Vector2(-8f, -2f));
        }

        private void EnsureTiles(int needed)
        {
            while (_tiles.Count < needed)
            {
                int idx = _tiles.Count;
                var btn = CreateButton(_gridArea, string.Empty, new Color(0.10f, 0.18f, 0.28f), () => OnTileClicked(idx));
                var lbl = btn.GetComponentInChildren<Text>();
                if (lbl != null) lbl.fontSize = 10;
                _tiles.Add(btn);
                _tileImages.Add(btn.GetComponent<Image>());
                _tileLabels.Add(lbl);
                _tileKeys.Add(string.Empty);
            }
        }

        private void HideTiles()
        {
            ActiveTileCount = 0;
            for (int i = 0; i < _tiles.Count; i++) _tiles[i].gameObject.SetActive(false);
        }

        private void OnTileClicked(int idx)
        {
            if (idx < 0 || idx >= _tileKeys.Count) return;
            string key = _tileKeys[idx];
            if (ActiveMode == CorridorVisualMode.Claims)
                CycleClaimBlock(key);
            else
                _onSelectEntry?.Invoke(key);
        }

        private void AddModeButton(Transform parent, string label, float x0, float x1, Action onClick)
        {
            var btn = CreateButton(parent, label, new Color(0.16f, 0.24f, 0.34f), onClick);
            SetRect(btn.GetComponent<RectTransform>(), new Vector2(x0, 1f), new Vector2(x1, 1f), new Vector2(0f, -24f), Vector2.zero);
        }

        private static void SetRect(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            if (rt == null) return;
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = oMin;
            rt.offsetMax = oMax;
        }

        private static GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color bg, TacSimUiTheme.ChromeKind kind = TacSimUiTheme.ChromeKind.Panel)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            SetRect(rt, aMin, aMax, oMin, oMax);
            var img = go.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg, kind);
            return go;
        }

        private Text CreateText(Transform parent, string text, int size, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("Text");
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            var t = go.AddComponent<Text>();
            t.font = _font;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Overflow;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject("Btn_" + label);
            go.transform.SetParent(parent, false);
            go.AddComponent<RectTransform>();
            var img = go.AddComponent<Image>();
            var btn = go.AddComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: true, accent: false);
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            var txt = CreateText(go.transform, label, 11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.92f, 0.96f, 1f));
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 0f), new Vector2(-4f, 0f));
            return btn;
        }
    }
}
