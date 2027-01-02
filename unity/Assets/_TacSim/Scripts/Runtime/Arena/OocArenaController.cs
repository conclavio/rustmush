using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TacSim.Arena
{
    public enum ArenaImpactKind
    {
        Hit = 0,
        SectionCrit = 1,
        Kill = 2,
        Miss = 3
    }

    public sealed class ArenaWeaponSlotState
    {
        public string Id;
        public bool Ready;
        public int ReadyInMs;
        public int Rounds;
        public int RoundsMax;
        public int HitPercent;
        public int HeatPerShot;
        public int ArmedSlot;
        public int ArmedMinPercent;
        public int ArmedKeeps;
        public string ArmedTarget = string.Empty;
        public string ArmedAspects = string.Empty;
        public int ArmedMinRangeM = -1;
        public int ArmedMaxRangeM = -1;
        public int RangeBandIndex;
        public int RangeBandTotal;
        public float MaxRangeM;
        public int DispersionMrad;
        public readonly List<int> BandsCm = new List<int>(4);
    }

    public sealed class ArenaContactState
    {
        public string Designator;   // e.g. "B1", "R2", "?1"
        public string ClassLabel;   // e.g. "line_tank", "biped_mk1"
        public string UnitType;
        public string Party;        // "R", "B", "?"
        public string Relation;     // "friendly", "hostile", "unknown"
        public bool Friendly;
        public int CellX;
        public int CellY;
        public float RangeM;
        public float BearingDeg;
        public float FacingDeg;
        public string Aspect = "front"; // "front" | "left" | "right" | "rear"
        public string Band = string.Empty; // "close" | "medium" | "far"
        public bool Moving;
        public int AgeMs;
        public string HealthWord;   // "intact", "damaged", "crippled", "wreck", or "unknown" before a reading
        public bool IsWreck;
        public int HitOddsPct;
        public int ConditionTable = -1;
        public string ConditionBands = string.Empty;
        public int ConditionAgeMs;
        public readonly List<string> FatalSections = new List<string>(2);
    }

    public sealed class ArenaDetachmentSlot
    {
        public int Slot;
        public string Callsign = string.Empty;
        public string Pilot;
        public string Controller = "automated"; // "player" | "npc" | "automated"
        public string OrderPrefill = string.Empty;
    }

    public sealed class ArenaDetachmentOrder
    {
        public string Sequence = string.Empty;
        public string From = string.Empty;
        public string Objective = string.Empty;
        public string Response; // null | "wilco" | "negative"
    }

    /// <summary>
    /// Strict server-projected detachment command roster matching `crates/tacsim/src/detachment/live.rs`
    /// and `web/src/lib/detachment.ts`. Invalid projected commands disable the whole surface (never trimmed/repaired).
    /// </summary>
    public sealed class ArenaDetachmentState
    {
        public string Id = string.Empty;
        public string Revision = string.Empty;
        public string Term = string.Empty;
        public int? LeaderSlot;
        public readonly List<ArenaDetachmentSlot> Slots = new List<ArenaDetachmentSlot>(6);
        public string AllOrderPrefill = string.Empty;
        public ArenaDetachmentOrder MyOrder;
        public string WilcoCommand;
        public string NegativeCommand;

        private static bool IsCounter(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 20) return false;
            if (s.Length > 1 && s[0] == '0') return false;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] < '0' || s[i] > '9') return false;
            }
            return ulong.TryParse(s, out _);
        }

        private static bool IsSafeLabel(string s, int maxChars)
        {
            if (string.IsNullOrEmpty(s) || s.Length > maxChars) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c < 0x20 || (c >= 0x7F && c <= 0x9F) || c == '\u2028' || c == '\u2029')
                    return false;
            }
            return true;
        }

        public static bool TryDecode(JsonNode node, out ArenaDetachmentState result)
        {
            result = null;
            if (node == null || !node.IsObject) return false;

            string id = node["id"].Kind == JsonKind.String ? node.Str("id", string.Empty) : string.Empty;
            string rev = node["revision"].Kind == JsonKind.String ? node.Str("revision", string.Empty) : string.Empty;
            string term = node["term"].Kind == JsonKind.String ? node.Str("term", string.Empty) : string.Empty;
            if (!IsCounter(id) || !IsCounter(rev) || !IsCounter(term)) return false;

            var slotsArr = node["slots"].AsArray();
            if (slotsArr == null || slotsArr.Count == 0 || slotsArr.Count > 6) return false;

            string prefix = $"ORDER DT:{id}:{rev}:{term} ";
            string allPrefill = node["all_order_prefill"].Kind == JsonKind.String ? node.Str("all_order_prefill", string.Empty) : string.Empty;
            if (!string.Equals(allPrefill, prefix + "ALL ", StringComparison.Ordinal)) return false;

            var parsed = new ArenaDetachmentState
            {
                Id = id,
                Revision = rev,
                Term = term,
                AllOrderPrefill = allPrefill
            };

            var seen = new HashSet<int>();
            for (int i = 0; i < slotsArr.Count; i++)
            {
                var raw = slotsArr[i];
                if (!raw.IsObject) return false;
                if (raw["slot"].Kind != JsonKind.Int && raw["slot"].Kind != JsonKind.Float) return false;
                double rawNum = raw.Double("slot", -1);
                int slot = (int)rawNum;
                if (Math.Abs(rawNum - slot) > 1e-9 || slot < 1 || slot > 6 || !seen.Add(slot)) return false;

                string cs = raw["callsign"].Kind == JsonKind.String ? raw.Str("callsign", string.Empty) : string.Empty;
                if (!IsSafeLabel(cs, 32)) return false;

                string pilot = null;
                if (!raw["pilot"].IsNull)
                {
                    if (raw["pilot"].Kind != JsonKind.String) return false;
                    pilot = raw.Str("pilot", string.Empty);
                    if (!IsSafeLabel(pilot, 96)) return false;
                }

                string ctrl = raw["controller"].Kind == JsonKind.String ? raw.Str("controller", string.Empty) : string.Empty;
                if (ctrl != "player" && ctrl != "npc" && ctrl != "automated") return false;

                string pref = raw["order_prefill"].Kind == JsonKind.String ? raw.Str("order_prefill", string.Empty) : string.Empty;
                if (!string.Equals(pref, $"{prefix}{slot} ", StringComparison.Ordinal)) return false;

                parsed.Slots.Add(new ArenaDetachmentSlot
                {
                    Slot = slot,
                    Callsign = cs,
                    Pilot = pilot,
                    Controller = ctrl,
                    OrderPrefill = pref
                });
            }
            parsed.Slots.Sort((a, b) => a.Slot.CompareTo(b.Slot));

            if (!node["leader_slot"].IsNull)
            {
                if (node["leader_slot"].Kind != JsonKind.Int && node["leader_slot"].Kind != JsonKind.Float) return false;
                double lNum = node.Double("leader_slot", -1);
                int ls = (int)lNum;
                if (Math.Abs(lNum - ls) > 1e-9 || !seen.Contains(ls)) return false;
                parsed.LeaderSlot = ls;
            }

            if (!node["my_order"].IsNull)
            {
                var ord = node["my_order"];
                if (!ord.IsObject) return false;
                string seq = ord["sequence"].Kind == JsonKind.String ? ord.Str("sequence", string.Empty) : string.Empty;
                string from = ord["from"].Kind == JsonKind.String ? ord.Str("from", string.Empty) : string.Empty;
                string obj = ord["objective"].Kind == JsonKind.String ? ord.Str("objective", string.Empty) : string.Empty;
                if (!IsCounter(seq) || !IsSafeLabel(from, 96) || !IsSafeLabel(obj, 256)) return false;

                string resp = null;
                if (!ord["response"].IsNull)
                {
                    if (ord["response"].Kind != JsonKind.String) return false;
                    resp = ord.Str("response", string.Empty);
                    if (resp != "wilco" && resp != "negative") return false;
                }
                parsed.MyOrder = new ArenaDetachmentOrder
                {
                    Sequence = seq,
                    From = from,
                    Objective = obj,
                    Response = resp
                };
            }

            string expectedWilco = parsed.MyOrder != null ? $"WILCO DT:{id}:{rev} {parsed.MyOrder.Sequence}" : null;
            string expectedNeg = parsed.MyOrder != null ? $"NEGATIVE DT:{id}:{rev} {parsed.MyOrder.Sequence}" : null;
            string actualWilco = node["wilco_command"].IsNull ? null : (node["wilco_command"].Kind == JsonKind.String ? node.Str("wilco_command", string.Empty) : "__bad__");
            string actualNeg = node["negative_command"].IsNull ? null : (node["negative_command"].Kind == JsonKind.String ? node.Str("negative_command", string.Empty) : "__bad__");
            if (!string.Equals(actualWilco, expectedWilco, StringComparison.Ordinal) ||
                !string.Equals(actualNeg, expectedNeg, StringComparison.Ordinal))
                return false;

            parsed.WilcoCommand = actualWilco;
            parsed.NegativeCommand = actualNeg;
            result = parsed;
            return true;
        }
    }

    public sealed class ArenaStandingRule
    {
        public int Slot;
        public string Action = string.Empty; // "fire" | "hold" | "lock"
        public string Weapon = string.Empty;
        public string Target = string.Empty;
        public int MinPercent;
    }

    public sealed class ArenaStandingOrderState
    {
        public string Squad = string.Empty;
        public string Objective = string.Empty;
        public string Target = string.Empty;
        public bool HasToCell;
        public int ToCellX;
        public int ToCellY;
        public bool HoldFire;
        public long ExpiresInMs;
    }

    /// <summary>
    /// Structured combat / tactical notice from `arena.cockpit.notices` (`crates/tacsim/src/match_/cockpit/frames.rs`).
    /// </summary>
    public sealed class ArenaCombatNotice
    {
        public string Kind = string.Empty;       // "hit" | "miss" | "kill" | "target_section_lost" | "struck" | "section_lost" | "destroyed" | "refused" | "slot_fired" | ...
        public string Designator = string.Empty;
        public string Was = string.Empty;
        public string Section = string.Empty;
        public string Weapon = string.Empty;
        public string Order = string.Empty;
        public string Cause = string.Empty;
        public string Refusal = string.Empty;
        public string Aspect = string.Empty;
        public string Text = string.Empty;
        public bool Spent;
        public bool Friendly;
        public int Slot;
        public int HitPercent;
        public float DetailRadiusM;
        public float DetailSecs;
        public int DetailFloorPercent;
    }

    /// <summary>
    /// Sealed unit mind metadata projected by `arena.cockpit` (`frames.rs:mind_json`).
    /// </summary>
    public sealed class ArenaMindState
    {
        public string Name = string.Empty; // empty when custom/unnamed -> display "OWN MIND"
        public string CardSchema = string.Empty;
        public readonly List<string> Profiles = new List<string>(4);
        public readonly List<string> SealedRules = new List<string>(8);
        public int ActiveIndex;
        public string ClassWord = string.Empty;
        public string CoreWord = string.Empty;
        public readonly List<string> Channels = new List<string>(3);
        public long? NextSwitchMs;
        public bool IsOff;

        public string ActiveProfileName =>
            ActiveIndex >= 0 && ActiveIndex < Profiles.Count ? Profiles[ActiveIndex] : string.Empty;
    }

    public sealed class ArenaCockpitState
    {
        public ulong MatchId;
        public long ArenaClockMs;
        /// <summary>What the match still has before its time limit, as the last frame said it, or null where there is no limit.</summary>
        public long? TimeLeftMs;
        public long TimeLeftReadAtMs;

        /// <summary>The time left, counted on from the last frame: a tank that stands still is sent none.</summary>
        internal long? TimeLeftNowMs => TimeLeftMs.HasValue
            ? Math.Max(0L, TimeLeftMs.Value - Math.Max(0L, OocArenaController.CurrentHelmClockMs() - TimeLeftReadAtMs))
            : (long?)null;

        /// <summary>The clock of the match: the time left, or the time gone where there is no limit.</summary>
        public string ClockText => TimeLeftNowMs is long left
            ? $"LEFT {TacSimArenaReplayModel.FormatClockText(left + 999L)}"
            : (ArenaClockMs > 0 ? TacSimArenaReplayModel.FormatClockText(ArenaClockMs) : string.Empty);

        /// <summary><see cref="ClockText"/>, amber for the last two minutes and red for the last thirty seconds.</summary>
        public string ClockRichText => TimeLeftNowMs is long left && left <= 120_000L
            ? $"<color={(left <= 30_000L ? "#FF5544" : "#FFBB44")}><b>TIME {ClockText}</b></color>"
            : ClockText;
        public string Callsign = "R1";
        public string Party = "R";
        public string UnitType = "tacsim.unit.line_tank";
        public string Mode = "skirmish";
        public string Power = "online";
        public bool IsWreck;
        public bool Immobile;
        public bool MovementBlocked;
        public int OddsFloorPercent;
        public bool HasEcm;
        public bool EcmExplicitlyAbsent;
        public bool EmconSilent;
        public float EcmRadiusMeters = 120f;
        public bool IsEcmJammingActive => HasEcm && !EmconSilent && !IsWreck;
        public bool WeaponsFree = true;
        public bool Armed = true;

        // Review B-10: `next_switch_ms` is an absolute arena millisecond (`tacsim/src/arena/step/frames.rs:328-335`);
        // compare it against the frame's arena clock (`ArenaClockMs`) rather than `> 0`.
        public long MindSwitchCooldownRemainingMs
        {
            get
            {
                if (Mind == null || !Mind.NextSwitchMs.HasValue || Mind.NextSwitchMs.Value <= 0L)
                    return 0L;
                long rem = Mind.NextSwitchMs.Value - Math.Max(0L, ArenaClockMs);
                return rem > 0L ? rem : 0L;
            }
        }

        public bool IsMindSwitchCoolingDown => MindSwitchCooldownRemainingMs > 0L;

        public float Xm = 240f;
        public float Zm = 1280f;
        public float HeadingDeg = 90f;
        public float SpeedKph;
        public float MaxSpeedKph = 54f;
        public float ReverseSpeedKph = 24f;

        public int Heat;
        public int HeatMax = 1000;
        public bool Overheated;

        public int ArmorFrontPct = 100;
        public int ArmorLeftPct = 100;
        public int ArmorRightPct = 100;
        public int ArmorRearPct = 100;
        public int InternalsPct = 100;

        public string LockedDesignator = string.Empty;
        /// <summary>The id of the locked contact. It stays when the contact gets another name.</summary>
        public string LockId = string.Empty;
        public float LockRangeM;
        public int LockHitPercent;

        public int RedAliveCount = 6;
        public int BlueAliveCount = 6;
        public string SquadPosture = "ENGAGE";
        public string Posture = "return"; // "return" | "guard" | "hold"
        public string MatchBanner = string.Empty;
        public float SightMeters = 120f;
        public float SensorHeightM = 2.5f;
        public string Scope = "clear"; // "clear" | "unidentified" | "hostile"
        public string Tempo = "alert";
        public bool HasReceiver;
        public int ReceiverBudget;
        public int ReceiverBudgetMax;
        public int ReceiverReachPercent = 100;
        public bool HasDynamicObjective;
        public int ObjectiveCellX;
        public int ObjectiveCellY;
        public string ObjectiveLetter = string.Empty;
        public int ObjectiveRadiusCells = 6;
        public ArenaDetachmentState Detachment;
        public bool DetachmentProjectionInvalid;
        public ArenaMindState Mind;
        public ArenaStandingOrderState StandingOrder;
        public bool HasReceivedCatchup;
        public long LastCatchupAwaySec;
        public string LastCatchupSummary = string.Empty;
        public string MotorGoal = string.Empty;
        public bool HasMotorGoalCell;
        public int MotorGoalCellX;
        public int MotorGoalCellY;
        public string MotorOutcome = string.Empty;
        public bool HasDriveWaypoint;
        public int DriveWaypointCellX;
        public int DriveWaypointCellY;
        public string DriveWaypointLabel = string.Empty;
        /// <summary>The pilot's own shots, hits and kills, as the server counted and worded them (doc 53
        /// unit CL.16). Empty until a round of theirs has come down.</summary>
        public string ScoreText = string.Empty;
        /// <summary>The kills of that score, for the words of a streak.</summary>
        public int ScoreKills;

        // Wave 197: Onboard Ship Engineering Simulator drill & transit telemetry (from `arena.cockpit` `ship_sim`)
        public bool IsShipSimPod;
        public string ShipSimRigName = string.Empty;
        public string ShipSimHullName = string.Empty;
        public string ActiveDrillId = string.Empty;
        public string ActiveDrillTitle = string.Empty;
        public int DrillTargetSeconds;
        public int DrillMyBestScore;
        public int DrillMyBestRank;
        public string DrillMyBestMedal = string.Empty;
        public string DrillLeaderPilot = string.Empty;
        public int DrillLeaderScore;
        public int DrillLeaderElapsedSeconds;
        public string DrillPaceTargetLabel = string.Empty;
        public int DrillPaceTargetScore;
        public int DrillPaceTargetSeconds;
        public int ShipSimRelayDelaySeconds;
        public bool ShipSimDocked;
        public string ShipSimVoyageDest = string.Empty;
        public int ShipSimVoyageEtaSeconds;
        public int ShipSimVoyageProgressPct;
        public string ShipSimVoyageSummary = string.Empty;

        public readonly List<ArenaWeaponSlotState> Weapons = new List<ArenaWeaponSlotState>();
        /// <summary>When the frame of `Weapons` arrived, on the helm's clock: their `ReadyInMs` run from here.</summary>
        public long WeaponsReadAtMs;
        public readonly List<ArenaContactState> Contacts = new List<ArenaContactState>();
        public readonly List<ArenaSectionState> Sections = new List<ArenaSectionState>();
        public readonly List<ArenaStandingRule> Rules = new List<ArenaStandingRule>(6);
        public readonly List<List<string>> ScanTables = new List<List<string>>(4);
        public readonly List<ArenaCombatNotice> RecentNotices = new List<ArenaCombatNotice>(10);
    }

    /// <summary>
    /// Pure-online 3D OOC Simulator Arena controller driven exclusively by authoritative
    /// `mushd` `arena.cockpit` (v9) and `arena.map` (v1) WebSocket panel feeds and live
    /// cockpit verbs (`startup`, `speed`, `heading`, `drive`, `lock`, `fire`, `scan`, `emcon`, `order`, `exit`).
    /// </summary>
    public sealed partial class OocArenaController : MonoBehaviour
    {
        public static readonly Vector3 ArenaStageOrigin = new Vector3(-3200f, 0f, 0f);
        public static bool ShowArenaTacticalRings { get; set; } = true;
        public static bool ShowArenaCombatPopups { get; set; } = true;

        public TacSimAssetCatalog Catalog;
        public DecodedTerrainGrid TerrainGrid { get; private set; }
        public ArenaCockpitState State { get; private set; } = new ArenaCockpitState();

        public SpawnedGroundVehicleRig PlayerRig { get; private set; }
        public Transform PlayerVehicleTransform => PlayerRig?.Root != null ? PlayerRig.Root.transform : null;
        public Transform PlayerCupolaAnchor => PlayerRig?.CupolaCameraAnchor;

        public bool IsArenaActive { get; private set; }
        public bool IsReplayModeActive { get; private set; }
        public bool IsLiveObserverActive { get; private set; }
        public bool IsSpectatorTheaterActive => !IsArenaActive && (IsReplayModeActive || IsLiveObserverActive);
        public bool IsStageVisible => IsArenaActive || IsReplayModeActive || IsLiveObserverActive;
        public bool KeyboardSuspended { get; set; }

        /// <summary>A key that begins a line in the log gives no order: `@` is on the key of a throttle step and of a unit in a replay, and `+` on that of the speed.</summary>
        private bool TakesKeys => !KeyboardSuspended && !UI.TacSimTypedLine.Begins;

        public ArenaPredictiveHelm Helm { get; } = new ArenaPredictiveHelm();
        public ArenaCoalescedThrottle Throttle { get; } = new ArenaCoalescedThrottle();
        public float TargetCruiseSpeedKph => Throttle.OrderedKph.HasValue ? Throttle.OrderedKph.Value : Throttle.PredictedKph();
        public float PredictedHeadingDeg => Helm.PredictedHeadingDeg(CurrentHelmClockMs()) ?? State.HeadingDeg;
        public ulong CachedMapMatchId { get; private set; }

        // Diegetic Simulator Selector Console preferences (sent via live `sim` verbs in `room.simulator_lobby` or Ship Engineering)
        public string SelectedLobbyTeam { get; set; } = "red";
        public string SelectedLobbyUnit { get; set; } = "line_tank";
        public string SelectedLobbyMode { get; set; } = "skirmish";
        public int SelectedLobbyAiCount { get; set; } = 6;
        public string LiveLobbyMatchState { get; set; } = "idle";
        public string LiveLobbySlotSummary { get; set; } = string.Empty;

        // Wave 196: Onboard Ship Engineering Simulator Bay & Async Sim Tournament state
        public bool IsShipSimBay { get; set; }
        public string ShipSimRigName { get; set; } = string.Empty;
        public string ShipSimHullName { get; set; } = string.Empty;
        public int ShipSimMaxPods { get; set; } = 2;
        public int ShipSimMaxAi { get; set; } = 3;
        public int ShipSimRelayDelaySeconds { get; set; }
        public string ShipSimRelaySummary { get; set; } = string.Empty;
        public string ActiveTournamentDrill { get; set; } = string.Empty;
        public TacSimShipSimDebrief LastShipSimDebrief { get; set; }
        public List<TacSimTournamentDrill> TournamentDrills { get; } = new List<TacSimTournamentDrill>();

        public event Action<string> OnLiveCockpitVerbRequested;
        public event Action OnRequestArenaMapSubscribe;
        public event Action OnRequestReplayDocumentSubscribe;
        public event Action OnArenaStateUpdated;
        public event Action OnReplayStateChanged;
        public event Action OnReplayClosed;
        public event Action<string> OnArenaCombatLog;
        /// <summary>The events of a fight in the frame that was read now.</summary>
        public event Action<IReadOnlyList<ArenaCombatNotice>> OnNoticesRead;
        public event Action<ArenaDetachmentOrder> OnNewDetachmentOrderReceived;
        public event Action OnToggleCameraViewRequested;
        public event Action OnCycleOpticsZoomRequested;
        public event Action<bool> OnWeaponShotFired; // (isLaser)
        public event Action<string, int, bool> OnPlayerArmorDamaged; // (facetLabel, deltaPct, internalHit)
        public event Action<ArenaCombatNotice> OnArenaNoticeReceived;
        public event Action<string> OnFireHeldBack; // The line that says why a press fired nothing

        private void OnDestroy()
        {
            if (_propsRoot != null)
                TacSimArenaEnvironmentBuilder.DestroyEnvironmentProps(_propsRoot);
            if (_terrainRoot != null)
                TacSimTerrainDecoder.DestroyTerrainChunkResources(_terrainRoot);
        }

        public int BuiltTreePropCount { get; private set; }
        public int BuiltRockPropCount { get; private set; }
        public int BuiltWallPropCount { get; private set; }
        public int BuiltWaterCellCount { get; private set; }
        public int BuiltRoadMarkerCount { get; private set; }
        public int BuiltPerimeterPylonCount { get; private set; }
        public bool IsPerimeterBoundaryBuilt => _arenaPerimeterLine != null && _arenaPerimeterLine.enabled && _arenaPerimeterLine.positionCount >= 4;
        public LightType ActiveSunLightType => _arenaSunLight != null ? _arenaSunLight.type : LightType.Point;
        public float LastPlayerSlopeTiltDeg { get; private set; }
        public ArenaTerrainTacticalSample CurrentTerrainIntel { get; private set; }
        public ArenaBiomeLightingProfile ActiveBiomeLighting { get; private set; }

        public void ResetSessionState()
        {
            IsArenaActive = false;
            IsReplayModeActive = false;
            IsLiveObserverActive = false;
            ActiveReplayDoc = null;
            ActiveObserverPicture = null;
            LatestReplayFrame = null;
            LastShipSimDebrief = null;
            ActiveSpectatorMatchId = 0;
            ReplayCursorMs = 0f;
            ReplayPlaying = false;
            ReplayPlaybackSpeed = 1f;
            ReplayFocusUnitIndex = 0;
            _pendingOpenKeyframeIndex = -1;
            CachedMapMatchId = 0;
            _desiredLiveSpeedKph = 0f;
            _lastSentSpeedKph = 0f;
            _lastSentHeadingDeg = -999f;
            _lastNotifiedDetachmentOrderKey = string.Empty;
            _nextHeldThrottleBumpMs = 0L;
            _lastFrameAnchorMs = 0L;
            _placeTMs = null;
            _hasPrevArmorSnapshot = false;
            _prevArmorMatchId = 0;
            _playerMuzzleFlashUntil = -1f;
            if (_playerMuzzleFlash != null)
                _playerMuzzleFlash.gameObject.SetActive(false);
            if (_lockedTargetGroundRing != null)
                _lockedTargetGroundRing.enabled = false;
            if (_weaponEnvelopeRing != null)
                _weaponEnvelopeRing.enabled = false;
            if (_ecmJammerRing != null)
                _ecmJammerRing.enabled = false;
            if (_driveWaypointRoot != null)
                _driveWaypointRoot.gameObject.SetActive(false);
            if (_driveCourseLine != null)
                _driveCourseLine.enabled = false;
            if (_arenaRangeRing != null)
                _arenaRangeRing.enabled = false;
            if (_arenaLockBeam != null)
                _arenaLockBeam.enabled = false;
            if (_playerHeadingLine != null)
                _playerHeadingLine.enabled = false;
            if (_playerTurretAimLine != null)
                _playerTurretAimLine.enabled = false;
            if (_playerDustRoot != null)
                _playerDustRoot.gameObject.SetActive(false);
            ClearActiveTracers();
            DeactivatePooledImpactsAndPopups();
            Helm.Reset();
            Throttle.Reset();
            LiveLobbyMatchState = "idle";
            LiveLobbySlotSummary = string.Empty;
            State = new ArenaCockpitState();
            ForgetNeutral();
            _mapAsks.Forget();
            GroundTold = null;

            ClearContactRigs();
            ClearReplayRigs();
            OnArenaStateUpdated?.Invoke();
            OnReplayStateChanged?.Invoke();
        }

        internal static long CurrentHelmClockMs() => (long)Math.Round(Time.unscaledTime * 1000.0);

        private Transform _terrainRoot;
        private Transform _propsRoot;
        private Transform _beaconsRoot;
        private Transform _unitsRoot;
        private Transform _vfxRoot;

        public static bool IsLiveCockpitFrameSeated(JsonNode d)
        {
            if (d == null || !d.IsObject) return false;
            if (d.Bool("cleared", false)) return false;
            if (!d.Bool("seated", true)) return false;
            if (d.Long("match", 0) <= 0) return false;
            if (string.IsNullOrWhiteSpace(d.Str("callsign", string.Empty))) return false;
            return true;
        }

        public void BuildArenaTerrain(TacSimAssetCatalog catalog, DecodedTerrainGrid grid)
        {
            Catalog = catalog;
            TerrainGrid = grid ?? TacSimTerrainDecoder.LoadStaticArena("proving_ground");

            if (_propsRoot != null)
                TacSimArenaEnvironmentBuilder.DestroyEnvironmentProps(_propsRoot);
            if (_terrainRoot != null)
                TacSimTerrainDecoder.DestroyTerrainChunkResources(_terrainRoot);

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var ch = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }
            _terrainRoot = null;
            _propsRoot = null;
            _dynamicObjectiveRoot = null;
            _dynamicObjectiveRing = null;
            _dynamicObjectivePillarRenderer = null;
            _dynamicObjectiveRingRenderer = null;
            _dynamicObjectiveLabel = null;
            _keySpotBeacons.Clear();
            ActiveHoldZoneVisualOwner = "NEUTRAL";
            _playerDustRoot = null;
            _playerMuzzleFlash = null;
            _playerMuzzleFlashRenderer = null;
            _playerMuzzleFlashUntil = -1f;
            _weaponEnvelopeRing = null;
            _ecmJammerRing = null;
            _lockedTargetGroundRing = null;
            _driveWaypointRoot = null;
            _driveWaypointLabel = null;
            _driveCourseLine = null;
            _playerHeadingLine = null;
            _playerTurretAimLine = null;
            _arenaPerimeterLine = null;
            _arenaSunLight = null;
            BuiltRoadMarkerCount = 0;
            BuiltPerimeterPylonCount = 0;
            _contactRigs.Clear();
            _replayRigs.Clear();
            _activeTracers.Clear();
            _impactBurstPool.Clear();
            _worldPopupPool.Clear();
            _nextImpactPoolCursor = 0;
            _nextPopupPoolCursor = 0;
            ActiveImpactBurstCount = 0;
            ActiveWorldPopupCount = 0;
            LastWorldPopupText = string.Empty;

            transform.position = ArenaStageOrigin;

            var centerGo = new GameObject("SpectatorCenterAnchor");
            centerGo.transform.SetParent(transform, false);
            float midX = TerrainGrid.Width * TerrainGrid.CellSizeM * 0.5f;
            float midZ = TerrainGrid.Height * TerrainGrid.CellSizeM * 0.5f;
            centerGo.transform.localPosition = new Vector3(midX, TerrainGrid.SampleElevationMeters(midX, midZ) + 2f, midZ);
            _spectatorCenterAnchor = centerGo.transform;

            _terrainRoot = new GameObject("ArenaTerrainChunks").transform;
            _terrainRoot.SetParent(transform, false);
            TacSimTerrainDecoder.BuildChunkedTerrainMeshes(TerrainGrid, _terrainRoot, chunkCells: 64);

            _propsRoot = new GameObject("ArenaTerrainProps").transform;
            _propsRoot.SetParent(transform, false);
            var propSummary = TacSimArenaEnvironmentBuilder.BuildArenaProps(TerrainGrid, _propsRoot);
            BuiltTreePropCount = propSummary.TreeCount;
            BuiltRockPropCount = propSummary.RockCount;
            BuiltWallPropCount = propSummary.WallCount;
            BuiltWaterCellCount = propSummary.WaterCellCount;
            BuiltRoadMarkerCount = propSummary.RoadMarkerCount;

            _beaconsRoot = new GameObject("KeySpotBeacons").transform;
            _beaconsRoot.SetParent(transform, false);
            BuildKeySpots();
            BuildDynamicObjectiveBeacon();

            _unitsRoot = new GameObject("ArenaCombatUnits").transform;
            _unitsRoot.SetParent(transform, false);

            _vfxRoot = new GameObject("ArenaCombatVfx").transform;
            _vfxRoot.SetParent(transform, false);
            BuildPlayerDustTrailVisual();
            BuildPlayerMuzzleFlashVisual();

            var pulseGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pulseGo.name = "ArenaRadarPulseRing";
            pulseGo.transform.SetParent(_vfxRoot, false);
            var pulseCol = pulseGo.GetComponent<Collider>();
            if (pulseCol != null) { if (Application.isPlaying) Destroy(pulseCol); else DestroyImmediate(pulseCol); }
            pulseGo.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaRadarWave", new Color(0.25f, 0.92f, 1.0f, 0.48f));
            pulseGo.SetActive(false);
            _radarPulseRing = pulseGo.transform;
            _radarPulseScale = -1f;

            var rangeGo = new GameObject("ArenaWeaponRangeRing");
            rangeGo.transform.SetParent(_vfxRoot, false);
            _arenaRangeRing = rangeGo.AddComponent<LineRenderer>();
            _arenaRangeRing.useWorldSpace = true;
            _arenaRangeRing.loop = true;
            _arenaRangeRing.startWidth = 0.35f;
            _arenaRangeRing.endWidth = 0.35f;
            _arenaRangeRing.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaRangeRingMat", new Color(0.24f, 0.86f, 0.96f, 0.32f));
            _arenaRangeRing.positionCount = 40;
            _arenaRangeRing.enabled = false;

            var wpnEnvGo = new GameObject("ArenaPrimaryWeaponEnvelopeRing");
            wpnEnvGo.transform.SetParent(_vfxRoot, false);
            _weaponEnvelopeRing = wpnEnvGo.AddComponent<LineRenderer>();
            _weaponEnvelopeRing.useWorldSpace = true;
            _weaponEnvelopeRing.loop = true;
            _weaponEnvelopeRing.startWidth = 0.30f;
            _weaponEnvelopeRing.endWidth = 0.30f;
            _weaponEnvelopeRing.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaWeaponEnvelopeMat", new Color(0.45f, 0.92f, 0.56f, 0.28f));
            _weaponEnvelopeRing.positionCount = 40;
            _weaponEnvelopeRing.enabled = false;

            var ecmRingGo = new GameObject("ArenaEcmJammerRing");
            ecmRingGo.transform.SetParent(_vfxRoot, false);
            _ecmJammerRing = ecmRingGo.AddComponent<LineRenderer>();
            _ecmJammerRing.useWorldSpace = true;
            _ecmJammerRing.loop = true;
            _ecmJammerRing.startWidth = 0.48f;
            _ecmJammerRing.endWidth = 0.48f;
            _ecmJammerRing.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaEcmJammerMat", new Color(0.80f, 0.44f, 1.0f, 0.44f));
            _ecmJammerRing.positionCount = 36;
            _ecmJammerRing.enabled = false;

            var lockGo = new GameObject("ArenaTargetLockBeam");
            lockGo.transform.SetParent(_vfxRoot, false);
            _arenaLockBeam = lockGo.AddComponent<LineRenderer>();
            _arenaLockBeam.useWorldSpace = true;
            _arenaLockBeam.positionCount = 2;
            _arenaLockBeam.startWidth = 0.24f;
            _arenaLockBeam.endWidth = 0.16f;
            _arenaLockBeam.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaLockBeamMat", new Color(1.0f, 0.32f, 0.20f, 0.65f));
            _arenaLockBeam.enabled = false;

            var lockRingGo = new GameObject("ArenaLockedTargetGroundRing");
            lockRingGo.transform.SetParent(_vfxRoot, false);
            _lockedTargetGroundRing = lockRingGo.AddComponent<LineRenderer>();
            _lockedTargetGroundRing.useWorldSpace = true;
            _lockedTargetGroundRing.loop = true;
            _lockedTargetGroundRing.startWidth = 0.42f;
            _lockedTargetGroundRing.endWidth = 0.42f;
            _lockedTargetGroundRing.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaLockGroundRingMat", new Color(1.0f, 0.72f, 0.18f, 0.82f));
            _lockedTargetGroundRing.positionCount = 28;
            _lockedTargetGroundRing.enabled = false;

            var wpGo = new GameObject("ArenaDriveWaypointBeacon");
            wpGo.transform.SetParent(_vfxRoot, false);
            _driveWaypointRoot = wpGo.transform;

            var wpPillar = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            wpPillar.name = "WaypointPillar";
            wpPillar.transform.SetParent(_driveWaypointRoot, false);
            wpPillar.transform.localPosition = new Vector3(0f, 11f, 0f);
            wpPillar.transform.localScale = new Vector3(0.95f, 11f, 0.95f);
            var wpc = wpPillar.GetComponent<Collider>();
            if (wpc != null) { if (Application.isPlaying) Destroy(wpc); else DestroyImmediate(wpc); }
            wpPillar.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaDriveWpPillar", new Color(0.24f, 0.92f, 1.0f, 0.50f));

            var wpRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            wpRing.name = "WaypointGroundRing";
            wpRing.transform.SetParent(_driveWaypointRoot, false);
            wpRing.transform.localPosition = new Vector3(0f, 0.35f, 0f);
            wpRing.transform.localScale = new Vector3(11f, 0.12f, 11f);
            var wrc = wpRing.GetComponent<Collider>();
            if (wrc != null) { if (Application.isPlaying) Destroy(wrc); else DestroyImmediate(wrc); }
            wpRing.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaDriveWpRing", new Color(0.24f, 0.92f, 1.0f, 0.34f));

            var wpBbGo = new GameObject("WaypointLabel");
            wpBbGo.transform.SetParent(_driveWaypointRoot, false);
            wpBbGo.transform.localPosition = new Vector3(0f, 24f, 0f);
            var wpBb = wpBbGo.AddComponent<WorldBillboard>();
            var wpTxtGo = new GameObject("Txt");
            wpTxtGo.transform.SetParent(wpBbGo.transform, false);
            var wpTmp = wpTxtGo.AddComponent<TextMeshPro>();
            wpTmp.richText = false;
            wpTmp.text = "WAYPOINT";
            wpTmp.fontSize = 15f;
            wpTmp.color = new Color(0.45f, 0.96f, 1.0f);
            wpTmp.alignment = TextAlignmentOptions.Center;
            wpTmp.textWrappingMode = TextWrappingModes.NoWrap;
            wpTmp.rectTransform.sizeDelta = new Vector2(84f, 8f);
            wpBb.NameplateText = wpTmp;
            _driveWaypointLabel = wpTmp;
            wpGo.SetActive(false);

            var courseGo = new GameObject("ArenaDriveCourseLine");
            courseGo.transform.SetParent(_vfxRoot, false);
            _driveCourseLine = courseGo.AddComponent<LineRenderer>();
            _driveCourseLine.useWorldSpace = true;
            _driveCourseLine.positionCount = 12;
            _driveCourseLine.startWidth = 0.28f;
            _driveCourseLine.endWidth = 0.28f;
            _driveCourseLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaDriveCourseMat", new Color(0.24f, 0.92f, 1.0f, 0.56f));
            _driveCourseLine.enabled = false;

            var hdgGo = new GameObject("ArenaPlayerHullHeadingLine");
            hdgGo.transform.SetParent(_vfxRoot, false);
            _playerHeadingLine = hdgGo.AddComponent<LineRenderer>();
            _playerHeadingLine.useWorldSpace = true;
            _playerHeadingLine.positionCount = 8;
            _playerHeadingLine.startWidth = 0.30f;
            _playerHeadingLine.endWidth = 0.10f;
            _playerHeadingLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaHullHeadingMat", new Color(0.24f, 0.94f, 0.78f, 0.62f));
            _playerHeadingLine.enabled = false;

            var aimGo = new GameObject("ArenaPlayerTurretAimLine");
            aimGo.transform.SetParent(_vfxRoot, false);
            _playerTurretAimLine = aimGo.AddComponent<LineRenderer>();
            _playerTurretAimLine.useWorldSpace = true;
            _playerTurretAimLine.positionCount = 10;
            _playerTurretAimLine.startWidth = 0.22f;
            _playerTurretAimLine.endWidth = 0.08f;
            _playerTurretAimLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaTurretAimMat", new Color(1.0f, 0.80f, 0.26f, 0.68f));
            _playerTurretAimLine.enabled = false;

            ActiveBiomeLighting = TacSimArenaEnvironmentBuilder.ResolveBiomeLighting(TerrainGrid.Biome);

            var sunGo = new GameObject("ArenaDirectionalFill");
            sunGo.transform.SetParent(transform, false);
            sunGo.transform.localPosition = new Vector3(midX, 360f, midZ);
            sunGo.transform.localRotation = Quaternion.Euler(ActiveBiomeLighting.SunDirectionEuler);
            var lt = sunGo.AddComponent<Light>();
            lt.type = LightType.Directional;
            lt.intensity = ActiveBiomeLighting.SunIntensity;
            lt.color = ActiveBiomeLighting.SunColor;
            _arenaSunLight = lt;

            BuildArenaPerimeterBoundary();

            if (IsArenaActive || IsSpectatorTheaterActive)
            {
                InteriorLighting.ApplyOutsideAmbient(ActiveBiomeLighting.AmbientColor);
                RenderSettings.fog = ActiveBiomeLighting.EnableFog;
                RenderSettings.fogColor = ActiveBiomeLighting.FogColor;
                RenderSettings.fogDensity = ActiveBiomeLighting.FogDensity;
            }
        }

        private void BuildArenaPerimeterBoundary()
        {
            if (TerrainGrid == null || _beaconsRoot == null) return;
            float maxW = TerrainGrid.Width * TerrainGrid.CellSizeM;
            float maxH = TerrainGrid.Height * TerrainGrid.CellSizeM;
            float inset = Mathf.Min(12f, Mathf.Min(maxW, maxH) * 0.04f);
            float x0 = inset;
            float x1 = Mathf.Max(x0 + 4f, maxW - inset);
            float z0 = inset;
            float z1 = Mathf.Max(z0 + 4f, maxH - inset);

            const int SegsPerSide = 12;
            var perimGo = new GameObject("ArenaPerimeterBoundaryLine");
            perimGo.transform.SetParent(_beaconsRoot, false);
            _arenaPerimeterLine = perimGo.AddComponent<LineRenderer>();
            _arenaPerimeterLine.useWorldSpace = true;
            _arenaPerimeterLine.loop = true;
            _arenaPerimeterLine.startWidth = 0.65f;
            _arenaPerimeterLine.endWidth = 0.65f;
            _arenaPerimeterLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("ArenaPerimeterFence", new Color(0.26f, 0.80f, 0.94f, 0.42f));
            _arenaPerimeterLine.positionCount = SegsPerSide * 4;

            int idx = 0;
            void AddEdge(float ax, float az, float bx, float bz)
            {
                for (int s = 0; s < SegsPerSide; s++)
                {
                    float u = s / (float)SegsPerSide;
                    float lx = Mathf.Lerp(ax, bx, u);
                    float lz = Mathf.Lerp(az, bz, u);
                    float ly = TerrainGrid.SampleElevationMeters(lx, lz) + 1.15f;
                    _arenaPerimeterLine.SetPosition(idx++, ArenaStageOrigin + new Vector3(lx, ly, lz));
                }
            }
            AddEdge(x0, z0, x1, z0);
            AddEdge(x1, z0, x1, z1);
            AddEdge(x1, z1, x0, z1);
            AddEdge(x0, z1, x0, z0);
            _arenaPerimeterLine.enabled = true;

            var corners = new (string label, float lx, float lz)[]
            {
                ("SW", x0, z0),
                ("SE", x1, z0),
                ("NE", x1, z1),
                ("NW", x0, z1)
            };
            Material pylonMat = UrpMaterialFactory.GetHologramUnlit("ArenaCornerPylon", new Color(0.28f, 0.84f, 0.98f, 0.48f));
            BuiltPerimeterPylonCount = 0;
            for (int i = 0; i < corners.Length; i++)
            {
                var c = corners[i];
                float ly = TerrainGrid.SampleElevationMeters(c.lx, c.lz);
                var pylon = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pylon.name = $"ArenaCornerPylon_{c.label}";
                pylon.transform.SetParent(_beaconsRoot, false);
                pylon.transform.position = ArenaStageOrigin + new Vector3(c.lx, ly + 10f, c.lz);
                pylon.transform.localScale = new Vector3(1.2f, 10f, 1.2f);
                var col = pylon.GetComponent<Collider>();
                if (col != null) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
                pylon.GetComponent<MeshRenderer>().sharedMaterial = pylonMat;
                BuiltPerimeterPylonCount++;
            }
        }

        public static Quaternion ComputeArenaChassisRotation(
            DecodedTerrainGrid grid,
            Vector3 localPos,
            float headingDeg,
            bool isBiped,
            out float slopeTiltDeg)
        {
            slopeTiltDeg = 0f;
            if (grid == null)
                return Quaternion.Euler(0f, headingDeg, 0f);

            float rad = headingDeg * Mathf.Deg2Rad;
            Vector3 fwd = new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
            Vector3 right = new Vector3(Mathf.Cos(rad), 0f, -Mathf.Sin(rad));
            const float ForeAftSample = 2.6f;
            const float SideSample = 1.9f;

            float yFwd = grid.SampleElevationMeters(localPos.x + fwd.x * ForeAftSample, localPos.z + fwd.z * ForeAftSample);
            float yAft = grid.SampleElevationMeters(localPos.x - fwd.x * ForeAftSample, localPos.z - fwd.z * ForeAftSample);
            float yRight = grid.SampleElevationMeters(localPos.x + right.x * SideSample, localPos.z + right.z * SideSample);
            float yLeft = grid.SampleElevationMeters(localPos.x - right.x * SideSample, localPos.z - right.z * SideSample);

            float scale = isBiped ? 0.32f : 1.0f;
            float maxAngle = isBiped ? 10f : 26f;
            float pitchDeg = Mathf.Clamp(-Mathf.Atan2(yFwd - yAft, ForeAftSample * 2f) * Mathf.Rad2Deg * scale, -maxAngle, maxAngle);
            float rollDeg = Mathf.Clamp(Mathf.Atan2(yRight - yLeft, SideSample * 2f) * Mathf.Rad2Deg * scale, -maxAngle, maxAngle);
            slopeTiltDeg = Mathf.Sqrt(pitchDeg * pitchDeg + rollDeg * rollDeg);
            return Quaternion.Euler(pitchDeg, headingDeg, rollDeg);
        }

        public Vector3 ArenaWorldMetersToLocalPos(float worldXm, float worldZm)
        {
            if (TerrainGrid == null)
                return new Vector3(worldXm, 0f, worldZm);
            float siteCellM = TerrainGrid.CellSizeM / Math.Max(1, TerrainGrid.SpanCells);
            float originXm = TerrainGrid.OriginCellX * siteCellM;
            float originZm = TerrainGrid.OriginCellY * siteCellM;
            float lx = Mathf.Clamp(worldXm - originXm, 0f, TerrainGrid.Width * TerrainGrid.CellSizeM);
            float lz = Mathf.Clamp(worldZm - originZm, 0f, TerrainGrid.Height * TerrainGrid.CellSizeM);
            float ly = TerrainGrid.SampleElevationMeters(lx, lz);
            return new Vector3(lx, ly, lz);
        }

        public void ExitArena()
        {
            IsArenaActive = false;
            _desiredLiveSpeedKph = 0f;
            _hasPrevArmorSnapshot = false;
            if (State != null) State.LastCatchupSummary = string.Empty;
            _prevArmorMatchId = 0;
            _playerMuzzleFlashUntil = -1f;
            if (_playerMuzzleFlash != null)
                _playerMuzzleFlash.gameObject.SetActive(false);
            if (_lockedTargetGroundRing != null)
                _lockedTargetGroundRing.enabled = false;
            if (_weaponEnvelopeRing != null)
                _weaponEnvelopeRing.enabled = false;
            if (_ecmJammerRing != null)
                _ecmJammerRing.enabled = false;
            if (_driveWaypointRoot != null)
                _driveWaypointRoot.gameObject.SetActive(false);
            if (_driveCourseLine != null)
                _driveCourseLine.enabled = false;
            if (_arenaRangeRing != null)
                _arenaRangeRing.enabled = false;
            if (_arenaLockBeam != null)
                _arenaLockBeam.enabled = false;
            if (_playerHeadingLine != null)
                _playerHeadingLine.enabled = false;
            if (_playerTurretAimLine != null)
                _playerTurretAimLine.enabled = false;
            if (_playerDustRoot != null)
                _playerDustRoot.gameObject.SetActive(false);
            // The ground stays for a replay of this match, which draws every unit itself (B-467).
            ClearContactRigs();
            ClearActiveTracers();
            DeactivatePooledImpactsAndPopups();
            Helm.Reset();
            Throttle.Reset();
            OnArenaStateUpdated?.Invoke();
        }

        private void Update()
        {
            float dt = Mathf.Max(0.0001f, Time.deltaTime);
            UpdateTracers(dt);

            if (TerrainGrid == null)
                return;

            if (IsArenaActive)
            {
                Handle3DBattlefieldMouseAndKeys();
                StepLiveClientInterpolationAndHelm(dt);
                return;
            }

            if (IsSpectatorTheaterActive)
            {
                UpdateSpectatorPlayback(dt);
            }
        }
    }
}
