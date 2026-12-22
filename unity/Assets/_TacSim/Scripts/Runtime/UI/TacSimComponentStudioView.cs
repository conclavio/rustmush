// Procedural UGUI Visual Component, Ballistics, Space Mount/Fit, Industry BOM,
// Workshop Tariff, Cab Template & Stowage Workbench mounted inside
// TacSimContentStudioModal's Components tab (Content Studio PR 6).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public sealed class TacSimComponentStudioView
    {
        private const int MaxBars = 8;

        private readonly GameObject _root;
        private readonly Font _font;
        private readonly Action<JsonNode, string> _onCommitDoc;
        private readonly Action<string> _onSelectEntry;

        private Text _headerText;
        private Button _duplicateEntryBtn;
        private Button _removeEntryBtn;
        private Text _telemetryText;
        private Text _chartTitleText;
        private Text _detailText;
        private Transform _chartArea;
        private readonly List<GameObject> _barRows = new List<GameObject>();
        private readonly List<Text> _barLabels = new List<Text>();
        private readonly List<RectTransform> _barFillRects = new List<RectTransform>();
        private readonly List<Image> _barFillImages = new List<Image>();
        private readonly List<Text> _barValues = new List<Text>();

        private Button _actionBtn1;
        private Button _actionBtn2;
        private Button _actionBtn3;
        private Button _actionBtn4;
        private Text _actionLbl1;
        private Text _actionLbl2;
        private Text _actionLbl3;
        private Text _actionLbl4;

        private JsonNode _doc;
        private string _entryId = string.Empty;
        private ContentStudioCatalog _catalog;
        private GunCatalog _guns;
        private IReadOnlyList<StudioUnitCatalogEntry> _hullUnits;
        private ComponentDocShape _shape = ComponentDocShape.Unknown;

        public GameObject Root => _root;
        public ComponentDocShape CurrentShape => _shape;
        public string TelemetryText => _telemetryText != null ? _telemetryText.text : string.Empty;
        public int ActiveBarCount { get; private set; }
        public StudioSupplyChainGraph LastSupplyChainGraph { get; private set; }
        public StudioSupplyChainBomReport LastSupplyChainBom { get; private set; }
        public StudioSupplyChainResilienceReport LastSupplyChainResilience { get; private set; }
        public TacSimSupplyChainModel.StudioCatalogEconomyNetworkReport LastCatalogEconomyNetwork { get; private set; }
        public StudioIndustryAuditReport LastIndustryAudit { get; private set; }
        public TacSimIndustryAuditModel.StudioSupplyBottleneckReport LastSupplyBottlenecks { get; private set; }
        public TacSimIndustryAuditModel.StudioIndustryPackReadinessReport LastIndustryPackReadiness { get; private set; }
        public StudioHullLayupAuditReport LastHullLayupAudit { get; private set; }
        public TacSimHullLayupAuditModel.StudioHullLayupReadinessReport LastHullLayupReadiness { get; private set; }
        public TacSimHullLayupAuditModel.StudioShipyardQueueReport LastShipyardQueue { get; private set; }
        public int ShipyardStandardSlipways { get; private set; } = 2;
        public int ShipyardHeavySlipways { get; private set; } = 1;
        public StudioSpaceFitAuditReport LastSpaceFitAudit { get; private set; }
        public TacSimSpaceFitAuditModel.StudioSpaceFitPackReadinessReport LastSpaceFitPackReadiness { get; private set; }
        public TacSimSpaceFitAuditModel.StudioCatalogSpaceOrdnanceSuiteReport LastCatalogSpaceOrdnanceSuite { get; private set; }
        public TacSimSpaceFitAuditModel.StudioSalvoInterceptionReport LastSalvoInterception { get; private set; }
        public int SalvoSimIncomingCount { get; private set; } = 2;
        public bool SalvoSimUseDecoy { get; private set; }
        public StudioSpaceMountBallisticsReport LastSpaceMountBallistics { get; private set; }
        public TacSimSpaceMountBallisticsModel.StudioSpaceMountPackReadinessReport LastSpaceMountPackReadiness { get; private set; }
        public StudioGroundWeaponAuditReport LastGroundWeaponAudit { get; private set; }
        public TacSimGroundWeaponAuditModel.StudioGroundWeaponPackReadinessReport LastGroundWeaponPackReadiness { get; private set; }
        public TacSimGroundWeaponAuditModel.StudioCatalogWeaponArsenalReport LastCatalogWeaponArsenal { get; private set; }
        public StudioSensorEwReport LastSensorEwReport { get; private set; }
        public TacSimSensorEwMatrixModel.StudioSensorEwPackReadinessReport LastSensorEwPackReadiness { get; private set; }
        public TacSimSensorEwMatrixModel.StudioCatalogSensorEwSuiteReport LastCatalogSensorEwSuite { get; private set; }
        public TacSimSensorEwMatrixModel.StudioSensorEnvelopeReport LastSensorEnvelope { get; private set; }
        public int SensorEnvelopeJamPods { get; private set; } = 1;
        public bool SensorEnvelopeHasFilter { get; private set; }
        public StudioGoodsAuditReport LastGoodsAudit { get; private set; }
        public TacSimGoodsAuditModel.StudioHoldCargoPlanReport LastHoldCargoPlan { get; private set; }
        public TacSimGoodsAuditModel.StudioGoodsValueChainReport LastGoodsValueChain { get; private set; }
        public TacSimGoodsAuditModel.StudioGoodsCatalogReadinessReport LastGoodsCatalogReadiness { get; private set; }
        public TacSimGoodsAuditModel.StudioGoodsEconomyDensityBenchmark LastGoodsEconomyDensity { get; private set; }
        public string CargoPlannerHullId { get; private set; } = "dray";
        public StudioWorkshopTariffAuditReport LastWorkshopAudit { get; private set; }
        public TacSimWorkshopCabAuditModel.StudioWorkshopTariffReadinessReport LastWorkshopReadiness { get; private set; }
        public TacSimWorkshopCabAuditModel.StudioFleetRefitBill LastFleetRefitEstimate { get; private set; }
        public StudioCabTemplatesAuditReport LastCabTemplatesAudit { get; private set; }
        public TacSimWorkshopCabAuditModel.StudioCabTemplatesReadinessReport LastCabTemplatesReadiness { get; private set; }
        public StudioResourceTableAuditReport LastResourceAudit { get; private set; }
        public TacSimResourceToolAuditModel.StudioResourceTableReadinessReport LastResourceTableReadiness { get; private set; }
        public StudioToolSortieReport LastToolSortieAudit { get; private set; }
        public TacSimResourceToolAuditModel.StudioMiningToolReadinessReport LastMiningToolReadiness { get; private set; }
        public TacSimResourceToolAuditModel.StudioMiningShiftReport LastMiningShift { get; private set; }
        public TacSimResourceToolAuditModel.StudioMiningToolBenchmarkReport LastMiningToolBenchmark { get; private set; }
        public TacSimResourceToolAuditModel.StudioCatalogFieldOpsSuiteReport LastCatalogFieldOpsSuite { get; private set; }
        public int MiningShiftHours { get; private set; } = 8;
        public double MiningShiftDistanceKm { get; private set; } = 2.0;
        public string MiningShiftRichness { get; private set; } = "fair";
        public StudioMindScriptAnalysis LastMindAnalysis { get; private set; }
        public TacSimMindScriptModel.StudioMindCallGraphAuditReport LastMindCallGraphAudit { get; private set; }
        public StudioGovernedHardwareReport LastHardwareReport { get; private set; }
        public TacSimHardwareRelayModel.StudioGovernedFabMonthReport LastGovernedFabMonth { get; private set; }
        public TacSimHardwareRelayModel.StudioGovernedHardwarePackReadinessReport LastGovernedHardwareReadiness { get; private set; }
        public TacSimHardwareRelayModel.StudioCatalogRelayHardwareEcosystemReport LastCatalogRelayHardwareEcosystem { get; private set; }
        public int HardwareFabUtilPct { get; private set; } = 100;
        public StudioHardwareRecipeReport LastHardwareRecipeReport { get; private set; }
        public StudioRaidersReport LastRaidersReport { get; private set; }
        public StudioRaiderBudgetReport LastRaiderBudget { get; private set; }
        public StudioRaiderCampaignCurveReport LastRaiderCampaignCurve { get; private set; }
        public StudioProvingScenariosReport LastScenariosReport { get; private set; }
        public StudioPicketCastReport LastPicketReport { get; private set; }
        public TacSimEncounterStudioModel.StudioPicketEngagementSimReport LastPicketEngagementSim { get; private set; }
        public string PicketSimTargetKey { get; private set; } = "raider";
        public StudioEncounterAuditReport LastEncounterAudit { get; private set; }
        public TacSimEncounterStudioModel.StudioEncounterSuiteReadinessReport LastEncounterSuiteReadiness { get; private set; }
        public TacSimEncounterStudioModel.StudioEncounterCatalogMatrixReport LastEncounterPortfolioMatrix { get; private set; }
        public StudioResolutionAnalysis LastResolutionAnalysis { get; private set; }
        public StudioAmmunitionAnalysis LastAmmunitionAnalysis { get; private set; }
        public StudioComputeCoreAnalysis LastComputeCoreAnalysis { get; private set; }
        public TacSimBallisticsPowerModel.StudioBallisticsPowerPackReadinessReport LastBallisticsPowerReadiness { get; private set; }
        public TacSimBallisticsPowerModel.StudioCatalogBallisticsPowerSuiteReport LastCatalogBallisticsPowerSuite { get; private set; }
        public StudioArenaReport LastArenaReport { get; private set; }
        public StudioArenaRouteAuditReport LastArenaRouteAudit { get; private set; }
        public StudioArenaMatchFairnessReport LastArenaMatchFairness { get; private set; }
        public TacSimArenaRouteAuditModel.StudioArenaReadinessReport LastArenaReadiness { get; private set; }
        public TacSimArenaRouteAuditModel.StudioArenaSuiteBenchmarkReport LastArenaSuiteBenchmark { get; private set; }
        public StudioRelayServiceReport LastRelayServiceReport { get; private set; }
        public StudioRelayServiceAuditReport LastRelayServiceAudit { get; private set; }
        public TacSimRelayConductModel.StudioRelayDailyThroughputReport LastRelayThroughput { get; private set; }
        public int RelaySimDailyMessages { get; private set; } = 100;
        public int RelaySimAvgBytes { get; private set; } = 1024;
        public int RelaySimPriorityPct { get; private set; } = 25;
        public StudioProvingConductReport LastProvingConductReport { get; private set; }
        public StudioProvingConductAuditReport LastProvingConductAudit { get; private set; }
        public TacSimRelayConductModel.StudioRelayConductSuiteReadinessReport LastRelayConductReadiness { get; private set; }
        public StudioMindEnvelopeReport LastMindEnvelopeReport { get; private set; }
        public StudioDoctrineManifestReport LastDoctrineManifestReport { get; private set; }
        public TacSimMindEnvelopeModel.StudioMindSuiteReadinessReport LastMindSuiteReadiness { get; private set; }
        public TacSimMindEnvelopeModel.StudioMindDoctrineFleetMatrixReport LastMindFleetMatrix { get; private set; }
        public StudioPowerPlantAnalysis LastPowerPlantAnalysis { get; private set; }
        public string CompareWeaponTargetId { get; private set; } = "tacsim.weapon.cannon_105";
        public double CompareWeaponTargetWidthM { get; private set; } = 3.5;
        public StudioWeaponComparisonReport LastWeaponComparison { get; private set; }
        public TacSimWeaponCompareModel.StudioWeaponThermalEnvelopeReport LastWeaponThermalEnvelope { get; private set; }

        public TacSimComponentStudioView(Transform parent, Font font, Action<JsonNode, string> onCommitDoc, Action<string> onSelectEntry = null)
        {
            _font = font;
            _onCommitDoc = onCommitDoc;
            _onSelectEntry = onSelectEntry;
            _root = CreatePanel(parent, "ComponentStudioView", Vector2.zero, Vector2.one, new Vector2(8f, 8f), new Vector2(-8f, -8f), Color.clear);
            BuildUi();
            _root.SetActive(false);
        }

        public void SetVisible(bool visible)
        {
            if (_root != null) _root.SetActive(visible);
        }

        public bool TriggerApplyWeaponPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId))
                return false;
            var updated = TacSimWeaponCompareModel.ApplyWeaponRolePreset(_doc, _entryId, presetId, _guns);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Applied weapon role preset '{presetId}' to {_entryId}.");
            return true;
        }

        public void SetCompareWeaponTarget(string targetId, double targetWidthM = 3.5)
        {
            CompareWeaponTargetId = string.IsNullOrWhiteSpace(targetId) ? "tacsim.weapon.cannon_105" : targetId.Trim();
            CompareWeaponTargetWidthM = targetWidthM > 0.1 ? targetWidthM : 3.5;
            if (_doc != null) Refresh(_doc, _entryId, _catalog, _guns, _hullUnits);
        }

        /// <summary>`guns` holds the staged packs too. Without it, only the server's packs and `doc` are laid.</summary>
        /// <param name="hullUnits">The server's units with the staged packs laid over them.</param>
        public void Refresh(
            JsonNode doc,
            string entryId,
            ContentStudioCatalog catalog,
            GunCatalog guns = null,
            IReadOnlyList<StudioUnitCatalogEntry> hullUnits = null)
        {
            _doc = doc;
            _entryId = entryId ?? string.Empty;
            _catalog = catalog ?? ContentStudioCatalog.Empty();
            _guns = guns ?? TacSimGunCatalogModel.ForStudio(_catalog, new[] { doc });
            _hullUnits = hullUnits ?? _catalog.Units;
            _shape = TacSimContentStudioModel.DetectComponentDocShape(doc);

            var bars = new List<(string label, float pct, string value, Color color)>();
            if (_doc == null || !_doc.IsObject)
            {
                if (_headerText != null) _headerText.text = "Select a component, space mount/fit, recipe, tariff, or goods pack.";
                if (_telemetryText != null) _telemetryText.text = string.Empty;
                if (_detailText != null) _detailText.text = string.Empty;
                UpdateLifecycleButtons();
                RenderBars(bars);
                return;
            }

            switch (_shape)
            {
                case ComponentDocShape.RulesPack:
                    RenderRulesPack(bars);
                    break;
                case ComponentDocShape.GoodsTable:
                    RenderGoodsTable(bars);
                    break;
                case ComponentDocShape.WorkshopTariff:
                    RenderWorkshopTariff(bars);
                    break;
                case ComponentDocShape.CabTemplates:
                    RenderCabTemplates(bars);
                    break;
                case ComponentDocShape.ToolDef:
                    RenderToolDef(bars);
                    break;
                case ComponentDocShape.ResourceTable:
                    RenderResourceTable(bars);
                    break;
                case ComponentDocShape.MindScript:
                    RenderMindScript(bars);
                    break;
                case ComponentDocShape.RaidersTable:
                    RenderRaidersTable(bars);
                    break;
                case ComponentDocShape.ProvingScenarios:
                    RenderProvingScenarios(bars);
                    break;
                case ComponentDocShape.PicketCast:
                    RenderPicketCast(bars);
                    break;
                case ComponentDocShape.RelayService:
                    RenderRelayService(bars);
                    break;
                case ComponentDocShape.ProvingConduct:
                    RenderProvingConduct(bars);
                    break;
                case ComponentDocShape.MindEnvelope:
                    RenderMindEnvelope(bars);
                    break;
                case ComponentDocShape.MindManifest:
                    RenderMindManifest(bars);
                    break;
                default:
                    if (_headerText != null) _headerText.text = "Component Document";
                    if (_telemetryText != null) _telemetryText.text = "Use Raw JSON to inspect this document shape.";
                    if (_detailText != null) _detailText.text = string.Empty;
                    SetActionLabels("Action 1", "Action 2", "Action 3", "Action 4");
                    break;
            }

            UpdateLifecycleButtons();
            RenderBars(bars);
        }

        public void TriggerAction(int slot)
        {
            if (_doc == null || !_doc.IsObject) return;

            if (_shape == ComponentDocShape.RaidersTable)
            {
                if (slot == 1) { TriggerRepairRaiders(); return; }
                if (slot == 2) { TriggerAddRaiderWavePreset("scout_probe"); return; }
                if (slot == 3) { TriggerAddRaiderWavePreset("armored_picket"); return; }
                if (slot == 4) { TriggerAddRaiderWavePreset("heavy_siege_line"); return; }
            }
            if (_shape == ComponentDocShape.ProvingScenarios)
            {
                if (slot == 1) { TriggerRepairProvingScenarios(); return; }
                if (slot == 2) { TriggerAddProvingFormationPreset("line_abreast"); return; }
                if (slot == 3) { TriggerAddProvingFormationPreset("echelon_flank"); return; }
                if (slot == 4) { TriggerAddProvingFormationPreset("ridge_hold"); return; }
            }
            if (_shape == ComponentDocShape.PicketCast)
            {
                if (slot == 1) { TriggerAlignPicketIntercept(); return; }
                if (slot == 2) { TriggerApplyPicketEngagementPreset("close_patrol"); return; }
                if (slot == 3) { TriggerApplyPicketEngagementPreset("long_intercept"); return; }
                if (slot == 4) { TriggerApplyPicketEngagementPreset("escort_screen"); return; }
            }
            if (_shape == ComponentDocShape.RelayService)
            {
                if (slot == 1) { TriggerRepairRelayServiceSla(); return; }
                if (slot == 2) { TriggerApplyRelayServicePreset("exchange_standard"); return; }
                if (slot == 3) { TriggerApplyRelayServicePreset("priority_express"); return; }
                if (slot == 4) { TriggerApplyRelayServicePreset("high_traffic_clearing"); return; }
            }
            if (_shape == ComponentDocShape.ProvingConduct)
            {
                if (slot == 1) { TriggerRepairProvingConduct(); return; }
                if (slot == 2) { TriggerApplyProvingConductPreset("standard_convoy"); return; }
                if (slot == 3) { TriggerApplyProvingConductPreset("heavy_escort"); return; }
                if (slot == 4) { TriggerApplyProvingConductPreset("contested_corridor"); return; }
            }
            if (_shape == ComponentDocShape.ToolDef)
            {
                if (slot == 1) { TriggerNormalizeToolParams(); return; }
                string roleKind = LastToolSortieAudit != null ? LastToolSortieAudit.RoleKind : "drill";
                string presetId = roleKind == "battery"
                    ? (slot == 2 ? "battery_mk1_pack" : slot == 3 ? "battery_rapid_bay" : "battery_long_haul")
                    : roleKind == "scanner"
                        ? (slot == 2 ? "scanner_mk1_mast" : slot == 3 ? "scanner_wide_sweep" : "scanner_quiet_probe")
                        : (slot == 2 ? "drill_mk1_core" : slot == 3 ? "drill_fast_auger" : "drill_deep_bore");
                TriggerApplyMiningToolPreset(presetId);
                return;
            }
            if (_shape == ComponentDocShape.ResourceTable)
            {
                if (slot == 1) { TriggerNormalizeResourceCodes(); return; }
                if (slot == 2) { TriggerStampResourcePreset("raw_ore"); return; }
                if (slot == 3) { TriggerStampResourcePreset("refined_alloy"); return; }
                if (slot == 4) { TriggerStampResourcePreset("operational_spares"); return; }
            }

            if (_shape == ComponentDocShape.MindScript)
            {
                string tmpl = slot == 1 ? "picket" : slot == 2 ? "escort" : slot == 3 ? "miner" : slot == 4 ? "flanker" : string.Empty;
                if (!string.IsNullOrEmpty(tmpl))
                    TriggerApplyMindTemplate(tmpl);
                return;
            }
            if (_shape == ComponentDocShape.MindEnvelope)
            {
                if (slot == 1) { TriggerClampAndSyncEnvelope(); return; }
                if (slot == 2) { TriggerGenerateEnvelopePosturePreset("aggressive"); return; }
                if (slot == 3) { TriggerGenerateEnvelopePosturePreset("balanced"); return; }
                if (slot == 4) { TriggerGenerateEnvelopePosturePreset("defensive"); return; }
            }

            if (_shape == ComponentDocShape.RulesPack && _doc["entries"].IsObject && !string.IsNullOrEmpty(_entryId))
            {
                var entry = _doc["entries"][_entryId];
                if (!entry.IsObject) return;
                string kind = entry.Str("kind", string.Empty);
                if (kind == "weapon")
                {
                    if (slot == 1) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AddWeaponBand(_doc, _entryId), $"Added weapon range band to {_entryId}.");
                    else if (slot == 2) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustWeaponCycleMs(_doc, _entryId, -1000L), $"Reduced cycle_ms on {_entryId}.");
                    else if (slot == 3) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustWeaponCycleMs(_doc, _entryId, 1000L), $"Increased cycle_ms on {_entryId}.");
                    else if (slot == 4)
                    {
                        var def = entry["def"].Clone();
                        def["heat_per_shot"] = JsonNode.FromLong(def.Long("heat_per_shot", 0L) + 5L);
                        _onCommitDoc?.Invoke(TacSimContentStudioModel.UpdateRulesPackEntryDef(_doc, _entryId, def), $"Adjusted heat_per_shot on {_entryId}.");
                    }
                    return;
                }
                if (kind == "recipe")
                {
                    string defaultGood = _catalog.Goods.Count > 0 ? _catalog.Goods[0].Id : "structural_alloys";
                    if (slot == 1) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AddRecipeLine(_doc, _entryId, "inputs", defaultGood, 1), $"Added BOM input {defaultGood} to {_entryId}.");
                    else if (slot == 2) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AddRecipeLine(_doc, _entryId, "outputs", defaultGood, 1), $"Added BOM output {defaultGood} to {_entryId}.");
                    else if (slot == 3) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustRecipeWorkUnits(_doc, _entryId, -1), $"Reduced work_units on {_entryId}.");
                    else if (slot == 4) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustRecipeWorkUnits(_doc, _entryId, 1), $"Increased work_units on {_entryId}.");
                    return;
                }
                if (kind == "space_fit")
                {
                    var existingMountIds = new List<string>();
                    var existingMounts = entry["def"]["mounts"].AsArray();
                    if (existingMounts != null)
                    {
                        for (int i = 0; i < existingMounts.Count; i++)
                            if (existingMounts[i].IsObject) existingMountIds.Add(existingMounts[i].Str("id", string.Empty));
                    }
                    if (slot == 1) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AddSpaceFitMount(_doc, _entryId, TacSimComponentStudioModel.NextUniqueMountId(existingMountIds, "pdc"), "tacsim.space_mount.rotary_pd", 2000), $"Mounted rotary PD on {_entryId}.");
                    else if (slot == 2) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AddSpaceFitMount(_doc, _entryId, TacSimComponentStudioModel.NextUniqueMountId(existingMountIds, "laser"), "tacsim.space_mount.turret_laser", 0, new[] { "offence", "defence" }, "offence"), $"Mounted turret laser on {_entryId}.");
                    else if (slot == 3) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustSpaceFitDecoys(_doc, _entryId, 2), $"Increased decoys on {_entryId}.");
                    else if (slot == 4) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustSpaceFitDecoys(_doc, _entryId, -1), $"Reduced decoys on {_entryId}.");
                    return;
                }
                if (kind == "arena")
                {
                    if (slot == 1) _onCommitDoc?.Invoke(TacSimArenaStudioModel.MirrorRedToBlueSpawns(_doc), $"Mirrored Red team spawns onto Blue team in {_entryId}.");
                    else if (slot == 2) TriggerHealArenaGraphAndSpawns();
                    else if (slot == 3) TriggerApplyArenaScenarioPreset("symmetric_crossroads");
                    else if (slot == 4) TriggerApplyArenaScenarioPreset("twin_ridge_corridor");
                    return;
                }
                if (kind == "hardware_catalogue")
                {
                    if (slot == 1) { TriggerRepairGovernedHardware(); return; }
                    string preset = slot == 2 ? "concord_standard" : slot == 3 ? "wartime_surge" : slot == 4 ? "frontier_ration" : string.Empty;
                    if (!string.IsNullOrEmpty(preset)) TriggerApplyGovernedHardwarePreset(preset);
                    return;
                }
                if (kind == "hardware_recipe")
                {
                    if (slot == 1) { TriggerRepairGovernedHardware(); return; }
                    string preset = slot == 2 ? "integrate" : slot == 3 ? "refit" : slot == 4 ? "ungovern" : string.Empty;
                    if (!string.IsNullOrEmpty(preset)) TriggerApplyHardwareRecipePreset(preset);
                    return;
                }
                if (kind == "resolution")
                {
                    if (slot == 1) { TriggerNormalizeResolutionCurve(); return; }
                    string preset = slot == 2 ? "stock_direct_fire" : slot == 3 ? "precision_optics" : slot == 4 ? "suppression_heavy" : string.Empty;
                    if (!string.IsNullOrEmpty(preset)) TriggerApplyResolutionPreset(preset);
                    return;
                }
                if (kind == "ammunition")
                {
                    string preset = slot == 1 ? "ap_30" : slot == 2 ? "he_105" : slot == 3 ? "laser_charge" : slot == 4 ? "missile_round" : string.Empty;
                    if (!string.IsNullOrEmpty(preset)) TriggerApplyAmmunitionPreset(preset);
                    return;
                }
                if (kind == "core")
                {
                    string preset = slot == 1 ? "doctrine" : slot == 2 ? "line" : slot == 3 ? "command" : slot == 4 ? "command_ungoverned" : string.Empty;
                    if (!string.IsNullOrEmpty(preset)) TriggerApplyComputeCorePreset(preset);
                    return;
                }
                if (kind == "plant")
                {
                    if (slot == 1) { TriggerNormalizePowerPlant(); return; }
                    string preset = slot == 2 ? "light_mk1" : slot == 3 ? "vehicle_mk1" : slot == 4 ? "hauler_mk1" : string.Empty;
                    if (!string.IsNullOrEmpty(preset)) TriggerApplyPowerPlantPreset(preset);
                    return;
                }
                if (kind == "sensor")
                {
                    string preset = slot == 1 ? "visual_mk1" : slot == 2 ? "thermal_mk1" : slot == 3 ? "ecm_mk1" : slot == 4 ? "eccm_mk1" : string.Empty;
                    if (!string.IsNullOrEmpty(preset)) TriggerApplySensorEwPreset(preset);
                    return;
                }
                if (kind == "space_mount")
                {
                    string preset = slot == 1 ? "twin_tubes" : slot == 2 ? "turret_laser" : slot == 3 ? "spinal_gun" : slot == 4 ? "rotary_pd" : string.Empty;
                    if (!string.IsNullOrEmpty(preset)) TriggerApplySpaceMountPreset(preset);
                    return;
                }
                if (slot == 1) TriggerDuplicateActiveEntry();
                else if (slot == 2) TriggerRemoveActiveEntry();
            }
            else if (_shape == ComponentDocShape.GoodsTable && !string.IsNullOrEmpty(_entryId))
            {
                if (slot == 1 || slot == 2)
                {
                    double mult = slot == 1 ? 1.1 : 0.9;
                    var next = TacSimContentStudioModel.UpdateGoodRow(_doc, _entryId, row =>
                    {
                        double cur = row.Double("reference_major", 100.0);
                        row["reference_major"] = JsonNode.FromDouble(Math.Max(1.0, Math.Round(cur * mult)));
                    });
                    _onCommitDoc?.Invoke(next, $"Adjusted reference price for {_entryId}.");
                }
                else if (slot == 3 || slot == 4)
                {
                    double delta = slot == 3 ? 100.0 : -100.0;
                    var next = TacSimContentStudioModel.UpdateGoodRow(_doc, _entryId, row =>
                    {
                        if (!row["measures"].IsObject) row["measures"] = JsonNode.NewObject();
                        double cur = row["measures"].Double("si.mass_kg", 1000.0);
                        row["measures"]["si.mass_kg"] = JsonNode.FromDouble(Math.Max(10.0, cur + delta));
                    });
                    _onCommitDoc?.Invoke(next, $"Adjusted mass_kg for {_entryId}.");
                }
            }
            else if (_shape == ComponentDocShape.WorkshopTariff)
            {
                if (slot == 1) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustWorkshopTariffField(_doc, "labor_cost_replace_component", 5000L, 1000L), "Increased refit labor tariff by 50 cr.");
                else if (slot == 2) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustWorkshopTariffField(_doc, "labor_cost_replace_component", -5000L, 1000L), "Reduced refit labor tariff by 50 cr.");
                else if (slot == 3) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustWorkshopTariffField(_doc, "cost_per_structural_point_repair", 25L, 10L), "Increased structural repair tariff by 0.25 cr/pt.");
                else if (slot == 4) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustWorkshopTariffField(_doc, "max_multiplier_permille", 100L, 1000L), "Increased max tariff multiplier by 0.1x.");
            }
            else if (_shape == ComponentDocShape.CabTemplates && !string.IsNullOrEmpty(_entryId))
            {
                if (slot == 1) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustCabTemplateLogistics(_doc, _entryId, "berths", 1L, 1L), $"Increased berths on {_entryId}.");
                else if (slot == 2) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustCabTemplateLogistics(_doc, _entryId, "berths", -1L, 1L), $"Reduced berths on {_entryId}.");
                else if (slot == 3) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustCabTemplateLogistics(_doc, _entryId, "payload_ceiling_kg", 50L, 50L), $"Increased payload ceiling on {_entryId}.");
                else if (slot == 4) _onCommitDoc?.Invoke(TacSimComponentStudioModel.AdjustCabTemplateLogistics(_doc, _entryId, "payload_ceiling_kg", -50L, 50L), $"Reduced payload ceiling on {_entryId}.");
            }
            else if (_shape == ComponentDocShape.MindEnvelope && slot == 1)
            {
                TriggerClampAndSyncEnvelope();
            }
            else if (_shape == ComponentDocShape.MindManifest)
            {
                if (slot == 1) TriggerRepairDoctrineManifest();
                else if (slot == 2) TriggerApplyDoctrineManifestClassPreset("class_1_doctrine");
                else if (slot == 3) TriggerApplyDoctrineManifestClassPreset("class_2_line");
                else if (slot == 4) TriggerApplyDoctrineManifestClassPreset("class_3_command");
            }
        }

        private void RenderRulesPack(List<(string label, float pct, string value, Color color)> bars)
        {
            if (!_doc["entries"].IsObject) return;
            var entry = !string.IsNullOrEmpty(_entryId) ? _doc["entries"][_entryId] : null;
            if (entry == null || !entry.IsObject)
            {
                foreach (var kv in _doc["entries"].AsObject())
                {
                    _entryId = kv.Key;
                    entry = kv.Value;
                    break;
                }
            }
            if (entry == null || !entry.IsObject)
            {
                string manifestId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", string.Empty) : string.Empty;
                if (manifestId.IndexOf("industry", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    manifestId.IndexOf("recipe", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    manifestId.IndexOf("manufacture", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    LastIndustryPackReadiness = TacSimIndustryAuditModel.AnalyzePackReadiness(_doc, _catalog?.Goods);
                    LastIndustryAudit = LastIndustryPackReadiness.Audit;
                    LastSupplyChainGraph = LastIndustryPackReadiness.Supply;
                    LastSupplyChainResilience = TacSimSupplyChainModel.AuditResilience(LastSupplyChainGraph);
                    LastSupplyBottlenecks = LastIndustryPackReadiness.Bottlenecks;
                }
                return;
            }

            string kind = entry.Str("kind", "entry");
            var def = entry["def"];
            string label = def.Str("label", _entryId);
            _headerText.text = $"{label} ({_entryId})  [{kind}]";

            if (kind == "weapon")
            {
                var bal = TacSimContentStudioModel.ComputeWeaponBallistics(def);
                double heatMin = TacSimComponentStudioModel.ComputeWeaponHeatPerMinute(def);
                var guns = _guns;
                var wAudit = TacSimGroundWeaponAuditModel.Analyze(def, _entryId, guns);
                LastGroundWeaponAudit = wAudit;
                LastGroundWeaponPackReadiness = TacSimGroundWeaponAuditModel.AnalyzePackReadiness(_doc, null, guns);
                string activeWeaponPackId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_weapons") : "active_weapons";
                LastCatalogWeaponArsenal = TacSimGroundWeaponAuditModel.AuditCatalogWeaponArsenal(new[]
                {
                    new TacSimGroundWeaponAuditModel.StudioGroundWeaponCatalogPackInput
                    {
                        PackId = string.IsNullOrEmpty(activeWeaponPackId) ? "active_weapons" : activeWeaponPackId,
                        Doc = _doc,
                    },
                }, null, guns);
                LastWeaponComparison = TacSimWeaponCompareModel.CompareWeaponDefs(
                    def,
                    def.Str("label", _entryId),
                    CompareWeaponTargetId,
                    _doc,
                    CompareWeaponTargetWidthM);
                LastWeaponThermalEnvelope = TacSimWeaponCompareModel.AnalyzeThermalEnvelope(
                    def,
                    CompareWeaponTargetWidthM,
                    _entryId,
                    guns);
                string loadPart = wAudit.SustainedFireMin.HasValue ? $"  |  Load: {wAudit.SustainedFireMin.Value:0.#} min" : string.Empty;
                string arsenalPart = LastGroundWeaponPackReadiness != null && LastGroundWeaponPackReadiness.IsWeaponPack
                    ? $"  |  Arsenal: Grade {LastGroundWeaponPackReadiness.Grade} ({LastGroundWeaponPackReadiness.ReadinessScore}%, {LastGroundWeaponPackReadiness.WeaponCount} wpn)"
                    : string.Empty;
                string cmpPart = LastWeaponComparison != null
                    ? $"\nCompare vs {LastWeaponComparison.RightLabel}: Hit@1km {LastWeaponComparison.LeftHit1000}% vs {LastWeaponComparison.RightHit1000}%  |  Range {LastWeaponComparison.LeftMaxRangeM}m vs {LastWeaponComparison.RightMaxRangeM}m"
                    : string.Empty;
                string thermalPart = LastWeaponThermalEnvelope != null
                    ? $"\nFirst Minute From Cold: {LastWeaponThermalEnvelope.ThermalDutyCyclePct.ToString("0.#", CultureInfo.InvariantCulture)}% ({LastWeaponThermalEnvelope.SustainedRoundsPerMin}/{LastWeaponThermalEnvelope.TheoreticalRoundsPerMin} rds/min, {LastWeaponThermalEnvelope.OverheatLockoutsPerMin} lockouts, ceiling {LastWeaponThermalEnvelope.HeatCeiling:0.#} cooling {LastWeaponThermalEnvelope.HeatDissipationPerS:0.#}/s on {LastWeaponThermalEnvelope.HeatBudgetUnitId})  |  Eff: {LastWeaponThermalEnvelope.CompositeEffectiveHitsPerMin.ToString("0.#", CultureInfo.InvariantCulture)} hits/min  |  Peer: {LastWeaponThermalEnvelope.ClosestBenchmarkId} ({LastWeaponThermalEnvelope.ThroughputRatioVsPeerPct.ToString("0.#", CultureInfo.InvariantCulture)}%)  |  Grade {LastWeaponThermalEnvelope.BalanceGrade} ({LastWeaponThermalEnvelope.BalanceScore}%)"
                    : string.Empty;
                _telemetryText.text =
                    $"Delivery: {def.Str("delivery", "direct")}  |  Max Range: {bal.MaxRangeM:0.#} m ({wAudit.ArenaDiagonalPct}% arena)  |  RoF: {bal.RoundsPerMinute:0.#} rds/min  |  Heat: {heatMin:0.#}/min\n" +
                    $"Ammo: {def.Str("ammunition", "none")}  |  Cycle: {def.Long("cycle_ms", 6000)} ms ({wAudit.EngagedPulsesPerCycle:0.#} pulses){loadPart}  |  Health: {wAudit.HealthScore}%{arsenalPart}" +
                    cmpPart + thermalPart + $"\n{LastCatalogWeaponArsenal.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
                _chartTitleText.text = "WEAPON 1-SIGMA DISPERSION & HIT PROBABILITY BY RANGE BAND";
                double maxDisp = 1.0;
                for (int i = 0; i < bal.Bands.Count; i++)
                    if (bal.Bands[i].DispersionRadiusM > maxDisp) maxDisp = bal.Bands[i].DispersionRadiusM;
                for (int i = 0; i < bal.Bands.Count && i < MaxBars; i++)
                {
                    var b = bal.Bands[i];
                    int hitPct = TacSimComponentStudioModel.ComputeCircularHitProbPct(b.DispersionRadiusM);
                    float ratio = (float)(b.DispersionRadiusM / maxDisp);
                    bars.Add(($"Band {b.BandIndex} ({b.MaxRangeM:0}m)", ratio, $"1s={b.DispersionRadiusM:0.##}m | {hitPct}% hit | {b.FlightTimeS:0.##}s", new Color(0.28f, 0.62f, 0.94f)));
                }
                _detailText.text = wAudit.Findings.Count > 0
                    ? $"{wAudit.Findings[0].Code}: {wAudit.Findings[0].Message}"
                    : def.Str("note", "Use the action buttons below to append range bands or tune cycle time and heat.");
                SetActionLabels("Add Band", "Cycle -1s", "Cycle +1s", "Heat +5");
            }
            else if (kind == "sensor")
            {
                var prof = TacSimComponentStudioModel.ComputeSensorProfile(def);
                var ew = TacSimSensorEwMatrixModel.Analyze(def);
                LastSensorEwReport = ew;
                var ewPack = TacSimSensorEwMatrixModel.AnalyzePackReadiness(_doc);
                LastSensorEwPackReadiness = ewPack;
                string activeSensorPackId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_sensors") : "active_sensors";
                LastCatalogSensorEwSuite = TacSimSensorEwMatrixModel.AuditCatalogSensorEwSuite(new[]
                {
                    new TacSimSensorEwMatrixModel.StudioSensorEwCatalogPackInput
                    {
                        PackId = string.IsNullOrEmpty(activeSensorPackId) ? "active_sensors" : activeSensorPackId,
                        Doc = _doc,
                    },
                });
                var env = TacSimSensorEwMatrixModel.SimulateDetectionEnvelope(def, SensorEnvelopeJamPods, SensorEnvelopeHasFilter);
                LastSensorEnvelope = env;
                string envTag = $"  |  Envelope ({env.JamPodCount}x{(env.HasFilter ? "+Filter" : "")}): budget {env.AttenuationBudget}, {env.PiercedCoverCount}/6 cover  |  EW Readiness: Grade {ewPack.Grade} ({ewPack.ReadinessScore}%)";
                if (prof.IsJammer)
                {
                    _telemetryText.text = $"Jamming Bubble: {prof.JammingRadiusM} m radius  |  Attenuation +{prof.JammingAttenuation}  |  Signature {prof.JammingSignaturePct}%\nVs Mk1 Sight: {ew.ClearRangeM}m -> {ew.JammedOnePodRangeM}m jammed ({ew.BurnThroughOnePodRangeM}m filtered){envTag}\n{LastCatalogSensorEwSuite.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
                    _chartTitleText.text = "JAMMING ATTENUATION & SIGNATURE REDUCTION";
                    bars.Add(("Bubble Radius", Math.Min(1f, prof.JammingRadiusM / 120f), $"{prof.JammingRadiusM} m", new Color(0.84f, 0.44f, 0.24f)));
                    bars.Add(("Attenuation", Math.Min(1f, prof.JammingAttenuation / 60f), $"+{prof.JammingAttenuation}", new Color(0.86f, 0.64f, 0.22f)));
                    bars.Add(("Signature", Math.Min(1f, prof.JammingSignaturePct / 100f), $"{prof.JammingSignaturePct}%", new Color(0.26f, 0.72f, 0.46f)));
                }
                else
                {
                    _telemetryText.text = $"Sight Max Range: {prof.MaxRangeM} m  |  Share: {prof.ShareRangeM} m  |  Max Attenuation: {prof.MaxAttenuation}  |  Classify: {prof.ClassifyAfterS:0.#} s\nCounter-Detection: {ew.ClearRangeM}m clear -> {ew.JammedOnePodRangeM}m jammed -> {ew.BurnThroughOnePodRangeM}m filtered{envTag}\n{LastCatalogSensorEwSuite.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
                    _chartTitleText.text = "TERRAIN DETECTION RANGE PROFILE (MOVING / STOPPED)";
                    for (int i = 0; i < prof.TerrainPoints.Count && i < MaxBars; i++)
                    {
                        var tp = prof.TerrainPoints[i];
                        float ratio = prof.MaxRangeM > 0 ? (float)tp.StoppedRangeM / prof.MaxRangeM : 0f;
                        bars.Add((tp.Terrain, ratio, $"{tp.MovingRangeM}m / {tp.StoppedRangeM}m", new Color(0.28f, 0.74f, 0.68f)));
                    }
                }
                _detailText.text = ew.Findings.Count > 0
                    ? $"{ew.Findings[0].Code}: {ew.Findings[0].Message} | {ewPack.NextPriorityAction}"
                    : !string.IsNullOrEmpty(ewPack.NextPriorityAction)
                        ? $"{ewPack.NextPriorityAction} | {def.Str("note", string.Empty)}"
                        : def.Str("note", string.Empty);
                SetActionLabels("Visual Mk1", "Thermal Mk1", "Jammer Mk1", "Filter Mk1");
            }
            else if (kind == "space_mount")
            {
                var ms = TacSimComponentStudioModel.ParseSpaceMountSummary(def);
                var mb = TacSimSpaceMountBallisticsModel.Analyze(def);
                LastSpaceMountBallistics = mb;
                var mp = TacSimSpaceMountBallisticsModel.AnalyzePackReadiness(_doc);
                LastSpaceMountPackReadiness = mp;
                string activeMountPackId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_space_mounts") : "active_space_mounts";
                LastCatalogSpaceOrdnanceSuite = TacSimSpaceFitAuditModel.AuditCatalogSpaceOrdnanceSuite(new[]
                {
                    new TacSimSpaceFitAuditModel.StudioSpaceOrdnanceCatalogPackInput
                    {
                        PackId = string.IsNullOrEmpty(activeMountPackId) ? "active_space_mounts" : activeMountPackId,
                        Doc = _doc,
                    },
                }, _guns);
                _telemetryText.text =
                    $"{ms.Headline}  |  Sustained: {mb.SustainedDpm} dmg/min  |  Max: {mb.MaxRangeKm:0.#} km  |  Ordnance Readiness: Grade {mp.Grade} ({mp.ReadinessScore}%) ({mp.FamilyCoveragePct}% fam)\n" +
                    $"{ms.Secondary}\n{LastCatalogSpaceOrdnanceSuite.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
                _chartTitleText.text = $"SPACE MOUNT ENVELOPE: {ms.FamilyKind}";
                for (int i = 0; i < mb.Envelope.Count && bars.Count < MaxBars; i++)
                {
                    var pt = mb.Envelope[i];
                    bars.Add((pt.Label, 0.78f, pt.MetricValue, new Color(0.56f, 0.44f, 0.92f)));
                }
                if (bars.Count == 0)
                    bars.Add((ms.FamilyKind, 0.85f, ms.Headline, new Color(0.56f, 0.44f, 0.92f)));
                _detailText.text = mb.Findings.Count > 0
                    ? $"{mb.Findings[0].Code}: {mb.Findings[0].Message} | {mp.NextPriorityAction}"
                    : !string.IsNullOrEmpty(mp.NextPriorityAction)
                        ? $"{mp.NextPriorityAction} | {def.Str("note", string.Empty)}"
                        : def.Str("note", string.Empty);
                SetActionLabels("Twin Tubes", "Turret Laser", "Spinal Gun", "Rotary PD");
            }
            else if (kind == "space_fit")
            {
                var mounts = def["mounts"].AsArray();
                int mCount = mounts != null ? mounts.Count : 0;
                var fitAudit = TacSimSpaceFitAuditModel.Analyze(def, _guns);
                LastSpaceFitAudit = fitAudit;
                var packReadiness = TacSimSpaceFitAuditModel.AnalyzePackReadiness(_doc, _catalog?.Units, _guns);
                LastSpaceFitPackReadiness = packReadiness;
                string activeFitPackId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_space_fits") : "active_space_fits";
                LastCatalogSpaceOrdnanceSuite = TacSimSpaceFitAuditModel.AuditCatalogSpaceOrdnanceSuite(new[]
                {
                    new TacSimSpaceFitAuditModel.StudioSpaceOrdnanceCatalogPackInput
                    {
                        PackId = string.IsNullOrEmpty(activeFitPackId) ? "active_space_fits" : activeFitPackId,
                        Doc = _doc,
                    },
                }, _guns);
                var salvoSim = TacSimSpaceFitAuditModel.SimulateSalvoInterception(def, SalvoSimIncomingCount, SalvoSimUseDecoy, _guns);
                LastSalvoInterception = salvoSim;
                _telemetryText.text =
                    $"Hull: {def.Str("unit", "unknown")}  |  Model: {def.Str("pixel_model", "none")}  |  Decoys: {def.Int("decoys", 0)}  |  Hardpoints: {mCount}  |  Fleet Readiness: Grade {packReadiness.Grade} ({packReadiness.ReadinessScore}%) ({packReadiness.FleetCoveragePct}% cov)\n" +
                    $"Screen: {fitAudit.ScreenRating} ({fitAudit.ScreenCapacity:0.#} torp/salvo)  |  RCS Damp: {fitAudit.TransDampPct}%/{fitAudit.AttitudeDampPct}%/{fitAudit.RollDampPct}%  |  Readiness {fitAudit.ReadinessScore}%  |  Salvo ({salvoSim.IncomingTorpedoes}t): {salvoSim.Leakers} leaker(s) ({salvoSim.Verdict})\n{LastCatalogSpaceOrdnanceSuite.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
                _chartTitleText.text = "SPACE FIT HARDPOINT LOADOUT";
                if (mounts != null)
                {
                    for (int i = 0; i < mounts.Count && i < MaxBars; i++)
                    {
                        var m = mounts[i];
                        string mag = m.ContainsKey("magazine") ? $"mag {m.Int("magazine", 0)}" : m.Str("mode", "beam");
                        bars.Add((m.Str("id", $"m{i}"), 0.75f, $"{m.Str("mount", string.Empty)} ({mag})", new Color(0.32f, 0.68f, 0.88f)));
                    }
                }
                _detailText.text = !string.IsNullOrEmpty(packReadiness.NextPriorityAction)
                    ? $"{packReadiness.NextPriorityAction} | {def.Str("note", string.Empty)}"
                    : def.Str("note", "Add hardpoints or tune decoy countermeasures below.");
                SetActionLabels("Add PD", "Add Laser", "Decoys +2", "Decoys -1");
            }
            else if (kind == "recipe")
            {
                var econ = TacSimComponentStudioModel.ComputeRecipeEconomics(def, _catalog.Goods);
                _telemetryText.text =
                    $"Input Cost: {econ.InputCostCr:0.##} cr  ->  Output Value: {econ.OutputValueCr:0.##} cr  |  Margin: {econ.GrossMarginCr:+0.##;-0.##;0} cr ({econ.MarginPct:0.#}%)\n" +
                    $"Work Units: {econ.WorkUnits} IC hr  |  Value / Work Unit: {econ.ValuePerWorkUnitCr:0.#} cr  |  Lots: {def.Str("output_lots", "pooled")}";
                _chartTitleText.text = "RECIPE BILL OF MATERIALS & MARGIN BREAKDOWN";
                double maxVal = Math.Max(1.0, Math.Max(econ.InputCostCr, econ.OutputValueCr));
                bars.Add(("Input Cost", (float)(econ.InputCostCr / maxVal), $"{econ.InputCostCr:0.##} cr ({econ.Inputs.Count} lines)", new Color(0.84f, 0.56f, 0.20f)));
                bars.Add(("Output Value", (float)(econ.OutputValueCr / maxVal), $"{econ.OutputValueCr:0.##} cr ({econ.Outputs.Count} lines)", new Color(0.24f, 0.74f, 0.42f)));
                for (int i = 0; i < econ.Inputs.Count && bars.Count < MaxBars; i++)
                {
                    var l = econ.Inputs[i];
                    bars.Add(($"In: {l.Commodity}", (float)Math.Min(1.0, l.LineTotalCr / maxVal), $"{l.Units:0.#} x {l.UnitPriceCr:0.#} = {l.LineTotalCr:0.#} cr", new Color(0.45f, 0.54f, 0.68f)));
                }
                var indReadiness = TacSimIndustryAuditModel.AnalyzePackReadiness(_doc, _catalog.Goods);
                LastIndustryPackReadiness = indReadiness;
                var supply = indReadiness.Supply;
                LastSupplyChainGraph = supply;
                LastSupplyChainResilience = TacSimSupplyChainModel.AuditResilience(supply);
                string activeRecPackId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_industry") : "active_industry";
                LastCatalogEconomyNetwork = TacSimSupplyChainModel.AuditCatalogEconomyNetwork(
                    new[]
                    {
                        new TacSimSupplyChainModel.StudioEconomyNetworkPackInput
                        {
                            PackId = string.IsNullOrEmpty(activeRecPackId) ? "active_industry" : activeRecPackId,
                            Doc = _doc,
                        },
                    },
                    _catalog?.Goods);
                string primaryOut = econ.Outputs.Count > 0 ? econ.Outputs[0].Commodity : string.Empty;
                LastSupplyChainBom = !string.IsNullOrEmpty(primaryOut)
                    ? TacSimSupplyChainModel.ExpandBom(supply, primaryOut, 1.0)
                    : null;
                var indAudit = indReadiness.Audit;
                LastIndustryAudit = indAudit;
                var bottlenecks = indReadiness.Bottlenecks;
                LastSupplyBottlenecks = bottlenecks;
                var hullReadiness = TacSimHullLayupAuditModel.AnalyzeReadiness(
                    _doc, _hullUnits, _catalog.Goods, ShipyardStandardSlipways, ShipyardHeavySlipways);
                var hullAudit = hullReadiness.Audit;
                LastHullLayupReadiness = hullReadiness;
                LastHullLayupAudit = hullAudit;
                var yardQueue = hullAudit.IsHullPack ? hullReadiness.Queue : null;
                LastShipyardQueue = yardQueue;
                string supplyLine = $"Industry Readiness: Grade {indReadiness.Grade} ({indReadiness.ReadinessScore}%, depth {indReadiness.MaxChainDepth}, {indReadiness.AutoFixableCount} fixable)  |  Supply-Chain DAG: {supply.Recipes.Count} recipes, {supply.Commodities.Count} commodities, {supply.EdgeCount} edges, Avg Margin {supply.AverageMarginPct:0.#}%, Underwater: {supply.UnderwaterRecipeIds.Count}\nFacility Audit: Balance {indAudit.BalanceScore}% ({indAudit.Facilities.Count} facilities, Median {indAudit.MedianCrPerHour:0.#} cr/hr, Outliers: {indAudit.OutlierCount})  |  Chain Flow: {bottlenecks.BalancedChainScore}% ({bottlenecks.BottleneckCount} bottleneck(s))";
                if (hullAudit.IsHullPack && yardQueue != null)
                    supplyLine += $"\nShipyard Fleet Readiness: Grade {hullReadiness.Grade} ({hullReadiness.ReadinessScore}%) | Coverage: {hullReadiness.FleetCoveragePct}% | Parity: {hullAudit.HealthScore}% ({hullAudit.HullCount} hulls: {hullAudit.LightHullCount} light / {hullAudit.HeavyHullCount} heavy, {hullAudit.TotalSlipwayHours}h slipway, {hullAudit.ErrorCount} err / {hullAudit.WarningCount} warn) | Queue ({yardQueue.StandardSlipways}s/{yardQueue.HeavySlipways}h): {yardQueue.FleetMakespanDays:0.#}d ({yardQueue.BottleneckTier})";
                _detailText.text = econ.UnknownCommodities.Count > 0
                    ? supplyLine + "\nUnpriced commodities: " + string.Join(", ", econ.UnknownCommodities) + "\n" + LastCatalogEconomyNetwork.Summary + TacSimGunCatalogModel.SuiteScopeNote
                    : supplyLine + "\nAll inputs and outputs matched catalog reference prices.\n" + LastCatalogEconomyNetwork.Summary + TacSimGunCatalogModel.SuiteScopeNote;
                SetActionLabels("Add Input", "Add Output", "Work -1", "Work +1");
            }
            else if (kind == "hardware_catalogue")
            {
                var hw = TacSimHardwareRelayModel.AnalyzeGovernedHardware(def, _catalog.Goods);
                var fab = TacSimHardwareRelayModel.SimulateGovernedFabMonth(def, _catalog.Goods, HardwareFabUtilPct);
                var hwReady = TacSimHardwareRelayModel.AnalyzePackReadiness(_doc, _catalog.Goods);
                LastHardwareReport = hw;
                LastGovernedFabMonth = fab;
                LastGovernedHardwareReadiness = hwReady;
                string hwPackId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_hardware") : "active_hardware";
                LastCatalogRelayHardwareEcosystem = TacSimHardwareRelayModel.AuditCatalogRelayHardwareEcosystem(new[]
                {
                    new TacSimHardwareRelayModel.StudioRelayHardwareEcosystemPackInput { PackId = string.IsNullOrEmpty(hwPackId) ? "active_hardware" : hwPackId, Doc = _doc },
                }, _catalog.Goods);
                _telemetryText.text =
                    $"Tank: {hw.TankUnitId} ({hw.TankPriceCr:0} cr)  |  Fit: {hw.FittingFeeCr:0} cr  |  Ungovern: {hw.UngovernFeeCr:0} cr  |  Markup: {hw.IntegrationPermille} permille\n" +
                    $"Monthly Fab ({fab.UtilizationPct}%): {fab.TotalDiesProduced} dies ({fab.FullLancesOutfitted} lances)  |  Gross {fab.GrossRevenueCr:0} cr  |  Net {fab.NetFabProfitCr:0} cr ({fab.BlendedMarginPct:0.#}%)  |  Pack Readiness: Grade {hwReady.Grade} ({hwReady.ReadinessScore}%, {hwReady.CoveredProcesses.Count}/3 processes)\n" +
                    LastCatalogRelayHardwareEcosystem.Summary + TacSimGunCatalogModel.SuiteScopeNote;
                _chartTitleText.text = "GOVERNED CORE CLASS ECONOMICS (CLASSES I-III)";
                double maxPrice = 1.0;
                for (int i = 0; i < hw.Tiers.Count; i++)
                    if (hw.Tiers[i].CorePriceCr > maxPrice) maxPrice = hw.Tiers[i].CorePriceCr;
                for (int i = 0; i < hw.Tiers.Count; i++)
                {
                    var t = hw.Tiers[i];
                    bars.Add((t.ClassLabel, (float)(t.CorePriceCr / maxPrice), $"{t.CorePriceCr:0} cr | mat {t.MaterialCostCr:0} | margin {t.MarginPct:0.#}% | {t.MonthlyDies}/mo", t.GrossMarginCr < 0 ? new Color(0.84f, 0.25f, 0.25f) : new Color(0.24f, 0.74f, 0.42f)));
                }
                _detailText.text = hw.Warnings.Count > 0 ? string.Join("\n", hw.Warnings) : "All governed hardware core tiers pass margin and supply checks.";
                SetActionLabels("Normalize HW", "Concord Std", "Wartime Surge", "Frontier Ration");
            }
            else if (kind == "hardware_recipe")
            {
                var hr = TacSimHardwareRelayModel.AnalyzeHardwareRecipe(def);
                var hwReady = TacSimHardwareRelayModel.AnalyzePackReadiness(_doc, _catalog.Goods);
                LastHardwareRecipeReport = hr;
                LastGovernedHardwareReadiness = hwReady;
                string hrPackId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_hardware") : "active_hardware";
                LastCatalogRelayHardwareEcosystem = TacSimHardwareRelayModel.AuditCatalogRelayHardwareEcosystem(new[]
                {
                    new TacSimHardwareRelayModel.StudioRelayHardwareEcosystemPackInput { PackId = string.IsNullOrEmpty(hrPackId) ? "active_hardware" : hrPackId, Doc = _doc },
                }, _catalog.Goods);
                _telemetryText.text = $"Process: {hr.Process}  |  Work Units: {hr.WorkUnits[0]} / {hr.WorkUnits[1]} / {hr.WorkUnits[2]}  |  Scaling: 1x / {hr.ScaleClass2:0.##}x / {hr.ScaleClass3:0.##}x  |  Pack Readiness: Grade {hwReady.Grade} ({hwReady.ReadinessScore}%, {hwReady.CoveredProcesses.Count}/3 processes)\n{LastCatalogRelayHardwareEcosystem.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
                _chartTitleText.text = "HARDWARE RECIPE WORK-UNIT SCHEDULE";
                double maxW = Math.Max(1.0, Math.Max(hr.WorkUnits[0], Math.Max(hr.WorkUnits[1], hr.WorkUnits[2])));
                for (int i = 0; i < 3; i++)
                    bars.Add(($"Class {i + 1}", (float)(hr.WorkUnits[i] / maxW), $"{hr.WorkUnits[i]} work units", new Color(0.32f, 0.68f, 0.88f)));
                _detailText.text = hr.Warnings.Count > 0 ? string.Join("\n", hr.Warnings) : "Monotonic hardware recipe work-unit schedule.";
                SetActionLabels("Normalize HW", "Integrate", "Refit", "Ungovern");
            }
            else if (kind == "resolution")
            {
                var res = TacSimBallisticsPowerModel.AnalyzeResolution(def);
                var bpReady = TacSimBallisticsPowerModel.AnalyzePackReadiness(_doc);
                LastResolutionAnalysis = res;
                LastBallisticsPowerReadiness = bpReady;
                string bpPackId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_support") : "active_support";
                LastCatalogBallisticsPowerSuite = TacSimBallisticsPowerModel.AuditCatalogBallisticsPowerSuite(new[]
                {
                    new TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput { PackId = string.IsNullOrEmpty(bpPackId) ? "active_support" : bpPackId, Doc = _doc },
                }, _guns);
                var refs = TacSimBallisticsPowerModel.EvaluateReferenceEngagements(res);
                var probe = refs[1];
                var longShot = refs[2];
                _telemetryText.text = $"Clamp: {res.PMin / 10.0:0.#}%..{res.PMax / 10.0:0.#}%  |  Knots: {res.Knots.Count}  |  1 km Tank: {probe.HitChancePct:0.#}%  |  2 km Tank: {longShot.HitChancePct:0.#}%  |  Pack Readiness: Grade {bpReady.Grade} ({bpReady.ReadinessScore}%)\n{LastCatalogBallisticsPowerSuite.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
                _chartTitleText.text = "DIRECT-FIRE HIT-PROBABILITY CURVE KNOTS";
                for (int i = 0; i < res.Knots.Count && bars.Count < MaxBars; i++)
                {
                    var k = res.Knots[i];
                    bars.Add(($"x={k.X:0}", (float)Math.Min(1.0, k.PPermille / 1000.0), $"{k.PPermille / 10.0:0.#}%", new Color(0.28f, 0.62f, 0.94f)));
                }
                _detailText.text = res.Warnings.Count > 0 ? string.Join("\n", res.Warnings) : "Monotonic direct-fire resolution curve.";
                SetActionLabels("Normalize Curve", "Stock Curve", "Precision", "Suppression");
            }
            else if (kind == "ammunition")
            {
                var am = TacSimBallisticsPowerModel.AnalyzeAmmunition(def);
                var bpReady = TacSimBallisticsPowerModel.AnalyzePackReadiness(_doc);
                LastAmmunitionAnalysis = am;
                LastBallisticsPowerReadiness = bpReady;
                string bpPackId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_support") : "active_support";
                LastCatalogBallisticsPowerSuite = TacSimBallisticsPowerModel.AuditCatalogBallisticsPowerSuite(new[]
                {
                    new TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput { PackId = string.IsNullOrEmpty(bpPackId) ? "active_support" : bpPackId, Doc = _doc },
                }, _guns);
                string beamTag = am.IsBeam ? $"  |  Beam 1/5th Armor: {am.EffectiveArmorDamage} dmg" : string.Empty;
                _telemetryText.text = $"Damage: {am.Damage} ({am.PenetrationClass}){beamTag}  |  Load: {am.CountPerLoad} rds  |  Total Load Output: {am.TotalLoadDamage} dmg  |  Pack Readiness: Grade {bpReady.Grade} ({bpReady.ReadinessScore}%)\n{LastCatalogBallisticsPowerSuite.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
                _chartTitleText.text = "KERNEL KILL-SHOT ARMOR PENETRATION MATRIX";
                for (int i = 0; i < am.KillMatrix.Count && bars.Count < MaxBars; i++)
                {
                    var k = am.KillMatrix[i];
                    string val = k.CannotBreach
                        ? "Cannot breach"
                        : $"{k.RoundsToBreach} br / {k.RoundsToKill} kill ({k.KillsPerLoad}/load)";
                    float fill = k.CannotBreach ? 0f : (float)Math.Min(1.0, k.KillLoadPct / 100.0);
                    var col = k.CannotBreach
                        ? new Color(0.75f, 0.25f, 0.25f)
                        : k.KillLoadPct <= 50 ? new Color(0.24f, 0.74f, 0.42f) : new Color(0.84f, 0.56f, 0.20f);
                    bars.Add((k.TargetLabel, fill, val, col));
                }
                _detailText.text = am.Warnings.Count > 0 ? string.Join("\n", am.Warnings) : def.Str("note", string.Empty);
                SetActionLabels("30mm AP", "105mm HE", "Laser Beam", "Missile");
            }
            else if (kind == "core")
            {
                var core = TacSimBallisticsPowerModel.AnalyzeComputeCore(def);
                var bpReady = TacSimBallisticsPowerModel.AnalyzePackReadiness(_doc);
                LastComputeCoreAnalysis = core;
                LastBallisticsPowerReadiness = bpReady;
                string bpPackId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_support") : "active_support";
                LastCatalogBallisticsPowerSuite = TacSimBallisticsPowerModel.AuditCatalogBallisticsPowerSuite(new[]
                {
                    new TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput { PackId = string.IsNullOrEmpty(bpPackId) ? "active_support" : bpPackId, Doc = _doc },
                }, _guns);
                _telemetryText.text = $"Class {core.CoreClass} ({(core.Governed ? "Governed" : "Ungoverned")})  |  {core.OpsPerThink} ops / {core.ThinkIntervalS:0.##}s  |  {core.ContactRows} contacts ({core.OddsRows} odds)  |  Pack Readiness: Grade {bpReady.Grade} ({bpReady.ReadinessScore}%, {bpReady.CoveredCoreClasses.Count}/3 classes)\n{LastCatalogBallisticsPowerSuite.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
                _chartTitleText.text = "COMPUTE CORE CLASS CAPABILITIES";
                bars.Add(("Ops/Think", core.OpsPerThink / 4500f, $"{core.OpsPerThink} ops", new Color(0.24f, 0.74f, 0.42f)));
                bars.Add(("Rule Slots", core.ConditionSlots / 6f, $"{core.ConditionSlots} slots", new Color(0.28f, 0.62f, 0.94f)));
                bars.Add(("Memory Keys", core.MemoryKeys / 128f, $"{core.MemoryKeys} keys", new Color(0.56f, 0.44f, 0.92f)));
                _detailText.text = def.Str("note", string.Empty);
                SetActionLabels("Class I", "Class II", "Class III", "Ungov III");
            }
            else if (kind == "plant")
            {
                var pl = TacSimBallisticsPowerModel.AnalyzePowerPlant(def);
                var bpReady = TacSimBallisticsPowerModel.AnalyzePackReadiness(_doc);
                LastPowerPlantAnalysis = pl;
                LastBallisticsPowerReadiness = bpReady;
                string bpPackId = _doc["manifest"].IsObject ? _doc["manifest"].Str("id", "active_support") : "active_support";
                LastCatalogBallisticsPowerSuite = TacSimBallisticsPowerModel.AuditCatalogBallisticsPowerSuite(new[]
                {
                    new TacSimBallisticsPowerModel.StudioBallisticsPowerCatalogPackInput { PackId = string.IsNullOrEmpty(bpPackId) ? "active_support" : bpPackId, Doc = _doc },
                }, _guns);
                _telemetryText.text = $"Dry Mass: {pl.MassTons:0.##} t ({pl.MassKg:0} kg)  |  Tier: {pl.SizeTier}  |  Fits: {pl.FittingHullCount}/{pl.HullFits.Count} hulls  |  States: {string.Join(" -> ", pl.States)}  |  Pack Readiness: Grade {bpReady.Grade} ({bpReady.ReadinessScore}%, {bpReady.CoveredPlantTiers.Count}/6 tiers)\n{LastCatalogBallisticsPowerSuite.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
                _chartTitleText.text = "POWER PLANT MASS & HULL BUDGET FIT";
                bars.Add(("Dry Mass", (float)Math.Min(1.0, pl.MassKg / 60000.0), $"{pl.MassTons:0.##} t ({pl.SizeTier})", new Color(0.32f, 0.68f, 0.88f)));
                for (int i = 0; i < pl.HullFits.Count && bars.Count < MaxBars; i++)
                {
                    var hf = pl.HullFits[i];
                    bars.Add((hf.HullLabel, (float)Math.Min(1.0, hf.MassPct / 100.0), $"{hf.MassPct:0.0}% ({(hf.Fits ? "Fit" : "Heavy")})", hf.Fits ? new Color(0.24f, 0.74f, 0.42f) : new Color(0.84f, 0.42f, 0.24f)));
                }
                _detailText.text = pl.Warnings.Count > 0 ? string.Join("\n", pl.Warnings) : def.Str("note", string.Empty);
                SetActionLabels("Fix Lifecycle", "Light 0.3t", "Vehicle 1.8t", "Hauler 30t");
            }
            else if (kind == "arena")
            {
                var ar = TacSimArenaStudioModel.Analyze(_doc);
                LastArenaReport = ar;
                var routeAudit = TacSimArenaRouteAuditModel.Analyze(_doc);
                LastArenaRouteAudit = routeAudit;
                var fairness = TacSimArenaRouteAuditModel.AnalyzeMatchFairness(_doc);
                LastArenaMatchFairness = fairness;
                var readiness = TacSimArenaRouteAuditModel.AnalyzeArenaReadiness(_doc);
                LastArenaReadiness = readiness;
                var suiteBench = TacSimArenaRouteAuditModel.BenchmarkArenaSuite(new[]
                {
                    new TacSimArenaRouteAuditModel.StudioArenaSuitePackInput
                    {
                        PackId = string.IsNullOrEmpty(readiness.ArenaId) ? "active_arena" : readiness.ArenaId,
                        Doc = _doc,
                    },
                });
                LastArenaSuiteBenchmark = suiteBench;
                if (ar != null)
                {
                    _headerText.text = $"Tactical Arena: {ar.Label}  [Readiness {readiness.ReadinessScore}% {readiness.Grade}]";
                    string roadPart = routeAudit != null && routeAudit.Objectives.Count > 0
                        ? $"\nRoad Timing ({routeAudit.RouteHealthScore}%): {routeAudit.Objectives[0].SpotName} — Red {routeAudit.Objectives[0].RedRoadM}m ({routeAudit.Objectives[0].RedTankS}s tank) vs Blue {routeAudit.Objectives[0].BlueRoadM}m ({routeAudit.Objectives[0].BlueTankS}s tank)"
                        : string.Empty;
                    string fairPart = fairness != null
                        ? $"  |  Fairness: {fairness.MatchFairnessScore}% (Grade {fairness.FairnessGrade})"
                        : string.Empty;
                    _telemetryText.text = $"Grid: {ar.Cols}x{ar.Rows} ({ar.WidthM}m x {ar.HeightM}m)  |  Spawns: Red {ar.RedCount} vs Blue {ar.BlueCount}  |  Waypoints: {ar.WaypointNodeCount} ({ar.RoadNetworkKm:0.##} km, {ar.ConnectedComponents} comp){fairPart}{roadPart}\n{suiteBench.Summary}";
                    _chartTitleText.text = "TACTICAL ARENA OBJECTIVE SYMMETRY & WAYPOINTS";
                    for (int i = 0; i < ar.Objectives.Count && bars.Count < MaxBars; i++)
                    {
                        var o = ar.Objectives[i];
                        bars.Add((o.Spot, (float)Math.Min(1.0, o.DeltaM / 500.0 + 0.15), $"R {o.RedDistM}m vs B {o.BlueDistM}m (delta {o.DeltaM}m)", o.Balanced ? new Color(0.24f, 0.74f, 0.42f) : new Color(0.84f, 0.56f, 0.20f)));
                    }
                    bars.Add(("Road Graph", ar.MustersConnected ? 1f : 0.4f, $"{ar.WaypointNodeCount} nodes / {ar.WaypointEdgeCount} edges ({(ar.MustersConnected ? "Connected" : "Split")})", ar.MustersConnected ? new Color(0.28f, 0.62f, 0.94f) : new Color(0.84f, 0.25f, 0.25f)));
                    _detailText.text = routeAudit != null && routeAudit.Findings.Count > 0
                        ? $"[{routeAudit.Findings[0].Code}] {routeAudit.Findings[0].Message}"
                        : (ar.Diagnostics.Count > 0 ? string.Join("\n", ar.Diagnostics) : "All arena bounds, waypoints, and team spawns passed validation.");
                }
                SetActionLabels("Mirror R->B", "Heal Graph", "Crossroads", "Twin Ridge");
            }
            else
            {
                _telemetryText.text = $"Entry kind: {kind}  |  Label: {label}";
                _chartTitleText.text = "COMPONENT ENTRY OVERVIEW";
                _detailText.text = def.Str("note", string.Empty);
                SetActionLabels("Duplicate", "Remove", "Raw JSON", "Validate");
            }
        }

        private void RenderRaidersTable(List<(string label, float pct, string value, Color color)> bars)
        {
            var rep = TacSimEncounterStudioModel.AnalyzeRaiders(_doc);
            var audit = TacSimEncounterStudioModel.AuditRaiders(_doc, _catalog);
            var leadBudget = rep.Parties.Count > 0 ? TacSimEncounterStudioModel.EvaluateRaiderPartyBudget(rep.Parties[0], _catalog) : null;
            var curve = TacSimEncounterStudioModel.AnalyzeRaiderCampaignCurve(_doc, _catalog);
            var suiteReady = TacSimEncounterStudioModel.AnalyzeEncounterSuiteReadiness(_doc, "raiders_table", _catalog);
            LastRaidersReport = rep;
            LastRaiderBudget = leadBudget;
            LastRaiderCampaignCurve = curve;
            LastEncounterAudit = audit;
            LastEncounterSuiteReadiness = suiteReady;
            LastEncounterPortfolioMatrix = TacSimEncounterStudioModel.AuditEncounterCatalogMatrix(new[]
            {
                new TacSimEncounterStudioModel.StudioEncounterCatalogPackInput
                {
                    PackId = "field/raiders.json",
                    Doc = _doc,
                    SuiteKind = "raiders_table",
                },
            }, _catalog);
            _headerText.text = $"Frontier Raiders (Schema {rep.Schema}, {rep.Parties.Count} parties · Health {audit.EncounterScore}% · Curve {curve.CampaignCurveScore}% {curve.CurveGrade} · Suite Grade {suiteReady.Grade} {suiteReady.ReadinessScore}%)";
            _telemetryText.text = (rep.Parties.Count > 0 && leadBudget != null
                ? $"Lead Party: {rep.Parties[0].Label} ({rep.Parties[0].Organization}) @ {rep.Parties[0].Site} | Ramp: {rep.Parties[0].RampChebyshevDist}/4 | Threat Budget: {leadBudget.ThreatBudgetScore} ({leadBudget.DifficultyTier}, Armor {leadBudget.EstimatedTotalArmor}) | Curve Max Step: {curve.MaxStepRatio:0.##}x"
                : "No frontier raider parties authored.") + $"\n{LastEncounterPortfolioMatrix.Summary}";
            _chartTitleText.text = "RAIDER PARTY RESOLVE & HULL ROSTER";
            for (int i = 0; i < rep.Parties.Count && bars.Count < MaxBars; i++)
            {
                var p = rep.Parties[i];
                var b = TacSimEncounterStudioModel.EvaluateRaiderPartyBudget(p, _catalog);
                bars.Add((p.Label, p.ResolvePermille / 1000f, $"{p.UnitCount} hulls | budget {b.ThreatBudgetScore} ({b.DifficultyTier}) | ramp {p.RampChebyshevDist}c", p.RampValid ? new Color(0.84f, 0.56f, 0.20f) : new Color(0.84f, 0.25f, 0.25f)));
            }
            _detailText.text = audit.Findings.Count > 0
                ? $"[{audit.Findings[0].Code}] {audit.Findings[0].Message}"
                : "All frontier raider parties pass cross-pack, ramp, and hull checks.";
            SetActionLabels("Normalize Raiders", "Stamp Scout", "Stamp Picket", "Stamp Siege");
        }

        private void RenderProvingScenarios(List<(string label, float pct, string value, Color color)> bars)
        {
            var rep = TacSimEncounterStudioModel.AnalyzeProvingScenarios(_doc);
            var audit = TacSimEncounterStudioModel.AuditProvingScenarios(_doc, _catalog);
            var suiteReady = TacSimEncounterStudioModel.AnalyzeEncounterSuiteReadiness(_doc, "proving_scenarios", _catalog);
            LastScenariosReport = rep;
            LastEncounterAudit = audit;
            LastEncounterSuiteReadiness = suiteReady;
            LastEncounterPortfolioMatrix = TacSimEncounterStudioModel.AuditEncounterCatalogMatrix(new[]
            {
                new TacSimEncounterStudioModel.StudioEncounterCatalogPackInput
                {
                    PackId = "proving/scenarios.json",
                    Doc = _doc,
                    SuiteKind = "proving_scenarios",
                },
            }, _catalog);
            _headerText.text = $"Proving Ground Scenarios ({rep.Ground}, {rep.Scenarios.Count} scenarios · Health {audit.EncounterScore}% · Suite Grade {suiteReady.Grade} {suiteReady.ReadinessScore}%)";
            _telemetryText.text = (rep.Scenarios.Count > 0
                ? $"Primary Scenario: {rep.Scenarios[0].Name} ({rep.Scenarios[0].Mode}) | Red {rep.Scenarios[0].RedCount} vs Blue {rep.Scenarios[0].BlueCount} | Range {rep.Scenarios[0].EngagementDistanceM} m"
                : "No proving scenarios authored.") + $"\n{LastEncounterPortfolioMatrix.Summary}";
            _chartTitleText.text = "SCENARIO FORCE COUNT & ENGAGEMENT RANGE";
            for (int i = 0; i < rep.Scenarios.Count && bars.Count < MaxBars; i++)
            {
                var s = rep.Scenarios[i];
                bars.Add((s.Name, Math.Min(1f, s.EngagementDistanceM / 1000f), $"{s.RedCount}v{s.BlueCount} | {s.EngagementDistanceM} m ({s.Mode})", s.SymmetryDelta == 0 ? new Color(0.28f, 0.62f, 0.94f) : new Color(0.84f, 0.56f, 0.20f)));
            }
            _detailText.text = audit.Findings.Count > 0
                ? $"[{audit.Findings[0].Code}] {audit.Findings[0].Message}"
                : "All proving scenarios and chassis references are balanced.";
            SetActionLabels("Mirror Spawns", "Add Line 6v6", "Add Flank 6v6", "Add Ridge 6v6");
        }

        private void RenderPicketCast(List<(string label, float pct, string value, Color color)> bars)
        {
            var rep = TacSimEncounterStudioModel.AnalyzePicketCast(_doc);
            var audit = TacSimEncounterStudioModel.AuditPicketCast(_doc, _catalog);
            var sim = TacSimEncounterStudioModel.SimulatePicketEngagement(_doc, PicketSimTargetKey);
            var suiteReady = TacSimEncounterStudioModel.AnalyzeEncounterSuiteReadiness(_doc, "picket_cast", _catalog);
            LastPicketReport = rep;
            LastPicketEngagementSim = sim;
            LastEncounterAudit = audit;
            LastEncounterSuiteReadiness = suiteReady;
            LastEncounterPortfolioMatrix = TacSimEncounterStudioModel.AuditEncounterCatalogMatrix(new[]
            {
                new TacSimEncounterStudioModel.StudioEncounterCatalogPackInput
                {
                    PackId = "space/picket_cast.json",
                    Doc = _doc,
                    SuiteKind = "picket_cast",
                },
            }, _catalog);
            _headerText.text = $"Space Picket & Raider Cast ({rep.Actors.Count} hulls · Health {audit.EncounterScore}% · Suite Grade {suiteReady.Grade} {suiteReady.ReadinessScore}%)";
            string torpStr = sim.EntersTorpedoRange ? $"{sim.TimeToTorpedoS:0.#}s" : "none";
            string laserStr = sim.EntersLaserRange ? $"{sim.TimeToLaserS:0.#}s" : "none";
            string pdStr = sim.EntersPdRange ? $"{sim.TimeToPdS:0.#}s" : "none";
            _telemetryText.text =
                $"Initial Range: {rep.InitialRangeKm:0.#} km  |  Closing: {rep.ClosingSpeedMs:0.#} m/s  |  Closest: {rep.ClosestApproachKm:0.##} km in {rep.TimeToClosestApproachS:0}s\n" +
                $"Envelope ({sim.TargetKey}): {sim.Verdict}  |  Torp 250km: {torpStr}  |  Laser 150km: {laserStr}  |  PD 4km: {pdStr}\n{LastEncounterPortfolioMatrix.Summary}";
            _chartTitleText.text = "ORBITAL ACTOR SPEEDS & DOCTRINE DIGESTS";
            for (int i = 0; i < rep.Actors.Count && bars.Count < MaxBars; i++)
            {
                var a = rep.Actors[i];
                bars.Add((a.Key, (float)Math.Min(1.0, a.SpeedMs / 40.0), $"{a.SpeedMs:0.#} m/s | {a.Doctrine} ({(a.DigestValid ? "OK" : "BAD SHA")})", a.DigestValid ? new Color(0.24f, 0.74f, 0.42f) : new Color(0.84f, 0.25f, 0.25f)));
            }
            _detailText.text = audit.Findings.Count > 0
                ? $"[{audit.Findings[0].Code}] {audit.Findings[0].Message}"
                : "All actor/drone doctrine digests, units, and intercept vectors passed.";
            SetActionLabels("Align Intercept", "Close Patrol", "Long Intercept", "Escort Screen");
        }

        public void SetPicketSimTarget(string targetKey)
        {
            PicketSimTargetKey = string.Equals(targetKey, "interdictor", StringComparison.Ordinal) ? "interdictor" : "raider";
            if (_doc != null && _shape == ComponentDocShape.PicketCast)
                Refresh(_doc, _entryId, _catalog, _guns, _hullUnits);
        }

        public bool TriggerApplyPicketEngagementPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.PicketCast || string.IsNullOrWhiteSpace(presetId)) return false;
            var next = TacSimEncounterStudioModel.ApplyPicketEngagementPreset(_doc, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied space picket engagement preset '{presetId}'.");
            return true;
        }

        public int TriggerRepairRaiders()
        {
            if (_doc == null || _shape != ComponentDocShape.RaidersTable) return 0;
            var next = TacSimEncounterStudioModel.RepairRaiders(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Normalized {fixedCount} frontier raider field(s).");
            return fixedCount;
        }

        public int TriggerAutoTuneRaiderEscalation()
        {
            if (_doc == null || _shape != ComponentDocShape.RaidersTable) return 0;
            var next = TacSimEncounterStudioModel.AutoTuneRaiderEscalation(_doc, _catalog, out int tunedCount);
            if (tunedCount > 0) _onCommitDoc?.Invoke(next, $"Auto-tuned director escalation curve across {tunedCount} frontier raider wave(s).");
            return tunedCount;
        }

        public int TriggerRepairProvingScenarios()
        {
            if (_doc == null || _shape != ComponentDocShape.ProvingScenarios) return 0;
            var next = TacSimEncounterStudioModel.RepairProvingScenarios(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Repaired {fixedCount} proving scenario spawn issue(s).");
            return fixedCount;
        }

        public int TriggerAlignPicketIntercept()
        {
            if (_doc == null || _shape != ComponentDocShape.PicketCast) return 0;
            var next = TacSimEncounterStudioModel.AlignPicketInterceptVector(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, "Aligned space picket raider intercept vector toward corvette.");
            return fixedCount;
        }

        public string TriggerDuplicateRaiderParty(int partyIndex = 0)
        {
            if (_doc == null || _shape != ComponentDocShape.RaidersTable) return string.Empty;
            var next = TacSimEncounterStudioModel.DuplicateRaiderParty(_doc, partyIndex, out _, out string newId);
            if (!string.IsNullOrEmpty(newId))
                _onCommitDoc?.Invoke(next, $"Duplicated raider party as {newId}.");
            return newId;
        }

        public string TriggerAddRaiderWavePreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RaidersTable) return string.Empty;
            var next = TacSimEncounterStudioModel.AddRaiderWaveFromPreset(_doc, presetId, _catalog, out _, out string partyId);
            if (!string.IsNullOrEmpty(partyId))
                _onCommitDoc?.Invoke(next, $"Stamped raider wave preset {presetId} as {partyId}.");
            return partyId;
        }

        public string TriggerAddProvingFormationPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.ProvingScenarios) return string.Empty;
            var next = TacSimEncounterStudioModel.AddProvingScenarioFromPreset(_doc, presetId, out _, out string scenarioName);
            if (!string.IsNullOrEmpty(scenarioName))
                _onCommitDoc?.Invoke(next, $"Added proving formation preset {presetId} as {scenarioName}.");
            return scenarioName;
        }

        public bool TriggerRemoveRaiderParty(int partyIndex)
        {
            if (_doc == null || _shape != ComponentDocShape.RaidersTable) return false;
            var next = TacSimEncounterStudioModel.RemoveRaiderParty(_doc, partyIndex, out bool removed, out _);
            if (removed)
                _onCommitDoc?.Invoke(next, $"Removed raider party #{partyIndex + 1}.");
            return removed;
        }

        public void TriggerMutateRaiderUnits(int partyIndex, bool add, string unit = "tacsim.unit.line_tank", string name = "Raider Hull", int removeIndex = -1)
        {
            if (_doc == null || _shape != ComponentDocShape.RaidersTable) return;
            var next = TacSimEncounterStudioModel.MutateRaiderUnits(_doc, partyIndex, add, unit, name, removeIndex);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, add ? $"Added hull {name} to raider party #{partyIndex + 1}." : $"Removed hull #{removeIndex + 1} from raider party #{partyIndex + 1}.");
        }

        public string TriggerDuplicateProvingScenario(int scenarioIndex = 0)
        {
            if (_doc == null || _shape != ComponentDocShape.ProvingScenarios) return string.Empty;
            var next = TacSimEncounterStudioModel.DuplicateProvingScenario(_doc, scenarioIndex, out _, out string newName);
            if (!string.IsNullOrEmpty(newName))
                _onCommitDoc?.Invoke(next, $"Duplicated proving scenario as {newName}.");
            return newName;
        }

        public bool TriggerRemoveProvingScenario(int scenarioIndex)
        {
            if (_doc == null || _shape != ComponentDocShape.ProvingScenarios) return false;
            var next = TacSimEncounterStudioModel.RemoveProvingScenario(_doc, scenarioIndex, out bool removed, out _);
            if (removed)
                _onCommitDoc?.Invoke(next, $"Removed proving scenario #{scenarioIndex + 1}.");
            return removed;
        }

        public void TriggerMutateScenarioSpawn(int scenarioIndex, string side, bool add, int x = 104, int y = 97, int removeIndex = -1)
        {
            if (_doc == null || _shape != ComponentDocShape.ProvingScenarios) return;
            var next = TacSimEncounterStudioModel.MutateScenarioSpawn(_doc, scenarioIndex, side, add, x, y, removeIndex);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, add ? $"Added {side} spawn ({x}, {y}) to scenario #{scenarioIndex + 1}." : $"Removed {side} spawn #{removeIndex + 1} from scenario #{scenarioIndex + 1}.");
        }

        private void RenderRelayService(List<(string label, float pct, string value, Color color)> bars)
        {
            var rep = TacSimRelayConductModel.AnalyzeRelayService(_doc);
            var readiness = TacSimRelayConductModel.AnalyzeSuiteReadiness(_doc, "relay_service", _catalog);
            var audit = readiness.RelayAudit;
            var throughput = TacSimRelayConductModel.EstimateRelayDailyThroughput(
                _doc, RelaySimDailyMessages, RelaySimAvgBytes, RelaySimPriorityPct);
            LastRelayServiceReport = rep;
            LastRelayServiceAudit = audit;
            LastRelayConductReadiness = readiness;
            LastRelayThroughput = throughput;
            _headerText.text = $"Relay Service Tariff & Congestion Policy ({rep.GovernmentCount} govs · SLA {audit.SlaScore}% · Readiness {readiness.Grade} {readiness.ReadinessScore}%)";
            string queueState = throughput.Congested ? $"Congested (+{throughput.BacklogUnits}u)" : "Clear";
            _telemetryText.text =
                $"Unit: {rep.BytesPerUnit} B  |  Burst: {rep.BurstUnits} u ({audit.BurstBytesCap} B)  |  Duty: {rep.WindowDutyCyclePct:0.##}%  |  Retail: {rep.RetailStandardCr:0.##} / {rep.RetailPriorityCr:0.##} cr\n" +
                $"Load ({throughput.DailyMessages} msgs/d @ {throughput.PrioritySharePct}% pri): {throughput.UtilizationPct:0.#}% ({queueState})  |  Est. Retail Rev: {throughput.DailyRetailRevenueCr:0.##} cr/d";
            _chartTitleText.text = "RELAY BILLING TARIFF LADDER (CREDITS / PERIOD)";
            double maxTariff = Math.Max(1.0, rep.BillingSovereignCr);
            bars.Add(("Standard", (float)(rep.BillingStandardCr / maxTariff), $"{rep.BillingStandardCr:0.##} cr", new Color(0.28f, 0.62f, 0.94f)));
            bars.Add(("Priority", (float)(rep.BillingPriorityCr / maxTariff), $"{rep.BillingPriorityCr:0.##} cr", new Color(0.84f, 0.56f, 0.20f)));
            bars.Add(("Sovereign", 1f, $"{rep.BillingSovereignCr:0.##} cr", new Color(0.68f, 0.42f, 0.92f)));
            bars.Add(("Queue Util", (float)Math.Min(1.0, throughput.UtilizationPct / 100.0), $"{throughput.UtilizationPct:0.#}% ({queueState})", throughput.Congested ? new Color(0.84f, 0.25f, 0.25f) : new Color(0.24f, 0.74f, 0.42f)));
            _detailText.text = audit.Findings.Count > 0
                ? $"[{audit.Findings[0].Code}] {audit.Findings[0].Message}"
                : "All relay SLA, window, tariff, and port concession invariants passed.";
            SetActionLabels("Normalize SLA", "Exchange Std", "Priority Exp", "High-Traffic");
        }

        public void SetRelaySimParams(int dailyMessages, int avgBytes = 1024, int priorityPct = 25)
        {
            RelaySimDailyMessages = Math.Max(1, Math.Min(100000, dailyMessages));
            RelaySimAvgBytes = Math.Max(1, Math.Min(65536, avgBytes));
            RelaySimPriorityPct = Math.Max(0, Math.Min(100, priorityPct));
            if (_doc != null && _shape == ComponentDocShape.RelayService)
                Refresh(_doc, _entryId, _catalog, _guns, _hullUnits);
        }

        public bool TriggerApplyRelayServicePreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RelayService || string.IsNullOrWhiteSpace(presetId)) return false;
            var next = TacSimRelayConductModel.ApplyRelayServicePreset(_doc, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied relay service SLA preset '{presetId}'.");
            return true;
        }

        public int TriggerRepairRelayServiceSla()
        {
            if (_doc == null || _shape != ComponentDocShape.RelayService) return 0;
            var next = TacSimRelayConductModel.RepairRelayServiceSla(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Normalized {fixedCount} relay SLA / tariff field(s).");
            return fixedCount;
        }

        private void RenderProvingConduct(List<(string label, float pct, string value, Color color)> bars)
        {
            var rep = TacSimRelayConductModel.AnalyzeProvingConduct(_doc);
            var readiness = TacSimRelayConductModel.AnalyzeSuiteReadiness(_doc, "proving_conduct", _catalog);
            var audit = readiness.ConductAudit;
            LastProvingConductReport = rep;
            LastProvingConductAudit = audit;
            LastRelayConductReadiness = readiness;
            _headerText.text = $"Safe-Conduct Proving Matrix ({rep.Name} · Health {audit.ConductScore}% · Readiness {readiness.Grade} {readiness.ReadinessScore}%)";
            _telemetryText.text = $"Escort: {rep.EscortUnit}  |  Carrier: {rep.CarrierUnit}  |  Seeds: {rep.SeedCount} ({rep.MaximumS}s cap)  |  Lot: {audit.CargoLotMassKg:0.#}/{audit.CargoLimitMassKg:0.#} kg";
            _chartTitleText.text = "ROLE COVERAGE ACROSS PROVING CASES";
            float denom = Math.Max(1, rep.TotalCases);
            bars.Add(("Escort Role", rep.EscortCount / denom, $"{rep.EscortCount} / {rep.TotalCases} cases", new Color(0.24f, 0.74f, 0.42f)));
            bars.Add(("Transit Role", rep.TransitCount / denom, $"{rep.TransitCount} / {rep.TotalCases} cases", new Color(0.28f, 0.62f, 0.94f)));
            _detailText.text = audit.Findings.Count > 0
                ? $"[{audit.Findings[0].Code}] {audit.Findings[0].Message}"
                : "All safe-conduct units, cargo stowage/limits, and role cases verified.";
            SetActionLabels("Repair Conduct", "Std Convoy", "Heavy Escort", "Contested Run");
        }

        public void SetHardwareFabUtilization(int utilPct)
        {
            HardwareFabUtilPct = Math.Max(10, Math.Min(100, utilPct));
            if (_doc != null && _shape == ComponentDocShape.RulesPack)
                Refresh(_doc, _entryId, _catalog, _guns, _hullUnits);
        }

        public bool TriggerApplyGovernedHardwarePreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId) || string.IsNullOrWhiteSpace(presetId))
                return false;
            var next = TacSimHardwareRelayModel.ApplyGovernedHardwarePreset(_doc, _entryId, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied governed hardware preset '{presetId}' to {_entryId}.");
            return true;
        }

        public bool TriggerApplyHardwareRecipePreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId) || string.IsNullOrWhiteSpace(presetId))
                return false;
            var next = TacSimHardwareRelayModel.ApplyHardwareRecipePreset(_doc, _entryId, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied hardware recipe preset '{presetId}' to {_entryId}.");
            return true;
        }

        public bool TriggerApplyProvingConductPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.ProvingConduct || string.IsNullOrWhiteSpace(presetId)) return false;
            var next = TacSimRelayConductModel.ApplyProvingConductPreset(_doc, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied proving conduct preset '{presetId}'.");
            return true;
        }

        public int TriggerRepairProvingConduct()
        {
            if (_doc == null || _shape != ComponentDocShape.ProvingConduct) return 0;
            var next = TacSimRelayConductModel.RepairProvingConduct(_doc, _catalog, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Repaired {fixedCount} safe-conduct matrix / cargo field(s).");
            return fixedCount;
        }

        public TacSimRelayConductModel.StudioRelayConductSuiteHealResult TriggerHealRelayConductSuite()
        {
            if (_doc == null) return null;
            string mode = _shape == ComponentDocShape.RelayService
                ? "relay_service"
                : _shape == ComponentDocShape.ProvingConduct
                    ? "proving_conduct"
                    : string.Empty;
            if (string.IsNullOrEmpty(mode)) return null;
            var res = TacSimRelayConductModel.HealSuite(_doc, mode, _catalog);
            if (res.Changed)
            {
                _onCommitDoc?.Invoke(
                    res.Doc,
                    $"Healed {mode} suite ({res.TotalActions} action(s): Grade {res.BeforeGrade} {res.BeforeScore}% -> Grade {res.AfterGrade} {res.AfterScore}%).");
            }
            return res;
        }

        public void TriggerAddRelayGovernment(string port, string government, string institution)
        {
            if (_doc == null || _shape != ComponentDocShape.RelayService) return;
            var next = TacSimRelayConductModel.AddRelayGovernment(_doc, port, government, institution);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Added relay concession government for {port}.");
        }

        public void TriggerRemoveRelayGovernment(int index)
        {
            if (_doc == null || _shape != ComponentDocShape.RelayService) return;
            var next = TacSimRelayConductModel.RemoveRelayGovernment(_doc, index);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Removed relay concession government #{index + 1}.");
        }

        public void TriggerAddConductCase(string caseName)
        {
            if (_doc == null || _shape != ComponentDocShape.ProvingConduct) return;
            var next = TacSimRelayConductModel.AddProvingConductCase(_doc, caseName);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Added proving conduct case '{caseName}'.");
        }

        public void TriggerRemoveConductCase(string caseName)
        {
            if (_doc == null || _shape != ComponentDocShape.ProvingConduct) return;
            var next = TacSimRelayConductModel.RemoveProvingConductCase(_doc, caseName);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Removed proving conduct case '{caseName}'.");
        }

        public void TriggerToggleConductRoleCase(string roleKey, string caseName)
        {
            if (_doc == null || _shape != ComponentDocShape.ProvingConduct) return;
            var next = TacSimRelayConductModel.ToggleConductRoleCase(_doc, roleKey, caseName);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Toggled '{caseName}' on {roleKey}.");
        }

        public int TriggerNormalizeResolutionCurve()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return 0;
            var next = TacSimBallisticsPowerModel.NormalizeResolutionCurve(_doc, _entryId, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Normalized {fixedCount} resolution hit-curve field(s) on {_entryId}.");
            return fixedCount;
        }

        public int TriggerNormalizePowerPlant()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return 0;
            var next = TacSimBallisticsPowerModel.NormalizePowerPlant(_doc, _entryId, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Normalized {fixedCount} power plant lifecycle field(s) on {_entryId}.");
            return fixedCount;
        }

        public bool TriggerApplyAmmunitionPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return false;
            var next = TacSimBallisticsPowerModel.ApplyAmmunitionPreset(_doc, _entryId, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied ammunition archetype preset '{presetId}' to {_entryId}.");
            return true;
        }

        public bool TriggerApplyComputeCorePreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return false;
            var next = TacSimBallisticsPowerModel.ApplyComputeCorePreset(_doc, _entryId, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied compute core archetype preset '{presetId}' to {_entryId}.");
            return true;
        }

        public bool TriggerApplyPowerPlantPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return false;
            var next = TacSimBallisticsPowerModel.ApplyPowerPlantPreset(_doc, _entryId, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied power plant archetype preset '{presetId}' to {_entryId}.");
            return true;
        }

        public void SetSensorEnvelopeParams(int jamPods, bool hasFilter)
        {
            SensorEnvelopeJamPods = Math.Max(0, Math.Min(3, jamPods));
            SensorEnvelopeHasFilter = hasFilter;
            if (_doc != null) Refresh(_doc, _entryId, _catalog, _guns, _hullUnits);
        }

        public bool TriggerApplySensorEwPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return false;
            var next = TacSimSensorEwMatrixModel.ApplySensorEwPreset(_doc, _entryId, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied sensor/EW preset '{presetId}' to {_entryId}.");
            return true;
        }

        public bool TriggerApplySpaceMountPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return false;
            var next = TacSimSpaceMountBallisticsModel.ApplySpaceMountPreset(_doc, _entryId, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied space mount preset '{presetId}' to {_entryId}.");
            return true;
        }

        public bool TriggerApplySpaceFitPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return false;
            var next = TacSimSpaceFitAuditModel.ApplySpaceFitPreset(_doc, _entryId, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied space fit loadout preset '{presetId}' to {_entryId}.");
            return true;
        }

        public void SetSalvoSimParams(int incomingTorpedoes, bool useDecoy)
        {
            SalvoSimIncomingCount = Math.Max(1, Math.Min(16, incomingTorpedoes));
            SalvoSimUseDecoy = useDecoy;
            if (_doc != null) Refresh(_doc, _entryId, _catalog, _guns, _hullUnits);
        }

        private void RenderMindEnvelope(List<(string label, float pct, string value, Color color)> bars)
        {
            var rep = TacSimMindEnvelopeModel.AnalyzeEnvelope(_doc);
            var suiteReady = TacSimMindEnvelopeModel.AnalyzeMindSuiteReadiness(_doc, "mind_envelope");
            LastMindEnvelopeReport = rep;
            LastMindSuiteReadiness = suiteReady;
            LastMindFleetMatrix = TacSimMindEnvelopeModel.AuditMindDoctrineFleetMatrix(new[]
            {
                new TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput
                {
                    Id = string.IsNullOrEmpty(_entryId) ? "active_envelope" : _entryId,
                    EnvelopeDoc = _doc,
                },
            });
            string activePreset = rep.PresetNames.Count > 0 ? rep.PresetNames[0] : string.Empty;
            _headerText.text = $"Mind Doctrine Envelope (Class {rep.DeclaredClass})  [Readiness {suiteReady.ReadinessScore}% {suiteReady.Grade}]";
            _telemetryText.text = $"Controls: {rep.Fields.Count} ({rep.SectionCount} sections)  |  Presets: {string.Join(", ", rep.PresetNames)}  |  ABI: {rep.MindAbi}";
            _chartTitleText.text = string.IsNullOrEmpty(activePreset) ? "ENVELOPE DEFAULTS" : $"PRESET '{activePreset}' CONTROL DECK";
            Dictionary<string, JsonNode> activeMap = !string.IsNullOrEmpty(activePreset) && rep.Presets.TryGetValue(activePreset, out var m) ? m : null;
            for (int i = 0; i < rep.Fields.Count && bars.Count < MaxBars; i++)
            {
                var f = rep.Fields[i];
                JsonNode val = activeMap != null && activeMap.TryGetValue(f.Id, out var v) ? v : f.DefaultValue;
                float pct = 0.7f;
                if (f.Kind == "slider" && f.Max > f.Min && val != null && (val.Kind == JsonKind.Int || val.Kind == JsonKind.Float))
                    pct = (float)Math.Max(0.05, Math.Min(1.0, (val.AsDouble() - f.Min) / (f.Max - f.Min)));
                else if (f.Kind == "toggle")
                    pct = val != null && val.AsBool() ? 1f : 0.15f;
                bars.Add((f.Label, pct, TacSimMindEnvelopeModel.FormatValue(f, val), new Color(0.28f, 0.62f, 0.94f)));
            }
            _detailText.text = rep.Findings.Count > 0
                ? $"Findings ({rep.ErrorCount} err, {rep.WarningCount} warn): {rep.Findings[0].Message}"
                : "All envelope bounds, choices, and presets verified.";
            SetActionLabels("Clamp & Sync", "+ Aggressive", "+ Balanced", "+ Defensive");
        }

        private void RenderMindManifest(List<(string label, float pct, string value, Color color)> bars)
        {
            var rep = TacSimMindEnvelopeModel.AnalyzeDoctrineManifest(_doc);
            var suiteReady = TacSimMindEnvelopeModel.AnalyzeMindSuiteReadiness(_doc, "mind_manifest");
            LastDoctrineManifestReport = rep;
            LastMindSuiteReadiness = suiteReady;
            LastMindFleetMatrix = TacSimMindEnvelopeModel.AuditMindDoctrineFleetMatrix(new[]
            {
                new TacSimMindEnvelopeModel.StudioMindDoctrineBundleInput
                {
                    Id = !string.IsNullOrEmpty(rep.ContentId) ? rep.ContentId : (string.IsNullOrEmpty(rep.Name) ? "active_doctrine" : rep.Name),
                    ManifestDoc = _doc,
                },
            });
            _headerText.text = $"Mind Doctrine Manifest: {rep.Name} (Class {rep.DeclaredClass})  [Readiness {suiteReady.ReadinessScore}% {suiteReady.Grade}]";
            _telemetryText.text = $"Ops Ceiling: {rep.OpsCeiling}  |  Profiles: {rep.ProfileCount}  |  Functions: {rep.FunctionCount}  |  Memory Keys: {rep.MemoryKeyCount}\n{LastMindFleetMatrix.Summary}";
            _chartTitleText.text = "DOCTRINE MANIFEST FOOTPRINT";
            long cap = rep.DeclaredClass == "III" ? 4500L : rep.DeclaredClass == "II" ? 3000L : 1500L;
            bars.Add(("Ops Budget", (float)Math.Min(1.0, (double)rep.OpsCeiling / cap), $"{rep.OpsCeiling} / {cap} ops", rep.OpsCeiling > cap ? new Color(0.84f, 0.25f, 0.25f) : new Color(0.24f, 0.74f, 0.42f)));
            bars.Add(("Functions", (float)Math.Min(1.0, rep.FunctionCount / 20.0), $"{rep.FunctionCount} fn", new Color(0.28f, 0.62f, 0.94f)));
            bars.Add(("Memory Keys", (float)Math.Min(1.0, rep.MemoryKeyCount / 64.0), $"{rep.MemoryKeyCount} / 64 keys", new Color(0.56f, 0.44f, 0.92f)));
            _detailText.text = rep.Warnings.Count > 0 ? string.Join("\n", rep.Warnings) : $"ABI: {rep.MindAbi}  |  Source: {rep.SourceBytes} B";
            SetActionLabels("Normalize Doc", "Class I", "Class II", "Class III");
        }

        public bool TriggerApplyDoctrineManifestClassPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.MindManifest || string.IsNullOrWhiteSpace(presetId)) return false;
            var next = TacSimMindEnvelopeModel.ApplyDoctrineManifestClassPreset(_doc, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied doctrine manifest class preset '{presetId}'.");
            return true;
        }

        public int TriggerClampAndSyncEnvelope()
        {
            if (_doc == null || _shape != ComponentDocShape.MindEnvelope) return 0;
            var fixedDoc = TacSimMindEnvelopeModel.ClampAndSyncPresets(_doc, out int count);
            if (count > 0) _onCommitDoc?.Invoke(fixedDoc, $"Repaired & synced {count} envelope field/preset item(s).");
            return count;
        }

        public void TriggerAddEnvelopePreset(string presetName)
        {
            if (_doc == null || _shape != ComponentDocShape.MindEnvelope || string.IsNullOrWhiteSpace(presetName)) return;
            var next = TacSimMindEnvelopeModel.AddPreset(_doc, presetName);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Added mind envelope preset '{presetName.Trim()}'.");
        }

        public void TriggerApplyMindTemplate(string templateKind)
        {
            if (_doc == null || _shape != ComponentDocShape.MindScript || string.IsNullOrWhiteSpace(templateKind)) return;
            var next = _doc.Clone();
            next["source"] = JsonNode.FromString(TacSimMindScriptModel.BuildStarterTemplate(templateKind));
            _onCommitDoc?.Invoke(next, $"Applied {templateKind} Rhai mind template.");
        }

        public string TriggerGenerateEnvelopePosturePreset(string posture)
        {
            if (_doc == null || _shape != ComponentDocShape.MindEnvelope) return string.Empty;
            var next = TacSimMindEnvelopeModel.GeneratePosturePreset(_doc, posture, out string createdName);
            if (!string.IsNullOrEmpty(createdName))
                _onCommitDoc?.Invoke(next, $"Generated '{createdName}' posture preset.");
            return createdName;
        }

        public string TriggerDuplicateEnvelopePreset(string presetName)
        {
            if (_doc == null || _shape != ComponentDocShape.MindEnvelope || string.IsNullOrEmpty(presetName)) return string.Empty;
            var next = TacSimMindEnvelopeModel.DuplicatePreset(_doc, presetName, out string newName);
            if (!string.IsNullOrEmpty(newName))
                _onCommitDoc?.Invoke(next, $"Duplicated mind envelope preset as '{newName}'.");
            return newName;
        }

        public bool TriggerRemoveEnvelopePreset(string presetName)
        {
            if (_doc == null || _shape != ComponentDocShape.MindEnvelope || string.IsNullOrEmpty(presetName)) return false;
            var next = TacSimMindEnvelopeModel.RemovePreset(_doc, presetName, out bool removed, out _);
            if (removed)
                _onCommitDoc?.Invoke(next, $"Removed mind envelope preset '{presetName}'.");
            return removed;
        }

        public int TriggerRepairDoctrineManifest()
        {
            if (_doc == null || _shape != ComponentDocShape.MindManifest) return 0;
            var fixedDoc = TacSimMindEnvelopeModel.RepairDoctrineManifest(_doc, out int count);
            if (count > 0) _onCommitDoc?.Invoke(fixedDoc, $"Normalized {count} doctrine manifest field(s).");
            return count;
        }

        public TacSimMindEnvelopeModel.StudioMindSuiteHealResult TriggerHealMindSuite(
            TacSimMindEnvelopeModel.StudioMindSuiteTriadContext triad = null)
        {
            if (_doc == null) return null;
            string suiteKind = _shape == ComponentDocShape.MindScript
                ? "mind_script"
                : _shape == ComponentDocShape.MindEnvelope
                    ? "mind_envelope"
                    : _shape == ComponentDocShape.MindManifest
                        ? "mind_manifest"
                        : "unknown";
            if (suiteKind == "unknown") return null;
            var res = TacSimMindEnvelopeModel.HealMindSuite(_doc, suiteKind, triad);
            if (res.Changed)
                _onCommitDoc?.Invoke(res.Doc, $"Healed {suiteKind} ({res.TotalActions} action(s), readiness {res.BeforeReadiness.ReadinessScore}% -> {res.AfterReadiness.ReadinessScore}%).");
            return res;
        }

        private void RenderGoodsTable(List<(string label, float pct, string value, Color color)> bars)
        {
            var goodsReadiness = TacSimGoodsAuditModel.AnalyzeCatalogReadiness(_doc);
            LastGoodsCatalogReadiness = goodsReadiness;
            var goods = _doc["goods"].AsArray();
            if (goods == null || goods.Count == 0)
            {
                _headerText.text = $"Goods Catalog (0 goods)  [Readiness {goodsReadiness.ReadinessScore}% {goodsReadiness.Grade}]";
                return;
            }
            JsonNode good = goods[0];
            for (int i = 0; i < goods.Count; i++)
            {
                if (string.Equals(goods[i].Str("id", string.Empty), _entryId, StringComparison.Ordinal))
                {
                    good = goods[i];
                    break;
                }
            }
            _entryId = good.Str("id", string.Empty);
            double massKg = good["measures"].IsObject ? good["measures"].Double("si.mass_kg", 1000.0) : 1000.0;
            double volL = good["measures"].IsObject ? good["measures"].Double("si.volume_l", 1000.0) : 1000.0;
            double price = good.Double("reference_major", 100.0);
            string stow = good.Str("stowage", "stow.bulk");
            var calc = TacSimContentStudioModel.ComputeHoldStowage(massKg, volL, stow);
            _headerText.text = $"{good.Str("label", _entryId)} ({_entryId})  [{stow}]";
            _telemetryText.text =
                $"Reference Price: {price:0.##} cr/{good.Str("quote_unit", "t")}  |  Unit Mass: {massKg:0.#} kg  |  Volume: {volL:0.#} L\n" +
                $"Dray: {calc.DrayMaxUnits} ({calc.DrayLimitingFactor})  |  Dray-P: {calc.DrayPMaxUnits} ({calc.DrayPLimitingFactor})";
            _chartTitleText.text = "DRAY & DRAY-P HOLD UTILIZATION";
            bars.Add(("Dray Mass", (float)Math.Min(1.0, (calc.DrayMaxUnits * massKg) / 100000.0), $"{calc.DrayMaxUnits * massKg / 1000.0:0.#} / 100 t", new Color(0.28f, 0.62f, 0.94f)));
            bars.Add(("Dray Volume", (float)Math.Min(1.0, (calc.DrayMaxUnits * volL) / 120000.0), $"{calc.DrayMaxUnits * volL / 1000.0:0.#} / 120 m3", new Color(0.84f, 0.56f, 0.20f)));
            bars.Add(("Dray-P Mass", (float)Math.Min(1.0, (calc.DrayPMaxUnits * massKg) / 86000.0), $"{calc.DrayPMaxUnits * massKg / 1000.0:0.#} / 86 t", new Color(0.24f, 0.74f, 0.42f)));
            bars.Add(("Dray-P Vol", (float)Math.Min(1.0, (calc.DrayPMaxUnits * volL) / 103200.0), $"{calc.DrayPMaxUnits * volL / 1000.0:0.#} / 103.2 m3", new Color(0.56f, 0.44f, 0.92f)));
            var goodsAudit = TacSimGoodsAuditModel.Audit(_doc);
            LastGoodsAudit = goodsAudit;
            var holdPlan = TacSimGoodsAuditModel.PlanMixedHoldCargo(_doc, CargoPlannerHullId);
            LastHoldCargoPlan = holdPlan;
            var valueChain = TacSimGoodsAuditModel.AnalyzeValueChain(_doc);
            LastGoodsValueChain = valueChain;
            var densityBench = TacSimGoodsAuditModel.BenchmarkEconomyDensity(_doc);
            LastGoodsEconomyDensity = densityBench;
            LastCatalogEconomyNetwork = TacSimSupplyChainModel.AuditCatalogEconomyNetwork(
                new[]
                {
                    new TacSimSupplyChainModel.StudioEconomyNetworkPackInput
                    {
                        PackId = "market/goods.json",
                        Doc = _doc,
                    },
                });
            _headerText.text = $"{good.Str("label", _entryId)} ({_entryId})  [{stow}]  [Readiness {goodsReadiness.ReadinessScore}% {goodsReadiness.Grade}]";
            string coLoadLine = holdPlan.BestCoLoad != null
                ? $"\nCo-Load ({holdPlan.HullId}): {holdPlan.BestCoLoad.DenseUnits}x {holdPlan.BestCoLoad.DenseGoodId} + {holdPlan.BestCoLoad.BulkyUnits}x {holdPlan.BestCoLoad.BulkyGoodId} = {holdPlan.BestCoLoad.TotalValueCr} cr (+{holdPlan.BestCoLoad.ValueLiftPct:0.#}% lift, {holdPlan.BestCoLoad.MassFillPct:0.#}%m/{holdPlan.BestCoLoad.VolumeFillPct:0.#}%v)"
                : string.Empty;
            string vcLine = $"\nValue Chain: Grade {valueChain.ValueChainGrade} ({valueChain.ValueChainScore}%)  |  Ore {valueChain.OreAvgCrPerTonne} -> Refined {valueChain.RefinedAvgCrPerTonne} cr/t ({valueChain.OverallRefinedToOreRatio.ToString("0.##", CultureInfo.InvariantCulture)}x)  |  Inverted: {valueChain.InvertedLinkCount}, Under 2.5x: {valueChain.UnderBreakEvenCount}, Outliers: {valueChain.HoldOutlierCount}";
            _detailText.text =
                $"Full Dray cargo value: {calc.DrayMaxUnits * price:0} cr  |  Full Dray-P cargo value: {calc.DrayPMaxUnits * price:0} cr\n" +
                $"Catalog Economy: {goodsAudit.EconomyScore}% ({goodsAudit.TotalGoods} goods, {goodsAudit.StowageClassCount} stowage classes, Top Dray: {goodsAudit.TopHoldGoodLabel} @ {goodsAudit.TopHoldValueCr} cr)" +
                coLoadLine + vcLine + "\n" + densityBench.Summary + "\n" + LastCatalogEconomyNetwork.Summary + TacSimGunCatalogModel.SuiteScopeNote;
            SetActionLabels("Price +10%", "Price -10%", "Mass +100kg", "Mass -100kg");
        }

        public void SetCargoPlannerHull(string hullId)
        {
            CargoPlannerHullId = string.Equals(hullId, "dray_p", StringComparison.Ordinal) ? "dray_p" : "dray";
            if (_doc != null && _shape == ComponentDocShape.GoodsTable)
                Refresh(_doc, _entryId, _catalog, _guns, _hullUnits);
        }

        public string TriggerStampGoodPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.GoodsTable || string.IsNullOrWhiteSpace(presetId)) return string.Empty;
            var next = TacSimGoodsAuditModel.StampGoodPreset(_doc, presetId, out string createdId);
            if (string.IsNullOrEmpty(createdId)) return string.Empty;
            _entryId = createdId;
            _onCommitDoc?.Invoke(next, $"Stamped good archetype preset '{presetId}' as '{createdId}'.");
            _onSelectEntry?.Invoke(createdId);
            return createdId;
        }

        public TacSimGoodsAuditModel.StudioGoodsPriceNormalizeResult TriggerNormalizeGoodsPriceTiers()
        {
            if (_doc == null || _shape != ComponentDocShape.GoodsTable)
                return new TacSimGoodsAuditModel.StudioGoodsPriceNormalizeResult();
            var next = TacSimGoodsAuditModel.NormalizePriceTiers(_doc, out var res);
            if (res.AdjustedCount > 0)
            {
                _onCommitDoc?.Invoke(
                    next,
                    $"Normalized {res.AdjustedCount} commodity price tier(s) (score {res.ScoreBefore}% -> {res.ScoreAfter}%).");
            }
            return res;
        }

        public TacSimGoodsAuditModel.StudioGoodsCatalogFullHealResult TriggerHealGoodsCatalogFull()
        {
            if (_doc == null || _shape != ComponentDocShape.GoodsTable) return null;
            var res = TacSimGoodsAuditModel.HealCatalogFull(_doc);
            if (res != null && res.Changed)
                _onCommitDoc?.Invoke(res.Doc, $"Healed goods catalog ({res.TotalActions} action(s), readiness {res.BeforeReadiness.ReadinessScore}% -> {res.AfterReadiness.ReadinessScore}%).");
            return res;
        }

        private void RenderWorkshopTariff(List<(string label, float pct, string value, Color color)> bars)
        {
            var prev = TacSimComponentStudioModel.ComputeWorkshopTariffPreview(_doc);
            var readiness = TacSimWorkshopCabAuditModel.AnalyzeWorkshopTariffReadiness(_doc);
            var audit = readiness.Audit;
            LastWorkshopReadiness = readiness;
            LastWorkshopAudit = audit;
            LastCatalogFieldOpsSuite = TacSimResourceToolAuditModel.AuditCatalogFieldOpsSuite(new[]
            {
                new TacSimResourceToolAuditModel.StudioFieldOpsSuitePackInput { PackId = "workshop_tariff", Doc = _doc },
            }, _catalog?.Goods, _catalog?.Units);
            var lanceEst = TacSimWorkshopCabAuditModel.EstimateFleetRefitBill(_doc, new TacSimWorkshopCabAuditModel.StudioFleetRefitRequest
            {
                StructuralPoints = 150,
                RebuiltSections = 1,
                RepairedComponents = 1,
                ReplacedComponents = 1,
                AmmoRounds = 40,
                RearmOps = 1,
                OperatorMultiplierPermille = 1200,
                FleetSize = 4,
                BerthCount = 2,
            });
            LastFleetRefitEstimate = lanceEst;
            _headerText.text = prev.ExceedsBayCeiling
                ? "Workshop Tariff Schedule  [EXCEEDS 1,000 cr BAY CEILING]"
                : "Workshop Tariff Schedule  [Within 1,000 cr Bay Ceiling]";
            string tankLine = audit.Estimates.Count > 0
                ? $"  |  Tank Turnaround: {audit.Estimates[0].BaseBillCr} cr ({audit.Estimates[0].MinBillCr}..{audit.Estimates[0].MaxBillCr} cr)"
                : string.Empty;
            _telemetryText.text =
                $"Tariff Readiness: Grade {readiness.Grade} ({readiness.ReadinessScore}%) | Headroom: {readiness.BayCeilingHeadroomCr:0.##} cr ({readiness.BayCeilingUtilizationPct}%) | Refit Labor: {prev.ReplaceComponentCr:0.##} cr ({prev.ReplaceComponentHours:0.#} IC hr)  |  Operator Band: {prev.RefitMinCr:0.#} cr to {prev.RefitMaxCr:0.#} cr{tankLine}\n" +
                $"Structural: {prev.RepairPointCr:0.##} cr/pt ({prev.RepairPointSec}s)  |  Rebuild: {prev.ReconstructSectionCr:0.#} cr  |  4-Hull Lance (2 berths): {lanceEst.FleetTotalBillCr} cr ({lanceEst.FleetWallHours:0.#}h)";
            _chartTitleText.text = "WORKSHOP TARIFF SCHEDULE VS 1,000 CR CEILING";
            bars.Add(("Component Rep", (float)Math.Min(1.0, prev.RepairComponentCr / 1000.0), $"{prev.RepairComponentCr:0.#} cr ({prev.RepairComponentHours:0.#}h)", new Color(0.28f, 0.62f, 0.94f)));
            bars.Add(("Refit Base", (float)Math.Min(1.0, prev.ReplaceComponentCr / 1000.0), $"{prev.ReplaceComponentCr:0.#} cr ({prev.ReplaceComponentHours:0.#}h)", new Color(0.24f, 0.74f, 0.42f)));
            bars.Add(("Refit Max", (float)Math.Min(1.0, prev.RefitMaxCr / 1000.0), $"{prev.RefitMaxCr:0.#} cr ({prev.MaxMult:0.#}x)", prev.ExceedsBayCeiling ? new Color(0.88f, 0.28f, 0.28f) : new Color(0.84f, 0.56f, 0.20f)));
            bars.Add(("Rebuild Sec", (float)Math.Min(1.0, prev.ReconstructSectionCr / 1000.0), $"{prev.ReconstructSectionCr:0.#} cr ({prev.ReconstructSectionHours:0.#}h)", new Color(0.56f, 0.44f, 0.92f)));
            _detailText.text = audit.Findings.Count > 0 ? audit.Findings[0].Message : _doc.Str("note", string.Empty);
            SetActionLabels("Refit +50cr", "Refit -50cr", "Repair +0.25", "Max Mult +0.1x");
        }

        private void RenderCabTemplates(List<(string label, float pct, string value, Color color)> bars)
        {
            var cabReadiness = TacSimWorkshopCabAuditModel.AnalyzeCabTemplatesReadiness(_doc, _catalog != null ? _catalog.Units : null);
            var cabAudit = cabReadiness.Audit;
            LastCabTemplatesReadiness = cabReadiness;
            LastCabTemplatesAudit = cabAudit;
            LastCatalogFieldOpsSuite = TacSimResourceToolAuditModel.AuditCatalogFieldOpsSuite(new[]
            {
                new TacSimResourceToolAuditModel.StudioFieldOpsSuitePackInput { PackId = "cab_templates", Doc = _doc },
            }, _catalog?.Goods, _catalog?.Units);
            var templates = _doc["templates"].AsObject();
            if (templates == null || templates.Count == 0) return;
            JsonNode tmpl = null;
            if (!string.IsNullOrEmpty(_entryId) && templates.TryGetValue(_entryId, out JsonNode found))
                tmpl = found;
            if (tmpl == null)
            {
                foreach (var kv in templates)
                {
                    _entryId = kv.Key;
                    tmpl = kv.Value;
                    break;
                }
            }
            if (tmpl == null) return;
            var logi = tmpl["logistics"];
            int appliesCount = tmpl["applies"].IsArray ? tmpl["applies"].Count : 0;
            _headerText.text = $"Cab Template: {_entryId}  ({appliesCount} units · {cabAudit.CoveredUnitCount} total covered)";
            _telemetryText.text =
                $"Cab Fleet Readiness: Grade {cabReadiness.Grade} ({cabReadiness.ReadinessScore}%) | Coverage: {cabReadiness.FleetCoveragePct}% | Berths: {logi.Int("berths", 1)}  |  Occupant Allowance: {logi.Int("occupant_allowance_kg", 100)} kg  |  Payload Ceiling: {logi.Int("payload_ceiling_kg", 220)} kg  |  Audit: {cabAudit.ErrorCount} err, {cabAudit.WarningCount} warn";
            _chartTitleText.text = "CAB TEMPLATE COVERAGE & LOGISTICS";
            bars.Add(("Applied Units", (float)Math.Min(1.0, appliesCount / 12.0), $"{appliesCount} designs", new Color(0.28f, 0.62f, 0.94f)));
            bars.Add(("Payload Cap", (float)Math.Min(1.0, logi.Double("payload_ceiling_kg", 220.0) / 500.0), $"{logi.Int("payload_ceiling_kg", 220)} kg", new Color(0.24f, 0.74f, 0.42f)));
            var sb = new StringBuilder("Applies to: ");
            if (tmpl["applies"].IsArray)
            {
                for (int i = 0; i < tmpl["applies"].Count; i++)
                {
                    if (i > 0) sb.Append(", ");
                    sb.Append(tmpl["applies"][i].AsString());
                }
            }
            if (cabAudit.Findings.Count > 0)
                sb.Append($" | {cabAudit.Findings[0].Code}: {cabAudit.Findings[0].Message}");
            _detailText.text = sb.ToString();
            SetActionLabels("Berths +1", "Berths -1", "Payload +50kg", "Payload -50kg");
        }

        public void TriggerClampWorkshopBayCeiling()
        {
            if (_doc == null || _shape != ComponentDocShape.WorkshopTariff) return;
            var next = TacSimWorkshopCabAuditModel.ClampTariffToBayCeiling(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Clamped workshop tariff to 1,000 cr bay ceiling ({fixedCount} field(s)).");
        }

        public TacSimWorkshopCabAuditModel.StudioWorkshopTariffHealResult TriggerHealWorkshopTariffCompliance()
        {
            if (_doc == null || _shape != ComponentDocShape.WorkshopTariff) return null;
            var res = TacSimWorkshopCabAuditModel.HealWorkshopTariffCompliance(_doc);
            if (res != null && res.Changed) _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        public bool TriggerApplyWorkshopTariffPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.WorkshopTariff) return false;
            var next = TacSimWorkshopCabAuditModel.ApplyWorkshopTariffPreset(_doc, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied workshop tariff schedule preset '{presetId}'.");
            return true;
        }

        public void TriggerRepairCabTemplates()
        {
            if (_doc == null || _shape != ComponentDocShape.CabTemplates) return;
            var next = TacSimWorkshopCabAuditModel.RepairCabTemplateConflicts(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Repaired {fixedCount} cab template conflict(s).");
        }

        public int TriggerAutoAssignUncoveredCabUnits()
        {
            if (_doc == null || _shape != ComponentDocShape.CabTemplates) return 0;
            var next = TacSimWorkshopCabAuditModel.AutoAssignUncoveredCabUnits(_doc, _catalog?.Units, out int assignedCount);
            if (assignedCount > 0) _onCommitDoc?.Invoke(next, $"Assigned {assignedCount} uncovered ground unit(s) to canonical cab templates.");
            return assignedCount;
        }

        public TacSimWorkshopCabAuditModel.StudioCabTemplatesHealResult TriggerHealCabTemplatesFull()
        {
            if (_doc == null || _shape != ComponentDocShape.CabTemplates) return null;
            var res = TacSimWorkshopCabAuditModel.HealCabTemplatesFull(_doc, _catalog != null ? _catalog.Units : null);
            if (res != null && res.Changed) _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        private void RenderToolDef(List<(string label, float pct, string value, Color color)> bars)
        {
            var summary = TacSimComponentStudioModel.ComputeToolRoleSummary(_doc);
            var toolReadiness = TacSimResourceToolAuditModel.AnalyzeMiningToolReadiness(_doc, MiningShiftHours);
            var sortie = toolReadiness.Sortie;
            var shift = TacSimResourceToolAuditModel.SimulateMiningShift(
                _doc, MiningShiftHours, MiningShiftDistanceKm, MiningShiftRichness);
            var bench = toolReadiness.Benchmark;
            LastMiningToolReadiness = toolReadiness;
            LastToolSortieAudit = sortie;
            LastMiningShift = shift;
            LastMiningToolBenchmark = bench;
            string toolPackId = _doc.Str("id", "active_tool");
            LastCatalogFieldOpsSuite = TacSimResourceToolAuditModel.AuditCatalogFieldOpsSuite(new[]
            {
                new TacSimResourceToolAuditModel.StudioFieldOpsSuitePackInput { PackId = string.IsNullOrEmpty(toolPackId) ? "active_tool" : toolPackId, Doc = _doc },
            }, _catalog?.Goods, _catalog?.Units);
            _headerText.text = $"Mining Tool: {_doc.Str("label", _doc.Str("id", "tool"))}  [{summary.RoleKind}]";
            string extra = sortie.RoleKind == "battery"
                ? $"\nSortie: {sortie.RegolithRangeKm:0.#} km regolith ({sortie.OutAndBackRadiusKm:0.#} km radius) | {sortie.DrillCyclesBeforeReserve} drill cycles | {sortie.FullRechargeHours:0.#}h recharge"
                : sortie.RoleKind == "scanner"
                    ? $"\nFootprint: {sortie.ScanSideM}m ({sortie.ScanAreaKm2:0.##} km2) | Sounding: {sortie.SoundSideM}m | Quiet: {sortie.QuietSideM}m"
                    : sortie.RoleKind == "drill"
                        ? $"\nSortie: {sortie.MaxCyclesOnRefBattery} cycles ({sortie.SortieHoursOnRefBattery:0.#}h) | Rich: {sortie.RichYieldTonnesPerHour:0.#} t/hr ({sortie.RichYieldPerSortieT} t/charge)"
                        : string.Empty;
            string shiftLine = shift.Reachable
                ? $"\nShift ({shift.ShiftHours}h @ {shift.SiteDistanceKm:0.#}km {shift.Richness}): {shift.TotalTonnes}t ({shift.TonnesPerHour:0.#} t/hr, {shift.SortiesPerShift} sorties, limit {shift.LimitingFactor}, {shift.GrossRevenueCr} cr)"
                : $"\nShift ({shift.SiteDistanceKm:0.#}km): Out of range ({shift.TransitCu} cu > {shift.UsableCu} cu usable)";
            string benchLine = $"\nCompliance: Grade {toolReadiness.Grade} ({toolReadiness.ReadinessScore}%) | 9-Cell Benchmark: {bench.BenchmarkScore}% ({bench.EfficiencyGrade}, Rank #{bench.CurrentRank}) | Avg {bench.AvgShiftRevenueCr} cr ({bench.AvgTonnesPerHour:0.#} t/hr, {bench.ReachableCellCount}/9 reach, bottleneck {bench.DominantBottleneck})\n{LastCatalogFieldOpsSuite.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
            _telemetryText.text = string.Join("\n", summary.Highlights) + extra + shiftLine + benchLine;
            _chartTitleText.text = "MINING TOOL PERFORMANCE METRICS";
            for (int i = 0; i < summary.Highlights.Count && i < MaxBars - 1; i++)
                bars.Add(($"Metric {i + 1}", 0.72f, summary.Highlights[i], new Color(0.28f, 0.74f, 0.68f)));
            bars.Add(("Shift Yield", (float)Math.Min(1.0, shift.TotalTonnes / 48.0), $"{shift.TotalTonnes}t ({shift.GrossRevenueCr} cr)", shift.Reachable ? new Color(0.24f, 0.74f, 0.42f) : new Color(0.84f, 0.25f, 0.25f)));
            _detailText.text = sortie.Findings.Count > 0 ? $"{sortie.Findings[0].Code}: {sortie.Findings[0].Message}" : _doc.Str("note", string.Empty);
            if (sortie.RoleKind == "battery")
                SetActionLabels("Fix Bounds", "Mk1 100k", "Rapid 80k", "Long 160k");
            else if (sortie.RoleKind == "scanner")
                SetActionLabels("Fix Bounds", "Mk1 Mast", "Wide 64c", "Stealth");
            else
                SetActionLabels("Fix Bounds", "Mk1 Core", "Fast Auger", "Deep Bore");
        }

        public void SetMiningShiftParams(int shiftHours, double siteDistanceKm, string richness)
        {
            MiningShiftHours = Math.Max(1, Math.Min(24, shiftHours));
            MiningShiftDistanceKm = Math.Max(0.5, Math.Min(25.0, Math.Round(siteDistanceKm, 1, MidpointRounding.AwayFromZero)));
            MiningShiftRichness = richness == "lean" || richness == "rich" ? richness : "fair";
            if (_doc != null && _shape == ComponentDocShape.ToolDef)
                Refresh(_doc, _entryId, _catalog, _guns, _hullUnits);
        }

        public bool TriggerApplyMiningToolPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.ToolDef || string.IsNullOrWhiteSpace(presetId)) return false;
            var next = TacSimResourceToolAuditModel.ApplyMiningToolPreset(_doc, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied mining tool preset '{presetId}'.");
            return true;
        }

        public string TriggerApplyOptimalMiningPreset()
        {
            if (_doc == null || _shape != ComponentDocShape.ToolDef) return string.Empty;
            var next = TacSimResourceToolAuditModel.ApplyOptimalMiningPreset(
                _doc, out string appliedPresetId, out int gainCr, MiningShiftHours);
            if (!string.IsNullOrEmpty(appliedPresetId))
                _onCommitDoc?.Invoke(next, $"Upgraded mining tool to optimal preset '{appliedPresetId}' (+{gainCr} cr/shift avg).");
            return appliedPresetId;
        }

        private void RenderResourceTable(List<(string label, float pct, string value, Color color)> bars)
        {
            var resReadiness = TacSimResourceToolAuditModel.AnalyzeResourceTableReadiness(_doc, _catalog != null ? _catalog.Goods : null);
            var resAudit = resReadiness.Audit;
            LastResourceTableReadiness = resReadiness;
            LastResourceAudit = resAudit;
            LastCatalogFieldOpsSuite = TacSimResourceToolAuditModel.AuditCatalogFieldOpsSuite(new[]
            {
                new TacSimResourceToolAuditModel.StudioFieldOpsSuitePackInput { PackId = "resources", Doc = _doc },
            }, _catalog?.Goods, _catalog?.Units);
            var list = _doc["resources"].AsArray();
            int count = list != null ? list.Count : 0;
            _headerText.text = $"Mineral Resource Table ({count} definitions · {resAudit.CoveredFamilyCount} linked to goods)";
            _telemetryText.text = $"Resource Readiness: Grade {resReadiness.Grade} ({resReadiness.ReadinessScore}%)  |  Market Coverage: {resReadiness.GoodsFamilyCoveragePct}%  |  Audit: {resReadiness.TotalErrors} errors, {resReadiness.TotalWarnings} warnings  |  Orphan families: {resAudit.OrphanFamilyCount}\n{LastCatalogFieldOpsSuite.Summary}{TacSimGunCatalogModel.SuiteScopeNote}";
            _chartTitleText.text = "RESOURCE DEFINITIONS";
            if (list != null)
            {
                for (int i = 0; i < list.Count && i < MaxBars; i++)
                    bars.Add((list[i].Str("code", $"R{i}"), 0.65f, $"{list[i].Str("label", string.Empty)} [{list[i].Str("family", string.Empty)}]", new Color(0.32f, 0.62f, 0.88f)));
            }
            _detailText.text = resAudit.Findings.Count > 0 ? $"{resAudit.Findings[0].Code}: {resAudit.Findings[0].Message}" : "All resource codes and family cross-references verified.";
            SetActionLabels("Fix Codes", "+ Raw Ore", "+ Alloy", "+ Spares");
        }

        public string TriggerStampResourcePreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.ResourceTable || string.IsNullOrWhiteSpace(presetId)) return string.Empty;
            var next = TacSimResourceToolAuditModel.StampResourcePreset(_doc, presetId, out string createdId, out string createdCode);
            if (string.IsNullOrEmpty(createdId)) return string.Empty;
            _onCommitDoc?.Invoke(next, $"Stamped resource preset '{presetId}' as {createdId} ({createdCode}).");
            return createdId;
        }

        public void TriggerNormalizeResourceCodes()
        {
            if (_doc == null || _shape != ComponentDocShape.ResourceTable) return;
            var next = TacSimResourceToolAuditModel.NormalizeResourceCodes(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Normalized {fixedCount} resource ticker code(s).");
        }

        public void TriggerNormalizeToolParams()
        {
            if (_doc == null || _shape != ComponentDocShape.ToolDef) return;
            var next = TacSimResourceToolAuditModel.NormalizeToolSortieParams(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Normalized {fixedCount} mining tool parameter bound(s).");
        }

        public TacSimResourceToolAuditModel.StudioResourceTableHealResult TriggerHealResourceTable()
        {
            if (_doc == null || _shape != ComponentDocShape.ResourceTable) return null;
            var res = TacSimResourceToolAuditModel.HealResourceTable(_doc, _catalog?.Goods);
            if (res != null && res.Changed) _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        public TacSimResourceToolAuditModel.StudioMiningToolHealResult TriggerHealMiningTool()
        {
            if (_doc == null || _shape != ComponentDocShape.ToolDef) return null;
            var res = TacSimResourceToolAuditModel.HealMiningTool(_doc, MiningShiftHours);
            if (res != null && res.Changed) _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        public void TriggerNormalizeSpaceMountBounds()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return;
            var next = TacSimSpaceMountBallisticsModel.NormalizeBounds(_doc, _entryId, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Normalized {fixedCount} space mount bound(s) on {_entryId}.");
        }

        public void TriggerNormalizeSensorBounds()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return;
            var next = TacSimSensorEwMatrixModel.NormalizeBounds(_doc, _entryId, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Normalized {fixedCount} sensor counter-detection bound(s) on {_entryId}.");
        }

        public TacSimHullLayupAuditModel.StudioHullLayupFleetHealResult TriggerHealHullLayupFleetPack()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return null;
            var res = TacSimHullLayupAuditModel.HealFleetPack(_doc, _hullUnits, _catalog?.Goods);
            if (res != null && res.Changed) _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        public void SetShipyardSlipways(int standardSlipways, int heavySlipways)
        {
            ShipyardStandardSlipways = Math.Max(1, Math.Min(8, standardSlipways));
            ShipyardHeavySlipways = Math.Max(1, Math.Min(8, heavySlipways));
            if (_doc != null && _shape == ComponentDocShape.RulesPack)
                Refresh(_doc, _entryId, _catalog, _guns, _hullUnits);
        }

        public string TriggerStampHullLayupPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrWhiteSpace(presetId)) return string.Empty;
            var next = TacSimHullLayupAuditModel.StampHullLayupPreset(_doc, presetId, out string createdId);
            if (string.IsNullOrEmpty(createdId)) return string.Empty;
            _entryId = createdId;
            _onCommitDoc?.Invoke(next, $"Stamped shipyard hull layup preset '{presetId}' as '{createdId}'.");
            _onSelectEntry?.Invoke(createdId);
            return createdId;
        }

        public bool TriggerApplyResolutionPreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return false;
            var next = TacSimBallisticsPowerModel.ApplyResolutionCurvePreset(_doc, _entryId, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied direct-fire resolution preset '{presetId}' to {_entryId}.");
            return true;
        }

        public int TriggerRepairIndustryPack(double targetCrPerHour = 120.0)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return 0;
            var next = TacSimIndustryAuditModel.RepairIndustryPack(_doc, _catalog?.Goods, out int fixedCount, targetCrPerHour);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Healed {fixedCount} industry recipe issue(s).");
            return fixedCount;
        }

        public TacSimIndustryAuditModel.StudioIndustryPackFullHealResult TriggerHealIndustryPackFull(
            double targetCrPerHour = 120.0,
            double targetMarginPct = 25.0)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return null;
            var res = TacSimIndustryAuditModel.HealPackFull(_doc, _catalog?.Goods, targetCrPerHour, targetMarginPct);
            if (res.Changed)
            {
                _onCommitDoc?.Invoke(
                    res.Doc,
                    $"Healed industry pack ({res.TotalFixes} fix(es): Grade {res.BeforeGrade} {res.BeforeScore}% -> Grade {res.AfterGrade} {res.AfterScore}%).");
            }
            return res;
        }

        public string TriggerStampIndustryRecipePreset(string presetId)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return string.Empty;
            var next = TacSimIndustryAuditModel.StampIndustryRecipePreset(_doc, presetId, out string createdId);
            if (string.IsNullOrEmpty(createdId)) return string.Empty;
            _onCommitDoc?.Invoke(next, $"Stamped industry recipe preset '{presetId}' as '{createdId}'.");
            _onSelectEntry?.Invoke(createdId);
            return createdId;
        }

        public TacSimIndustryAuditModel.StudioAutoBalanceReport TriggerAutoBalanceIndustryWorkUnits(double targetCrPerHour = 120.0)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return new TacSimIndustryAuditModel.StudioAutoBalanceReport();
            var next = TacSimIndustryAuditModel.AutoBalanceAllRecipeWorkUnits(_doc, _catalog?.Goods, out var rep, targetCrPerHour);
            if (rep.AdjustedCount > 0)
                _onCommitDoc?.Invoke(next, $"Balanced work_units on {rep.AdjustedCount} industry recipe(s) to {targetCrPerHour:0} cr/hr band (median {rep.PreviousMedianCrPerHour:0.#} -> {rep.NextMedianCrPerHour:0.#} cr/hr).");
            return rep;
        }

        public int TriggerRebalanceUnderwaterRecipes(double targetMarginPct = 25.0)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return 0;
            var next = TacSimSupplyChainModel.RebalanceUnderwaterRecipes(_doc, _catalog?.Goods, out var fixedIds, targetMarginPct);
            if (fixedIds.Count > 0)
                _onCommitDoc?.Invoke(next, $"Rebalanced {fixedIds.Count} underwater recipe(s) to >= +{targetMarginPct:0}% margin.");
            return fixedIds.Count;
        }

        public int TriggerRepairGovernedHardware()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return 0;
            var next = TacSimHardwareRelayModel.RepairGovernedHardware(_doc, _entryId, _catalog?.Goods, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Normalized {fixedCount} governed hardware field(s) on {_entryId}.");
            return fixedCount;
        }

        public TacSimHardwareRelayModel.StudioGovernedHardwarePackHealResult TriggerHealGovernedHardwarePack()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return null;
            var res = TacSimHardwareRelayModel.HealPack(_doc, _catalog?.Goods);
            if (res != null && res.Changed)
                _onCommitDoc?.Invoke(res.Doc, $"Healed governed hardware pack ({res.TotalActions} action(s): Grade {res.BeforeReadiness.Grade} -> {res.AfterReadiness.Grade}).");
            return res;
        }

        public TacSimBallisticsPowerModel.StudioBallisticsPowerPackHealResult TriggerHealBallisticsPowerPack()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return null;
            var res = TacSimBallisticsPowerModel.HealPack(_doc);
            if (res != null && res.Changed)
                _onCommitDoc?.Invoke(res.Doc, $"Healed ballistics/power pack ({res.TotalActions} action(s): Grade {res.BeforeReadiness.Grade} -> {res.AfterReadiness.Grade}).");
            return res;
        }

        public TacSimEncounterStudioModel.StudioEncounterSuiteHealResult TriggerHealEncounterSuite()
        {
            if (_doc == null) return null;
            string suiteKind = _shape == ComponentDocShape.RaidersTable
                ? "raiders_table"
                : _shape == ComponentDocShape.ProvingScenarios
                    ? "proving_scenarios"
                    : _shape == ComponentDocShape.PicketCast
                        ? "picket_cast"
                        : "unknown";
            if (suiteKind == "unknown") return null;
            var res = TacSimEncounterStudioModel.HealEncounterSuite(_doc, suiteKind, _catalog);
            if (res != null && res.Changed)
                _onCommitDoc?.Invoke(res.Doc, $"Healed {suiteKind} encounter suite ({res.TotalActions} action(s): Grade {res.BeforeReadiness.Grade} -> {res.AfterReadiness.Grade}).");
            return res;
        }

        public int TriggerRepairSpaceFit()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return 0;
            var next = TacSimSpaceFitAuditModel.RepairSpaceFit(_doc, _entryId, out int fixedCount, _guns);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Healed {fixedCount} space fit issue(s) on {_entryId}.");
            return fixedCount;
        }

        public TacSimSpaceFitAuditModel.StudioSpaceFitPackHealResult TriggerHealSpaceFitPack()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return null;
            var res = TacSimSpaceFitAuditModel.HealPack(_doc, _catalog?.Units, _guns);
            if (res != null && res.Changed) _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        public TacSimSpaceMountBallisticsModel.StudioSpaceMountPackHealResult TriggerHealSpaceMountPack()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return null;
            var res = TacSimSpaceMountBallisticsModel.HealPack(_doc);
            if (res != null && res.Changed) _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        public TacSimSensorEwMatrixModel.StudioSensorEwPackHealResult TriggerHealSensorEwPack()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return null;
            var res = TacSimSensorEwMatrixModel.HealPack(_doc);
            if (res != null && res.Changed) _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        public void TriggerNormalizeGroundWeaponBounds()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return;
            var next = TacSimGroundWeaponAuditModel.NormalizeBounds(_doc, _entryId, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Normalized {fixedCount} ground weapon bound(s) on {_entryId}.");
        }

        public TacSimGroundWeaponAuditModel.StudioGroundWeaponPackHealResult TriggerHealGroundWeaponArsenal()
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack) return null;
            var res = TacSimGroundWeaponAuditModel.HealPack(_doc, null, _guns);
            if (res != null && res.Changed) _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        public int TriggerHealArenaGraphAndSpawns()
        {
            if (_doc == null) return 0;
            var next = TacSimArenaRouteAuditModel.HealGraphAndSpawns(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Healed {fixedCount} arena waypoint / spawn / mode issue(s).");
            return fixedCount;
        }

        public int TriggerAutoBalanceArenaFairness()
        {
            if (_doc == null) return 0;
            var next = TacSimArenaRouteAuditModel.AutoBalanceFairness(_doc, out int fixesCount);
            if (fixesCount > 0) _onCommitDoc?.Invoke(next, $"Auto-balanced {fixesCount} arena match fairness issue(s).");
            return fixesCount;
        }

        public TacSimArenaRouteAuditModel.StudioArenaFullHealResult TriggerHealArenaFull()
        {
            if (_doc == null) return null;
            var res = TacSimArenaRouteAuditModel.HealArenaFull(_doc);
            if (res != null && res.Changed)
                _onCommitDoc?.Invoke(res.Doc, $"Healed arena ({res.TotalActions} action(s), readiness {res.BeforeReadiness.ReadinessScore}% -> {res.AfterReadiness.ReadinessScore}%).");
            return res;
        }

        public void TriggerMoveArenaKeySpot(string spotName, int x, int y)
        {
            if (_doc == null || string.IsNullOrEmpty(spotName)) return;
            var next = TacSimArenaStudioModel.MoveKeySpot(_doc, spotName, x, y);
            _onCommitDoc?.Invoke(next, $"Moved arena key spot '{spotName}' to ({x}, {y}).");
        }

        public void TriggerAddArenaWaypoint(string nodeId, int x, int y, string connectToId = null)
        {
            if (_doc == null || string.IsNullOrWhiteSpace(nodeId)) return;
            var next = TacSimArenaStudioModel.AddWaypointNode(_doc, nodeId, x, y, connectToId);
            _onCommitDoc?.Invoke(next, $"Added arena waypoint '{nodeId.Trim()}' at ({x}, {y}).");
        }

        public void TriggerUpdateArenaHoldMode(int modeIndex, string spot = null, int? radiusCells = null, int? holdMs = null)
        {
            if (_doc == null || modeIndex < 0) return;
            var next = TacSimArenaStudioModel.UpdateHoldMode(_doc, modeIndex, spot, radiusCells, holdMs);
            _onCommitDoc?.Invoke(next, $"Updated arena hold objective #{modeIndex + 1}.");
        }

        public void TriggerAddArenaKeySpot(string name, int x, int y)
        {
            if (_doc == null || string.IsNullOrWhiteSpace(name)) return;
            var next = TacSimArenaStudioModel.AddKeySpot(_doc, name, x, y);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Added arena key spot '{name.Trim()}' at ({x}, {y}).");
        }

        public void TriggerRemoveArenaKeySpot(string spotName)
        {
            if (_doc == null || string.IsNullOrEmpty(spotName)) return;
            var next = TacSimArenaStudioModel.RemoveKeySpot(_doc, spotName);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Removed arena key spot '{spotName}'.");
        }

        public void TriggerRemoveArenaWaypoint(string nodeId)
        {
            if (_doc == null || string.IsNullOrWhiteSpace(nodeId)) return;
            var next = TacSimArenaStudioModel.RemoveWaypointNode(_doc, nodeId);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Removed arena waypoint '{nodeId.Trim()}' and its incident edges.");
        }

        public void TriggerToggleArenaWaypointEdge(string nodeA, string nodeB)
        {
            if (_doc == null || string.IsNullOrWhiteSpace(nodeA) || string.IsNullOrWhiteSpace(nodeB)) return;
            var next = TacSimArenaStudioModel.ToggleWaypointEdge(_doc, nodeA, nodeB);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Toggled arena waypoint edge [{nodeA.Trim()}, {nodeB.Trim()}].");
        }

        public void TriggerAddArenaHoldMode(string spot = null, int radiusCells = 6, int holdMs = 120000)
        {
            if (_doc == null) return;
            var next = TacSimArenaStudioModel.AddHoldMode(_doc, spot, radiusCells, holdMs);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, "Added arena hold objective.");
        }

        public void TriggerRemoveArenaHoldMode(int modeIndex)
        {
            if (_doc == null || modeIndex < 0) return;
            var next = TacSimArenaStudioModel.RemoveHoldMode(_doc, modeIndex);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Removed arena hold objective #{modeIndex + 1}.");
        }

        public void TriggerAddArenaTankSpawn(string team, string unit = "tacsim.unit.line_tank")
        {
            if (_doc == null) return;
            var next = TacSimArenaStudioModel.AddTankSpawn(_doc, team, unit);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Added {team} team spawn ({unit}).");
        }

        public void TriggerRemoveArenaTankSpawn(string tankId)
        {
            if (_doc == null || string.IsNullOrEmpty(tankId)) return;
            var next = TacSimArenaStudioModel.RemoveTankSpawn(_doc, tankId);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Removed arena spawn '{tankId}'.");
        }

        public bool TriggerApplyArenaScenarioPreset(string presetId)
        {
            if (_doc == null || string.IsNullOrWhiteSpace(presetId)) return false;
            var next = TacSimArenaStudioModel.ApplyScenarioPreset(_doc, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            _onCommitDoc?.Invoke(next, $"Applied arena tactical scenario preset '{presetId}'.");
            return true;
        }

        private void RenderMindScript(List<(string label, float pct, string value, Color color)> bars)
        {
            string source = _doc.Str("source", string.Empty);
            string repoPath = _doc.Str("repo_path", "minds/custom.rhai");
            var analysis = TacSimMindScriptModel.Analyze(source);
            var callGraph = TacSimMindScriptModel.AuditCallGraph(source);
            var suiteReady = TacSimMindEnvelopeModel.AnalyzeMindSuiteReadiness(_doc, "mind_script");
            LastMindAnalysis = analysis;
            LastMindCallGraphAudit = callGraph;
            LastMindSuiteReadiness = suiteReady;
            _headerText.text = $"Tactical Mind Script ({repoPath})  [Recommended: {(analysis.RecommendedClass == "exceeds" ? "Exceeds Class III" : "Class " + analysis.RecommendedClass)} · Readiness {suiteReady.ReadinessScore}% {suiteReady.Grade}]";
            _telemetryText.text =
                $"Lines: {analysis.LineCount}  |  Bytes: {analysis.ByteCount} B  |  Est. Ops/Think: ~{analysis.EstimatedOps}  |  Fns: {analysis.Functions.Count}/32 (Reachable {callGraph.ReachableFunctions.Count}/{callGraph.DefinedFunctions.Count}, Dead {callGraph.DeadFunctions.Count})  |  Mem: {analysis.MemoryKeys.Count}  |  Card: {analysis.CardParams.Count}\n" +
                $"APIs: {(analysis.ApiCalls.Count > 0 ? string.Join(", ", analysis.ApiCalls) : "none")}  |  Traces: {analysis.TraceTags.Count}  |  Complexity: {callGraph.CyclomaticComplexity} (Depth {callGraph.MaxCallDepth})";
            _chartTitleText.text = "CORE CLASS OP-BUDGET UTILIZATION";
            for (int i = 0; i < analysis.CoreFits.Count; i++)
            {
                var fit = analysis.CoreFits[i];
                Color col = fit.Fits && fit.UtilizationPct <= 75.0
                    ? new Color(0.24f, 0.74f, 0.42f)
                    : fit.Fits
                        ? new Color(0.84f, 0.56f, 0.20f)
                        : new Color(0.88f, 0.28f, 0.28f);
                bars.Add((fit.Label, (float)Math.Min(1.0, fit.UtilizationPct / 100.0), $"{fit.UtilizationPct:0.#}% of {fit.OpsCeiling} ops ({fit.TickIntervalS:0.##}s)", col));
            }
            _detailText.text = analysis.Warnings.Count > 0
                ? "Warnings: " + string.Join(" | ", analysis.Warnings)
                : "Valid `fn think(v, c)` hook; ready for server sandbox Check & Sign.";
            SetActionLabels("Picket Tmpl", "Escort Tmpl", "Miner Tmpl", "Flanker Tmpl");
        }

        public int TriggerPruneDeadMindFunctions()
        {
            if (_doc == null || _shape != ComponentDocShape.MindScript) return 0;
            string source = _doc.Str("source", string.Empty);
            string nextSrc = TacSimMindScriptModel.PruneDeadFunctions(source, out var pruned, out int bytesSaved);
            if (pruned.Count == 0) return 0;
            var nextDoc = _doc.Clone();
            nextDoc["source"] = JsonNode.FromString(nextSrc);
            _onCommitDoc?.Invoke(nextDoc, $"Pruned {pruned.Count} unreachable helper function(s) (-{bytesSaved} B).");
            return pruned.Count;
        }

        public string TriggerDuplicateActiveEntry()
        {
            if (_doc == null || !_doc.IsObject || string.IsNullOrEmpty(_entryId)) return string.Empty;
            if (_shape == ComponentDocShape.RulesPack)
            {
                var next = TacSimComponentStudioModel.DuplicateRulesPackEntry(_doc, _entryId, out string newId);
                if (!string.IsNullOrEmpty(newId))
                {
                    _entryId = newId;
                    _onCommitDoc?.Invoke(next, $"Duplicated rules-pack entry as {newId}.");
                    _onSelectEntry?.Invoke(newId);
                }
                return newId;
            }
            if (_shape == ComponentDocShape.GoodsTable)
            {
                var next = TacSimComponentStudioModel.DuplicateGoodRow(_doc, _entryId, out string newId);
                if (!string.IsNullOrEmpty(newId))
                {
                    _entryId = newId;
                    _onCommitDoc?.Invoke(next, $"Duplicated commodity row as {newId}.");
                    _onSelectEntry?.Invoke(newId);
                }
                return newId;
            }
            if (_shape == ComponentDocShape.CabTemplates)
            {
                var next = TacSimComponentStudioModel.DuplicateCabTemplate(_doc, _entryId, out string newKey);
                if (!string.IsNullOrEmpty(newKey))
                {
                    _entryId = newKey;
                    _onCommitDoc?.Invoke(next, $"Duplicated cab template as {newKey}.");
                    _onSelectEntry?.Invoke(newKey);
                }
                return newKey;
            }
            return string.Empty;
        }

        public bool TriggerRemoveActiveEntry()
        {
            if (_doc == null || !_doc.IsObject || string.IsNullOrEmpty(_entryId)) return false;
            string removedId = _entryId;
            if (_shape == ComponentDocShape.RulesPack)
            {
                var next = TacSimComponentStudioModel.RemoveRulesPackEntry(_doc, _entryId, out bool removed, out string nextId);
                if (removed)
                {
                    _entryId = nextId;
                    _onCommitDoc?.Invoke(next, $"Removed rules-pack entry {removedId}.");
                    _onSelectEntry?.Invoke(nextId);
                }
                return removed;
            }
            if (_shape == ComponentDocShape.GoodsTable)
            {
                var next = TacSimComponentStudioModel.RemoveGoodRow(_doc, _entryId, out bool removed, out string nextId);
                if (removed)
                {
                    _entryId = nextId;
                    _onCommitDoc?.Invoke(next, $"Removed commodity row {removedId}.");
                    _onSelectEntry?.Invoke(nextId);
                }
                return removed;
            }
            if (_shape == ComponentDocShape.CabTemplates)
            {
                var next = TacSimComponentStudioModel.RemoveCabTemplate(_doc, _entryId, out bool removed, out string nextKey);
                if (removed)
                {
                    _entryId = nextKey;
                    _onCommitDoc?.Invoke(next, $"Removed cab template {removedId}.");
                    _onSelectEntry?.Invoke(nextKey);
                }
                return removed;
            }
            return false;
        }

        public void TriggerRemoveWeaponBand(int bandIdx)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return;
            var next = TacSimComponentStudioModel.RemoveWeaponBand(_doc, _entryId, bandIdx);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Removed weapon range band #{bandIdx + 1} from {_entryId}.");
        }

        public void TriggerRemoveSpaceFitMount(int mountIndex)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return;
            var next = TacSimComponentStudioModel.RemoveSpaceFitMount(_doc, _entryId, mountIndex);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Removed space-fit mount #{mountIndex + 1} from {_entryId}.");
        }

        public void TriggerRemoveRecipeLine(string side, int lineIndex)
        {
            if (_doc == null || _shape != ComponentDocShape.RulesPack || string.IsNullOrEmpty(_entryId)) return;
            var next = TacSimComponentStudioModel.RemoveRecipeLine(_doc, _entryId, side, lineIndex);
            if (!ReferenceEquals(next, _doc))
                _onCommitDoc?.Invoke(next, $"Removed recipe {side} line #{lineIndex + 1} from {_entryId}.");
        }

        private void UpdateLifecycleButtons()
        {
            bool supportsLifecycle = _doc != null && _doc.IsObject && !string.IsNullOrEmpty(_entryId) &&
                (_shape == ComponentDocShape.RulesPack || _shape == ComponentDocShape.GoodsTable || _shape == ComponentDocShape.CabTemplates);
            int itemCount = 0;
            if (supportsLifecycle)
            {
                if (_shape == ComponentDocShape.RulesPack && _doc["entries"].IsObject)
                    itemCount = _doc["entries"].AsObject().Count;
                else if (_shape == ComponentDocShape.GoodsTable && _doc["goods"].IsArray)
                    itemCount = _doc["goods"].Count;
                else if (_shape == ComponentDocShape.CabTemplates && _doc["templates"].IsObject)
                    itemCount = _doc["templates"].AsObject().Count;
            }
            if (_duplicateEntryBtn != null)
            {
                _duplicateEntryBtn.gameObject.SetActive(supportsLifecycle);
                _duplicateEntryBtn.interactable = supportsLifecycle && itemCount > 0;
            }
            if (_removeEntryBtn != null)
            {
                _removeEntryBtn.gameObject.SetActive(supportsLifecycle);
                _removeEntryBtn.interactable = supportsLifecycle && itemCount > 1;
            }
        }

        private void BuildUi()
        {
            _headerText = CreateText(_root.transform, "Component & Industry Studio", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.88f, 0.94f, 1f));
            SetRect(_headerText.rectTransform, new Vector2(0f, 1f), new Vector2(0.72f, 1f), new Vector2(0f, -24f), Vector2.zero);

            _duplicateEntryBtn = CreateButton(_root.transform, "Duplicate", new Color(0.16f, 0.30f, 0.42f), () => TriggerDuplicateActiveEntry());
            SetRect(_duplicateEntryBtn.GetComponent<RectTransform>(), new Vector2(0.73f, 1f), new Vector2(0.86f, 1f), new Vector2(0f, -24f), new Vector2(-2f, -2f));
            _duplicateEntryBtn.gameObject.SetActive(false);

            _removeEntryBtn = CreateButton(_root.transform, "Remove", new Color(0.42f, 0.16f, 0.18f), () => TriggerRemoveActiveEntry());
            SetRect(_removeEntryBtn.GetComponent<RectTransform>(), new Vector2(0.87f, 1f), new Vector2(1f, 1f), new Vector2(2f, -24f), new Vector2(0f, -2f));
            _removeEntryBtn.gameObject.SetActive(false);

            var telBg = CreatePanel(_root.transform, "TelemetryBox", new Vector2(0f, 0.76f), new Vector2(1f, 1f), new Vector2(0f, 2f), new Vector2(0f, -28f), new Color(0.03f, 0.06f, 0.11f, 0.96f), TacSimUiTheme.ChromeKind.Input);
            _telemetryText = CreateText(telBg.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.76f, 0.92f, 0.96f));
            SetRect(_telemetryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 4f), new Vector2(-8f, -4f));

            var chartBg = CreatePanel(_root.transform, "VisualBarChart", new Vector2(0f, 0.28f), new Vector2(1f, 0.75f), Vector2.zero, Vector2.zero, new Color(0.02f, 0.05f, 0.09f, 0.98f), TacSimUiTheme.ChromeKind.Card);
            _chartTitleText = CreateText(chartBg.transform, "VISUAL METRICS", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.60f, 0.78f, 0.96f));
            SetRect(_chartTitleText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -22f), new Vector2(-8f, -2f));
            _chartArea = CreatePanel(chartBg.transform, "BarsContainer", new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 8f), new Vector2(-8f, -26f), Color.clear).transform;

            var ctrlBg = CreatePanel(_root.transform, "ComponentControls", new Vector2(0f, 0f), new Vector2(1f, 0.27f), Vector2.zero, Vector2.zero, new Color(0.04f, 0.07f, 0.12f, 0.95f), TacSimUiTheme.ChromeKind.Input);
            _detailText = CreateText(ctrlBg.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.82f, 0.88f, 0.96f));
            SetRect(_detailText.rectTransform, new Vector2(0f, 0.36f), new Vector2(1f, 1f), new Vector2(8f, 2f), new Vector2(-8f, -4f));

            _actionBtn1 = AddChip(ctrlBg.transform, "Action 1", 0.01f, 0.24f, () => TriggerAction(1), out _actionLbl1);
            _actionBtn2 = AddChip(ctrlBg.transform, "Action 2", 0.255f, 0.485f, () => TriggerAction(2), out _actionLbl2);
            _actionBtn3 = AddChip(ctrlBg.transform, "Action 3", 0.50f, 0.73f, () => TriggerAction(3), out _actionLbl3);
            _actionBtn4 = AddChip(ctrlBg.transform, "Action 4", 0.745f, 0.99f, () => TriggerAction(4), out _actionLbl4);
        }

        private void SetActionLabels(string l1, string l2, string l3, string l4)
        {
            if (_actionLbl1 != null) _actionLbl1.text = l1;
            if (_actionLbl2 != null) _actionLbl2.text = l2;
            if (_actionLbl3 != null) _actionLbl3.text = l3;
            if (_actionLbl4 != null) _actionLbl4.text = l4;
        }

        private void RenderBars(List<(string label, float pct, string value, Color color)> bars)
        {
            ActiveBarCount = Math.Min(bars.Count, MaxBars);
            while (_barRows.Count < ActiveBarCount)
            {
                var row = CreatePanel(_chartArea, "BarRow_" + _barRows.Count, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);
                var lbl = CreateText(row.transform, string.Empty, 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.76f, 0.86f, 0.96f));
                SetRect(lbl.rectTransform, new Vector2(0f, 0f), new Vector2(0.26f, 1f), Vector2.zero, Vector2.zero);

                var track = CreatePanel(row.transform, "Track", new Vector2(0.27f, 0.22f), new Vector2(0.68f, 0.78f), Vector2.zero, Vector2.zero, new Color(0.08f, 0.12f, 0.18f, 1f));
                var fillGo = CreatePanel(track.transform, "Fill", new Vector2(0f, 0f), new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero, new Color(0.28f, 0.62f, 0.94f, 1f));

                var val = CreateText(row.transform, string.Empty, 10, FontStyle.Normal, TextAnchor.MiddleRight, new Color(0.84f, 0.90f, 0.96f));
                SetRect(val.rectTransform, new Vector2(0.69f, 0f), new Vector2(1f, 1f), Vector2.zero, Vector2.zero);

                _barRows.Add(row);
                _barLabels.Add(lbl);
                _barFillRects.Add(fillGo.GetComponent<RectTransform>());
                _barFillImages.Add(fillGo.GetComponent<Image>());
                _barValues.Add(val);
            }

            float slotH = 1f / Math.Max(1, ActiveBarCount);
            for (int i = 0; i < _barRows.Count; i++)
            {
                bool active = i < ActiveBarCount;
                _barRows[i].SetActive(active);
                if (!active) continue;
                var b = bars[i];
                float y1 = 1f - i * slotH;
                float y0 = Math.Max(0f, y1 - slotH);
                SetRect(_barRows[i].GetComponent<RectTransform>(), new Vector2(0f, y0), new Vector2(1f, y1), new Vector2(0f, 2f), new Vector2(0f, -2f));
                _barLabels[i].text = b.label;
                float clamped = Mathf.Clamp(b.pct, 0.04f, 1f);
                SetRect(_barFillRects[i], new Vector2(0f, 0f), new Vector2(clamped, 1f), Vector2.zero, Vector2.zero);
                _barFillImages[i].color = b.color;
                _barValues[i].text = b.value;
            }
        }

        private Button AddChip(Transform parent, string label, float x0, float x1, Action onClick, out Text lblText)
        {
            var btn = CreateButton(parent, label, new Color(0.14f, 0.24f, 0.34f), onClick);
            SetRect(btn.GetComponent<RectTransform>(), new Vector2(x0, 0.06f), new Vector2(x1, 0.34f), Vector2.zero, Vector2.zero);
            lblText = btn.GetComponentInChildren<Text>();
            if (lblText != null) lblText.fontSize = 11;
            return btn;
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
