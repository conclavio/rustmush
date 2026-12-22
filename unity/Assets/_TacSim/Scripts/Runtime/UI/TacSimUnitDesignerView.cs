// Procedural UGUI Visual Ship & Combat Unit Designer view mounted inside
// TacSimContentStudioModal's Units tab (Content Studio PR 5).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public sealed class TacSimUnitDesignerView
    {
        private const int MaxSectionTiles = 12;

        private readonly GameObject _root;
        private readonly Font _font;
        private readonly Action<JsonNode, string> _onCommitDoc;

        private Text _headerText;
        private Text _telemetryText;
        private Text _detailText;
        private Transform _paperDollArea;
        private readonly List<Button> _sectionTiles = new List<Button>();
        private readonly List<Image> _sectionImages = new List<Image>();
        private readonly List<Text> _sectionLabels = new List<Text>();
        private readonly List<string> _sectionIds = new List<string>();
        private Button _driveBoostBtn;
        private Button _addShipRoomBtn;

        private JsonNode _doc;
        private UnitShipModel _model;
        private IReadOnlyList<StudioUnitCatalogEntry> _fleetUnits;
        private GunCatalog _guns;
        private UnitShipModel _loadedDuelTarget;
        private UnitShipModel _loadedCompareTarget;

        public GameObject Root => _root;
        public string TelemetryText => _telemetryText != null ? _telemetryText.text : string.Empty;
        public UnitShipModel CurrentModel => _model;
        public DuelSimulationResult LastDuelResult { get; private set; }
        public TacSimCombatDuelModel.StudioDuelRangeSweepReport LastRangeSweep { get; private set; }
        public TacSimCombatDuelModel.StudioUnitBenchmarkMatrixReport LastBenchmarkMatrix { get; private set; }
        public TacSimCombatDuelModel.StudioUnitCounterPickMatrixReport LastCounterPickMatrix { get; private set; }
        public string DuelTargetId { get; private set; } = string.Empty;
        public double DuelRangeM { get; private set; } = 1000.0;
        public string DuelFacet { get; private set; } = "front";
        public string CompareTargetId { get; private set; } = string.Empty;
        public double CompareRangeM { get; private set; } = 1000.0;
        public string CompareFacet { get; private set; } = "front";
        public StudioUnitComparisonReport LastComparisonReport { get; private set; }
        public StudioFleetBalanceReport LastFleetBalanceReport { get; private set; }
        public StudioFleetClassTierAuditReport LastClassTierAudit { get; private set; }
        public StudioFleetRosterCoverageReport LastFleetCoverage { get; private set; }
        public UnitVulnerabilityReport LastVulnerabilityReport { get; private set; }
        public TacSimUnitVulnerabilityModel.UnitSurvivabilityProfile LastSurvivabilityProfile { get; private set; }
        public StudioShipInteriorAuditReport LastInteriorAudit { get; private set; }
        public TacSimShipInteriorAuditModel.StudioShipInteriorResilienceReport LastInteriorResilience { get; private set; }
        public StudioUnitHardpointAuditReport LastHardpointAudit { get; private set; }
        public TacSimUnitHardpointAuditModel.StudioUnitLoadoutReadinessReport LastLoadoutReadiness { get; private set; }
        public StudioShipLogisticsRailReport LastLogisticsRailAudit { get; private set; }
        public string MissionProfileId { get; private set; } = "inner_corridor";
        public string ConvoyRouteId { get; private set; } = "inner_belt_milk_run";
        public int ConvoyCargoLoadPct { get; private set; } = 100;
        public bool ConvoyAllowPortRefuel { get; private set; } = true;
        public TacSimShipLogisticsRailAuditModel.StudioShipMissionEnvelopeReport LastMissionEnvelope { get; private set; }
        public TacSimShipLogisticsRailAuditModel.StudioShipFlightReadinessReport LastFlightReadiness { get; private set; }
        public TacSimShipLogisticsRailAuditModel.StudioMultiLegShipMissionReport LastMultiLegMissionPlan { get; private set; }
        public StudioUnitReleaseGateReport LastReleaseGateReport { get; private set; }
        public TacSimUnitReleaseGateModel.StudioCatalogUnitFleetMatrixReport LastCatalogUnitFleetMatrix { get; private set; }
        public string CompareGoalMode { get; private set; } = "parity";
        public TacSimUnitCompareModel.StudioUnitMatchupParityReport LastMatchupParity { get; private set; }
        public string SelectedSectionId { get; private set; } = string.Empty;
        public bool IsDriveBoostEnabled => _driveBoostBtn != null && _driveBoostBtn.interactable;
        public bool IsAddShipRoomEnabled => _addShipRoomBtn != null && _addShipRoomBtn.interactable;

        public TacSimUnitDesignerView(Transform parent, Font font, Action<JsonNode, string> onCommitDoc)
        {
            _font = font;
            _onCommitDoc = onCommitDoc;
            _root = CreatePanel(parent, "UnitShipDesignerView", Vector2.zero, Vector2.one, new Vector2(8f, 8f), new Vector2(-8f, -8f), Color.clear);
            BuildUi();
            _root.SetActive(false);
        }

        public void SetVisible(bool visible)
        {
            if (_root != null) _root.SetActive(visible);
        }

        public void SetDuelParameters(
            string targetId,
            double rangeM = 1000.0,
            string facet = "front",
            UnitShipModel loadedTarget = null)
        {
            DuelTargetId = targetId ?? string.Empty;
            DuelRangeM = Math.Max(50.0, Math.Min(4000.0, rangeM));
            DuelFacet = facet == "side" || facet == "rear" ? facet : "front";
            _loadedDuelTarget = loadedTarget;
            if (_model != null) RenderTelemetry();
        }

        public string CycleDuelTarget()
        {
            var options = new List<string> { "mirror", "line_tank", "heavy_mk1", "scout_mk1", "biped_mk1", "dray", "corvette" };
            if (_fleetUnits != null)
            {
                for (int i = 0; i < _fleetUnits.Count; i++)
                {
                    if (!string.IsNullOrEmpty(_fleetUnits[i].UnitId))
                        options.Add(TacSimCombatDuelModel.CatalogTargetPrefix + _fleetUnits[i].UnitId);
                }
            }
            string cur = string.IsNullOrEmpty(DuelTargetId)
                ? (_model != null && _model.IsShip ? "corvette" : "line_tank")
                : DuelTargetId;
            int idx = options.IndexOf(cur);
            DuelTargetId = options[(idx + 1) % options.Count];
            _loadedDuelTarget = null;
            if (_model != null) RenderTelemetry();
            return DuelTargetId;
        }

        public string CycleDuelFacet()
        {
            DuelFacet = DuelFacet == "front" ? "side" : (DuelFacet == "side" ? "rear" : "front");
            if (_model != null) RenderTelemetry();
            return DuelFacet;
        }

        public void SetCompareTarget(
            string targetId,
            double rangeM = 1000.0,
            string facet = "front",
            UnitShipModel loadedTarget = null)
        {
            CompareTargetId = targetId ?? string.Empty;
            CompareRangeM = Math.Max(50.0, Math.Min(4000.0, rangeM));
            CompareFacet = facet == "side" || facet == "rear" ? facet : "front";
            _loadedCompareTarget = loadedTarget;
            if (_model != null) RenderTelemetry();
        }

        public string CycleCompareTarget()
        {
            var options = new List<string> { "line_tank", "heavy_mk1", "scout_mk1", "biped_mk1", "dray", "corvette" };
            if (_fleetUnits != null)
            {
                for (int i = 0; i < _fleetUnits.Count; i++)
                {
                    if (!string.IsNullOrEmpty(_fleetUnits[i].UnitId))
                        options.Add(TacSimCombatDuelModel.CatalogTargetPrefix + _fleetUnits[i].UnitId);
                }
            }
            string cur = string.IsNullOrEmpty(CompareTargetId)
                ? (_model != null && _model.IsShip ? "corvette" : "line_tank")
                : CompareTargetId;
            int idx = options.IndexOf(cur);
            CompareTargetId = options[(idx + 1) % options.Count];
            _loadedCompareTarget = null;
            if (_model != null) RenderTelemetry();
            return CompareTargetId;
        }

        public string ExportComparisonMarkdown()
        {
            return LastComparisonReport != null
                ? TacSimUnitCompareModel.FormatMarkdown(LastComparisonReport)
                : string.Empty;
        }

        public void SetCompareGoalMode(string goalMode)
        {
            CompareGoalMode = goalMode == "counter" || goalMode == "survivor" ? goalMode : "parity";
            if (_model != null) RenderTelemetry();
        }

        public TacSimUnitCompareModel.StudioUnitMatchupParityReport RunMatchupParityAudit()
        {
            if (_model == null) return null;
            string targetId = string.IsNullOrEmpty(CompareTargetId)
                ? (_model.IsShip ? "corvette" : "line_tank")
                : CompareTargetId;
            var opponent = TacSimUnitCompareModel.ResolveOpponent(targetId, _fleetUnits, _loadedCompareTarget, out bool isExact);
            LastMatchupParity = TacSimUnitCompareModel.AnalyzeMatchupParity(
                _model,
                opponent,
                new TacSimUnitCompareModel.StudioUnitMatchupParityOptions
                {
                    RangeM = CompareRangeM,
                    Facet = CompareFacet,
                    GoalMode = CompareGoalMode,
                    RightIsExact = isExact,
                    Guns = _guns,
                });
            return LastMatchupParity;
        }

        public TacSimUnitCompareModel.StudioUnitMatchupAutoTuneResult TriggerAutoTuneForMatchup()
        {
            if (_doc == null || _model == null) return null;
            string targetId = string.IsNullOrEmpty(CompareTargetId)
                ? (_model.IsShip ? "corvette" : "line_tank")
                : CompareTargetId;
            var opponent = TacSimUnitCompareModel.ResolveOpponent(targetId, _fleetUnits, _loadedCompareTarget, out bool isExact);
            var res = TacSimUnitCompareModel.AutoTuneUnitDocForMatchup(
                _doc,
                opponent,
                new TacSimUnitCompareModel.StudioUnitMatchupParityOptions
                {
                    RangeM = CompareRangeM,
                    Facet = CompareFacet,
                    GoalMode = CompareGoalMode,
                    RightIsExact = isExact,
                    Guns = _guns,
                });
            LastMatchupParity = res.AfterReport;
            if (res.Changed && res.Doc != null)
            {
                _doc = res.Doc;
                _model = TacSimUnitDesignerModel.Parse(_doc);
                _onCommitDoc?.Invoke(res.Doc, $"Auto-tuned unit for {CompareGoalMode} vs {opponent.Label} ({res.FixesApplied} fix(es), Grade {res.AfterReport.Grade} {res.AfterReport.MatchupScore}%).");
                if (_model != null) RenderTelemetry();
            }
            return res;
        }

        /// <summary>The guns' figures come from `guns`. Null reads the shipped packs.</summary>
        public void Refresh(JsonNode doc, IReadOnlyList<StudioUnitCatalogEntry> fleetUnits = null, GunCatalog guns = null)
        {
            _doc = doc;
            _guns = guns;
            if (fleetUnits != null) _fleetUnits = fleetUnits;
            _model = TacSimUnitDesignerModel.Parse(doc);
            if (_model == null)
            {
                if (_headerText != null) _headerText.text = "Select a ship or combat unit pack (units/*.json) to visualize.";
                if (_telemetryText != null) _telemetryText.text = string.Empty;
                for (int i = 0; i < _sectionTiles.Count; i++) _sectionTiles[i].gameObject.SetActive(false);
                if (_driveBoostBtn != null) _driveBoostBtn.interactable = false;
                if (_addShipRoomBtn != null) _addShipRoomBtn.interactable = false;
                return;
            }

            if (_driveBoostBtn != null) _driveBoostBtn.interactable = _model.HasDrive;
            if (_addShipRoomBtn != null) _addShipRoomBtn.interactable = _model.HasInterior;

            bool foundSel = false;
            for (int i = 0; i < _model.Sections.Count; i++)
            {
                if (string.Equals(_model.Sections[i].Id, SelectedSectionId, StringComparison.Ordinal))
                {
                    foundSel = true;
                    break;
                }
            }
            if (!foundSel && _model.Sections.Count > 0)
                SelectedSectionId = _model.Sections[0].Id;

            RenderPaperDoll();
            RenderTelemetry();
        }

        public void AdjustSelectedSectionArmor(int delta)
        {
            if (_doc == null || string.IsNullOrEmpty(SelectedSectionId)) return;
            var updated = TacSimUnitDesignerModel.AdjustSectionArmor(_doc, SelectedSectionId, delta);
            _onCommitDoc?.Invoke(updated, $"Adjusted {SelectedSectionId} facet armor by {delta:+#;-#;0}.");
        }

        public void TriggerAdjustSelectedSectionInternals(int delta)
        {
            if (_doc == null || _model == null || string.IsNullOrEmpty(SelectedSectionId)) return;
            UnitSectionInfo sel = null;
            for (int i = 0; i < _model.Sections.Count; i++)
            {
                if (string.Equals(_model.Sections[i].Id, SelectedSectionId, StringComparison.Ordinal))
                {
                    sel = _model.Sections[i];
                    break;
                }
            }
            if (sel == null) return;
            int nextVal = Math.Max(1, sel.Internals + delta);
            var updated = TacSimUnitDesignerModel.UpdateSectionInternals(_doc, sel.Id, nextVal);
            _onCommitDoc?.Invoke(updated, $"Updated {sel.Id} internals to {nextVal}.");
        }

        public bool TriggerScaleAllArmor(double factor)
        {
            if (_doc == null) return false;
            var updated = TacSimUnitDesignerModel.ScaleUnitArmor(_doc, factor);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Scaled hull armor by x{factor:0.##}.");
            return true;
        }

        public bool TriggerMirrorSymmetricArmor()
        {
            if (_doc == null) return false;
            var updated = TacSimUnitDesignerModel.MirrorSymmetricArmor(_doc);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, "Balanced left/right facet & twin-section armor symmetrically.");
            return true;
        }

        public bool TriggerApplyArmorProfile(string profileId)
        {
            if (_doc == null || string.IsNullOrWhiteSpace(profileId)) return false;
            var updated = TacSimUnitDesignerModel.ApplyArmorDistributionProfile(_doc, profileId);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Applied '{profileId}' armor distribution profile (total armor conserved).");
            return true;
        }

        public bool TriggerNormalizeToClassMedian()
        {
            if (_doc == null || LastClassTierAudit == null) return false;
            if (LastClassTierAudit.ActiveVerdict != "overtuned" && LastClassTierAudit.ActiveVerdict != "undertuned")
                return false;
            var updated = TacSimFleetBalanceModel.NormalizeUnitToClassBudget(
                _doc,
                LastClassTierAudit.PeerMedianArmor,
                LastClassTierAudit.PeerMedianInternals,
                out int changed,
                out int newArm,
                out int newInt);
            if (changed <= 0) return false;
            _onCommitDoc?.Invoke(updated, $"Normalized unit to class median ({newArm} armor / {newInt} internals).");
            return true;
        }

        public bool TriggerRemoveComponent(int index)
        {
            if (_doc == null) return false;
            var updated = TacSimUnitDesignerModel.RemoveComponent(_doc, index);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Removed hardpoint component #{index + 1}.");
            return true;
        }

        public bool TriggerRemoveInteriorRoom(string roomId)
        {
            if (_doc == null || string.IsNullOrEmpty(roomId)) return false;
            var updated = TacSimUnitDesignerModel.RemoveInteriorRoom(_doc, roomId);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Removed interior compartment {roomId}.");
            return true;
        }

        public bool TriggerAutoTuneThermalSink()
        {
            if (_doc == null) return false;
            var updated = TacSimUnitHardpointAuditModel.AutoTuneThermalSink(_doc, out long heatMax, out long dissipation);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Auto-tuned thermal sink to {heatMax} max / {dissipation}/s dissipation.");
            return true;
        }

        public bool TriggerApplyLoadoutPreset(string presetId)
        {
            if (_doc == null || string.IsNullOrWhiteSpace(presetId)) return false;
            var next = TacSimUnitDesignerModel.ApplyUnitLoadoutPreset(_doc, presetId);
            if (ReferenceEquals(next, _doc)) return false;
            next = TacSimUnitHardpointAuditModel.AutoTuneThermalSink(next, out _, out _);
            next = TacSimUnitHardpointAuditModel.SyncManifestRequires(next, out _, out _);
            _onCommitDoc?.Invoke(next, $"Applied loadout preset '{presetId}' with auto-tuned thermal sink and synced requires.");
            return true;
        }

        public int TriggerSyncUnitRequires()
        {
            if (_doc == null) return 0;
            var updated = TacSimUnitHardpointAuditModel.SyncManifestRequires(_doc, out int addedCount, out int removedCount);
            int total = addedCount + removedCount;
            if (total > 0)
                _onCommitDoc?.Invoke(updated, $"Synced manifest.requires (+{addedCount}/-{removedCount}).");
            return total;
        }

        public TacSimUnitHardpointAuditModel.StudioUnitHardpointLoadoutHealResult TriggerHealHardpointLoadout()
        {
            if (_doc == null) return new TacSimUnitHardpointAuditModel.StudioUnitHardpointLoadoutHealResult();
            var healed = TacSimUnitHardpointAuditModel.HealLoadout(_doc, out var res);
            if (res.Healed) _onCommitDoc?.Invoke(healed, res.Summary);
            return res;
        }

        public int TriggerRepairLogisticsRail()
        {
            if (_doc == null) return 0;
            var next = TacSimShipLogisticsRailAuditModel.Repair(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(next, $"Repaired {fixedCount} ship logistics rail / drive bound(s).");
            return fixedCount;
        }

        public void SetMissionProfile(string profileId)
        {
            MissionProfileId = string.IsNullOrWhiteSpace(profileId) ? "inner_corridor" : profileId.Trim();
            if (_model != null) RenderTelemetry();
        }

        public void SetConvoyMissionConfig(string routeId, int cargoLoadPct = 100, bool allowPortRefuel = true)
        {
            ConvoyRouteId = string.IsNullOrWhiteSpace(routeId) ? "inner_belt_milk_run" : routeId.Trim();
            ConvoyCargoLoadPct = Math.Max(0, Math.Min(100, cargoLoadPct));
            ConvoyAllowPortRefuel = allowPortRefuel;
            if (_model != null) RenderTelemetry();
        }

        public TacSimShipLogisticsRailAuditModel.StudioShipMissionResizeResult TriggerAutoSizeForMission(string targetId = "")
        {
            string resolved = string.IsNullOrWhiteSpace(targetId) ? MissionProfileId : targetId.Trim();
            if (_doc == null) return new TacSimShipLogisticsRailAuditModel.StudioShipMissionResizeResult { TargetId = resolved };
            var next = TacSimShipLogisticsRailAuditModel.AutoSizeForMission(_doc, out var res, resolved);
            if (res.Resized)
            {
                _onCommitDoc?.Invoke(
                    next,
                    $"Auto-sized ship for {resolved}: propellant {res.PreviousPropellantT:0.#}t -> {res.NextPropellantT:0.#}t, provisions {res.PreviousProvisionsKg} -> {res.NextProvisionsKg} kg.");
            }
            return res;
        }

        public TacSimShipLogisticsRailAuditModel.StudioShipFlightHealResult TriggerHealShipFlightLogistics(string targetId = "")
        {
            string resolved = string.IsNullOrWhiteSpace(targetId) ? MissionProfileId : targetId.Trim();
            if (_doc == null) return new TacSimShipLogisticsRailAuditModel.StudioShipFlightHealResult { TargetId = resolved };
            var res = TacSimShipLogisticsRailAuditModel.HealFlightLogistics(_doc, resolved);
            if (res.Changed) _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        public void MountWeaponOnSelected(string weaponId)
        {
            if (_doc == null || _model == null) return;
            string sec = !string.IsNullOrEmpty(SelectedSectionId) ? SelectedSectionId : (_model.Sections.Count > 0 ? _model.Sections[0].Id : "hull");
            string compId = TacSimUnitDesignerModel.NextUniqueComponentId(_doc, "mount");
            var updated = TacSimUnitDesignerModel.AddComponent(_doc, compId, sec, "weapon", weaponId);
            _onCommitDoc?.Invoke(updated, $"Mounted {weaponId} ({compId}) on {sec}.");
        }

        public void MountSensorOnSelected(string sensorId)
        {
            if (_doc == null || _model == null) return;
            string sec = !string.IsNullOrEmpty(SelectedSectionId) ? SelectedSectionId : (_model.Sections.Count > 0 ? _model.Sections[0].Id : "hull");
            string compId = TacSimUnitDesignerModel.NextUniqueComponentId(_doc, "sensor");
            var updated = TacSimUnitDesignerModel.AddComponent(_doc, compId, sec, "sensor", sensorId);
            _onCommitDoc?.Invoke(updated, $"Mounted {sensorId} ({compId}) on {sec}.");
        }

        public bool TriggerMountCore(string coreId)
        {
            if (_doc == null || _model == null || string.IsNullOrWhiteSpace(coreId)) return false;
            string sec = !string.IsNullOrEmpty(SelectedSectionId) ? SelectedSectionId : (_model.Sections.Count > 0 ? _model.Sections[0].Id : "hull");
            string compId = TacSimUnitDesignerModel.NextUniqueComponentId(_doc, "core");
            var updated = TacSimUnitDesignerModel.AddComponent(_doc, compId, sec, "core", coreId.Trim());
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Mounted compute core {coreId.Trim()} ({compId}) on {sec}.");
            return true;
        }

        public bool TriggerMountPlant(string plantId)
        {
            if (_doc == null || _model == null || string.IsNullOrWhiteSpace(plantId)) return false;
            string sec = !string.IsNullOrEmpty(SelectedSectionId) ? SelectedSectionId : (_model.Sections.Count > 0 ? _model.Sections[0].Id : "hull");
            string compId = TacSimUnitDesignerModel.NextUniqueComponentId(_doc, "power");
            var updated = TacSimUnitDesignerModel.AddComponent(_doc, compId, sec, "power", plantId.Trim());
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Mounted power plant {plantId.Trim()} ({compId}) on {sec}.");
            return true;
        }

        public bool TriggerUpdateComponentRef(int index, string newRefId)
        {
            if (_doc == null || string.IsNullOrWhiteSpace(newRefId)) return false;
            var updated = TacSimUnitDesignerModel.UpdateComponentRef(_doc, index, newRefId);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Updated component #{index + 1} ref to {newRefId.Trim()}.");
            return true;
        }

        public bool TriggerUpdateUnitIdentity(
            string label = null,
            string unitClass = null,
            int? sensorHeightCm = null,
            int? heatMax = null,
            int? heatDissipationPerS = null,
            string note = null)
        {
            if (_doc == null) return false;
            var updated = TacSimUnitDesignerModel.UpdateUnitIdentity(_doc, label, unitClass, sensorHeightCm, heatMax, heatDissipationPerS, note);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, "Updated unit identity and thermal parameters.");
            return true;
        }

        public bool TriggerUpdateSectionFacetArmor(string sectionId, string facetId, int armor)
        {
            if (_doc == null || string.IsNullOrWhiteSpace(sectionId) || string.IsNullOrWhiteSpace(facetId)) return false;
            var updated = TacSimUnitDesignerModel.UpdateSectionArmor(_doc, sectionId, facetId, armor);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Set {sectionId}.{facetId} armor to {Math.Max(0, armor)}.");
            return true;
        }

        public bool TriggerUpdateMobility(
            int? maxSpeedCms = null,
            int? accelCms2 = null,
            int? brakeCms2 = null,
            int? turnRateMdegS = null)
        {
            if (_doc == null) return false;
            var updated = TacSimUnitDesignerModel.UpdateMobility(_doc, maxSpeedCms, accelCms2, brakeCms2, turnRateMdegS);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, "Updated unit mobility parameters.");
            return true;
        }

        public bool TriggerUpdateStowageBay(string bayId, long? maxMassKg = null, long? maxVolumeL = null)
        {
            if (_doc == null || string.IsNullOrWhiteSpace(bayId)) return false;
            var updated = TacSimUnitDesignerModel.UpdateStowageBay(_doc, bayId, maxMassKg, maxVolumeL);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Updated stowage bay {bayId}.");
            return true;
        }

        public void BoostShipDrive(double accelDeltaMg)
        {
            if (_doc == null || _model == null || !_model.HasDrive) return;
            double nextAccel = Math.Max(50.0, _model.AccelMg + accelDeltaMg);
            var updated = TacSimUnitDesignerModel.UpdateShipDrive(_doc, null, nextAccel, null);
            if (!ReferenceEquals(updated, _doc))
                _onCommitDoc?.Invoke(updated, $"Adjusted flip-burn drive acceleration to {nextAccel:0} mg.");
        }

        public void TriggerAddInteriorCompartment()
        {
            if (_doc == null || _model == null || !_model.HasInterior) return;
            string connectFrom = _model.InteriorRooms.Count > 0 ? _model.InteriorRooms[0].Id : string.Empty;
            var updated = TacSimUnitDesignerModel.AddInteriorRoom(_doc, "Compartment " + (_model.InteriorRooms.Count + 1), connectFrom, out string roomId);
            if (!ReferenceEquals(updated, _doc) && !string.IsNullOrEmpty(roomId))
                _onCommitDoc?.Invoke(updated, $"Added ship interior compartment {roomId}.");
        }

        public void TriggerNormalizeBandWeights(string band)
        {
            if (_doc == null || string.IsNullOrEmpty(band)) return;
            var updated = TacSimUnitVulnerabilityModel.NormalizeFacetBandWeights(_doc, band);
            _onCommitDoc?.Invoke(updated, $"Normalized {band} hit-attribution weights to 100%.");
        }

        public int TriggerNormalizeAllBandWeights()
        {
            if (_doc == null) return 0;
            var updated = TacSimUnitVulnerabilityModel.NormalizeAllFacetBands(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(updated, $"Normalized {fixedCount} facet band(s) to 100%.");
            return fixedCount;
        }

        public TacSimUnitVulnerabilityModel.UnitVulnerabilityHealResult TriggerHealVulnerabilityIntegrity()
        {
            if (_doc == null) return new TacSimUnitVulnerabilityModel.UnitVulnerabilityHealResult();
            var healed = TacSimUnitVulnerabilityModel.HealVulnerabilityIntegrity(_doc, out var res);
            if (res.Healed) _onCommitDoc?.Invoke(healed, res.Summary);
            return res;
        }

        public void TriggerSyncShipBerths()
        {
            if (_doc == null) return;
            var updated = TacSimShipInteriorAuditModel.SyncBerthSlotCapacity(_doc);
            _onCommitDoc?.Invoke(updated, "Synchronized ship interior berths_slot with logistics.berths.");
        }

        public void TriggerConnectShipCompartments(string roomA, string roomB)
        {
            if (_doc == null || string.IsNullOrEmpty(roomA) || string.IsNullOrEmpty(roomB)) return;
            var updated = TacSimShipInteriorAuditModel.ConnectCompartments(_doc, roomA, roomB);
            _onCommitDoc?.Invoke(updated, $"Connected bidirectional ship hatch {roomA} <-> {roomB}.");
        }

        public int TriggerHealShipInterior()
        {
            if (_doc == null) return 0;
            var updated = TacSimShipInteriorAuditModel.HealShipInterior(_doc, out int fixedCount);
            if (fixedCount > 0) _onCommitDoc?.Invoke(updated, $"Healed {fixedCount} ship interior issue(s).");
            return fixedCount;
        }

        public TacSimShipInteriorAuditModel.StudioShipInteriorFullHealResult TriggerHealShipInteriorFull()
        {
            if (_doc == null)
            {
                return new TacSimShipInteriorAuditModel.StudioShipInteriorFullHealResult
                {
                    Summary = "No active ship document to heal.",
                };
            }
            var updated = TacSimShipInteriorAuditModel.HealInteriorFull(_doc, out var res);
            if (res.Healed) _onCommitDoc?.Invoke(updated, res.Summary);
            return res;
        }

        public StudioUnitReleaseGateHealResult TriggerHealUnitReleaseGateFull(string targetId = "")
        {
            if (_doc == null)
            {
                return new StudioUnitReleaseGateHealResult
                {
                    Summary = "No active unit or ship document to heal.",
                };
            }
            string effTarget = string.IsNullOrEmpty(targetId) ? MissionProfileId : targetId;
            var res = TacSimUnitReleaseGateModel.HealUnitFull(_doc, effTarget);
            if (res.Healed) _onCommitDoc?.Invoke(res.Doc, res.Summary);
            return res;
        }

        private void BuildUi()
        {
            _headerText = CreateText(_root.transform, "Ship & Combat Unit Designer", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.88f, 0.94f, 1f));
            SetRect(_headerText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -24f), Vector2.zero);

            var telBg = CreatePanel(_root.transform, "TelemetryBox", new Vector2(0f, 0.72f), new Vector2(1f, 1f), new Vector2(0f, 2f), new Vector2(0f, -28f), new Color(0.03f, 0.06f, 0.11f, 0.96f), TacSimUiTheme.ChromeKind.Input);
            _telemetryText = CreateText(telBg.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.76f, 0.92f, 0.96f));
            SetRect(_telemetryText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 4f), new Vector2(-8f, -4f));

            // Interactive armor heatmap paper-doll area
            var dollBg = CreatePanel(_root.transform, "ArmorPaperDoll", new Vector2(0f, 0.30f), new Vector2(1f, 0.71f), Vector2.zero, Vector2.zero, new Color(0.02f, 0.05f, 0.09f, 0.98f), TacSimUiTheme.ChromeKind.Card);
            _paperDollArea = CreatePanel(dollBg.transform, "PaperDollGrid", Vector2.zero, Vector2.one, new Vector2(8f, 8f), new Vector2(-8f, -8f), Color.clear).transform;

            // Selected section & quick actions pane
            var ctrlBg = CreatePanel(_root.transform, "UnitControls", new Vector2(0f, 0f), new Vector2(1f, 0.29f), Vector2.zero, Vector2.zero, new Color(0.04f, 0.07f, 0.12f, 0.95f), TacSimUiTheme.ChromeKind.Input);
            _detailText = CreateText(ctrlBg.transform, "Click any armor section tile above.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.82f, 0.88f, 0.96f));
            SetRect(_detailText.rectTransform, new Vector2(0f, 0.36f), new Vector2(1f, 1f), new Vector2(8f, 2f), new Vector2(-8f, -4f));

            AddChip(ctrlBg.transform, "Armor +20", 0.01f, 0.14f, () => AdjustSelectedSectionArmor(20));
            AddChip(ctrlBg.transform, "Armor -20", 0.145f, 0.275f, () => AdjustSelectedSectionArmor(-20));
            AddChip(ctrlBg.transform, "Add Laser", 0.285f, 0.425f, () => MountWeaponOnSelected("tacsim.weapon.laser_mk1"));
            AddChip(ctrlBg.transform, "Add ECM", 0.43f, 0.56f, () => MountSensorOnSelected("tacsim.sensor.ecm_mk1"));
            _driveBoostBtn = AddChip(ctrlBg.transform, "Drive +250mg", 0.57f, 0.74f, () => BoostShipDrive(250.0));
            _addShipRoomBtn = AddChip(ctrlBg.transform, "Add Ship Room", 0.75f, 0.99f, TriggerAddInteriorCompartment, new Color(0.14f, 0.32f, 0.26f));
        }

        private void RenderPaperDoll()
        {
            int count = Math.Min(_model.Sections.Count, MaxSectionTiles);
            while (_sectionTiles.Count < count)
            {
                int captured = _sectionTiles.Count;
                var btn = CreateButton(_paperDollArea, string.Empty, new Color(0.12f, 0.24f, 0.36f), () => OnSectionClicked(captured));
                var lbl = btn.GetComponentInChildren<Text>();
                lbl.fontSize = 10;
                _sectionTiles.Add(btn);
                _sectionImages.Add(btn.GetComponent<Image>());
                _sectionLabels.Add(lbl);
                _sectionIds.Add(string.Empty);
            }

            int cols = Math.Max(1, Math.Min(3, count));
            int rows = Math.Max(1, (count + cols - 1) / cols);
            float w = 1f / cols;
            float h = 1f / rows;

            for (int i = 0; i < _sectionTiles.Count; i++)
            {
                bool active = i < count;
                _sectionTiles[i].gameObject.SetActive(active);
                if (!active) continue;

                var sec = _model.Sections[i];
                _sectionIds[i] = sec.Id;
                int c = i % cols;
                int r = i / cols;
                float yMax = 1f - r * h;
                float yMin = 1f - (r + 1) * h;
                SetRect(_sectionTiles[i].GetComponent<RectTransform>(), new Vector2(c * w, yMin), new Vector2((c + 1) * w, yMax), new Vector2(4f, 4f), new Vector2(-4f, -4f));

                float ratio = _model.MaxSectionArmor > 0 ? Mathf.Clamp01((float)sec.TotalArmor / _model.MaxSectionArmor) : 0f;
                Color fill = ratio >= 0.75f
                    ? new Color(0.10f, 0.42f, 0.32f, 0.92f)
                    : ratio >= 0.45f
                        ? new Color(0.45f, 0.32f, 0.10f, 0.92f)
                        : new Color(0.14f, 0.26f, 0.40f, 0.90f);
                if (string.Equals(sec.Id, SelectedSectionId, StringComparison.Ordinal))
                    fill = Color.Lerp(fill, new Color(0.96f, 0.74f, 0.20f, 1f), 0.35f);

                _sectionImages[i].color = fill;
                _sectionLabels[i].text = $"{sec.Id}\nArmor: {sec.TotalArmor}  |  Int: {sec.Internals}";
            }
        }

        private void RenderTelemetry()
        {
            if (_headerText != null)
                _headerText.text = $"{_model.Label} ({_model.UnitId}) [{_model.UnitClass} / {(_model.IsShip ? "Spacecraft" : "Combat Unit")}]";

            var perf = TacSimUnitDesignerModel.ComputeShipPerformance(_model);
            var issues = TacSimUnitDesignerModel.Validate(_model);
            var sb = new StringBuilder();
            sb.AppendLine($"Total Armor: {_model.TotalArmor}  |  Internals: {_model.TotalInternals}  |  Hardpoints: {_model.Components.Count}  |  Speed: {_model.MaxSpeedCms} cm/s");
            if (perf.HasDrive)
            {
                string eta = perf.CeresStickneyDays.HasValue ? $"{perf.CeresStickneyDays.Value:0.1}d" : "n/a";
                sb.AppendLine($"Drive: {_model.DriveClass} ({perf.EffectiveAccelG:0.00}g)  |  Dry {perf.DryMassT:0}t / Wet {perf.WetMassT:0}t  |  Delta-V {perf.LoadedDeltaVKms:0} km/s  |  Ceres-Phobos {eta}");
            }
            sb.AppendLine($"Ship Interior: {_model.InteriorRooms.Count} room(s), {_model.InteriorExits.Count} hatch(es)  |  Checks: {(issues.Count == 0 ? "OK" : issues.Count + " issue(s): " + issues[0].Message)}");
            string effectiveTargetId = string.IsNullOrEmpty(DuelTargetId)
                ? (_model.IsShip ? "corvette" : "line_tank")
                : DuelTargetId;
            UnitShipModel catalogTarget = TacSimCombatDuelModel.ResolveCatalogDuelTarget(
                effectiveTargetId, _fleetUnits, _loadedDuelTarget);
            LastDuelResult = TacSimCombatDuelModel.SimulateUnitDuel(
                _model, effectiveTargetId, DuelRangeM, DuelFacet, _guns, catalogTarget);
            LastRangeSweep = TacSimCombatDuelModel.SweepDuelAcrossRanges(
                _model, effectiveTargetId, DuelFacet, _guns, catalogTarget);
            LastBenchmarkMatrix = TacSimCombatDuelModel.EvaluateUnitAgainstBenchmarks(
                _model, DuelRangeM, DuelFacet, _guns);
            LastCounterPickMatrix = TacSimCombatDuelModel.BuildUnitCounterPickMatrix(
                _model, DuelFacet, _guns);
            string ttk = LastDuelResult.TimeToKillS.HasValue ? $"{LastDuelResult.TimeToKillS.Value:0.#}s{(LastDuelResult.RunsDryBeforeKill ? " (dry)" : string.Empty)}" : "n/a";
            sb.AppendLine($"Duel @ {LastDuelResult.RangeM:0}m ({LastDuelResult.TargetFacet}) vs {LastDuelResult.TargetLabel}: {LastDuelResult.TotalArmorEffectiveDps:0.##}/{LastDuelResult.TotalEffectiveDps:0.##} arm/int DPS  |  Est TTK {ttk}  |  {LastDuelResult.ThermalStatus}");
            var notSimulated = TacSimCombatDuelModel.GunsNotSimulated(LastDuelResult);
            if (notSimulated.Count > 0)
                sb.AppendLine($"Not simulated, no pack gives their figures: {string.Join(", ", notSimulated)}");
            string bestSweepTtk = LastRangeSweep.BestTtkS.HasValue ? $"{LastRangeSweep.BestTtkS.Value:0.#}s @ {LastRangeSweep.BestTtkRangeM:0}m" : "n/a";
            sb.AppendLine($"Range Sweep (250-2000m): {LastRangeSweep.EnvelopeVerdict}  |  Optimal {LastRangeSweep.OptimalStandOffRangeM:0}m  |  Best TTK {bestSweepTtk}  |  Favorable {LastRangeSweep.FavorableRangeCount}/{LastRangeSweep.Rows.Count}");
            sb.AppendLine($"Benchmark Matrix (6 hulls): {LastBenchmarkMatrix.WinRatePct}% ({LastBenchmarkMatrix.WinCount}W-{LastBenchmarkMatrix.DrawCount}D-{LastBenchmarkMatrix.LossCount}L, {LastBenchmarkMatrix.MetaVerdict})  |  Toughest: {LastBenchmarkMatrix.ToughestMatchupTargetId}");
            sb.AppendLine(LastCounterPickMatrix.Summary);
            LastFleetBalanceReport = TacSimFleetBalanceModel.BuildReport(_fleetUnits, _model);
            LastClassTierAudit = TacSimFleetBalanceModel.AuditClassTiers(LastFleetBalanceReport);
            LastFleetCoverage = TacSimFleetBalanceModel.AuditRosterCoverage(LastFleetBalanceReport);
            sb.AppendLine($"Fleet Balance ({LastFleetBalanceReport.Rows.Count} units): {LastFleetBalanceReport.ActiveArmorPercentile}th class pct  |  Class median {LastFleetBalanceReport.ClassMedianArmor} ({LastFleetBalanceReport.ActiveVsClassMedianPct:+#;-#;0}%)  |  Tier {LastClassTierAudit.FleetBalanceScore}% ({LastClassTierAudit.ActiveVerdict})  |  {LastFleetCoverage.Summary}");
            LastSurvivabilityProfile = TacSimUnitVulnerabilityModel.AnalyzeSurvivabilityProfile(_doc);
            LastVulnerabilityReport = LastSurvivabilityProfile?.Report;
            if (LastVulnerabilityReport != null && LastSurvivabilityProfile != null)
            {
                string strong = string.IsNullOrEmpty(LastVulnerabilityReport.StrongestBand) ? "n/a" : LastVulnerabilityReport.StrongestBand;
                string weak = string.IsNullOrEmpty(LastVulnerabilityReport.WeakestBand) ? "n/a" : LastVulnerabilityReport.WeakestBand;
                sb.AppendLine($"Vulnerability ({LastSurvivabilityProfile.SurvivabilityGrade} {LastSurvivabilityProfile.SurvivabilityScore}%, {LastSurvivabilityProfile.PresentStandardBandCount}/5 bands): Strong {strong} ({LastVulnerabilityReport.MaxEffectiveArmor.ToString("0.#", CultureInfo.InvariantCulture)})  |  Weak {weak} ({LastVulnerabilityReport.MinEffectiveArmor.ToString("0.#", CultureInfo.InvariantCulture)}, {LastVulnerabilityReport.FlankArmorRatioPct}%)  |  Diag: {LastVulnerabilityReport.Diagnostics.Count}");
            }
            LastInteriorResilience = TacSimShipInteriorAuditModel.AnalyzeResilience(_doc);
            LastInteriorAudit = LastInteriorResilience.Audit;
            if (LastInteriorAudit.HasInterior)
            {
                string endur = LastInteriorAudit.CrewEnduranceDays.HasValue ? $"{LastInteriorAudit.CrewEnduranceDays.Value:0.#}d" : "n/a";
                sb.AppendLine($"Interior Audit ({LastInteriorResilience.ResilienceGrade} {LastInteriorResilience.ResilienceScore}%): Readiness {LastInteriorAudit.ReadinessScore}% ({LastInteriorAudit.ReachableWalkableCount}/{LastInteriorAudit.WalkableRoomCount} reachable, max {LastInteriorResilience.MaxHopsFromAirlock} hops, {LastInteriorResilience.ChokePointRoomIds.Count} chokes)  |  Endurance {endur}  |  Berths Sync: {(LastInteriorAudit.BerthsInSync ? "OK" : "DRIFT")}");
            }
            LastLoadoutReadiness = TacSimUnitHardpointAuditModel.AnalyzeLoadoutReadiness(_doc);
            LastHardpointAudit = LastLoadoutReadiness.Audit;
            sb.AppendLine($"Hardpoints ({LastLoadoutReadiness.LoadoutReadinessGrade} {LastLoadoutReadiness.LoadoutReadinessScore}% · Readiness {LastHardpointAudit.ReadinessScore}%): Heat {LastHardpointAudit.TotalHeatPerS.ToString("0.#", CultureInfo.InvariantCulture)}/{LastHardpointAudit.HeatDissipationPerS.ToString("0.#", CultureInfo.InvariantCulture)}/s ({LastHardpointAudit.SustainableDutyPct}% duty)  |  EW {LastLoadoutReadiness.EwProtectionTier}  |  Missing Requires: {LastHardpointAudit.MissingRequires.Count}");
            LastFlightReadiness = TacSimShipLogisticsRailAuditModel.AnalyzeFlightReadiness(_doc, MissionProfileId);
            LastLogisticsRailAudit = LastFlightReadiness.Rail;
            LastMissionEnvelope = LastFlightReadiness.Envelope;
            LastMultiLegMissionPlan = LastLogisticsRailAudit.HasLogistics
                ? TacSimShipLogisticsRailAuditModel.PlanMultiLegMission(_doc, ConvoyRouteId, ConvoyCargoLoadPct, ConvoyAllowPortRefuel)
                : null;
            LastReleaseGateReport = TacSimUnitReleaseGateModel.AnalyzeReleaseGate(_doc, MissionProfileId);
            string activeUnitPackId = _doc != null && _doc["manifest"] != null && _doc["manifest"].IsObject
                ? _doc["manifest"].Str("id", "active_unit")
                : "active_unit";
            LastCatalogUnitFleetMatrix = TacSimUnitReleaseGateModel.AuditCatalogUnitFleetMatrix(
                new[]
                {
                    new TacSimUnitReleaseGateModel.StudioUnitCatalogPackInput
                    {
                        PackId = string.IsNullOrEmpty(activeUnitPackId) ? "active_unit" : activeUnitPackId,
                        Doc = _doc,
                    },
                },
                MissionProfileId);
            if (LastReleaseGateReport != null && LastReleaseGateReport.HasUnit)
            {
                sb.AppendLine($"Unit Release Gate: Grade {LastReleaseGateReport.Grade} ({LastReleaseGateReport.ReadinessScore}%, {LastReleaseGateReport.ErrorCount} err, {LastReleaseGateReport.WarningCount} warn)  |  Loadout {LastReleaseGateReport.LoadoutScore}%  |  Surv {LastReleaseGateReport.SurvivabilityScore}%{(LastReleaseGateReport.HasInterior ? $"  |  Interior {LastReleaseGateReport.InteriorScore}%" : string.Empty)}{(LastReleaseGateReport.HasLogistics ? $"  |  Flight {LastReleaseGateReport.FlightScore}%" : string.Empty)}");
            }
            if (LastCatalogUnitFleetMatrix != null && LastCatalogUnitFleetMatrix.TotalPacks > 0)
            {
                sb.AppendLine(LastCatalogUnitFleetMatrix.Summary);
            }
            if (LastLogisticsRailAudit.HasLogistics)
            {
                sb.AppendLine($"Flight Readiness ({LastFlightReadiness.TargetId}): Grade {LastFlightReadiness.Grade} ({LastFlightReadiness.ReadinessScore}%)  |  Payload Rail: {LastLogisticsRailAudit.RailHealthScore}%  |  Floor {LastLogisticsRailAudit.PayloadFloorKg} kg / Ceiling {LastLogisticsRailAudit.PayloadCeilingKg} kg ({LastLogisticsRailAudit.PayloadHeadroomKg:+#;-#;0} kg)  |  Landing: {LastLogisticsRailAudit.ClearedBodyCount}/{LastLogisticsRailAudit.LandingMatrix.Count} bodies @ {LastLogisticsRailAudit.EffectiveLandingMg} mg");
            }
            if (LastMissionEnvelope != null && LastMissionEnvelope.HasMissionProfile)
            {
                sb.AppendLine($"Mission Envelope ({LastMissionEnvelope.TargetId}): Grade {LastMissionEnvelope.EnduranceGrade} ({LastMissionEnvelope.EnduranceScore}%)  |  dV {LastMissionEnvelope.FullLoadDeltaVKms.ToString("0.#", CultureInfo.InvariantCulture)} km/s ({LastMissionEnvelope.FullLoadMaxRangeAu.ToString("0.##", CultureInfo.InvariantCulture)} AU 1-way / {LastMissionEnvelope.FullLoadRoundTripAu.ToString("0.##", CultureInfo.InvariantCulture)} AU RT)  |  Tank {LastMissionEnvelope.PropellantTankT.ToString("0.#", CultureInfo.InvariantCulture)}/{LastMissionEnvelope.RequiredPropellantT} t  |  Legs {LastMissionEnvelope.OneWayClearedCount}/4 1-way, {LastMissionEnvelope.RoundTripClearedCount}/4 RT");
            }
            if (LastMultiLegMissionPlan != null && LastMultiLegMissionPlan.HasMissionPlan)
            {
                sb.AppendLine(LastMultiLegMissionPlan.Summary);
            }
            if (!string.IsNullOrEmpty(CompareTargetId))
            {
                var opponent = TacSimUnitCompareModel.ResolveOpponent(CompareTargetId, _fleetUnits, _loadedCompareTarget, out bool isExact);
                LastComparisonReport = TacSimUnitCompareModel.Compare(_model, opponent, CompareRangeM, CompareFacet, isExact, _guns);
                LastMatchupParity = TacSimUnitCompareModel.AnalyzeMatchupParity(
                    _model,
                    opponent,
                    new TacSimUnitCompareModel.StudioUnitMatchupParityOptions
                    {
                        RangeM = CompareRangeM,
                        Facet = CompareFacet,
                        GoalMode = CompareGoalMode,
                        RightIsExact = isExact,
                        Guns = _guns,
                    });
                if (LastComparisonReport != null)
                    sb.AppendLine($"Compare vs {LastComparisonReport.RightLabel}: {LastComparisonReport.VerdictSummary}");
                if (LastMatchupParity != null)
                    sb.AppendLine($"Matchup Parity: {LastMatchupParity.Summary}");
            }
            else
            {
                LastComparisonReport = null;
                LastMatchupParity = null;
            }
            if (_telemetryText != null) _telemetryText.text = sb.ToString().TrimEnd();

            UnitSectionInfo sel = null;
            for (int i = 0; i < _model.Sections.Count; i++)
            {
                if (string.Equals(_model.Sections[i].Id, SelectedSectionId, StringComparison.Ordinal))
                {
                    sel = _model.Sections[i];
                    break;
                }
            }
            if (sel != null && _detailText != null)
            {
                var d = new StringBuilder();
                d.Append($"Section {sel.Id} (Int {sel.Internals}): ");
                for (int i = 0; i < sel.Facets.Count; i++)
                    d.Append($"{sel.Facets[i].Id}={sel.Facets[i].Armor} ");
                if (sel.Facets.Count == 0 && !string.IsNullOrEmpty(sel.StruckThroughSection))
                    d.Append($"internal via {sel.StruckThroughSection}/{sel.StruckThroughFacet}");
                d.AppendLine();
                d.Append("Mounted: ");
                int mounted = 0;
                for (int i = 0; i < _model.Components.Count; i++)
                {
                    if (string.Equals(_model.Components[i].Section, sel.Id, StringComparison.Ordinal))
                    {
                        d.Append($"{_model.Components[i].Id}[{_model.Components[i].RefId}]  ");
                        mounted++;
                    }
                }
                if (mounted == 0) d.Append("(none)");
                _detailText.text = d.ToString().TrimEnd();
            }
        }

        private void OnSectionClicked(int idx)
        {
            if (idx < 0 || idx >= _sectionIds.Count) return;
            SelectedSectionId = _sectionIds[idx];
            RenderPaperDoll();
            RenderTelemetry();
        }

        private Button AddChip(Transform parent, string label, float x0, float x1, Action onClick, Color? bg = null)
        {
            var btn = CreateButton(parent, label, bg ?? new Color(0.14f, 0.24f, 0.36f), onClick);
            SetRect(btn.GetComponent<RectTransform>(), new Vector2(x0, 0.06f), new Vector2(x1, 0.32f), Vector2.zero, Vector2.zero);
            return btn;
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color color, TacSimUiTheme.ChromeKind chrome = TacSimUiTheme.ChromeKind.Panel)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
            if (color.a > 0f)
            {
                var img = go.AddComponent<Image>();
                TacSimUiTheme.ApplyPanelChrome(img, color, chrome);
            }
            return go;
        }

        private Text CreateText(Transform parent, string content, int fontSize, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = _font;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.text = content;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg, TacSimUiTheme.ChromeKind.Button);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            var txt = CreateText(go.transform, label, 11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.92f, 0.96f, 1f));
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(3f, 0f), new Vector2(-3f, 0f));
            return btn;
        }

        private static void SetRect(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = oMin;
            rt.offsetMax = oMax;
        }
    }
}
