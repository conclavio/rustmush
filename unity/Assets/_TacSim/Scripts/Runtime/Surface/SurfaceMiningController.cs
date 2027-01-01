using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TacSim.Surface
{
    public struct RoverLegWaypoint
    {
        public long XCm;
        public long YCm;
        public double AtSec;
    }

    public sealed class SurfaceRigSummary
    {
        public int Slot;
        public string Mark = string.Empty;
        public string Line = string.Empty;
        /// <summary>Null when the server did not say.</summary>
        public int? ChargePct;
        public bool IsChargeKnown => ChargePct.HasValue;
        /// <summary>`71`, or `?`.</summary>
        public string ChargeWords => ChargePct?.ToString() ?? "?";
        public int HopperLoadedTonnes;
        public int HopperCapacityTonnes;
        public bool OnGround;
        /// <summary>`bay`, `ground` or `away`, and empty while it is unknown. The map of a site does not say which are away.</summary>
        public string Place = string.Empty;
        public bool IsAway => !OnGround && Place == "away";
        public bool IsInBay => !OnGround && Place == "bay";
        public string RunText = string.Empty;
        public int RunCyclesDone;
        public int RunCyclesTotal;
        public bool RunStopping;
        public string PlanText = string.Empty;
        public string PlanState = string.Empty;
        public int PlanStep;
        public int PlanSteps;
        public string QueuedText = string.Empty;
        public bool HasActiveRun => !string.IsNullOrEmpty(RunText) || RunCyclesTotal > 0;
        public bool HasActivePlan => !string.IsNullOrEmpty(PlanText) || PlanSteps > 0;
        public bool IsHopperFull => HopperCapacityTonnes > 0 && HopperLoadedTonnes >= HopperCapacityTonnes;
        public bool IsLowBattery => ChargePct <= 25;
        public bool NeedsAttention => IsHopperFull || IsLowBattery;
    }

    /// <summary>
    /// Pure-online 3D Planetary Surface Heightfield, Landed Dray-P Pad, and
    /// Articulated Prospector Rover (`+tv`) driven by authoritative `mushd` `site.map`
    /// (`rows`, `site.grid`, `site.clock`, `site.rigs[]`, `readings[]`, `others[]`) and `tv.status` feeds.
    /// </summary>
    public enum SurfaceReadingFilterMode
    {
        All = 0,
        RichAndFair = 1,
        RichOnly = 2
    }

    public readonly struct SiteReadingPortfolioSummary
    {
        public readonly int TotalCount;
        public readonly int FilteredCount;
        public readonly int RichCount;
        public readonly int FairCount;
        public readonly int LeanCount;
        public readonly int UnknownCount;
        public readonly string TopTarget;
        public readonly string TopGrade;
        public readonly string TopDistanceLabel;
        public readonly string SummaryText;

        public SiteReadingPortfolioSummary(
            int totalCount,
            int filteredCount,
            int richCount,
            int fairCount,
            int leanCount,
            int unknownCount,
            string topTarget,
            string topGrade,
            string topDistanceLabel,
            string summaryText)
        {
            TotalCount = totalCount;
            FilteredCount = filteredCount;
            RichCount = richCount;
            FairCount = fairCount;
            LeanCount = leanCount;
            UnknownCount = unknownCount;
            TopTarget = topTarget ?? string.Empty;
            TopGrade = topGrade ?? string.Empty;
            TopDistanceLabel = topDistanceLabel ?? string.Empty;
            SummaryText = summaryText ?? string.Empty;
        }
    }

    public sealed class SurfaceMiningController : MonoBehaviour
    {
        public static readonly Vector3 SurfaceStageOrigin = new Vector3(1200f, 0f, 0f);
        private static double MonotonicSeconds() =>
            Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;

        public TacSimAssetCatalog Catalog;
        public DecodedTerrainGrid TerrainGrid { get; private set; }
        public SpawnedGroundVehicleRig ActiveRoverRig { get; private set; }
        public Transform RoverTransform => ActiveRoverRig?.Root != null ? ActiveRoverRig.Root.transform : null;
        public Transform RoverCupolaAnchor => ActiveRoverRig?.CupolaCameraAnchor;

        public bool IsExcursionActive { get; private set; }
        public bool KeyboardSuspended { get; set; }
        public string ActiveSiteSlug { get; private set; } = "occator_rim";
        public string ActiveSiteTitle { get; private set; } = "Occator Rim (Ceres)";
        public string ActiveOreFamily { get; private set; } = "volatiles";
        public int AddressedRigSlot { get; private set; } = 1;
        private SurfaceRigSummary AddressedRig => _ownedRigs.Find(rig => rig.Slot == AddressedRigSlot);
        public bool AddressedRigIsAway => AddressedRig != null && AddressedRig.IsAway;
        public bool AddressedRigIsInBay => AddressedRig != null && AddressedRig.IsInBay && !RigOnGround;
        public bool RigOnGround { get; private set; }
        public string RigStateWord { get; private set; } = "bay";
        public bool IsRigHeld { get; private set; }
        public int AuthoritativeSiteCellX { get; private set; } = 128;
        public int AuthoritativeSiteCellY { get; private set; } = 128;
        public int HopperLoadedTonnes { get; private set; }
        public int HopperCapacityTonnes { get; private set; } = 6;
        /// <summary>The charge of the rig that the orders go to, or null while nobody has said it.</summary>
        public int? ChargePct { get; private set; }
        public bool IsChargeKnown => ChargePct.HasValue;
        /// <summary>`71`, or `?`.</summary>
        public string ChargeWords => ChargePct?.ToString() ?? "?";
        public int HoldUnreservedTonnes { get; private set; } = 86;
        public string StatusSummaryLine { get; private set; } = "Rig 1 cradled in Dray-P Vehicle Bay.";

        public event Action<int, int> OnTerrainCellDriveClicked;
        public event Action<int> OnRigSlotSelected;
        public event Action OnSurfaceTelemetryChanged;

        private readonly List<SurfaceRigSummary> _ownedRigs = new List<SurfaceRigSummary>(4);
        public IReadOnlyList<SurfaceRigSummary> OwnedRigs => _ownedRigs;
        public string ActiveRunSummary { get; private set; } = string.Empty;
        public bool HasActiveRun { get; private set; }
        public int ActiveRunCyclesDone { get; private set; }
        public int ActiveRunCyclesTotal { get; private set; }
        public bool ActiveRunStopping { get; private set; }
        public string ActivePlanSummary { get; private set; } = string.Empty;
        public bool HasActivePlan { get; private set; }
        public string ActivePlanState { get; private set; } = string.Empty;
        public int ActivePlanStep { get; private set; }
        public int ActivePlanSteps { get; private set; }
        public string ActiveQueuedSummary { get; private set; } = string.Empty;
        private readonly List<string> _soundedPocketTargets = new List<string>(8);
        public IReadOnlyList<string> SoundedPocketTargets => _soundedPocketTargets;
        public SurfaceReadingFilterMode ReadingFilterMode { get; private set; } = SurfaceReadingFilterMode.All;
        public SiteReadingPortfolioSummary ReadingPortfolio { get; private set; }
        public string PresenceLine { get; private set; } = string.Empty;
        public string OtherRigsLine { get; private set; } = string.Empty;
        /// <summary>A sounding here gives echoes and no grades, and a rig takes one core at a time.</summary>
        public bool HasEchoes { get; private set; }

        public void SetReadingFilterMode(SurfaceReadingFilterMode mode)
        {
            if (ReadingFilterMode == mode) return;
            ReadingFilterMode = mode;
            RebuildSoundedPocketTargets(_lastReadings);
            RebuildLiveReadingsMarkers(_lastReadings);
            OnSurfaceTelemetryChanged?.Invoke();
        }

        public SurfaceReadingFilterMode CycleReadingFilterMode()
        {
            var next = ReadingFilterMode switch
            {
                SurfaceReadingFilterMode.All => SurfaceReadingFilterMode.RichAndFair,
                SurfaceReadingFilterMode.RichAndFair => SurfaceReadingFilterMode.RichOnly,
                _ => SurfaceReadingFilterMode.All
            };
            SetReadingFilterMode(next);
            return next;
        }

        private static bool ReadingPassesFilter(JsonNode reading, SurfaceReadingFilterMode mode)
        {
            // An echo has no grade to go by.
            if (TacSimEcho.Read(reading) != null) return true;
            string grade = reading.Str("grade", string.Empty);
            if (mode == SurfaceReadingFilterMode.RichOnly)
                return string.Equals(grade, "rich", StringComparison.Ordinal);
            if (mode == SurfaceReadingFilterMode.RichAndFair)
                return string.Equals(grade, "rich", StringComparison.Ordinal) ||
                       string.Equals(grade, "fair", StringComparison.Ordinal);
            return true;
        }

        public void SelectRigSlot(int slot)
        {
            if (slot <= 0 || slot == AddressedRigSlot) return;
            AddressedRigSlot = slot;
            OnRigSlotSelected?.Invoke(slot);
            OnSurfaceTelemetryChanged?.Invoke();
        }

        private Transform _terrainRoot;
        private Transform _padRoot;
        private Transform _markersRoot;
        private Transform _otherRigsRoot;
        private Transform _scanPulseRing;
        private Transform _drillSparksGlow;
        private LineRenderer _roverRouteLine;
        private Transform _roverWaypointRing;
        private Transform _hoverCursorRing;
        private readonly List<Light> _roverHeadlights = new List<Light>(2);
        private Transform _roverDustPlume;
        private float _pulseScale = -1f;
        private Color _pulseColor = Color.cyan;
        private float _drillActiveUntil;

        public bool IsRouteSplineVisible => _roverRouteLine != null && _roverRouteLine.enabled;
        public int RouteSplinePointCount => _roverRouteLine != null ? _roverRouteLine.positionCount : 0;
        public bool HasHoverDriveCursor => _hoverCursorRing != null;
        public int ActiveBeaconHaloCount => _markersRoot != null ? _markersRoot.childCount : 0;
        public string QuestTargetOreSlug { get; private set; } = string.Empty;
        public string QuestTargetFamily { get; private set; } = string.Empty;
        public int QuestMatchedBeaconCount { get; private set; }
        public int RoverHeadlightCount => _roverHeadlights.Count;
        public bool IsRoverDustPlumeActive => _roverDustPlume != null && _roverDustPlume.gameObject.activeSelf;
        public float LastRoverSlopeTiltDeg { get; private set; }

        private List<JsonNode> _lastReadings;
        private bool _hasCachedHullSiteCell;
        private int _cachedHullSiteX;
        private int _cachedHullSiteY;
        private string _cachedHullSiteTitle;
        public bool IsPadVisible => _padRoot != null && _padRoot.gameObject.activeSelf;

        /// <summary>What the last map with the ore of the quest said, nearest first, and which rig it was asked for.</summary>
        private (int Slot, List<JsonNode> Readings)? _questReadings;

        /// <summary>
        /// Reads the ore of the quest from a `site.map`. True when the frame is good for nothing else: the player looks at
        /// another ore, or no rig is on the ground.
        /// </summary>
        public bool TakeQuestReadings(JsonNode frame)
        {
            var site = frame["site"];
            string family = site.Str("family_word", string.Empty);
            if (family.Length == 0 || family != QuestTargetFamily) return false;
            _questReadings = (site.Int("addressed", AddressedRigSlot), site["readings"].AsArray() ?? new List<JsonNode>());
            bool forTheStage = family == ActiveOreFamily && (IsExcursionActive || !frame["you"].IsNull);
            if (!forTheStage) OnSurfaceTelemetryChanged?.Invoke();
            return !forTheStage;
        }

        /// <summary>The ship has left the site, so nothing that was read there is of the ground where she is.</summary>
        public void ForgetSite()
        {
            _questReadings = null;
            _lastReadings = null;
            HasEchoes = false;
        }

        /// <summary>What is read of the ore of the quest, seen from its rig, or null before the first map.</summary>
        public TacSimSiteReadings QuestReadings()
        {
            if (_questReadings == null) return null;
            var ore = _questReadings.Value.Readings.Where(reading => reading.Str("grade") != "barren" && reading.Str("target", string.Empty).Length > 0).ToList();
            TacSimSiteReading? First(IEnumerable<JsonNode> readings) =>
                readings.Select(reading => (TacSimSiteReading?)new TacSimSiteReading(reading.Str("target"), reading.Int("m", 0))).FirstOrDefault();
            return new TacSimSiteReadings(
                _questReadings.Value.Slot,
                First(ore.OrderByDescending(reading => GradeRank(reading.Str("grade"))).ThenByDescending(reading => GradeRank(reading.Str("grade_low"))).ThenBy(reading => reading.Int("m", 0))),
                First(ore.Where(reading => TacSimSiteReading.IsPocket(reading.Str("target"))).OrderBy(reading => reading.Int("m", 0))));
        }

        /// <summary>How far the nearest pocket is that holds the ore on the map, or null while none is known.</summary>
        public int? PocketMetres() => _lastReadings?
            .Where(reading => TacSimSiteReading.IsPocket(reading.Str("target", string.Empty)))
            .Select(reading => (int?)reading.Int("m", 0)).Min();

        private static int GradeRank(string grade) => grade == "rich" ? 3 : grade == "fair" ? 2 : grade == "lean" ? 1 : 0;

        public void SetQuestMiningTarget(string oreSlug, string family)
        {
            string normOre = string.IsNullOrWhiteSpace(oreSlug) ? string.Empty : oreSlug.Trim().ToLowerInvariant();
            string normFam = string.IsNullOrWhiteSpace(family) ? string.Empty : family.Trim().ToLowerInvariant();
            if (string.Equals(QuestTargetOreSlug, normOre, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(QuestTargetFamily, normFam, StringComparison.OrdinalIgnoreCase))
                return;
            QuestTargetOreSlug = normOre;
            QuestTargetFamily = normFam;
            // Once, so that the player can look at another ore after it.
            if (NormalizeCanonicalOreFamilyToken(normFam).Length > 0) ActiveOreFamily = NormalizeCanonicalOreFamilyToken(normFam);
            if (_lastReadings != null && TerrainGrid != null)
                RebuildLiveReadingsMarkers(_lastReadings);
        }

        private bool IsQuestMatchingReading(JsonNode reading) =>
            QuestTargetFamily.Length > 0 && reading.Str("family") == QuestTargetFamily;

        private void OnDestroy()
        {
            if (_terrainRoot != null)
                TacSimTerrainDecoder.DestroyTerrainChunkResources(_terrainRoot);
        }

        public void ResetSessionState()
        {
            IsExcursionActive = false;
            RigOnGround = false;
            RigStateWord = "bay";
            IsRigHeld = false;
            _activeLegWaypoints.Clear();
            _hasDriveWaypoint = false;
            _hasCachedHullSiteCell = false;
            _cachedHullSiteTitle = null;
            ForgetSite();
            QuestTargetOreSlug = string.Empty;
            QuestTargetFamily = string.Empty;
            QuestMatchedBeaconCount = 0;
            _recentSiteLines.Clear();
            _ownedRigs.Clear();
            ActiveRunSummary = string.Empty;
            HasActiveRun = false;
            ActiveRunCyclesDone = 0;
            ActiveRunCyclesTotal = 0;
            ActiveRunStopping = false;
            ActivePlanSummary = string.Empty;
            HasActivePlan = false;
            ActivePlanState = string.Empty;
            ActivePlanStep = 0;
            ActivePlanSteps = 0;
            ActiveQueuedSummary = string.Empty;
            _soundedPocketTargets.Clear();
            ReadingFilterMode = SurfaceReadingFilterMode.All;
            ReadingPortfolio = default;
            PresenceLine = string.Empty;
            OtherRigsLine = string.Empty;
            HopperLoadedTonnes = 0;
            ChargePct = null;
            StatusSummaryLine = "Rig 1 cradled in Dray-P Vehicle Bay.";
            if (_padRoot != null) _padRoot.gameObject.SetActive(false);
            if (_roverRouteLine != null)
            {
                _roverRouteLine.positionCount = 0;
                _roverRouteLine.enabled = false;
            }
            if (_roverWaypointRing != null) _roverWaypointRing.gameObject.SetActive(false);
            if (_markersRoot != null)
            {
                for (int i = _markersRoot.childCount - 1; i >= 0; i--)
                {
                    var ch = _markersRoot.GetChild(i).gameObject;
                    if (Application.isPlaying) Destroy(ch);
                    else DestroyImmediate(ch);
                }
            }
            if (_otherRigsRoot != null)
            {
                for (int i = _otherRigsRoot.childCount - 1; i >= 0; i--)
                {
                    var ch = _otherRigsRoot.GetChild(i).gameObject;
                    if (Application.isPlaying) Destroy(ch);
                    else DestroyImmediate(ch);
                }
            }
            OnSurfaceTelemetryChanged?.Invoke();
        }

        private Vector3 _roverTargetLocalPos;
        private float _roverHeadingDeg = 180f;
        private float _roverSpeedKph;
        private bool _hasDriveWaypoint;
        private float _nextKeyboardDriveCommandAt;

        private readonly List<RoverLegWaypoint> _activeLegWaypoints = new List<RoverLegWaypoint>();
        private long _activeLegStartedIc;
        private double _clockBaseIcSec;
        private double _clockRateIcPerRealSec = 1.0;
        private double _clockBaseMonotonicSec;

        public IReadOnlyList<RoverLegWaypoint> ActiveLegWaypoints => _activeLegWaypoints;
        public long ActiveLegStartedIc => _activeLegStartedIc;

        private readonly List<string> _recentSiteLines = new List<string>();
        public IReadOnlyList<string> RecentSiteLines => _recentSiteLines;

        public readonly struct SurfaceOreBeaconPoint
        {
            public readonly Vector3 WorldPos;
            public readonly string Label;
            public readonly bool IsRich;
            public readonly int SiteCellX;
            public readonly int SiteCellY;
            public readonly bool IsQuestTarget;
            /// <summary>What a sounding heard there, or null where it reads a grade.</summary>
            public readonly TacSimEcho Echo;
            /// <summary>To drive to first: the ore of a quest, and then the best.</summary>
            internal int Rank => IsQuestTarget ? (Echo?.IsDrilled == true ? 4 : 5) : Echo?.Rank ?? (IsRich ? 2 : 1);
            public SurfaceOreBeaconPoint(Vector3 worldPos, string label, bool isRich, int siteCellX = -1, int siteCellY = -1, bool isQuestTarget = false, TacSimEcho echo = null)
            {
                Echo = echo;
                WorldPos = worldPos;
                Label = label;
                IsRich = isRich;
                SiteCellX = siteCellX;
                SiteCellY = siteCellY;
                IsQuestTarget = isQuestTarget;
            }
        }

        private readonly List<SurfaceOreBeaconPoint> _oreBeacons = new List<SurfaceOreBeaconPoint>();
        public IReadOnlyList<SurfaceOreBeaconPoint> OreBeacons => _oreBeacons;
        public float RoverHeadingDeg => _roverHeadingDeg;
        public float RoverSpeedKph => _roverSpeedKph;
        public bool IsDrillingActive => Time.time < _drillActiveUntil;

        public static string NormalizeCanonicalOreFamilyToken(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string low = raw.Trim().ToLowerInvariant();
            if (low.StartsWith("metal")) return "metals";
            if (low.StartsWith("volatil") || low.StartsWith("ice")) return "volatiles";
            if (low.StartsWith("carbon")) return "carbon";
            if (low.StartsWith("strat")) return "strategic";
            return string.Empty;
        }

        /// <summary>
        /// Wave LV: Ranks scanned/sounded ore beacons (quest targets first, then rich pockets, then nearest)
        /// and returns distance in meters (10 m/cell) plus 8-point compass bearing from the rig's authoritative cell.
        /// </summary>
        public bool TryFindBestOreBeacon(out SurfaceOreBeaconPoint bestBeacon, out int distanceMeters, out string compassDir)
        {
            bestBeacon = default;
            distanceMeters = 0;
            compassDir = "HERE";
            if (_oreBeacons.Count == 0) return false;

            bool found = false;
            int bestRank = -1;
            float bestDistSq = float.MaxValue;
            int bestDx = 0;
            int bestDy = 0;

            for (int i = 0; i < _oreBeacons.Count; i++)
            {
                var b = _oreBeacons[i];
                if (b.SiteCellX < 0 || b.SiteCellY < 0) continue;
                int rank = b.Rank;
                int dx = b.SiteCellX - AuthoritativeSiteCellX;
                int dy = b.SiteCellY - AuthoritativeSiteCellY;
                float distSq = dx * dx + dy * dy;
                if (!found || rank > bestRank || (rank == bestRank && distSq < bestDistSq))
                {
                    found = true;
                    bestRank = rank;
                    bestDistSq = distSq;
                    bestBeacon = b;
                    bestDx = dx;
                    bestDy = dy;
                }
            }
            if (!found) return false;

            distanceMeters = Mathf.RoundToInt(Mathf.Sqrt(bestDistSq) * 10f);
            compassDir = FormatCompassDirection(bestDx, bestDy);
            return true;
        }

        private static string FormatCompassDirection(int dx, int dy)
        {
            if (dx == 0 && dy == 0) return "HERE";
            double angle = Math.Atan2(dx, dy) * (180.0 / Math.PI);
            if (angle < 0.0) angle += 360.0;
            int sector = (int)Math.Floor((angle + 22.5) / 45.0) % 8;
            switch (sector)
            {
                case 0: return "N";
                case 1: return "NE";
                case 2: return "E";
                case 3: return "SE";
                case 4: return "S";
                case 5: return "SW";
                case 6: return "W";
                default: return "NW";
            }
        }

        /// <summary>
        /// Wave LV: Issues an authoritative terrain drive order to the highest-priority scanned ore pocket.
        /// </summary>
        public bool DriveToBestOreBeacon()
        {
            if (!TryFindBestOreBeacon(out var best, out _, out _))
                return false;
            if (TerrainGrid != null)
            {
                _roverTargetLocalPos = TerrainGrid.SiteCellToLocalPos(best.SiteCellX, best.SiteCellY, 0f);
                _hasDriveWaypoint = true;
            }
            OnTerrainCellDriveClicked?.Invoke(best.SiteCellX, best.SiteCellY);
            return true;
        }

        public bool TryGetActiveWaypointWorldPos(out Vector3 worldPos, out string label)
        {
            worldPos = Vector3.zero;
            label = string.Empty;
            if (TerrainGrid == null) return false;
            if (_activeLegWaypoints.Count > 0)
            {
                var last = _activeLegWaypoints[_activeLegWaypoints.Count - 1];
                int cx = (int)Math.Floor(last.XCm / 1000.0);
                int cy = (int)Math.Floor(last.YCm / 1000.0);
                worldPos = SurfaceStageOrigin + TerrainGrid.SiteCmToLocalPos(last.XCm, last.YCm, 1.8f);
                label = $"WP ({cx},{cy})";
                return true;
            }
            if (_hasDriveWaypoint)
            {
                int cx = TerrainGrid.LocalPosToSiteCellX(_roverTargetLocalPos.x);
                int cy = TerrainGrid.LocalPosToSiteCellY(_roverTargetLocalPos.z);
                worldPos = SurfaceStageOrigin + _roverTargetLocalPos + Vector3.up * 1.8f;
                label = $"WP ({cx},{cy})";
                return true;
            }
            return false;
        }

        public void BuildSurfaceStage(TacSimAssetCatalog catalog, string siteSlug = "occator_rim")
        {
            Catalog = catalog;
            ActiveSiteSlug = string.IsNullOrWhiteSpace(siteSlug) ? "occator_rim" : siteSlug.Trim().ToLowerInvariant();

            if (_terrainRoot != null)
                TacSimTerrainDecoder.DestroyTerrainChunkResources(_terrainRoot);

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var ch = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }
            _terrainRoot = null;
            _padRoot = null;

            transform.position = SurfaceStageOrigin;
            // Do not invent a 64x64 procedural grid at startup — wait for authoritative `site.map` keyframes!
            TerrainGrid = null;
            ActiveSiteTitle = ActiveSiteSlug;

            _terrainRoot = new GameObject("PlanetaryTerrainMesh").transform;
            _terrainRoot.SetParent(transform, false);

            _markersRoot = new GameObject("OrePocketBeacons").transform;
            _markersRoot.SetParent(transform, false);

            _otherRigsRoot = new GameObject("OtherSurfaceRigs").transform;
            _otherRigsRoot.SetParent(transform, false);

            BuildLandedDrayCarrierOnPad();
            SpawnPlayerProspectorRover();
            BuildScanAndDrillVfx();
        }

        private void SyncPadPlacementFromGrid()
        {
            if (_padRoot == null || TerrainGrid == null) return;
            // Cache authoritative hull cell per site so when a rover drives onto 'H' (causing server site.marks.hull == null),
            // the landed Dray-P carrier & pad stay visible while that cell remains inside the current window!
            if (TerrainGrid.HasAuthoritativeHullCell)
            {
                _hasCachedHullSiteCell = true;
                _cachedHullSiteX = TerrainGrid.LocalToSiteCellX(TerrainGrid.HullFrameX);
                _cachedHullSiteY = TerrainGrid.LocalToSiteCellY(TerrainGrid.HullFrameY);
                _cachedHullSiteTitle = TerrainGrid.DisplayName;
                _padRoot.gameObject.SetActive(true);
                _padRoot.position = SurfaceStageOrigin + TerrainGrid.CellToLocalPos(TerrainGrid.HullFrameX, TerrainGrid.HullFrameY, 0f);
            }
            else if (_hasCachedHullSiteCell &&
                     string.Equals(_cachedHullSiteTitle, TerrainGrid.DisplayName, StringComparison.OrdinalIgnoreCase) &&
                     TerrainGrid.IsSiteCellInWindow(_cachedHullSiteX, _cachedHullSiteY))
            {
                _padRoot.gameObject.SetActive(true);
                _padRoot.position = SurfaceStageOrigin + TerrainGrid.SiteCellToLocalPos(_cachedHullSiteX, _cachedHullSiteY, 0f);
            }
            else
            {
                _padRoot.gameObject.SetActive(false);
            }
        }

        private void RebuildLiveTerrainMesh(DecodedTerrainGrid liveGrid)
        {
            if (liveGrid == null) return;
            TerrainGrid = liveGrid;

            if (_terrainRoot != null)
            {
                TacSimTerrainDecoder.DestroyTerrainChunkResources(_terrainRoot);
                for (int i = _terrainRoot.childCount - 1; i >= 0; i--)
                {
                    var ch = _terrainRoot.GetChild(i).gameObject;
                    if (Application.isPlaying) Destroy(ch);
                    else DestroyImmediate(ch);
                }
            }
            else
            {
                _terrainRoot = new GameObject("PlanetaryTerrainMesh").transform;
                _terrainRoot.SetParent(transform, false);
            }

            TacSimTerrainDecoder.BuildChunkedTerrainMeshes(TerrainGrid, _terrainRoot, chunkCells: 32);
            SyncPadPlacementFromGrid();
        }

        private void BuildLandedDrayCarrierOnPad()
        {
            Vector3 padWorld = SurfaceStageOrigin + new Vector3(140f, 0f, 140f);

            _padRoot = new GameObject("LandedCarrierPad").transform;
            _padRoot.SetParent(transform, false);
            _padRoot.position = padWorld;
            _padRoot.gameObject.SetActive(false);

            Material apronMat = UrpMaterialFactory.GetOpaque("PadApron", new Color(0.24f, 0.27f, 0.31f), 0.38f, 0.55f);
            Material rampMat = UrpMaterialFactory.GetEmissive("SternRamp", new Color(0.45f, 0.36f, 0.14f), new Color(0.85f, 0.58f, 0.12f) * 0.65f);

            var apron = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            apron.name = "LandingApron";
            apron.transform.SetParent(_padRoot, false);
            apron.transform.localPosition = new Vector3(0f, 0.08f, 0f);
            apron.transform.localScale = new Vector3(26f, 0.12f, 26f);
            var ac = apron.GetComponent<Collider>();
            if (ac != null) { if (Application.isPlaying) Destroy(ac); else DestroyImmediate(ac); }
            apron.GetComponent<MeshRenderer>().sharedMaterial = apronMat;

            if (Catalog != null && Catalog.drayExteriorHullPrefab != null)
            {
                PrefabFittingHelper.SpawnGrounded(Catalog.drayExteriorHullPrefab, _padRoot, "SettledDrayPHull", padWorld + Vector3.up * 0.2f, Quaternion.identity, 8.5f, 26f, keepColliders: true);
            }
            else
            {
                Material hMat = UrpMaterialFactory.GetOpaque("PadDrayHull", new Color(0.48f, 0.45f, 0.40f), 0.4f, 0.55f);
                Material tMat = UrpMaterialFactory.GetOpaque("PadDrayTrim", new Color(0.22f, 0.26f, 0.32f), 0.45f, 0.7f);
                StationWorldController.BuildSculptedDrayExterior(_padRoot, padWorld + Vector3.up * 3.2f, hMat, tMat, "SettledDrayPHull");
            }

            var ramp = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ramp.name = "LoweredSternRamp";
            ramp.transform.SetParent(_padRoot, false);
            ramp.transform.localPosition = new Vector3(0f, 0.65f, -12.8f);
            ramp.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);
            ramp.transform.localScale = new Vector3(4.6f, 0.22f, 5.4f);
            ramp.GetComponent<MeshRenderer>().sharedMaterial = rampMat;

            var floodGo = new GameObject("PadFloodLight");
            floodGo.transform.SetParent(_padRoot, false);
            floodGo.transform.localPosition = new Vector3(0f, 14f, -10f);
            floodGo.transform.localRotation = Quaternion.Euler(50f, 0f, 0f);
            var lt = floodGo.AddComponent<Light>();
            lt.type = LightType.Spot;
            lt.spotAngle = 88f;
            lt.range = 65f;
            lt.intensity = 16f;
            lt.color = new Color(0.92f, 0.96f, 1f);
        }

        private void SpawnPlayerProspectorRover()
        {
            _roverHeadlights.Clear();
            _roverDustPlume = null;
            LastRoverSlopeTiltDeg = 0f;

            AuthoritativeSiteCellX = 128;
            AuthoritativeSiteCellY = 124;
            _roverTargetLocalPos = new Vector3(140f, 0f, 120f);
            Vector3 worldPos = SurfaceStageOrigin + _roverTargetLocalPos;
            ActiveRoverRig = TacSimVehicleVisualFactory.SpawnSurfaceRover(Catalog, transform, "RIG 1 [@]", worldPos, 180f, isEscort: false);
            _roverHeadingDeg = 180f;
            RigOnGround = IsExcursionActive;

            if (ActiveRoverRig?.Root != null)
            {
                Transform chassisParent = ActiveRoverRig.HullTiltRoot != null
                    ? ActiveRoverRig.HullTiltRoot
                    : ActiveRoverRig.Root.transform;

                Material lampMat = UrpMaterialFactory.GetEmissive("RoverHeadlightLens", new Color(0.92f, 0.96f, 1.0f), new Color(1.0f, 0.98f, 0.88f) * 2.4f);
                float[] lampXs = { -0.82f, 0.82f };
                for (int i = 0; i < lampXs.Length; i++)
                {
                    var lampGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    lampGo.name = i == 0 ? "RoverHeadlight_L" : "RoverHeadlight_R";
                    lampGo.transform.SetParent(chassisParent, false);
                    lampGo.transform.localPosition = new Vector3(lampXs[i], 1.24f, 2.38f);
                    lampGo.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);
                    lampGo.transform.localScale = new Vector3(0.32f, 0.16f, 0.10f);
                    var col = lampGo.GetComponent<Collider>();
                    if (col != null) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
                    lampGo.GetComponent<MeshRenderer>().sharedMaterial = lampMat;

                    var spot = lampGo.AddComponent<Light>();
                    spot.type = LightType.Spot;
                    spot.range = 42f;
                    spot.spotAngle = 56f;
                    spot.intensity = 9.5f;
                    spot.color = new Color(0.94f, 0.97f, 1.0f);
                    _roverHeadlights.Add(spot);
                }

                var dustRoot = new GameObject("RoverDustPlume").transform;
                dustRoot.SetParent(chassisParent, false);
                dustRoot.localPosition = new Vector3(0f, 0.42f, -2.85f);
                Material dustMat = UrpMaterialFactory.GetHologramUnlit("RegolithDustPlume", new Color(0.72f, 0.68f, 0.62f, 0.34f));
                for (int p = 0; p < 2; p++)
                {
                    var puff = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    puff.name = p == 0 ? "DustPuff_L" : "DustPuff_R";
                    puff.transform.SetParent(dustRoot, false);
                    puff.transform.localPosition = new Vector3(p == 0 ? -1.15f : 1.15f, 0.15f, -0.35f * p);
                    puff.transform.localScale = new Vector3(1.1f, 0.65f, 1.45f);
                    var dc = puff.GetComponent<Collider>();
                    if (dc != null) { if (Application.isPlaying) Destroy(dc); else DestroyImmediate(dc); }
                    puff.GetComponent<MeshRenderer>().sharedMaterial = dustMat;
                }
                dustRoot.gameObject.SetActive(false);
                _roverDustPlume = dustRoot;
            }
        }

        private void BuildScanAndDrillVfx()
        {
            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "ScanShockwaveRing";
            ring.transform.SetParent(transform, false);
            ring.transform.localScale = new Vector3(2f, 0.08f, 2f);
            var rc = ring.GetComponent<Collider>();
            if (rc != null) { if (Application.isPlaying) Destroy(rc); else DestroyImmediate(rc); }
            ring.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit("SurfaceScanWave", new Color(0.25f, 0.92f, 1.0f, 0.55f));
            _scanPulseRing = ring.transform;
            _scanPulseRing.gameObject.SetActive(false);

            var sparks = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sparks.name = "CoreDrillGlow";
            sparks.transform.SetParent(transform, false);
            sparks.transform.localScale = Vector3.one * 1.35f;
            var sc = sparks.GetComponent<Collider>();
            if (sc != null) { if (Application.isPlaying) Destroy(sc); else DestroyImmediate(sc); }
            sparks.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetEmissive("DrillGlow", new Color(1f, 0.65f, 0.15f), new Color(1f, 0.72f, 0.2f) * 2.6f);
            _drillSparksGlow = sparks.transform;
            _drillSparksGlow.gameObject.SetActive(false);

            var splineGo = new GameObject("RoverRouteSpline");
            splineGo.transform.SetParent(transform, false);
            _roverRouteLine = splineGo.AddComponent<LineRenderer>();
            _roverRouteLine.useWorldSpace = true;
            _roverRouteLine.startWidth = 0.42f;
            _roverRouteLine.endWidth = 0.28f;
            _roverRouteLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("RoverSplineMat", new Color(0.28f, 0.94f, 1.0f, 0.85f));
            _roverRouteLine.positionCount = 0;
            _roverRouteLine.enabled = false;

            var wpRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            wpRing.name = "RoverWaypointRing";
            wpRing.transform.SetParent(transform, false);
            wpRing.transform.localScale = new Vector3(4.2f, 0.10f, 4.2f);
            var wrc = wpRing.GetComponent<Collider>();
            if (wrc != null) { if (Application.isPlaying) Destroy(wrc); else DestroyImmediate(wrc); }
            wpRing.GetComponent<MeshRenderer>().sharedMaterial =
                UrpMaterialFactory.GetHologramUnlit("RoverWpRingMat", new Color(0.28f, 0.96f, 0.86f, 0.65f));
            _roverWaypointRing = wpRing.transform;
            _roverWaypointRing.gameObject.SetActive(false);

            var hoverRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            hoverRing.name = "SurfaceHoverDriveCursor";
            hoverRing.transform.SetParent(transform, false);
            hoverRing.transform.localScale = new Vector3(3.4f, 0.08f, 3.4f);
            var hrc = hoverRing.GetComponent<Collider>();
            if (hrc != null) { if (Application.isPlaying) Destroy(hrc); else DestroyImmediate(hrc); }
            hoverRing.GetComponent<MeshRenderer>().sharedMaterial =
                UrpMaterialFactory.GetHologramUnlit("SurfaceHoverCursorMat", new Color(1.0f, 0.84f, 0.32f, 0.55f));
            _hoverCursorRing = hoverRing.transform;
            _hoverCursorRing.gameObject.SetActive(false);
        }

        public void SyncRoverRouteSpline()
        {
            if (_roverRouteLine == null) return;
            if (!IsExcursionActive || TerrainGrid == null || ActiveRoverRig?.Root == null)
            {
                _roverRouteLine.positionCount = 0;
                _roverRouteLine.enabled = false;
                if (_roverWaypointRing != null) _roverWaypointRing.gameObject.SetActive(false);
                return;
            }

            Vector3 roverPos = ActiveRoverRig.Root.transform.position;
            var pts = new List<Vector3>(16);
            pts.Add(roverPos + Vector3.up * 0.55f);

            if (_activeLegWaypoints.Count > 0)
            {
                for (int i = 0; i < _activeLegWaypoints.Count; i++)
                {
                    var wp = _activeLegWaypoints[i];
                    Vector3 worldWp = SurfaceStageOrigin + TerrainGrid.SiteCmToLocalPos(wp.XCm, wp.YCm, 0.55f);
                    if (Vector3.Distance(pts[pts.Count - 1], worldWp) > 0.35f)
                        pts.Add(worldWp);
                }
            }
            else if (_hasDriveWaypoint)
            {
                Vector3 dstWorld = SurfaceStageOrigin + _roverTargetLocalPos + Vector3.up * 0.55f;
                if (Vector3.Distance(roverPos, dstWorld) > 1.2f)
                {
                    // Sample 6 terrain-hugging intermediate points along the drive vector
                    for (int s = 1; s <= 6; s++)
                    {
                        float t = s / 6f;
                        Vector3 localLerp = Vector3.Lerp(roverPos - SurfaceStageOrigin, _roverTargetLocalPos, t);
                        localLerp.y = TerrainGrid.SampleElevationMeters(localLerp.x, localLerp.z) + 0.55f;
                        pts.Add(SurfaceStageOrigin + localLerp);
                    }
                }
            }

            bool show = pts.Count >= 2;
            _roverRouteLine.positionCount = show ? pts.Count : 0;
            if (show)
            {
                for (int i = 0; i < pts.Count; i++)
                    _roverRouteLine.SetPosition(i, pts[i]);
            }
            _roverRouteLine.enabled = show;

            if (_roverWaypointRing != null)
            {
                _roverWaypointRing.gameObject.SetActive(show);
                if (show)
                {
                    Vector3 endPos = pts[pts.Count - 1];
                    _roverWaypointRing.position = new Vector3(endPos.x, endPos.y - 0.40f, endPos.z);
                    float pulse = 3.6f + 0.8f * Mathf.Sin(Time.time * 4f);
                    _roverWaypointRing.localScale = new Vector3(pulse, 0.10f, pulse);
                }
            }
        }

        public void EnterSurfaceMode()
        {
            if (TerrainGrid == null)
                BuildSurfaceStage(Catalog, ActiveSiteSlug);
            IsExcursionActive = true;
            RigOnGround = true;
            OnSurfaceTelemetryChanged?.Invoke();
        }

        public void ExitSurfaceMode()
        {
            IsExcursionActive = false;
            _activeLegWaypoints.Clear();
            _hasDriveWaypoint = false;
            _hasCachedHullSiteCell = false;
            _cachedHullSiteTitle = null;
            OnSurfaceTelemetryChanged?.Invoke();
        }

        private static readonly string[] OreFamilyOrder = { "volatiles", "metals", "strategic", "carbon" };

        public void SetOreFamilyFilter(string family)
        {
            if (string.IsNullOrWhiteSpace(family)) return;
            ActiveOreFamily = family.Trim().ToLowerInvariant();
            OnSurfaceTelemetryChanged?.Invoke();
        }

        /// <summary>
        /// Wave 209: Cycles the surface deposit scan family forward (`+1`, `[Tab]`) or reverse (`-1`, `[Shift+Tab]`).
        /// </summary>
        public string CycleOreFamily(int direction = 1)
        {
            int cur = Array.FindIndex(OreFamilyOrder, f => string.Equals(f, ActiveOreFamily, StringComparison.OrdinalIgnoreCase));
            int dir = direction < 0 ? -1 : 1;
            int next = cur < 0
                ? (dir < 0 ? OreFamilyOrder.Length - 1 : 0)
                : (cur + dir + OreFamilyOrder.Length) % OreFamilyOrder.Length;
            SetOreFamilyFilter(OreFamilyOrder[next]);
            return ActiveOreFamily;
        }

        /// <summary>What is in the hopper of a rig and what goes in, in tonnes. A load below one tonne is not empty. False when it does not read.</summary>
        private static bool TryReadHopper(JsonNode rig, out int loadedTonnes, out int capacityTonnes)
        {
            loadedTonnes = capacityTonnes = 0;
            if (!rig["hopper_kg"].IsNumber || !rig["hopper_capacity_kg"].IsNumber) return false;
            long kg = Math.Max(0L, rig.Long("hopper_kg"));
            loadedTonnes = kg > 0 ? Math.Max(1, (int)(kg / 1000)) : 0;
            capacityTonnes = (int)(rig.Long("hopper_capacity_kg") / 1000);
            return true;
        }

        /// <summary>Tells where each rig is, from the `rigs` of `port.operations`.</summary>
        public void ReadRigPlaces(Func<string, string> placeOf)
        {
            _placeOf = placeOf;
            bool changed = false;
            foreach (var rig in _ownedRigs)
            {
                string place = placeOf(rig.Mark);
                changed |= place != rig.Place;
                rig.Place = place;
            }
            if (changed) OnSurfaceTelemetryChanged?.Invoke();
        }

        private Func<string, string> _placeOf = _ => string.Empty;

        /// <summary>The addressed rig has begun a `scan`, a `sound` or a cycle of a run (`mine`) since the last map.</summary>
        public event Action<string> OnRigActBegun;
        private string _actOf;
        private string _actWas = string.Empty;

        private void NoteRigAct(JsonNode rig)
        {
            var act = rig["act"];
            var run = rig["run"];
            string kind = act.IsObject ? act.Str("kind", string.Empty) : run.IsObject ? "mine" : string.Empty;
            string now = act.IsObject ? $"{kind} {act.Long("due_ic")}" : run.IsObject ? $"{kind} {run.Int("k")}" : string.Empty;
            bool begun = _actOf == rig.Str("mark") && now != _actWas && kind.Length > 0;
            _actOf = rig.Str("mark");
            _actWas = now;
            if (begun) OnRigActBegun?.Invoke(kind);
        }

        public static bool ParseLegWaypoints(JsonNode legNode, out long startedIc, List<RoverLegWaypoint> outWaypoints)
        {
            startedIc = 0;
            outWaypoints?.Clear();
            if (legNode == null || !legNode.IsObject || outWaypoints == null)
                return false;

            startedIc = legNode.Long("started_ic", 0L);
            var wps = legNode["waypoints"].AsArray();
            if (wps == null || wps.Count == 0)
                return false;

            for (int i = 0; i < wps.Count; i++)
            {
                var wp = wps[i];
                if (wp.IsObject)
                {
                    if (!wp.ContainsKey("x_cm") || !wp.ContainsKey("y_cm"))
                        continue;
                    outWaypoints.Add(new RoverLegWaypoint
                    {
                        XCm = wp.Long("x_cm", 0L),
                        YCm = wp.Long("y_cm", 0L),
                        AtSec = Math.Max(0.0, wp.Double("at_s", 0.0))
                    });
                }
                else if (wp.IsArray && wp.AsArray().Count >= 2)
                {
                    var arr = wp.AsArray();
                    long rx = arr[0].AsLong(0L);
                    long ry = arr[1].AsLong(0L);
                    outWaypoints.Add(new RoverLegWaypoint
                    {
                        XCm = rx > 1024 ? rx : rx * 1000L + 500L,
                        YCm = ry > 1024 ? ry : ry * 1000L + 500L,
                        AtSec = arr.Count >= 3 ? Math.Max(0.0, arr[2].AsDouble(0.0)) : i * 10.0
                    });
                }
            }
            return outWaypoints.Count > 0;
        }

        /// <summary>
        /// Exact port of <c>tacsim::port::site_map::leg_position</c>: piecewise-linear interpolation
        /// across <c>{x_cm, y_cm, at_s}</c> waypoints by elapsed IC seconds since <c>started_ic</c>.
        /// </summary>
        public static bool EvaluateLegPositionCm(
            IReadOnlyList<RoverLegWaypoint> waypoints,
            double elapsedIcSec,
            out double xCm,
            out double yCm,
            out float headingDeg,
            out double segmentSpeedMps,
            out bool stillMoving)
        {
            xCm = 0.0;
            yCm = 0.0;
            headingDeg = 180f;
            segmentSpeedMps = 0.0;
            stillMoving = false;
            if (waypoints == null || waypoints.Count == 0)
                return false;

            var first = waypoints[0];
            if (elapsedIcSec <= first.AtSec)
            {
                xCm = first.XCm;
                yCm = first.YCm;
                if (waypoints.Count >= 2)
                {
                    var second = waypoints[1];
                    double dx0 = second.XCm - first.XCm;
                    double dy0 = second.YCm - first.YCm;
                    if (Math.Abs(dx0) > 0.01 || Math.Abs(dy0) > 0.01)
                        headingDeg = Mathf.Atan2((float)dx0, (float)dy0) * Mathf.Rad2Deg;
                    stillMoving = waypoints[waypoints.Count - 1].AtSec > elapsedIcSec;
                }
                return true;
            }

            for (int i = 0; i < waypoints.Count - 1; i++)
            {
                var a = waypoints[i];
                var b = waypoints[i + 1];
                if (elapsedIcSec <= b.AtSec)
                {
                    double dx = b.XCm - a.XCm;
                    double dy = b.YCm - a.YCm;
                    if (Math.Abs(dx) > 0.01 || Math.Abs(dy) > 0.01)
                        headingDeg = Mathf.Atan2((float)dx, (float)dy) * Mathf.Rad2Deg;

                    if (b.AtSec <= a.AtSec)
                    {
                        xCm = b.XCm;
                        yCm = b.YCm;
                        stillMoving = i + 1 < waypoints.Count - 1;
                        return true;
                    }

                    double span = b.AtSec - a.AtSec;
                    double t = (elapsedIcSec - a.AtSec) / span;
                    xCm = a.XCm + dx * t;
                    yCm = a.YCm + dy * t;
                    stillMoving = (i + 1 < waypoints.Count - 1) || (elapsedIcSec < b.AtSec);
                    segmentSpeedMps = stillMoving ? (Math.Sqrt(dx * dx + dy * dy) * 0.01) / span : 0.0;
                    return true;
                }
            }

            var last = waypoints[waypoints.Count - 1];
            xCm = last.XCm;
            yCm = last.YCm;
            if (waypoints.Count >= 2)
            {
                var prev = waypoints[waypoints.Count - 2];
                double dxl = last.XCm - prev.XCm;
                double dyl = last.YCm - prev.YCm;
                if (Math.Abs(dxl) > 0.01 || Math.Abs(dyl) > 0.01)
                    headingDeg = Mathf.Atan2((float)dxl, (float)dyl) * Mathf.Rad2Deg;
            }
            stillMoving = false;
            return true;
        }

        private static int? ChargeOf(JsonNode rig) => rig["charge_pct"].IsNumber ? Mathf.Clamp(rig.Int("charge_pct"), 0, 100) : (int?)null;

        private void ApplyRigRowNode(JsonNode rig)
        {
            if (rig == null || !rig.IsObject) return;
            // The status of a rig has no such key at all, and then the map's word stands.
            if (rig.ContainsKey("charge_pct")) ChargePct = ChargeOf(rig);

            if (TryReadHopper(rig, out int loaded, out int capacity))
            {
                HopperLoadedTonnes = loaded;
                HopperCapacityTonnes = Mathf.Max(1, capacity);
            }

            var cellArr = rig["cell"].AsArray();
            if (cellArr != null && cellArr.Count >= 2)
            {
                AuthoritativeSiteCellX = cellArr[0].AsInt(AuthoritativeSiteCellX);
                AuthoritativeSiteCellY = cellArr[1].AsInt(AuthoritativeSiteCellY);
                RigOnGround = true;
            }
            else if (rig.ContainsKey("cell") && rig["cell"].IsNull)
            {
                _activeLegWaypoints.Clear();
                _hasDriveWaypoint = false;
                RigOnGround = false;
            }
        }

        public void ApplyTvStatusFrame(JsonNode frame)
        {
            if (frame == null || !frame.IsObject) return;
            var rigNode = frame["rig"].IsObject ? frame["rig"] : frame;
            int reportedSlot = rigNode.ContainsKey("slot") ? rigNode.Int("slot", 0) : frame.Int("slot", 0);
            if (!IsExcursionActive && reportedSlot > 0)
                AddressedRigSlot = reportedSlot;

            bool appliesToAddressed = reportedSlot <= 0 || reportedSlot == AddressedRigSlot || !IsExcursionActive;
            if (appliesToAddressed)
            {
                // Support both site.rigs[] rows and canonical server TvRec (`pose`, `state`, `leg`, `log`, `plan`, `site`)
                ApplyRigRowNode(rigNode);

                string siteEntry = rigNode.Str("site", string.Empty);
                if (!string.IsNullOrEmpty(siteEntry))
                    ActiveSiteSlug = siteEntry;

                string state = rigNode.Str("state", string.Empty).Trim().ToLowerInvariant();
                if (!string.IsNullOrEmpty(state))
                    RigStateWord = state;

                if (frame.Bool("cleared", false) || state == "bay")
                {
                    _activeLegWaypoints.Clear();
                    _hasDriveWaypoint = false;
                    RigOnGround = false;
                    IsRigHeld = false;
                }
                else if (state == "held")
                {
                    RigOnGround = true;
                    IsRigHeld = true;
                    StatusSummaryLine = $"Rig {AddressedRigSlot} HELD (stranded/fault — recover or inspect +tv/{AddressedRigSlot}).";
                }
                else if (state == "out" || state == "parked")
                {
                    RigOnGround = true;
                    IsRigHeld = false;
                }

                // Decode canonical TvPose (`x_cm`, `y_cm`, `heading_mdeg`)
                var poseObj = rigNode["pose"];
                if (poseObj.IsObject && poseObj.ContainsKey("x_cm") && poseObj.ContainsKey("y_cm"))
                {
                    long xCm = poseObj.Long("x_cm", 0L);
                    long yCm = poseObj.Long("y_cm", 0L);
                    AuthoritativeSiteCellX = (int)Math.Floor(xCm / 1000.0);
                    AuthoritativeSiteCellY = (int)Math.Floor(yCm / 1000.0);
                    if (poseObj.ContainsKey("heading_mdeg") && !poseObj["heading_mdeg"].IsNull)
                        _roverHeadingDeg = poseObj.Int("heading_mdeg", 180000) * 0.001f;
                    if (TerrainGrid != null)
                    {
                        _roverTargetLocalPos = TerrainGrid.SiteCmToLocalPos(xCm, yCm, 0f);
                        if (ActiveRoverRig?.Root != null && _activeLegWaypoints.Count == 0)
                            ActiveRoverRig.Root.transform.position = SurfaceStageOrigin + _roverTargetLocalPos;
                    }
                    if (state != "bay")
                        RigOnGround = true;
                }

                // Decode canonical TvRec.leg (`started_ic`, `waypoints[]`)
                var legObj = rigNode["leg"];
                if (legObj.IsObject)
                {
                    if (ParseLegWaypoints(legObj, out _activeLegStartedIc, _activeLegWaypoints))
                    {
                        if (_clockBaseMonotonicSec <= 0.0)
                        {
                            _clockBaseIcSec = _activeLegStartedIc;
                            _clockRateIcPerRealSec = 1.0;
                            _clockBaseMonotonicSec = MonotonicSeconds();
                        }
                        _hasDriveWaypoint = true;
                    }
                }
                else if (rigNode.ContainsKey("leg") && rigNode["leg"].IsNull)
                {
                    _activeLegWaypoints.Clear();
                }

                // Decode canonical TvRec.log (`[{ at_ic, text }, ...]`)
                var logArr = rigNode["log"].AsArray();
                if (logArr != null && logArr.Count > 0)
                {
                    var lastLog = logArr[logArr.Count - 1];
                    string latestLine = lastLog.IsObject ? lastLog.Str("text", string.Empty) : lastLog.AsString(string.Empty);
                    // The server says this line to the player too, so it goes on the card alone.
                    if (!string.IsNullOrWhiteSpace(latestLine)) StatusSummaryLine = latestLine;
                }
            }
            OnSurfaceTelemetryChanged?.Invoke();
        }

        private static bool HaveElevationsChanged(DecodedTerrainGrid prev, DecodedTerrainGrid next)
        {
            if (prev == null || next == null || prev.ElevMeters == null || next.ElevMeters == null)
                return true;
            if (prev.ElevMeters.Length != next.ElevMeters.Length)
                return true;
            for (int i = 0; i < prev.ElevMeters.Length; i++)
            {
                if (Mathf.Abs(prev.ElevMeters[i] - next.ElevMeters[i]) > 0.01f)
                    return true;
            }
            return false;
        }

        public void ApplySiteMapFrame(JsonNode frame)
        {
            if (frame == null || !frame.IsObject) return;

            // 1. Decode live RLE terrain & site.grid coordinate frame (`x0`, `y0`, `span`, `width`, `height`)
            var decoded = TacSimTerrainDecoder.DecodeSiteMapFrame(frame);
            if (decoded != null)
            {
                bool shouldRebuildMesh = TerrainGrid == null ||
                                         !TerrainGrid.IsFromLiveServerFeed ||
                                         TerrainGrid.Width != decoded.Width ||
                                         TerrainGrid.Height != decoded.Height ||
                                         TerrainGrid.OriginCellX != decoded.OriginCellX ||
                                         TerrainGrid.OriginCellY != decoded.OriginCellY ||
                                         TerrainGrid.SpanCells != decoded.SpanCells ||
                                         HaveElevationsChanged(TerrainGrid, decoded);
                if (shouldRebuildMesh)
                {
                    RebuildLiveTerrainMesh(decoded);
                }
                else
                {
                    TerrainGrid = decoded;
                    // Same-window update (scans, ore-family toggle, claims): refresh splatmap Texture2D in-place!
                    TacSimTerrainDecoder.RefreshTerrainSplatMaterial(TerrainGrid, _terrainRoot);
                    SyncPadPlacementFromGrid();
                }
            }
            else if (!frame.ContainsKey("you") || frame["you"].IsNull)
            {
                _activeLegWaypoints.Clear();
                _hasDriveWaypoint = false;
                RigOnGround = false;
            }

            var siteBlock = frame["site"];
            bool positionedFromRigRow = false;
            if (siteBlock.IsObject)
            {
                ActiveSiteTitle = siteBlock.Str("site", ActiveSiteTitle);
                ActiveOreFamily = siteBlock.Str("family_word", siteBlock.Str("family", ActiveOreFamily));
                AddressedRigSlot = Mathf.Max(1, siteBlock.Int("addressed", AddressedRigSlot));
                var holdObj = siteBlock["hold"];
                if (holdObj.IsObject)
                    HoldUnreservedTonnes = holdObj.Int("room_t", HoldUnreservedTonnes);

                var clockObj = siteBlock["clock"];
                if (clockObj.IsObject && clockObj.ContainsKey("now_ic"))
                {
                    _clockBaseIcSec = clockObj.Double("now_ic", _clockBaseIcSec);
                    _clockRateIcPerRealSec = Math.Max(0.0, clockObj.Double("rate", 1.0));
                    _clockBaseMonotonicSec = MonotonicSeconds();
                }

                // 2. Read authoritative battery, hopper, cell, run, fill plan, and active leg from `site.rigs[]`!
                _ownedRigs.Clear();
                ActiveRunSummary = string.Empty;
                HasActiveRun = false;
                ActiveRunCyclesDone = 0;
                ActiveRunCyclesTotal = 0;
                ActiveRunStopping = false;
                ActivePlanSummary = string.Empty;
                HasActivePlan = false;
                ActivePlanState = string.Empty;
                ActivePlanStep = 0;
                ActivePlanSteps = 0;
                ActiveQueuedSummary = string.Empty;
                PresenceLine = siteBlock.Str("presence_line", string.Empty).Trim();
                OtherRigsLine = siteBlock.Str("other_rigs", string.Empty).Trim();
                HasEchoes = siteBlock.Bool("echoes", false);

                var rigsArr = siteBlock["rigs"].AsArray();
                if (rigsArr != null && rigsArr.Count > 0)
                {
                    JsonNode matchedRig = JsonNode.Null;
                    for (int i = 0; i < rigsArr.Count; i++)
                    {
                        var r = rigsArr[i];
                        if (!r.IsObject) continue;
                        int rSlot = r.Int("slot", i + 1);
                        TryReadHopper(r, out int hopLoaded, out int hopCap);
                        var runNode = r["run"];
                        var planNode = r["plan"];
                        string rigLine = r.Str("line", string.Empty);
                        bool onGround = r["cell"].IsArray && r["cell"].AsArray().Count >= 2;
                        var summary = new SurfaceRigSummary
                        {
                            Slot = rSlot,
                            Mark = r.Str("mark", string.Empty),
                            Line = rigLine,
                            ChargePct = ChargeOf(r),
                            HopperLoadedTonnes = hopLoaded,
                            HopperCapacityTonnes = hopCap,
                            OnGround = onGround,
                            Place = _placeOf(r.Str("mark", string.Empty)),
                            RunText = runNode.IsObject ? runNode.Str("text", string.Empty).Trim() : string.Empty,
                            RunCyclesDone = runNode.IsObject ? Math.Max(0, runNode.Int("k", 0)) : 0,
                            RunCyclesTotal = runNode.IsObject ? Math.Max(0, runNode.Int("cycles", 0)) : 0,
                            RunStopping = runNode.IsObject && runNode.Bool("stop", false),
                            PlanText = planNode.IsObject ? planNode.Str("text", string.Empty).Trim() : string.Empty,
                            PlanState = planNode.IsObject ? planNode.Str("state", string.Empty).Trim().ToLowerInvariant() : string.Empty,
                            PlanStep = planNode.IsObject ? Math.Max(0, planNode.Int("step", 0)) : 0,
                            PlanSteps = planNode.IsObject ? Math.Max(0, planNode.Int("steps", 0)) : 0,
                            QueuedText = r.Str("queued", string.Empty).Trim()
                        };
                        _ownedRigs.Add(summary);
                        if (rSlot == AddressedRigSlot) matchedRig = r;
                    }
                    if (!matchedRig.IsObject) matchedRig = rigsArr[0];

                    if (matchedRig.IsObject)
                    {
                        var mRun = matchedRig["run"];
                        var mPlan = matchedRig["plan"];
                        ActiveRunSummary = mRun.IsObject ? mRun.Str("text", string.Empty).Trim() : string.Empty;
                        ActiveRunCyclesDone = mRun.IsObject ? Math.Max(0, mRun.Int("k", 0)) : 0;
                        ActiveRunCyclesTotal = mRun.IsObject ? Math.Max(0, mRun.Int("cycles", 0)) : 0;
                        ActiveRunStopping = mRun.IsObject && mRun.Bool("stop", false);
                        HasActiveRun = mRun.IsObject && (!string.IsNullOrEmpty(ActiveRunSummary) || ActiveRunCyclesTotal > 0);
                        ActivePlanSummary = mPlan.IsObject ? mPlan.Str("text", string.Empty).Trim() : string.Empty;
                        ActivePlanState = mPlan.IsObject ? mPlan.Str("state", string.Empty).Trim().ToLowerInvariant() : string.Empty;
                        ActivePlanStep = mPlan.IsObject ? Math.Max(0, mPlan.Int("step", 0)) : 0;
                        ActivePlanSteps = mPlan.IsObject ? Math.Max(0, mPlan.Int("steps", 0)) : 0;
                        HasActivePlan = mPlan.IsObject && (!string.IsNullOrEmpty(ActivePlanSummary) || ActivePlanSteps > 0);
                        ActiveQueuedSummary = matchedRig.Str("queued", string.Empty).Trim();
                        ChargePct = ChargeOf(matchedRig);
                        ApplyRigRowNode(matchedRig);
                        NoteRigAct(matchedRig);
                        if (matchedRig["cell"].IsArray && matchedRig["cell"].AsArray().Count >= 2)
                        {
                            var rc = matchedRig["cell"].AsArray();
                            AuthoritativeSiteCellX = rc[0].AsInt(AuthoritativeSiteCellX);
                            AuthoritativeSiteCellY = rc[1].AsInt(AuthoritativeSiteCellY);
                            RigOnGround = true;
                            if (TerrainGrid != null)
                                UpdateRoverTargetFromSiteCell(AuthoritativeSiteCellX, AuthoritativeSiteCellY, matchedRig["leg"]);
                            positionedFromRigRow = true;
                        }
                        else if (matchedRig.ContainsKey("cell") && matchedRig["cell"].IsNull)
                        {
                            _activeLegWaypoints.Clear();
                            _hasDriveWaypoint = false;
                            RigOnGround = false;
                            positionedFromRigRow = true;
                        }
                    }
                }

                _recentSiteLines.Clear();
                var linesArr = siteBlock["lines"].AsArray();
                if (linesArr != null)
                {
                    for (int i = 0; i < linesArr.Count; i++)
                    {
                        string ln = linesArr[i].AsString();
                        if (!string.IsNullOrWhiteSpace(ln)) _recentSiteLines.Add(ln);
                    }
                }
                var logArr = siteBlock["log"].AsArray();
                if (logArr != null && logArr.Count > 0)
                {
                    string latest = logArr[logArr.Count - 1].AsString(StatusSummaryLine);
                    if (!string.IsNullOrWhiteSpace(latest)) StatusSummaryLine = latest;
                }
                else if (_recentSiteLines.Count > 0)
                {
                    StatusSummaryLine = _recentSiteLines[0];
                }

                RebuildSoundedPocketTargets(siteBlock["readings"].AsArray());
                RebuildLiveReadingsMarkers(siteBlock["readings"].AsArray());
                RebuildOtherRigsVisuals(siteBlock["others"].AsArray());
            }

            if (!positionedFromRigRow)
            {
                var youArr = frame["you"].AsArray();
                if (TerrainGrid != null && youArr != null && youArr.Count >= 2)
                {
                    int localFx = youArr[0].AsInt(0);
                    int localFy = youArr[1].AsInt(0);
                    AuthoritativeSiteCellX = TerrainGrid.LocalToSiteCellX(localFx);
                    AuthoritativeSiteCellY = TerrainGrid.LocalToSiteCellY(localFy);
                    UpdateRoverTargetFromSiteCell(AuthoritativeSiteCellX, AuthoritativeSiteCellY, JsonNode.Null);
                }
                else if (frame.ContainsKey("you") && frame["you"].IsNull)
                {
                    _activeLegWaypoints.Clear();
                    _hasDriveWaypoint = false;
                    RigOnGround = false;
                }
            }

            SyncRoverRouteSpline();
            OnSurfaceTelemetryChanged?.Invoke();
        }

        private void UpdateRoverTargetFromSiteCell(int siteX, int siteY, JsonNode legNode)
        {
            if (TerrainGrid == null) return;

            _activeLegWaypoints.Clear();
            bool hasLeg = ParseLegWaypoints(legNode, out _activeLegStartedIc, _activeLegWaypoints);
            if (hasLeg && _clockBaseMonotonicSec <= 0.0)
            {
                _clockBaseIcSec = _activeLegStartedIc;
                _clockRateIcPerRealSec = 1.0;
                _clockBaseMonotonicSec = MonotonicSeconds();
            }

            Vector3 curLocalPos;
            if (hasLeg && EvaluateLegPositionCm(
                    _activeLegWaypoints,
                    Math.Max(0.0, _clockBaseIcSec - _activeLegStartedIc),
                    out double xCm,
                    out double yCm,
                    out float legHeading,
                    out _,
                    out bool moving))
            {
                curLocalPos = TerrainGrid.SiteCmToLocalPos(xCm, yCm, 0f);
                _roverTargetLocalPos = curLocalPos;
                _roverHeadingDeg = legHeading;
                _hasDriveWaypoint = moving;
            }
            else
            {
                curLocalPos = TerrainGrid.SiteCellToLocalPos(siteX, siteY, 0f);
                _roverTargetLocalPos = curLocalPos;
                _hasDriveWaypoint = true;
            }
            RigOnGround = true;

            if (ActiveRoverRig?.Root != null)
            {
                if (!hasLeg || Vector3.Distance(ActiveRoverRig.Root.transform.position - SurfaceStageOrigin, curLocalPos) > TerrainGrid.CellSizeM * 4f)
                {
                    ActiveRoverRig.Root.transform.position = SurfaceStageOrigin + curLocalPos;
                }
            }
        }

        // Review B-62: Surface plan compiler (`surface::plan::compile`) accepts ONLY a single block letter (`A`..`P`)
        // or a pocket address (`A1`..`P9999`), never scanned field names containing `-` (e.g. `C-NW`, `B-SE-NE`).
        private static readonly Regex SurfacePlanAddressRegex = new Regex(
            @"^[A-P](?:[1-9]\d{0,3})?$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public static bool IsValidSurfacePlanAddress(string target)
        {
            if (string.IsNullOrWhiteSpace(target)) return false;
            return SurfacePlanAddressRegex.IsMatch(target.Trim());
        }

        /// <summary>A pocket is a reading with a number. A scan alone reads fields.</summary>
        public bool HasSoundedPocket => _lastReadings != null && _lastReadings.Exists(reading => char.IsDigit(reading.Str("target", " ").Trim().LastOrDefault()));

        private void RebuildSoundedPocketTargets(List<JsonNode> readings)
        {
            _soundedPocketTargets.Clear();
            ReadingPortfolio = default;
            if (readings == null || readings.Count == 0) return;

            int richCount = 0;
            int fairCount = 0;
            int leanCount = 0;
            int unknownCount = 0;
            var echoes = new List<TacSimEcho>();
            var allRanked = new List<(string target, string grade, int rank, int distM, string dir)>(readings.Count);
            var filteredRanked = new List<(string target, string grade, int rank, int distM, string dir)>(readings.Count);
            var planAllRanked = new List<(string target, string grade, int rank, int distM, string dir)>(readings.Count);
            var planFilteredRanked = new List<(string target, string grade, int rank, int distM, string dir)>(readings.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < readings.Count; i++)
            {
                var r = readings[i];
                if (!r.IsObject) continue;
                string target = r.Str("target", string.Empty).Trim().ToUpperInvariant();
                if (string.IsNullOrEmpty(target) || target.Length > 16 || !seen.Add(target))
                    continue;
                string grade = r.Str("grade", string.Empty);
                var echo = TacSimEcho.Read(r);
                if (echo != null) echoes.Add(echo);
                else if (grade == "rich") richCount++;
                else if (grade == "fair") fairCount++;
                else if (grade == "lean") leanCount++;
                else unknownCount++;

                bool isQuest = IsQuestMatchingReading(r);
                int gradeRank = grade == "rich" ? 4 : (grade == "fair" ? 3 : (grade == "lean" ? 2 : 1));
                int echoRank = echo == null ? gradeRank : echo.Rank > 1 ? echo.Rank + 3 : echo.Rank;
                int rank = (isQuest ? 10 : 0) + echoRank;
                int distM = Math.Max(0, r.Int("m", 9999));
                string dir = r.Str("dir", string.Empty).Trim();
                var entry = (target, grade, rank, distM, dir);
                allRanked.Add(entry);
                bool passesFilter = ReadingPassesFilter(r, ReadingFilterMode);
                if (passesFilter)
                    filteredRanked.Add(entry);
                // A plan digs plain ore and crushes what it passes, so it goes by distance and keeps off an odd echo.
                if (echo != null) entry.rank -= echoRank;
                if (IsValidSurfacePlanAddress(target) && echo?.IsOdd != true)
                {
                    planAllRanked.Add(entry);
                    if (passesFilter)
                        planFilteredRanked.Add(entry);
                }
            }

            Comparison<(string target, string grade, int rank, int distM, string dir)> cmpFn = (a, b) =>
            {
                int cmp = b.rank.CompareTo(a.rank);
                if (cmp != 0) return cmp;
                cmp = a.distM.CompareTo(b.distM);
                if (cmp != 0) return cmp;
                return string.Compare(a.target, b.target, StringComparison.OrdinalIgnoreCase);
            };
            allRanked.Sort(cmpFn);
            filteredRanked.Sort(cmpFn);
            planAllRanked.Sort(cmpFn);
            planFilteredRanked.Sort(cmpFn);

            var activePlanList = planFilteredRanked.Count > 0 ? planFilteredRanked : planAllRanked;
            int take = Math.Min(4, activePlanList.Count);
            for (int i = 0; i < take; i++)
                _soundedPocketTargets.Add(activePlanList[i].target);

            if (allRanked.Count > 0)
            {
                var top = allRanked[0];
                string distLabel = top.distM <= 0 || top.distM >= 9999
                    ? "here"
                    : (string.IsNullOrEmpty(top.dir) ? $"{top.distM}m" : $"{top.distM}m {top.dir}");
                var parts = new List<string>(8);
                foreach (var kind in echoes.GroupBy(echo => echo.Word).OrderByDescending(kind => kind.First().IsOdd).ThenByDescending(kind => kind.First().IsStrong))
                    parts.Add($"{kind.Count()} {kind.Key}");
                if (richCount > 0) parts.Add($"{richCount} Rich");
                if (fairCount > 0) parts.Add($"{fairCount} Fair");
                if (leanCount > 0) parts.Add($"{leanCount} Lean");
                if (unknownCount > 0) parts.Add($"{unknownCount} Unknown");
                // The way to it stands on the drive button, from the rig. The map can give it from the ship.
                parts.Add($"Top: {top.target}");
                string summary = $"POCKETS ({allRanked.Count}): {string.Join(" · ", parts)}";
                ReadingPortfolio = new SiteReadingPortfolioSummary(
                    allRanked.Count,
                    filteredRanked.Count,
                    richCount,
                    fairCount,
                    leanCount,
                    unknownCount,
                    top.target,
                    top.grade,
                    distLabel,
                    summary);
            }
        }

        private void RebuildLiveReadingsMarkers(List<JsonNode> readings)
        {
            _lastReadings = readings;
            _oreBeacons.Clear();
            QuestMatchedBeaconCount = 0;
            if (_markersRoot == null || TerrainGrid == null) return;
            for (int i = _markersRoot.childCount - 1; i >= 0; i--)
            {
                var ch = _markersRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }

            if (readings == null) return;
            const int MaxReadingMarkers = 64;
            int spawned = 0;
            for (int i = 0; i < readings.Count && spawned < MaxReadingMarkers; i++)
            {
                var r = readings[i];
                var cell = r["cell"].AsArray();
                if (cell == null || cell.Count < 2) continue;
                int siteCx = cell[0].AsInt(AuthoritativeSiteCellX);
                int siteCy = cell[1].AsInt(AuthoritativeSiteCellY);
                if (!TerrainGrid.IsSiteCellInWindow(siteCx, siteCy))
                    continue;
                // The line of the server ends in the way from the ship. A driver goes by the way from the rig, which the lists add.
                string txt = r.Str("text", r.Str("line", "Ore Reading"));
                string grade = r.Str("grade", string.Empty);
                if (!ReadingPassesFilter(r, ReadingFilterMode))
                    continue;
                var echo = TacSimEcho.Read(r);
                bool isRich = string.Equals(grade, "rich", StringComparison.Ordinal);
                bool isQuest = IsQuestMatchingReading(r);
                if (isQuest) QuestMatchedBeaconCount++;
                Vector3 wp = SurfaceStageOrigin + TerrainGrid.SiteCellToLocalPos(siteCx, siteCy, 2.2f);
                _oreBeacons.Add(new SurfaceOreBeaconPoint(wp, txt, isRich, siteCx, siteCy, isQuest, echo));
                Color beaconCol = isQuest
                    ? new Color(1.0f, 0.86f, 0.24f)
                    : echo?.Color ?? (isRich ? new Color(0.2f, 1f, 0.58f) : new Color(0.32f, 0.85f, 1f));
                string beaconLabel = isQuest ? $"[QUEST] {txt}" : txt;
                if (echo != null) beaconLabel = beaconLabel.Replace(": ", "\n");
                SpawnBeaconPillarAtSiteCell(siteCx, siteCy, beaconLabel, beaconCol, isRich || isQuest || echo?.IsOdd == true || echo?.IsStrong == true);
                spawned++;
            }
        }

        private void RebuildOtherRigsVisuals(List<JsonNode> others)
        {
            if (_otherRigsRoot == null || TerrainGrid == null) return;
            for (int i = _otherRigsRoot.childCount - 1; i >= 0; i--)
            {
                var ch = _otherRigsRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }

            if (others == null) return;
            const int MaxOtherRigs = 32;
            int spawned = 0;
            for (int i = 0; i < others.Count && spawned < MaxOtherRigs; i++)
            {
                var o = others[i];
                var c = o["cell"].AsArray();
                if (c == null || c.Count < 2) continue;
                int siteCx = c[0].AsInt(AuthoritativeSiteCellX);
                int siteCy = c[1].AsInt(AuthoritativeSiteCellY);
                // Omit rigs outside the current drive/site window instead of clamping them to its border!
                if (!TerrainGrid.IsSiteCellInWindow(siteCx, siteCy))
                    continue;
                Vector3 wp = SurfaceStageOrigin + TerrainGrid.SiteCellToLocalPos(siteCx, siteCy, 0f);
                string tag = o.Bool("sounding", false) ? "OTHER RIG [SOUNDING!]" : "OTHER RIG [o]";
                TacSimVehicleVisualFactory.SpawnSurfaceRover(Catalog, _otherRigsRoot, tag, wp, 90f, isEscort: true);
                spawned++;
            }
        }

        public void TriggerScanPulseVfx(bool seismicSounding)
        {
            if (ActiveRoverRig?.Root == null || _scanPulseRing == null) return;
            _pulseScale = 1f;
            _pulseColor = seismicSounding ? new Color(1.0f, 0.72f, 0.22f, 0.65f) : new Color(0.25f, 0.92f, 1.0f, 0.58f);
            _scanPulseRing.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit(seismicSounding ? "SeismicWave" : "RadarWave", _pulseColor);
            _scanPulseRing.position = ActiveRoverRig.Root.transform.position + Vector3.up * 0.4f;
            _scanPulseRing.gameObject.SetActive(true);
        }

        public void TriggerDrillVfx(float durationSec = 2.8f)
        {
            _drillActiveUntil = Time.time + durationSec;
            if (_drillSparksGlow != null && ActiveRoverRig?.Root != null)
            {
                _drillSparksGlow.position = ActiveRoverRig.Root.transform.position + ActiveRoverRig.Root.transform.forward * 3.1f + Vector3.up * 0.35f;
                _drillSparksGlow.gameObject.SetActive(true);
            }
        }

        private void SpawnBeaconPillarAtSiteCell(int siteCx, int siteCy, string label, Color color, bool isRich = false)
        {
            Vector3 wp = SurfaceStageOrigin + TerrainGrid.SiteCellToLocalPos(siteCx, siteCy, 0f);
            var root = new GameObject($"PocketBeacon_{siteCx}_{siteCy}");
            root.transform.SetParent(_markersRoot, false);
            root.transform.position = wp;

            var halo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            halo.name = "OreYieldHaloRing";
            halo.transform.SetParent(root.transform, false);
            halo.transform.localPosition = new Vector3(0f, 0.14f, 0f);
            float haloDia = isRich ? 7.8f : 4.8f;
            halo.transform.localScale = new Vector3(haloDia, 0.08f, haloDia);
            var hc = halo.GetComponent<Collider>();
            if (hc != null) { if (Application.isPlaying) Destroy(hc); else DestroyImmediate(hc); }
            string colorKey = $"{Mathf.RoundToInt(Mathf.Clamp01(color.r) * 255f):X2}{Mathf.RoundToInt(Mathf.Clamp01(color.g) * 255f):X2}{Mathf.RoundToInt(Mathf.Clamp01(color.b) * 255f):X2}";
            halo.GetComponent<MeshRenderer>().sharedMaterial =
                UrpMaterialFactory.GetHologramUnlit($"BeaconHalo_{isRich}_{colorKey}", new Color(color.r, color.g, color.b, isRich ? 0.42f : 0.26f));

            var beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beam.transform.SetParent(root.transform, false);
            beam.transform.localPosition = new Vector3(0f, 3.5f, 0f);
            beam.transform.localScale = new Vector3(0.45f, 3.5f, 0.45f);
            var bc = beam.GetComponent<Collider>();
            if (bc != null) { if (Application.isPlaying) Destroy(bc); else DestroyImmediate(bc); }
            beam.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit($"Beacon_{color}", new Color(color.r, color.g, color.b, 0.62f));

            var tagGo = new GameObject("PocketLabel");
            tagGo.transform.SetParent(root.transform, false);
            tagGo.transform.localPosition = new Vector3(0f, 7.6f, 0f);
            var bb = tagGo.AddComponent<WorldBillboard>();
            var tmpGo = new GameObject("Txt");
            tmpGo.transform.SetParent(tagGo.transform, false);
            var tmp = tmpGo.AddComponent<TextMeshPro>();
            tmp.richText = false;
            tmp.text = label.Replace("<", "‹").Replace(">", "›");
            tmp.fontSize = 4.2f;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(18f, 3f);
            bb.NameplateText = tmp;
        }

        private void Update()
        {
            float dt = Mathf.Max(0.0001f, Time.deltaTime);

            if (_pulseScale >= 0f && _scanPulseRing != null)
            {
                _pulseScale += dt * 48f;
                _scanPulseRing.localScale = new Vector3(_pulseScale, 0.08f, _pulseScale);
                if (_pulseScale > 95f)
                {
                    _pulseScale = -1f;
                    _scanPulseRing.gameObject.SetActive(false);
                }
            }

            bool drilling = Time.time < _drillActiveUntil;
            if (_drillSparksGlow != null && _drillSparksGlow.gameObject.activeSelf != drilling)
                _drillSparksGlow.gameObject.SetActive(drilling);

            if (!IsExcursionActive || ActiveRoverRig?.Root == null || TerrainGrid == null)
                return;

            // Route camera-relative keyboard WASD / Arrow driving through authoritative `+tv/<slot> drive <x>,<y> go`
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (!KeyboardSuspended && Time.unscaledTime >= _nextKeyboardDriveCommandAt)
            {
                float inFwd = 0f;
                float inRight = 0f;
                if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) inFwd = 1f;
                else if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) inFwd = -1f;
                if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) inRight = 1f;
                else if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) inRight = -1f;

                if (Mathf.Abs(inFwd) > 0.1f || Mathf.Abs(inRight) > 0.1f)
                {
                    Vector3 worldMove;
                    Camera cam = Camera.main;
                    if (cam != null)
                    {
                        Vector3 cf = cam.transform.forward; cf.y = 0f;
                        Vector3 cr = cam.transform.right; cr.y = 0f;
                        cf = cf.sqrMagnitude > 0.001f ? cf.normalized : Vector3.forward;
                        cr = cr.sqrMagnitude > 0.001f ? cr.normalized : Vector3.right;
                        worldMove = (cf * inFwd + cr * inRight).normalized;
                    }
                    else
                    {
                        worldMove = new Vector3(inRight, 0f, inFwd).normalized;
                    }

                    int step = Mathf.Max(2, TerrainGrid.SpanCells * 3);
                    int maxSiteX = Math.Max(255, TerrainGrid.OriginCellX + TerrainGrid.Width * Math.Max(1, TerrainGrid.SpanCells) - 1);
                    int maxSiteY = Math.Max(255, TerrainGrid.OriginCellY + TerrainGrid.Height * Math.Max(1, TerrainGrid.SpanCells) - 1);
                    int nextSiteX = Mathf.Clamp(AuthoritativeSiteCellX + Mathf.RoundToInt(worldMove.x * step), 0, maxSiteX);
                    int nextSiteY = Mathf.Clamp(AuthoritativeSiteCellY + Mathf.RoundToInt(worldMove.z * step), 0, maxSiteY);
                    _nextKeyboardDriveCommandAt = Time.unscaledTime + 0.50f;
                    OnTerrainCellDriveClicked?.Invoke(nextSiteX, nextSiteY);
                }
            }

            if (!overUi)
            {
                Camera cam = Camera.main;
                bool hitTerrain = false;
                if (cam != null && Vector3.Distance(cam.transform.position, ActiveRoverRig.Root.transform.position) < 340f)
                {
                    Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                    if (Physics.Raycast(ray, out RaycastHit hit, 600f))
                    {
                        hitTerrain = true;
                        Vector3 hitLocal = hit.point - SurfaceStageOrigin;
                        int siteX = TerrainGrid.LocalPosToSiteCellX(hitLocal.x);
                        int siteY = TerrainGrid.LocalPosToSiteCellY(hitLocal.z);
                        if (_hoverCursorRing != null)
                        {
                            _hoverCursorRing.gameObject.SetActive(true);
                            _hoverCursorRing.position = hit.point + Vector3.up * 0.16f;
                        }
                        if (Input.GetMouseButtonDown(0))
                            OnTerrainCellDriveClicked?.Invoke(siteX, siteY);
                    }
                }
                if (!hitTerrain && _hoverCursorRing != null && _hoverCursorRing.gameObject.activeSelf)
                    _hoverCursorRing.gameObject.SetActive(false);
            }
            else if (_hoverCursorRing != null && _hoverCursorRing.gameObject.activeSelf)
            {
                _hoverCursorRing.gameObject.SetActive(false);
            }

            // Follow authoritative `{x_cm, y_cm, at_s}` leg waypoints on the IC clock when present,
            // or hold at the authoritative server cell otherwise.
            Vector3 localPos = ActiveRoverRig.Root.transform.position - SurfaceStageOrigin;
            StepRoverKinematics(ref localPos, dt, MonotonicSeconds());

            ActiveRoverRig.Root.transform.position = SurfaceStageOrigin + localPos;
            Quaternion slopeRot = ComputeTerrainAlignedRotation(TerrainGrid, localPos, _roverHeadingDeg, out float slopeTiltDeg);
            LastRoverSlopeTiltDeg = slopeTiltDeg;
            ActiveRoverRig.Root.transform.rotation = Quaternion.Slerp(ActiveRoverRig.Root.transform.rotation, slopeRot, Mathf.Clamp01(dt * 8f));
            ActiveRoverRig.UpdateArticulation(dt, _roverSpeedKph, null, drilling);
            SyncRoverDustPlume();
            SyncRoverRouteSpline();
        }

        public static Quaternion ComputeTerrainAlignedRotation(
            DecodedTerrainGrid grid,
            Vector3 localPos,
            float headingDeg,
            out float slopeTiltDeg)
        {
            slopeTiltDeg = 0f;
            if (grid == null)
                return Quaternion.Euler(0f, headingDeg, 0f);

            float rad = headingDeg * Mathf.Deg2Rad;
            Vector3 fwd = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
            Vector3 right = new Vector3(Mathf.Cos(rad), 0f, -Mathf.Sin(rad));
            const float ForeAftSample = 1.6f;
            const float SideSample = 1.2f;

            float yFwd = grid.SampleElevationMeters(localPos.x + fwd.x * ForeAftSample, localPos.z + fwd.z * ForeAftSample);
            float yAft = grid.SampleElevationMeters(localPos.x - fwd.x * ForeAftSample, localPos.z - fwd.z * ForeAftSample);
            float yRight = grid.SampleElevationMeters(localPos.x + right.x * SideSample, localPos.z + right.z * SideSample);
            float yLeft = grid.SampleElevationMeters(localPos.x - right.x * SideSample, localPos.z - right.z * SideSample);

            float pitchDeg = Mathf.Clamp(-Mathf.Atan2(yFwd - yAft, ForeAftSample * 2f) * Mathf.Rad2Deg, -28f, 28f);
            float rollDeg = Mathf.Clamp(Mathf.Atan2(yRight - yLeft, SideSample * 2f) * Mathf.Rad2Deg, -28f, 28f);
            slopeTiltDeg = Mathf.Sqrt(pitchDeg * pitchDeg + rollDeg * rollDeg);
            return Quaternion.Euler(pitchDeg, headingDeg, rollDeg);
        }

        private void SyncRoverDustPlume()
        {
            if (_roverDustPlume == null) return;
            bool moving = IsExcursionActive && _roverSpeedKph > 1.5f;
            if (_roverDustPlume.gameObject.activeSelf != moving)
                _roverDustPlume.gameObject.SetActive(moving);
            if (moving)
            {
                float speedFrac = Mathf.Clamp01(_roverSpeedKph / 28f);
                float pulse = 0.85f + 0.25f * Mathf.Sin(Time.time * 12f);
                float s = Mathf.Lerp(0.45f, 1.15f, speedFrac) * pulse;
                _roverDustPlume.localScale = new Vector3(s, s * 0.75f, s * 1.25f);
            }
        }

        public void StepRoverKinematics(ref Vector3 localPos, float dt, double nowMonotonicSec)
        {
            if (TerrainGrid == null) return;
            double nowIc = _clockBaseIcSec + Math.Max(0.0, nowMonotonicSec - _clockBaseMonotonicSec) * _clockRateIcPerRealSec;
            double elapsedIc = nowIc - _activeLegStartedIc;
            int cellX = AuthoritativeSiteCellX;
            int cellY = AuthoritativeSiteCellY;
            AdvanceRoverKinematicsStep(
                TerrainGrid,
                _activeLegWaypoints,
                elapsedIc,
                _clockRateIcPerRealSec,
                dt,
                ref localPos,
                ref _roverTargetLocalPos,
                ref _hasDriveWaypoint,
                ref _roverHeadingDeg,
                ref _roverSpeedKph,
                ref cellX,
                ref cellY);
            AuthoritativeSiteCellX = cellX;
            AuthoritativeSiteCellY = cellY;
        }

        public static void AdvanceRoverKinematicsStep(
            DecodedTerrainGrid grid,
            List<RoverLegWaypoint> activeLegWaypoints,
            double elapsedIcSec,
            double clockRateIcPerRealSec,
            float dt,
            ref Vector3 localPos,
            ref Vector3 roverTargetLocalPos,
            ref bool hasDriveWaypoint,
            ref float roverHeadingDeg,
            ref float roverSpeedKph,
            ref int authoritativeSiteCellX,
            ref int authoritativeSiteCellY)
        {
            if (grid == null) return;

            if (activeLegWaypoints != null && activeLegWaypoints.Count > 0)
            {
                if (EvaluateLegPositionCm(
                        activeLegWaypoints,
                        elapsedIcSec,
                        out double xCm,
                        out double yCm,
                        out float legHeading,
                        out double segMps,
                        out bool moving))
                {
                    authoritativeSiteCellX = (int)Math.Floor(xCm / 1000.0);
                    authoritativeSiteCellY = (int)Math.Floor(yCm / 1000.0);
                    localPos = grid.SiteCmToLocalPos(xCm, yCm, 0f);
                    roverHeadingDeg = Mathf.MoveTowardsAngle(roverHeadingDeg, legHeading, 180f * dt);
                    roverSpeedKph = moving ? (float)(segMps * Math.Max(0.25, clockRateIcPerRealSec) * 3.6) : 0f;
                    if (!moving)
                    {
                        // Anchor fallback destination at the finished endpoint and clear hasDriveWaypoint
                        // so subsequent frames hold position instead of reversing toward the leg's origin!
                        roverTargetLocalPos = localPos;
                        hasDriveWaypoint = false;
                        activeLegWaypoints.Clear();
                    }
                }
            }
            else if (hasDriveWaypoint)
            {
                Vector3 toTarget = roverTargetLocalPos - localPos;
                toTarget.y = 0f;
                if (toTarget.magnitude > 0.35f)
                {
                    float desiredYaw = Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg;
                    roverHeadingDeg = Mathf.MoveTowardsAngle(roverHeadingDeg, desiredYaw, 150f * dt);
                    Vector3 step = toTarget.normalized * Mathf.Min(toTarget.magnitude, 14f * dt);
                    localPos += step;
                    roverSpeedKph = 24f;
                }
                else
                {
                    localPos = roverTargetLocalPos;
                    hasDriveWaypoint = false;
                    roverSpeedKph = 0f;
                }
            }
            else
            {
                roverSpeedKph = Mathf.MoveTowards(roverSpeedKph, 0f, 40f * dt);
            }

            float maxCoordX = Mathf.Max(grid.CellSizeM, grid.Width * grid.CellSizeM);
            float maxCoordZ = Mathf.Max(grid.CellSizeM, grid.Height * grid.CellSizeM);
            localPos.x = Mathf.Clamp(localPos.x, 0f, maxCoordX);
            localPos.z = Mathf.Clamp(localPos.z, 0f, maxCoordZ);
            localPos.y = grid.SampleElevationMeters(localPos.x, localPos.z);
        }
    }
}
