using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using Ref = TacSim.World.TacSimReference;

namespace TacSim.Space
{
    /// <summary>
    /// Authoritative Doc 49 (`CC.9`) per-mount telemetry row from `space.cockpit.fire.mounts[]`.
    /// </summary>
    public sealed class SpaceMountTelemetry
    {
        public string Id = string.Empty;
        public string Family = string.Empty; // "laser" | "tubes" | "spinal" | "point_defence"
        public string State = "ready";       // "down" | "empty" | "cycling" | "too_hot" | "past_reach" | "ready"
        public int ReadyInMs;
        public string Mode = string.Empty;   // normalized US: "offense" | "defense" | ""
        public int Rounds = -1;              // -1 when mount has no magazine (e.g. laser)
        public int RoundsMax = -1;           // -1 when drum max is omitted (e.g. rotary PDC)
        public int DamageAtLock = -1;        // deterministic laser pulse damage at held lock range
        public int FlightMsAtLock = -1;      // deterministic spinal slug flight time (ms) at held lock range
    }

    /// <summary>
    /// Authoritative Doc 49 (`CC.8` / `CC.9`) held target lock &amp; 5-band hull aspect from `space.cockpit.fire.lock`.
    /// </summary>
    public sealed class SpaceLockTelemetry
    {
        public string ShipId = string.Empty;
        public string Label = string.Empty;
        public long RangeM;
        public string Facet = "front";       // "front" | "left" | "right" | "rear" | "top"
    }

    public enum OrbitalBurnPhase
    {
        Idle = 0,
        Departing = 1,
        AccelBurn = 2,
        FlipTurnover = 3,
        BrakingBurn = 4,
        FinalApproach = 5,
        /// <summary>The drive is off.</summary>
        Coast = 6
    }

    public readonly struct OrbitalRadarBlip
    {
        public readonly string Id;
        public readonly string Label;
        public readonly double OffsetXKm;
        public readonly double OffsetYKm;
        public readonly double RangeKm;
        public readonly bool IsRock;
        public readonly bool IsHostile;
        public readonly bool IsFriendly;
        public readonly bool IsTorpedo;
        public readonly bool IsLocked;
        public readonly bool HasClosingSpeed;
        public readonly int ClosingMps;
        public readonly float AccelMps2;
        public readonly bool HasBearingPitch;
        public readonly int BearingDeg;
        public readonly int PitchDeg;
        public readonly bool IsDerelict;
        public readonly double RelVelXKmS;
        public readonly double RelVelYKmS;
        public readonly double RelVelZKmS;
        public readonly bool HasTargetOffset;
        public readonly double TargetOffsetXKm;
        public readonly double TargetOffsetYKm;
        public readonly int TorpedoTtiSeconds;
        public readonly double OffsetZKm;
        public readonly string SpectralClass;
        public readonly bool HasPinged;
        public readonly bool Pinged;
        public readonly string TenureKind;
        public readonly string TenureHolder;
        public readonly bool Contestable;
        /// <summary>The `reserves_t` of a rock: tonnes by good. Null for one that the player has not pinged.</summary>
        public readonly JsonNode Reserves;

        public OrbitalRadarBlip(
            string id,
            string label,
            double offsetXKm,
            double offsetYKm,
            double rangeKm,
            bool isRock,
            bool isHostile,
            bool isFriendly,
            bool isTorpedo,
            bool isLocked,
            bool hasClosingSpeed = false,
            int closingMps = 0,
            float accelMps2 = 0f,
            bool hasBearingPitch = false,
            int bearingDeg = 0,
            int pitchDeg = 0,
            bool isDerelict = false,
            double relVelXKmS = 0.0,
            double relVelYKmS = 0.0,
            bool hasTargetOffset = false,
            double targetOffsetXKm = 0.0,
            double targetOffsetYKm = 0.0,
            int torpedoTtiSeconds = -1,
            double offsetZKm = 0.0,
            string spectralClass = "",
            double relVelZKmS = 0.0,
            bool hasPinged = false,
            bool pinged = false,
            string tenureKind = "",
            string tenureHolder = "",
            bool contestable = false,
            JsonNode reserves = null)
        {
            Reserves = reserves != null && reserves.IsObject ? reserves : null;
            Id = id;
            Label = label;
            OffsetXKm = offsetXKm;
            OffsetYKm = offsetYKm;
            RangeKm = rangeKm;
            IsRock = isRock;
            IsHostile = isHostile;
            IsFriendly = isFriendly;
            IsTorpedo = isTorpedo;
            IsLocked = isLocked;
            HasClosingSpeed = hasClosingSpeed;
            ClosingMps = closingMps;
            AccelMps2 = accelMps2;
            HasBearingPitch = hasBearingPitch;
            BearingDeg = bearingDeg;
            PitchDeg = pitchDeg;
            IsDerelict = isDerelict;
            RelVelXKmS = relVelXKmS;
            RelVelYKmS = relVelYKmS;
            RelVelZKmS = relVelZKmS;
            HasTargetOffset = hasTargetOffset;
            TargetOffsetXKm = targetOffsetXKm;
            TargetOffsetYKm = targetOffsetYKm;
            TorpedoTtiSeconds = torpedoTtiSeconds;
            OffsetZKm = offsetZKm;
            SpectralClass = spectralClass ?? string.Empty;
            HasPinged = hasPinged;
            Pinged = pinged;
            TenureKind = tenureKind ?? string.Empty;
            TenureHolder = tenureHolder ?? string.Empty;
            Contestable = contestable;
        }
    }

    /// <summary>
    /// Renders authoritative 3D Orbital Space Flight (player ship hull + fusion plume, rotating body,
    /// server-perceived Zero-G Ore Asteroids &amp; Naval Contacts from `space.holotank` / `space.cockpit`,
    /// 3D Mining Laser &amp; Collector Drones) AND drives the 60 Hz 6-DOF Bow Docking Collar Mini-Game
    /// with bounded RLE submission and authoritative `space.docking` outcome reconciliation.
    /// </summary>
    public sealed class SpaceFlightController : MonoBehaviour
    {
        public static readonly Vector3 OrbitalStageOrigin = new Vector3(0f, 620f, 0f);
        public static readonly Vector3 DockingStageOrigin = new Vector3(450f, 620f, 0f);

        public TacSimAssetCatalog Catalog;

        public Transform PlayerShipTransform { get; private set; }
        public Transform BowDockingCameraAnchor { get; private set; }

        public bool IsDockingActive => ActiveDockingSession != null;
        public bool HasExplicitHullDisabled { get; private set; }
        public bool IsExplicitHullDisabled { get; private set; }
        public bool IsHullWrecked => HasExplicitHullDisabled ? IsExplicitHullDisabled : (HasHullVitals && HullIntegrityPct <= 0);
        /// <summary>Review B-167: True only when `space.cockpit` carried an authoritative `fire` object.</summary>
        public bool HasAuthoritativeFireBlock { get; private set; }
        public bool IsInActiveSpaceBubble() => FlightMode == "bubble";
        public bool IsInFreeFlight => FlightMode == "free_flight";
        public bool TryGetRockRelSpeedMps(string rockId, out double relSpeedMps)
        {
            relSpeedMps = -1.0;
            if (string.IsNullOrWhiteSpace(rockId)) return false;
            string key = rockId.Trim();
            for (int i = 0; i < _radarBlips.Count; i++)
            {
                var b = _radarBlips[i];
                if (!b.IsRock || !string.Equals(b.Id, key, StringComparison.OrdinalIgnoreCase)) continue;
                double vKms = Math.Sqrt(b.RelVelXKmS * b.RelVelXKmS + b.RelVelYKmS * b.RelVelYKmS + b.RelVelZKmS * b.RelVelZKmS);
                if (vKms > 1e-6)
                {
                    relSpeedMps = vKms * 1000.0;
                    return true;
                }
                if (b.HasClosingSpeed)
                {
                    relSpeedMps = Math.Abs(b.ClosingMps);
                    return true;
                }
                break;
            }
            if (HasShipSpeed)
            {
                relSpeedMps = Math.Max(0.0, ShipSpeedMps);
                return true;
            }
            return false;
        }
        public DockingClientSession ActiveDockingSession { get; private set; }
        public bool GuidanceAssistEnabled { get; set; }
        public bool KeyboardSuspended { get; set; }
        public int LiveTorpedoCount => _liveTorpedoMarkers.Count;
        public bool IsActiveNavalBeamVfxVisible => _activeBeamRenderer != null && _activeBeamRenderer.enabled;
        public bool IsActiveNavalTorpedoVfxVisible => _activeTorpedoVisual != null && _activeTorpedoVisual.gameObject.activeSelf;
        public bool HasPendingDockingAbort => _pendingAbort;
        /// <summary>The run is flown and its tape is with the server: there is nothing left to abort.</summary>
        public bool IsDockingTapeWithServer => _tapeSubmittedAwaitingServer;
        public bool HasPendingDampenerToggle => _pendingDampenerToggle;

        public float ShipYawDeg { get; private set; }
        public float ShipPitchDeg { get; private set; }
        public float ShipRollDeg { get; private set; }
        public bool HasShipSpeed { get; private set; }
        public float ShipSpeedMps { get; private set; }
        public bool HasProgradeVector { get; private set; }
        public float ProgradeBearingDeg { get; private set; }
        public float ProgradePitchDeg { get; private set; }
        public float ThrottlePermille { get; private set; }
        public bool HasHullVitals { get; private set; }
        /// <summary>Whether the last frame said it. Each of these keeps its last value also after a frame without it, and <see cref="HasHullVitals"/> stands for all of them together.</summary>
        internal bool HasEmcon { get; private set; }
        internal bool HasHeat { get; private set; }
        internal bool HasHullPct { get; private set; }
        internal bool HasPdcMode { get; private set; }
        /// <summary>A list of the faults came, also an empty one. Without it nobody knows whether the ship has any.</summary>
        internal bool HasFaults { get; private set; }
        public int HullIntegrityPct { get; private set; } = 100;
        public int HeatPermille { get; private set; }
        public bool HasDeltaV { get; private set; }
        public int DeltaVMps { get; private set; }
        public bool HasPropellantKg { get; private set; }
        public int PropellantKg { get; private set; }
        public bool HasDecoysRemaining { get; private set; }
        public int DecoysRemaining { get; private set; }
        public int ActiveDecoyMs { get; private set; }
        private readonly List<string> _activeSubsystemCrits = new List<string>();
        /// <summary>The faults that `+helm/repair` takes now.</summary>
        public IReadOnlyList<string> ActiveSubsystemCrits => _activeSubsystemCrits;
        private readonly List<string> _damagedSubsystems = new List<string>();
        /// <summary>B-220: every fault the ship carries, in a combat bubble or out.</summary>
        public IReadOnlyList<string> DamagedSubsystems => _damagedSubsystems;
        private readonly Dictionary<string, int> _subsystemPatchMs = new Dictionary<string, int>();
        private readonly List<string> _patchesInTurn = new List<string>();
        /// <summary>The faults whose patch is not done, in the order in which damage control makes them. It works on the first alone.</summary>
        internal IReadOnlyList<string> PatchesInTurn => _patchesInTurn;
        /// <summary>The time left on damage control's patch: 0 when it holds, -1 when there is none.</summary>
        public int SubsystemPatchRemainingMs(string slug) =>
            slug != null && _subsystemPatchMs.TryGetValue(slug, out int ms) ? ms : -1;
        /// <summary>The faults without a patch. Whether damage control may work on them now is the row of `+helm/repair`.</summary>
        public List<string> RepairableSubsystems() => _activeSubsystemCrits.FindAll(slug => SubsystemPatchRemainingMs(slug) <= 0);
        /// <summary>B-116: whether the server says what the customs picket does.</summary>
        public bool HasPicketState { get; private set; }
        /// <summary>A picket holds the ship: she is told to heave to, and is neither cleared nor run.</summary>
        public bool PicketHailed { get; private set; }
        /// <summary>`submit` or `run` while customs has not recorded that order; else empty.</summary>
        public string PicketPending { get; private set; } = string.Empty;
        public string PdcModeLabel { get; private set; } = string.Empty;
        public string EmconPosture { get; private set; } = "standard";
        public string ActiveSiteId { get; private set; } = string.Empty;
        public string BubbleTitle { get; private set; } = string.Empty;
        public string ShipCallsign { get; private set; } = string.Empty;
        private readonly List<SpaceCanopyBodyInfo> _canopyBodies = new List<SpaceCanopyBodyInfo>(6);
        public IReadOnlyList<SpaceCanopyBodyInfo> CanopyBodies => _canopyBodies;
        public string SelectedRockId { get; private set; } = string.Empty;
        public string LockedContactId { get; private set; } = string.Empty;
        // The bridge, from the last `space.cockpit` frame and from nothing else.
        private JsonNode _orderFrame;
        public bool HasOrderFrame => _orderFrame != null;
        /// <summary>The control of an order of the bridge: on, off with the server's reason, or not there (Q-53-1).</summary>
        public PortGateButton OrderGate(string line) => TacSimSpaceOrders.Gate(_orderFrame, line);
        /// <summary>One control that gives several orders: the first of them that is not there, else the first that is off, or on.</summary>
        public PortGateButton OrderGate(IReadOnlyList<string> lines)
        {
            var gate = OrderGate(lines[0]);
            for (int i = 1; i < lines.Count && gate.Offered; i++)
            {
                var next = OrderGate(lines[i]);
                if (!next.Offered || gate.Interactable) gate = next;
            }
            return gate;
        }
        /// <summary>Whether the server takes this order now. When it does not, the player is told why.</summary>
        public bool MayOrder(string line)
        {
            var gate = OrderGate(line);
            if (!gate.Interactable) TellRefusal(gate.Reason);
            return gate.Interactable;
        }
        public void TellRefusal(string reason)
        {
            if (!string.IsNullOrEmpty(reason)) OnOrderRefused?.Invoke(reason);
        }
        /// <summary>An order was not sent. The text is the server's reason.</summary>
        public event Action<string> OnOrderRefused;
        /// <summary>`docked`, `passage`, `free_flight`, `cluster`, `bubble` or `adrift`. Empty before a frame.</summary>
        public string FlightMode { get; private set; } = string.Empty;
        /// <summary>The derelict on the tow line, as `#42`.</summary>
        public string ActiveTowTargetId { get; private set; } = string.Empty;
        /// <summary>The same derelict's id among the contacts, which is another word. Empty when none of them is hers.</summary>
        public string TowedContactId { get; private set; } = string.Empty;
        /// <summary>The contact in the collar, by its id. `+helm/tow` takes no other (B-30).</summary>
        public string ClampedContactId { get; private set; } = string.Empty;
        /// <summary>The name of the derelict on the tow line, and of the one in the collar. Empty without one.</summary>
        internal string TowedName { get; private set; } = string.Empty;
        internal string ClampedName { get; private set; } = string.Empty;
        private string _clampedHullId = string.Empty;
        internal bool HasClamp => _clampedHullId.Length > 0;
        /// <summary>When the collar took hold, or null when this client did not see it: no frame came before the one that had it already.</summary>
        internal float? ClampedAt { get; private set; }
        /// <summary>The speed and the thrust of the last frame, or null when it did not say them. <see cref="ThrottlePermille"/> also holds what the client assumes.</summary>
        internal float? ToldSpeedMps { get; private set; }
        internal int? ToldThrustPermille { get; private set; }
        public bool IsTowedContact(string contactId) => TowedContactId.Length > 0 && TowedContactId == contactId;
        /// <summary>The control that puts this contact on the tow line. The row judges the one in the collar.</summary>
        public PortGateButton TowGate(string contactId)
        {
            var gate = OrderGate("+helm/tow");
            return gate.Interactable && ClampedContactId != contactId ? gate.Off("The clamp holds another contact.") : gate;
        }
        /// <summary>The guidance mode, by the word `+helm/guidance` takes. Empty where no mode is taken.</summary>
        public string GuidanceMode { get; private set; } = string.Empty;
        /// <summary>Whether an approach flies the ship now. An order of thrust ends that, `+helm/thrust 0` too.</summary>
        public bool ApproachFlies { get; private set; }
        /// <summary>The ship that hails, customs or an interdictor, by its id among the contacts. Empty when none does,
        /// and when the sensors do not hold it.</summary>
        public string HailedBy { get; private set; } = string.Empty;
        private int? _goesOnToldS;
        internal float GoesOnToldAt { get; private set; }
        /// <summary>The seconds at the time <paramref name="now"/> (<see cref="Time.unscaledTime"/>) until the voyage goes on
        /// after an encounter. Null when nothing waits, while an approach or a collar holds the ship, and with an older server.</summary>
        public int? GoesOnInS(float now) =>
            _goesOnToldS is int told ? Math.Max(0, told - Mathf.FloorToInt(Mathf.Max(0f, now - GoesOnToldAt))) : (int?)null;
        /// <summary>Whether `+helm/thrust 0` ends anything: a burn, an approach, or an order that steers her against her
        /// lock, also while she coasts.</summary>
        public bool CanCutThrust => ThrottlePermille > 0f || ApproachFlies
            || IsSteeredAgainstLock;
        private bool IsSteeredAgainstLock => FlightMode == "bubble" && (GuidanceMode == "intercept" || GuidanceMode == "match");
        /// <summary>Whether the pilot has the throttle: in an encounter or in free flight, while nothing steers her for them.</summary>
        public bool IsFlownByHand => (FlightMode == "bubble" || FlightMode == "free_flight")
            && AutopilotDestination.Length == 0 && !IsSteeredAgainstLock && !ApproachFlies;
        /// <summary>The place the ship flies to by itself.</summary>
        public string AutopilotDestination { get; private set; } = string.Empty;
        /// <summary>The player's own station, `none` without one. Empty before a frame.</summary>
        public string ActiveBridgeSeat { get; private set; } = string.Empty;
        /// <summary>False for a captain who has the command only because nobody holds it: there is nothing to vacate.</summary>
        public bool BridgeSeatAssigned { get; private set; }
        public string LockTetherState { get; private set; } = string.Empty;
        public IReadOnlyList<SpaceMountTelemetry> FireMounts => _fireMounts;
        public int BestBallisticFlightMs
        {
            get
            {
                int bestReady = int.MaxValue;
                int bestAny = int.MaxValue;
                for (int i = 0; i < _fireMounts.Count; i++)
                {
                    var m = _fireMounts[i];
                    if (m == null || m.FlightMsAtLock <= 0) continue;
                    string st = (m.State ?? string.Empty).Trim().ToLowerInvariant();
                    if (st == "down" || st == "empty" || m.Rounds == 0) continue;
                    if (m.FlightMsAtLock < bestAny) bestAny = m.FlightMsAtLock;
                    if (st == "ready" && m.FlightMsAtLock < bestReady) bestReady = m.FlightMsAtLock;
                }
                if (bestReady < int.MaxValue) return bestReady;
                return bestAny < int.MaxValue ? bestAny : 0;
            }
        }
        public SpaceLockTelemetry ActiveLock { get; private set; }
        public IReadOnlyList<OrbitalRadarBlip> RadarBlips => _radarBlips;
        public double RadarRangeKm { get; private set; } = 1000.0;
        public double PdcRangeKm { get; private set; }
        public int MinTorpedoTtiSeconds { get; private set; } = -1;
        public int IncomingTorpedoCount { get; private set; }
        public int IncomingTorpedoesInPdcRange { get; private set; }
        public double NearestIncomingTorpedoKm { get; private set; } = -1.0;
        public int OutboundTorpedoCount { get; private set; }
        public int MinOutboundTorpedoTtiSeconds { get; private set; } = -1;
        public bool IsLockAspectSectorPlateActive =>
            _lockAspectSectorPlate != null && _lockAspectSectorPlate.gameObject.activeInHierarchy;
        public string LockAspectLabelSnapshot =>
            _lockAspectLabel != null ? _lockAspectLabel.text : string.Empty;

        public bool TryGetLockedContactClosingSpeedMps(out int closingMps)
        {
            closingMps = 0;
            string lid = ActiveLock != null && !string.IsNullOrEmpty(ActiveLock.ShipId)
                ? ActiveLock.ShipId
                : LockedContactId;
            if (string.IsNullOrEmpty(lid)) return false;
            for (int i = 0; i < _radarBlips.Count; i++)
            {
                var b = _radarBlips[i];
                if (!b.IsRock && !b.IsTorpedo && b.HasClosingSpeed &&
                    string.Equals(b.Id, lid, StringComparison.OrdinalIgnoreCase))
                {
                    closingMps = b.ClosingMps;
                    return true;
                }
            }
            return false;
        }

        public bool TryGetLockedContactBurnAccelMps2(out float accelMps2)
        {
            accelMps2 = 0f;
            string lid = ActiveLock != null && !string.IsNullOrEmpty(ActiveLock.ShipId)
                ? ActiveLock.ShipId
                : LockedContactId;
            if (string.IsNullOrEmpty(lid)) return false;
            for (int i = 0; i < _radarBlips.Count; i++)
            {
                var b = _radarBlips[i];
                if (!b.IsRock && !b.IsTorpedo && b.AccelMps2 >= 0.5f &&
                    string.Equals(b.Id, lid, StringComparison.OrdinalIgnoreCase))
                {
                    accelMps2 = b.AccelMps2;
                    return true;
                }
            }
            return false;
        }

        public bool TryGetLockedContactBearingPitchDeg(out int bearingDeg, out int pitchDeg)
        {
            bearingDeg = 0;
            pitchDeg = 0;
            string lid = ActiveLock != null && !string.IsNullOrEmpty(ActiveLock.ShipId)
                ? ActiveLock.ShipId
                : LockedContactId;
            if (string.IsNullOrEmpty(lid)) return false;
            for (int i = 0; i < _radarBlips.Count; i++)
            {
                var b = _radarBlips[i];
                if (!b.IsRock && !b.IsTorpedo && b.HasBearingPitch &&
                    string.Equals(b.Id, lid, StringComparison.OrdinalIgnoreCase))
                {
                    bearingDeg = b.BearingDeg;
                    pitchDeg = b.PitchDeg;
                    return true;
                }
            }
            return false;
        }

        public bool TryGetLockedContactOffsetZKm(out double offsetZKm)
        {
            offsetZKm = 0.0;
            string lid = ActiveLock != null && !string.IsNullOrEmpty(ActiveLock.ShipId)
                ? ActiveLock.ShipId
                : LockedContactId;
            if (string.IsNullOrEmpty(lid)) return false;
            for (int i = 0; i < _radarBlips.Count; i++)
            {
                var b = _radarBlips[i];
                if (!b.IsRock && !b.IsTorpedo &&
                    string.Equals(b.Id, lid, StringComparison.OrdinalIgnoreCase))
                {
                    offsetZKm = b.OffsetZKm;
                    return true;
                }
            }
            return false;
        }

        public bool TryGetNearestHostileContactId(out string contactId)
        {
            contactId = string.Empty;
            double bestDist = double.PositiveInfinity;
            for (int i = 0; i < _radarBlips.Count; i++)
            {
                var b = _radarBlips[i];
                if (b.IsRock || b.IsTorpedo || b.IsDerelict || !b.IsHostile || string.IsNullOrEmpty(b.Id))
                    continue;
                if (b.RangeKm < bestDist)
                {
                    bestDist = b.RangeKm;
                    contactId = b.Id;
                }
            }
            return !string.IsNullOrEmpty(contactId);
        }

        public bool TryGetNearestDerelictContact(out string contactId, out string label, out double rangeKm)
        {
            contactId = string.Empty;
            label = string.Empty;
            rangeKm = 0.0;
            double bestDist = double.PositiveInfinity;
            for (int i = 0; i < _radarBlips.Count; i++)
            {
                var b = _radarBlips[i];
                if (b.IsRock || b.IsTorpedo || !b.IsDerelict || string.IsNullOrEmpty(b.Id))
                    continue;
                if (b.RangeKm < bestDist)
                {
                    bestDist = b.RangeKm;
                    contactId = b.Id;
                    label = string.IsNullOrEmpty(b.Label) ? b.Id : b.Label;
                    rangeKm = b.RangeKm;
                }
            }
            return !string.IsNullOrEmpty(contactId);
        }

        public bool IsLockedContactDerelictOrFriendly(out bool isDerelict)
        {
            isDerelict = false;
            string lockId = ActiveLock != null && !string.IsNullOrEmpty(ActiveLock.ShipId)
                ? ActiveLock.ShipId
                : LockedContactId;
            if (string.IsNullOrEmpty(lockId))
                return false;
            for (int i = 0; i < _radarBlips.Count; i++)
            {
                var b = _radarBlips[i];
                if (b.IsRock || b.IsTorpedo || string.IsNullOrEmpty(b.Id))
                    continue;
                if (string.Equals(b.Id, lockId, StringComparison.OrdinalIgnoreCase))
                {
                    isDerelict = b.IsDerelict;
                    // Review B-07: Server `verify_hostile_fire_allowed` refuses Own, Friend, Neutral, Unknown, and Derelicts.
                    return b.IsDerelict || b.IsFriendly || !b.IsHostile;
                }
            }
            return false;
        }

        public bool IsLockedContactNeutral()
        {
            string lockId = ActiveLock != null && !string.IsNullOrEmpty(ActiveLock.ShipId)
                ? ActiveLock.ShipId
                : LockedContactId;
            if (string.IsNullOrEmpty(lockId))
                return false;
            for (int i = 0; i < _radarBlips.Count; i++)
            {
                var b = _radarBlips[i];
                if (b.IsRock || b.IsTorpedo || string.IsNullOrEmpty(b.Id))
                    continue;
                if (string.Equals(b.Id, lockId, StringComparison.OrdinalIgnoreCase))
                    return !b.IsDerelict && !b.IsFriendly && !b.IsHostile;
            }
            return false;
        }

        private readonly List<OrbitalRadarBlip> _radarBlips = new List<OrbitalRadarBlip>();
        private int _cycleBlipIndex = -1;

        /// <summary>
        /// Wave 209: Cycles orbital radar contacts forward (`+1`, `[Tab]`) or reverse (`-1`, `[Shift+Tab]`),
        /// skipping torpedoes and wrapping seamlessly across the contact ring. A rock takes a burn and not a
        /// lock, so the ring skips it too (B-314).
        /// </summary>
        public bool TryCycleNextRadarContact(out string id, int direction = 1)
        {
            id = null;
            int count = _radarBlips.Count;
            if (count == 0) return false;
            int dir = direction < 0 ? -1 : 1;
            // The next one is the one after the lock.
            int locked = string.IsNullOrEmpty(LockedContactId) ? -1
                : _radarBlips.FindIndex(b => string.Equals(b.Id, LockedContactId, StringComparison.OrdinalIgnoreCase));
            if (locked >= 0) _cycleBlipIndex = locked;
            if (_cycleBlipIndex < 0 || _cycleBlipIndex >= count)
                _cycleBlipIndex = dir < 0 ? 0 : -1;
            for (int step = 0; step < count; step++)
            {
                _cycleBlipIndex = (_cycleBlipIndex + dir + count) % count;
                var b = _radarBlips[_cycleBlipIndex];
                if (b.IsTorpedo || b.IsRock || string.IsNullOrEmpty(b.Id)) continue;
                id = b.Id;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Fired when the local 60 Hz integrator reaches a terminal contact (`(tapeCommand, isClampCandidate)`).
        /// Final success/failure is decided only when the server replies with `space.docking` (`closed: true, outcome`).
        /// </summary>
        public event Action<string, bool> OnDockingTapeReadyToSubmit;
        public event Action OnDockingAborted;
        public event Action<string> OnDockingEndedByServer;
        public event Action<string> OnSpaceAlert;
        public event Action<string> OnSpaceCriticalAlarm;
        public event Action<string, bool> OnOrbitalTargetClicked; // (designator, isAsteroid)
        public event Action OnSpaceTelemetryChanged;
        public event Action<string> OnStationClearedLineOfSight;

        private Transform _ceresBody;
        private Vector3 _originBodyBaseScale = Vector3.one * 150f;
        private MeshRenderer[] _originBodyRenderers = Array.Empty<MeshRenderer>();
        private Transform _destinationBody;
        private MeshRenderer[] _destinationBodyRenderers = Array.Empty<MeshRenderer>();
        /// <summary>The body whose surface each of the two balls has.</summary>
        private string _originBodyShown = string.Empty;
        private string _destinationBodyShown = string.Empty;

        /// <summary>One end of a passage: its name, the body that it is at, and whether it is a station or a mining site.</summary>
        private sealed class PassageEnd
        {
            public static readonly PassageEnd Nowhere = new PassageEnd(string.Empty);
            private readonly string _said;
            public readonly string Label;
            public readonly string Body = string.Empty;
            public readonly bool HasStation;
            public readonly bool IsSite;

            private PassageEnd(string said)
            {
                _said = said;
                string venue = TacSimTradeAndShipState.VenueNamed(said, out Label);
                // A name that the lane does not have has no body and no station.
                if (venue.Length == 0)
                {
                    Label = said;
                    return;
                }
                Body = Ref.Text("ports", venue, "body");
                HasStation = Contains(Ref.MarketPortIds, venue);
                IsSite = Contains(Ref.SiteIds, venue);
            }

            private static bool Contains(IReadOnlyList<string> ids, string id)
            {
                foreach (string one in ids)
                    if (one == id) return true;
                return false;
            }

            /// <summary>The end with this name. The lane is read again only for another name.</summary>
            public PassageEnd Named(string said) => said == _said ? this : new PassageEnd(said);
        }

        private PassageEnd _origin = PassageEnd.Nowhere;
        private PassageEnd _destination = PassageEnd.Nowhere;
        private GameObject _starfieldRoot;
        private GameObject _sunVisualRoot;
        private Transform _mainDrivePlume;
        private Transform _particlePlumeInstance;
        private Transform _contactsContainer;
        private Transform _departureStationAnchor;
        private Transform _departureStationRing;
        /// <summary>What is left of the station once it is too small to see: a light with its name.</summary>
        private Transform _originStationLight;
        private TextMeshPro _originStationLightText;
        private float _stationRecedeSec;
        private const float StationRecedeDurationSec = 150f;
        private const float StationSmallestScale = 0.03f;
        private static readonly Vector3 DepartureEndOffset = new Vector3(-112f, -26f, -440f);
        private Transform _approachStationAnchor;
        private Transform _approachStationRing;
        private Transform _transitDestBeacon;
        private TextMeshPro _transitDestBeaconText;
        private readonly List<Transform> _sceneryRocks = new List<Transform>();
        private readonly List<Transform> _transitDustStreaks = new List<Transform>();
        public int StarfieldStarCount { get; private set; }
        public bool HasSunVisual => _sunVisualRoot != null && _sunVisualRoot.activeSelf;
        public int ActiveTransitDustStreakCount { get; private set; }
        public Vector3 OriginBodyStageOffset => _ceresBody != null ? (_ceresBody.position - OrbitalStageOrigin) : Vector3.zero;
        public Vector3 DestinationBodyStageOffset => _destinationBody != null ? (_destinationBody.position - OrbitalStageOrigin) : Vector3.zero;
        public bool DestinationBodyVisible => _destinationBody != null && _destinationBody.gameObject.activeSelf;
        private float _departureElapsedSec;
        private float _cruisePulseClock;
        private float _transitProgress01;
        private const float DepartureClearDurationSec = 10.5f;
        public const float FinalApproachStartProgress01 = 0.90f;
        /// <summary>From here the station ahead grows out of a point, until the final approach.</summary>
        private const float StationInSightProgress01 = 0.75f;

        public bool IsDepartureSequenceActive { get; private set; }
        public bool IsInOrbitalCruiseMode { get; private set; }
        public bool IsDestinationApproachActive { get; private set; }
        public OrbitalBurnPhase CurrentOrbitalBurnPhase { get; private set; } = OrbitalBurnPhase.Idle;
        /// <summary>The plan that she flies on her passage, or null.</summary>
        private TacSimFlight _flight;
        public float CurrentOrbitalShipYawDeg { get; private set; }
        public float DeparturePhaseProgress01 { get; private set; }
        public bool DepartureStationVisible => _departureStationAnchor != null && _departureStationAnchor.gameObject.activeSelf;
        public bool ApproachStationVisible => _approachStationAnchor != null && _approachStationAnchor.gameObject.activeSelf;
        public bool OriginStationLightVisible => _originStationLight != null && _originStationLight.gameObject.activeSelf;
        public string DepartureOriginLabel => _origin.Label;
        public string TransitDestinationLabel => _destination.Label;
        public float DepartureStationOffsetZ =>
            _departureStationAnchor != null ? (_departureStationAnchor.position.z - OrbitalStageOrigin.z) : 0f;
        public float DestinationStationOffsetZ =>
            _approachStationAnchor != null ? (_approachStationAnchor.position.z - OrbitalStageOrigin.z) : 0f;
        private Transform _dockingCollarTarget;
        private GameObject _dockingStageRoot;
        public bool IsDockingStageVisible => _dockingStageRoot != null && _dockingStageRoot.activeSelf;
        private readonly List<MeshRenderer> _gateRingRenderers = new List<MeshRenderer>();
        private readonly List<Transform> _dockingGateFrames = new List<Transform>();
        private readonly List<MeshRenderer> _dockingCorridorRails = new List<MeshRenderer>();
        private Transform _dockingGhostSight;
        private MeshRenderer _dockingGhostRenderer;
        public int DockingCorridorGateCount => _dockingGateFrames.Count;
        public int DockingCorridorRailCount => _dockingCorridorRails.Count;
        public bool HasDockingGhostSight => _dockingGhostSight != null;
        public int LastDockingGreenGateCount { get; private set; }
        public bool LastDockingCorridorDangerAlert { get; private set; }
        public bool IsDockingClosureDanger =>
            ActiveDockingSession != null && ActiveDockingSession.VzMmps > DockingClientSession.GateClosureMaxMmps;
        private readonly Dictionary<string, Transform> _namedOrbitalTargets = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextMeshPro> _targetLabelTexts = new Dictionary<string, TextMeshPro>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, LineRenderer> _contactVelocityLines = new Dictionary<string, LineRenderer>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, LineRenderer> _contactBurnLines = new Dictionary<string, LineRenderer>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _contactStyleKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private int _prevInPdcTorpedoCount;
        private bool _wasSpaceVitalsCritical;

        public int ActiveContactVelocityVectorCount
        {
            get
            {
                int count = 0;
                foreach (var kv in _contactVelocityLines)
                {
                    if (kv.Value != null && kv.Value.enabled)
                        count++;
                }
                return count;
            }
        }

        public int ActiveContactBurnVectorCount
        {
            get
            {
                int count = 0;
                foreach (var kv in _contactBurnLines)
                {
                    if (kv.Value != null && kv.Value.enabled)
                        count++;
                }
                return count;
            }
        }
        private readonly Dictionary<string, Transform> _liveTorpedoMarkers = new Dictionary<string, Transform>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, TextMeshPro> _torpedoLabelTexts = new Dictionary<string, TextMeshPro>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, LineRenderer> _torpedoTrajectoryLines = new Dictionary<string, LineRenderer>(StringComparer.OrdinalIgnoreCase);

        public int ActiveTorpedoTrajectoryCount
        {
            get
            {
                int count = 0;
                foreach (var kv in _torpedoTrajectoryLines)
                {
                    if (kv.Value != null && kv.Value.enabled)
                        count++;
                }
                return count;
            }
        }
        private readonly HashSet<string> _knownRockIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Transform> _collectorDrones = new List<Transform>();
        private readonly List<SpaceMountTelemetry> _fireMounts = new List<SpaceMountTelemetry>(8);
        private float _lastHolotankBurnPermille;
        private bool _hasLastCockpitSpeed;
        private float _lastCockpitSpeedMps;

        private Transform _lockAspectIndicator;
        private Transform _lockAspectSectorPlate;
        private TextMeshPro _lockAspectLabel;

        // Homeworld/EVE 3D Orbital Tactical Reference Plane, Heading Vector, Newtonian Velocity Vector, Rock Scanner & Drop-Lines
        private const float TacticalPlaneOffsetY = -6.0f;
        private const int MaxDropLines = 24;
        private GameObject _tacticalGridRoot;
        private LineRenderer _headingVectorLine;
        private LineRenderer _velocityVectorLine;
        private Transform _velocityProgradeTip;
        private LineRenderer _burnVectorLine;
        private Transform _burnVectorTip;
        private LineRenderer _lockTetherLine;
        private LineRenderer _ballisticLeadLine;
        private Transform _ballisticLeadPip;
        private Transform _rockScannerRing;
        private MeshRenderer _rockScannerOuterRenderer;
        private MeshRenderer _rockScannerInnerRenderer;
        private readonly List<LineRenderer> _dropLinePool = new List<LineRenderer>(MaxDropLines);
        public bool IsTacticalGridVisible => _tacticalGridRoot != null && _tacticalGridRoot.activeSelf;
        public int ActiveDropLineCount { get; private set; }
        public int ActiveTorpedoDropLineCount { get; private set; }
        public bool HasActiveLockTether => _lockTetherLine != null && _lockTetherLine.enabled;
        public bool HasActiveBurnVector => _burnVectorLine != null && _burnVectorLine.enabled;
        public bool HasActiveBallisticLead => _ballisticLeadLine != null && _ballisticLeadLine.enabled;
        public bool IsMainDrivePlumeActive => _mainDrivePlume != null && _mainDrivePlume.gameObject.activeSelf;
        public string PdcDefenseRingMaterialNameForTests => _pdcDefenseRing != null && _pdcDefenseRing.sharedMaterial != null ? _pdcDefenseRing.sharedMaterial.name : string.Empty;
        public string LockTetherMaterialNameForTests => _lockTetherLine != null && _lockTetherLine.sharedMaterial != null ? _lockTetherLine.sharedMaterial.name : string.Empty;
        public Vector3 OwnVelocityUnityMps { get; private set; }
        public Vector3 OwnAccelUnityMps2 { get; private set; }
        public float OwnBurnGLoad { get; private set; }
        public bool IsVelocityVectorVisible => _velocityVectorLine != null && _velocityVectorLine.enabled;
        public bool IsBurnVectorVisible => _burnVectorLine != null && _burnVectorLine.enabled;
        public bool IsBallisticLeadPipVisible => _ballisticLeadPip != null && _ballisticLeadPip.gameObject.activeSelf;
        public bool IsRockScannerRingVisible => _rockScannerRing != null && _rockScannerRing.gameObject.activeSelf;

        public void SetTacticalGridVisible(bool visible)
        {
            if (_tacticalGridRoot != null) _tacticalGridRoot.SetActive(visible);
        }

        private LineRenderer _activeBeamRenderer;
        private LineRenderer _pdcDefenseRing;
        private Transform _activeBeamEndGlow;
        private Transform _activeTorpedoVisual;
        private Transform _navalImpactBurst;
        private MeshRenderer _navalImpactBurstRenderer;
        private Vector3 _torpStart;
        private Vector3 _torpEnd;
        private float _torpProgress = -1f;
        private float _beamExpireTime;
        private float _pdcFlashExpireTime;
        private float _navalImpactExpireTime;
        private float _navalImpactDurationSec = 0.85f;
        private bool _droneSortieActive;

        public bool IsNavalImpactBurstActive => _navalImpactBurst != null && _navalImpactBurst.gameObject.activeSelf;
        public bool LastNavalImpactWasKill { get; private set; }

        public bool IsPdcDefenseRingActive => _pdcDefenseRing != null && _pdcDefenseRing.enabled;
        public bool IsPdcDefenseRingAlert => _pdcDefenseRing != null && _pdcDefenseRing.enabled && IncomingTorpedoesInPdcRange > 0;
        public bool HasDefenseLaserActive
        {
            get
            {
                for (int i = 0; i < _fireMounts.Count; i++)
                {
                    if (string.Equals(_fireMounts[i].Family, "laser", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(_fireMounts[i].Mode, "defense", StringComparison.OrdinalIgnoreCase))
                        return true;
                }
                return false;
            }
        }

        private float _dockingAccumulatorS;
        private bool _pendingDampenerToggle;
        private bool _pendingAbort;
        private int _pendingBrakePulseFrames;
        private bool _tapeSubmittedAwaitingServer;
        private float _tapeSubmittedAtUnscaledTime;
        private const float DockingSubmitTimeoutSec = 10.0f;

        public bool HasTargetableRock(string rockId) => !string.IsNullOrEmpty(rockId) && _knownRockIds.Contains(rockId.Trim().ToUpperInvariant());
        public bool HasPerceivedContact(string designator)
        {
            if (string.IsNullOrEmpty(designator)) return false;
            return ResolveContactKey(designator, out string key) && !_knownRockIds.Contains(key);
        }

        public readonly struct OrbitalDroneWingSlot
        {
            public readonly int Slot;
            public readonly string RockId;
            public readonly string FamilyLabel;

            public OrbitalDroneWingSlot(int slot, string rockId, string familyLabel)
            {
                Slot = slot;
                RockId = rockId ?? string.Empty;
                FamilyLabel = familyLabel ?? string.Empty;
            }
        }

        private readonly List<OrbitalDroneWingSlot> _authoritativeDroneWing = new List<OrbitalDroneWingSlot>(4);

        public bool IsDroneSortieActive => _droneSortieActive;
        public string OwnShipHolotankId { get; private set; } = string.Empty;
        public bool HasClusterMiningTelemetry { get; private set; }
        public string AuthoritativeMiningClusterId { get; private set; } = string.Empty;
        public string AuthoritativeMiningClusterLabel { get; private set; } = string.Empty;
        public string AuthoritativeMiningZone { get; private set; } = string.Empty;
        public bool HasAuthoritativeProspectorFlag { get; private set; }
        public bool AuthoritativeIsProspector { get; private set; }
        public int AuthoritativeMaxDrones { get; private set; }
        public int AuthoritativeFreeDroneSlots { get; private set; }
        public int AuthoritativeFrontierBloomHeat { get; private set; }
        /// <summary>B-215: mining bloom from 0 to 1000, or -1 when the server does not send it. It is not hull heat.</summary>
        public int MiningBloomPermille { get; private set; } = -1;
        public int AuthoritativeMiningHoldCapacityTonnes { get; private set; }
        public string AuthoritativeMatchedRockId { get; private set; } = string.Empty;
        public string AuthoritativeApproachingRockId { get; private set; } = string.Empty;
        public string AuthoritativeMiningLaserRockId { get; private set; } = string.Empty;
        public string AuthoritativeLaserFamily { get; private set; } = string.Empty;
        public int AuthoritativeLaserYieldTonnes { get; private set; }
        public long AuthoritativeLaserStartedIc { get; private set; }
        public long AuthoritativeLaserDueIc { get; private set; }
        public int AuthoritativeActiveDroneCount { get; private set; }
        public IReadOnlyList<OrbitalDroneWingSlot> AuthoritativeDroneWing => _authoritativeDroneWing;
        public bool IsAuthoritativeMiningLaserActive { get; private set; }

        public bool IsVelocityMatchedToRock(string rockId) =>
            !string.IsNullOrWhiteSpace(rockId) &&
            string.Equals(AuthoritativeMatchedRockId, rockId.Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Wave MD: Returns detected orbital rock blips sorted nearest-first, with spectral class metadata.
        /// </summary>
        public List<OrbitalRadarBlip> GetDetectedOrbitalRocks()
        {
            var rocks = new List<OrbitalRadarBlip>();
            if (RadarBlips == null || RadarBlips.Count == 0)
                return rocks;
            for (int i = 0; i < RadarBlips.Count; i++)
            {
                var b = RadarBlips[i];
                if (b.IsRock && !string.IsNullOrEmpty(b.Id))
                    rocks.Add(b);
            }
            rocks.Sort((a, b) =>
            {
                int rCmp = a.RangeKm.CompareTo(b.RangeKm);
                return rCmp != 0 ? rCmp : string.Compare(a.Id, b.Id, StringComparison.OrdinalIgnoreCase);
            });
            return rocks;
        }

        public bool TryGetOrbitalRockBlip(string rockId, out OrbitalRadarBlip rock)
        {
            rock = default;
            if (string.IsNullOrWhiteSpace(rockId) || RadarBlips == null) return false;
            string needle = rockId.Trim();
            for (int i = 0; i < RadarBlips.Count; i++)
            {
                var b = RadarBlips[i];
                if (b.IsRock && string.Equals(b.Id, needle, StringComparison.OrdinalIgnoreCase))
                {
                    rock = b;
                    return true;
                }
            }
            return false;
        }

        private static string ExtractRockSpectralToken(JsonNode node, string fallbackLabel)
        {
            string raw = node != null ? node.Str("spectral", string.Empty).Trim() : string.Empty;
            if (!string.IsNullOrEmpty(raw)) return raw.ToUpperInvariant();
            if (!string.IsNullOrEmpty(fallbackLabel))
            {
                string upper = fallbackLabel.ToUpperInvariant();
                if (upper.Contains("M-TYPE")) return "M-TYPE";
                if (upper.Contains("C-TYPE")) return "C-TYPE";
                if (upper.Contains("S-TYPE")) return "S-TYPE";
            }
            return string.Empty;
        }

        /// <summary>
        /// Wave LW: Collects all detected asteroid rocks from live radar blips, sorts by range ascending
        /// then rock ID, and returns the next rock after <paramref name="currentRockId"/> (wrapping around).
        /// </summary>
        public bool TryGetNextOrbitalRockId(
            string currentRockId,
            out string nextRockId,
            out double nextRangeKm,
            out int totalRockCount)
        {
            nextRockId = string.Empty;
            nextRangeKm = 0.0;
            totalRockCount = 0;
            if (RadarBlips == null || RadarBlips.Count == 0)
                return false;

            var rocks = new List<(string id, double rangeKm)>(RadarBlips.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < RadarBlips.Count; i++)
            {
                var b = RadarBlips[i];
                if (!b.IsRock || string.IsNullOrWhiteSpace(b.Id)) continue;
                string cleanId = b.Id.Trim().ToUpperInvariant();
                if (!seen.Add(cleanId)) continue;
                rocks.Add((cleanId, Math.Max(0.0, b.RangeKm)));
            }
            totalRockCount = rocks.Count;
            if (totalRockCount == 0)
                return false;

            rocks.Sort((a, b) =>
            {
                int cmp = a.rangeKm.CompareTo(b.rangeKm);
                return cmp != 0 ? cmp : string.CompareOrdinal(a.id, b.id);
            });

            string cur = string.IsNullOrWhiteSpace(currentRockId) ? string.Empty : currentRockId.Trim().ToUpperInvariant();
            if (string.IsNullOrEmpty(cur))
            {
                nextRockId = rocks[0].id;
                nextRangeKm = rocks[0].rangeKm;
                return true;
            }
            if (totalRockCount == 1)
            {
                if (string.Equals(rocks[0].id, cur, StringComparison.OrdinalIgnoreCase))
                    return false;
                nextRockId = rocks[0].id;
                nextRangeKm = rocks[0].rangeKm;
                return true;
            }

            int idx = -1;
            for (int i = 0; i < rocks.Count; i++)
            {
                if (string.Equals(rocks[i].id, cur, StringComparison.OrdinalIgnoreCase))
                {
                    idx = i;
                    break;
                }
            }
            int nextIdx = idx >= 0 ? (idx + 1) % rocks.Count : 0;
            nextRockId = rocks[nextIdx].id;
            nextRangeKm = rocks[nextIdx].rangeKm;
            return true;
        }

        public bool TryGetTargetPosition(string id, out Vector3 worldPos)
        {
            if (ResolveContactKey(id, out string key) && _namedOrbitalTargets.TryGetValue(key, out var tr) && tr != null)
            {
                worldPos = tr.position;
                return true;
            }
            worldPos = Vector3.zero;
            return false;
        }

        public bool TryGetTorpedoPosition(string blipId, out Vector3 worldPos)
        {
            worldPos = Vector3.zero;
            if (string.IsNullOrWhiteSpace(blipId)) return false;
            string key = blipId.Trim();
            if (key.StartsWith("torp.", StringComparison.OrdinalIgnoreCase))
                key = key.Substring(5);
            if (_liveTorpedoMarkers.TryGetValue(key, out var tr) && tr != null)
            {
                worldPos = tr.position;
                return true;
            }
            return false;
        }

        private bool ResolveContactKey(string id, out string resolvedKey)
        {
            resolvedKey = null;
            if (string.IsNullOrWhiteSpace(id)) return false;
            string trimmed = id.Trim();
            if (_namedOrbitalTargets.ContainsKey(trimmed))
            {
                resolvedKey = trimmed;
                return true;
            }
            foreach (var k in _namedOrbitalTargets.Keys)
            {
                if (string.Equals(k, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    resolvedKey = k;
                    return true;
                }
            }
            return false;
        }

        public void BuildSpaceStage(TacSimAssetCatalog catalog)
        {
            Catalog = catalog;
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var ch = transform.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }
            _gateRingRenderers.Clear();
            _dockingGateFrames.Clear();
            _dockingCorridorRails.Clear();
            _dockingGhostSight = null;
            _dockingGhostRenderer = null;
            LastDockingGreenGateCount = 0;
            LastDockingCorridorDangerAlert = false;
            _namedOrbitalTargets.Clear();
            _targetLabelTexts.Clear();
            _contactVelocityLines.Clear();
            _contactBurnLines.Clear();
            _contactStyleKeys.Clear();
            _liveTorpedoMarkers.Clear();
            _torpedoLabelTexts.Clear();
            _torpedoTrajectoryLines.Clear();
            _knownRockIds.Clear();
            _collectorDrones.Clear();
            _sceneryRocks.Clear();
            _transitDustStreaks.Clear();
            _ceresBody = null;
            _destinationBody = null;
            _originBodyRenderers = Array.Empty<MeshRenderer>();
            _destinationBodyRenderers = Array.Empty<MeshRenderer>();
            _originBodyShown = string.Empty;
            _destinationBodyShown = string.Empty;
            _starfieldRoot = null;
            _sunVisualRoot = null;
            StarfieldStarCount = 0;
            ActiveTransitDustStreakCount = 0;
            _departureStationAnchor = null;
            _departureStationRing = null;
            _originStationLight = null;
            _originStationLightText = null;
            _approachStationAnchor = null;
            _approachStationRing = null;
            _transitDestBeacon = null;
            _transitDestBeaconText = null;
            IsDepartureSequenceActive = false;
            IsInOrbitalCruiseMode = false;
            IsDestinationApproachActive = false;
            DeparturePhaseProgress01 = 0f;
            _departureElapsedSec = 0f;
            _cruisePulseClock = 0f;
            _transitProgress01 = 0f;
            _origin = PassageEnd.Nowhere;
            _destination = PassageEnd.Nowhere;
            _fireMounts.Clear();
            ActiveLock = null;
            SelectedRockId = string.Empty;
            LockedContactId = string.Empty;
            LockTetherState = string.Empty;
            OwnShipHolotankId = string.Empty;
            _radarBlips.Clear();
            RadarRangeKm = 1000.0;
            HasClusterMiningTelemetry = false;
            AuthoritativeMiningClusterId = string.Empty;
            AuthoritativeMiningClusterLabel = string.Empty;
            AuthoritativeMiningZone = string.Empty;
            HasAuthoritativeProspectorFlag = false;
            AuthoritativeIsProspector = false;
            AuthoritativeMaxDrones = 0;
            AuthoritativeFreeDroneSlots = 0;
            AuthoritativeFrontierBloomHeat = 0;
            MiningBloomPermille = -1;
            AuthoritativeMiningHoldCapacityTonnes = 0;
            AuthoritativeMatchedRockId = string.Empty;
            AuthoritativeApproachingRockId = string.Empty;
            AuthoritativeMiningLaserRockId = string.Empty;
            AuthoritativeActiveDroneCount = 0;
            AuthoritativeLaserFamily = string.Empty;
            AuthoritativeLaserYieldTonnes = 0;
            AuthoritativeLaserStartedIc = 0;
            AuthoritativeLaserDueIc = 0;
            _authoritativeDroneWing.Clear();
            AuthoritativeMiningLaserRockId = string.Empty;
            AuthoritativeActiveDroneCount = 0;
            IsAuthoritativeMiningLaserActive = false;
            _droneSortieActive = false;
            _lastHolotankBurnPermille = 0f;
            _hasLastCockpitSpeed = false;
            _lastCockpitSpeedMps = 0f;

            transform.position = OrbitalStageOrigin;

            // 1. Player's Orbital Ship Hull + Main Fusion Plume
            // Always use a unit-scale pivot as PlayerShipTransform so child VFX (drive plume, particles)
            // never inherit non-unit prefab fit scales from imported FBX hulls.
            Material hullMat = UrpMaterialFactory.GetOpaque("SpaceDrayHull", new Color(0.50f, 0.48f, 0.44f), 0.42f, 0.6f);
            Material trimMat = UrpMaterialFactory.GetOpaque("SpaceDrayTrim", new Color(0.24f, 0.28f, 0.34f), 0.5f, 0.7f);

            var shipPivotGo = new GameObject("PlayerOrbitalShip");
            shipPivotGo.transform.SetParent(transform, false);
            shipPivotGo.transform.position = OrbitalStageOrigin;
            shipPivotGo.transform.rotation = Quaternion.identity;
            shipPivotGo.transform.localScale = Vector3.one;
            PlayerShipTransform = shipPivotGo.transform;

            if (Catalog != null && Catalog.drayExteriorHullPrefab != null)
            {
                var inst = PrefabFittingHelper.SpawnCentered(Catalog.drayExteriorHullPrefab, PlayerShipTransform, "PlayerOrbitalHullMesh", OrbitalStageOrigin, Quaternion.identity, 26f, keepColliders: false);
                if (inst != null)
                    SealExteriorHullBayDoors(inst);
                else
                    StationWorldController.BuildSculptedDrayExterior(PlayerShipTransform, OrbitalStageOrigin, hullMat, trimMat, "PlayerOrbitalHullMesh");
            }
            else
            {
                StationWorldController.BuildSculptedDrayExterior(PlayerShipTransform, OrbitalStageOrigin, hullMat, trimMat, "PlayerOrbitalHullMesh");
            }

            var plumeGo = new GameObject("FusionDrivePlume");
            plumeGo.transform.SetParent(PlayerShipTransform, false);
            plumeGo.transform.localPosition = new Vector3(0f, 0f, -12.5f); // just inside the stern of the 26 m hull
            plumeGo.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            plumeGo.transform.localScale = new Vector3(1.6f, 3.6f, 1.6f);
            plumeGo.AddComponent<MeshFilter>().sharedMesh = GetDrivePlumeMesh();
            plumeGo.AddComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetDrivePlume(new Color(0.35f, 0.78f, 1.0f, 0.62f));
            _mainDrivePlume = plumeGo.transform;
            _mainDrivePlume.gameObject.SetActive(false);

            if (Catalog != null && Catalog.thrusterPlumePrefab != null)
            {
                var fx = Instantiate(Catalog.thrusterPlumePrefab, OrbitalStageOrigin + new Vector3(0f, 0f, -13.2f), Quaternion.Euler(0f, 180f, 0f), PlayerShipTransform);
                fx.name = "FusionThrusterParticles";
                _particlePlumeInstance = fx.transform;
                _particlePlumeInstance.gameObject.SetActive(false);
            }

            // 2. Distant Planet Backdrop, Starfield Dome & Visible Sun
            BuildOrbitalStarfieldAndSun();

            if (Catalog != null && Catalog.ceresPlanetPrefab != null)
            {
                var p = PrefabFittingHelper.SpawnCentered(
                    Catalog.ceresPlanetPrefab,
                    transform,
                    "CeresGlobe",
                    OrbitalStageOrigin + new Vector3(160f, -55f, 340f),
                    Quaternion.identity,
                    maxDimensionM: 150f,
                    keepColliders: false);
                if (p != null) _ceresBody = p.transform;
            }
            else
            {
                var ceres = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                ceres.name = "CeresGlobe";
                ceres.transform.SetParent(transform, true);
                ceres.transform.position = OrbitalStageOrigin + new Vector3(160f, -55f, 340f);
                ceres.transform.localScale = Vector3.one * 150f;
                var cc = ceres.GetComponent<Collider>();
                if (cc != null) { if (Application.isPlaying) Destroy(cc); else DestroyImmediate(cc); }
                _ceresBody = ceres.transform;
            }
            if (_ceresBody != null) _originBodyRenderers = _ceresBody.GetComponentsInChildren<MeshRenderer>(true);
            // The shader of the bought planet is not for this pipeline, so the ball has a material from the start.
            ShowBody(_originBodyRenderers, ref _originBodyShown, "ceres");
            _originBodyBaseScale = _ceresBody != null ? _ceresBody.localScale : Vector3.one * 150f;

            var destGlobe = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            destGlobe.name = "DestinationBodyGlobe";
            destGlobe.transform.SetParent(transform, true);
            destGlobe.transform.position = OrbitalStageOrigin + new Vector3(320f, 75f, 1550f);
            destGlobe.transform.localScale = Vector3.one * 32f;
            var dc = destGlobe.GetComponent<Collider>();
            if (dc != null) { if (Application.isPlaying) Destroy(dc); else DestroyImmediate(dc); }
            _destinationBodyRenderers = destGlobe.GetComponents<MeshRenderer>();
            ShowBody(_destinationBodyRenderers, ref _destinationBodyShown, "ceres");
            _destinationBody = destGlobe.transform;
            _destinationBody.gameObject.SetActive(false);

            // Authoritative contacts & cluster rocks container (starts empty until server telemetry arrives!)
            _contactsContainer = new GameObject("OrbitalContacts").transform;
            _contactsContainer.SetParent(transform, false);
            BuildAmbientSceneryAndVfxPool();

            // 3. Dedicated 60 Hz 6-DOF Bow Docking Collar Stage
            BuildBowDockingRig();
        }

        private void BuildAmbientSceneryAndVfxPool()
        {
            Material rockMat = UrpMaterialFactory.GetOpaque("AsteroidOre", new Color(0.32f, 0.28f, 0.24f), 0.15f, 0.2f);
            Material veinMat = UrpMaterialFactory.GetEmissive("OreVein", new Color(0.22f, 0.72f, 0.85f), new Color(0.25f, 0.95f, 1.0f) * 1.4f);

            // Collector drone visual pool (hidden until server reports active drones in flight)
            for (int d = 0; d < 2; d++)
            {
                Vector3 dPos = OrbitalStageOrigin + new Vector3(d == 0 ? -7.5f : 7.5f, 2.2f, 2f);
                GameObject droneGo;
                if (Catalog != null && Catalog.collectorDronePrefab != null)
                {
                    droneGo = PrefabFittingHelper.SpawnCentered(Catalog.collectorDronePrefab, transform, $"MiningDrone_{d + 1}", dPos, Quaternion.identity, 3.6f, keepColliders: false);
                }
                else
                {
                    droneGo = CreateDockBox(transform, $"MiningDrone_{d + 1}", Vector3.zero, new Vector3(1.8f, 1.1f, 2.4f), veinMat);
                    droneGo.transform.position = dPos;
                }
                if (droneGo != null)
                {
                    droneGo.SetActive(false);
                    _collectorDrones.Add(droneGo.transform);
                }
            }

            // Non-interactive distant belt scenery ring (no colliders, no target IDs)
            for (int i = 0; i < 8; i++)
            {
                float ang = i * 0.785f;
                float dist = 165f + (i % 3) * 42f;
                Vector3 pos = OrbitalStageOrigin + new Vector3(Mathf.Cos(ang) * dist, ((i % 5) - 2) * 16f, Mathf.Sin(ang) * dist);
                GameObject rock;
                if (Catalog != null && Catalog.asteroidPrefabs != null && Catalog.asteroidPrefabs.Count > 0 && Catalog.asteroidPrefabs[i % Catalog.asteroidPrefabs.Count] != null)
                {
                    rock = Instantiate(Catalog.asteroidPrefabs[i % Catalog.asteroidPrefabs.Count], pos, Quaternion.Euler(i * 23f, i * 47f, 0f), transform);
                }
                else
                {
                    rock = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                    rock.transform.SetParent(transform, true);
                    rock.transform.position = pos;
                    rock.transform.localScale = new Vector3(6f + (i % 4) * 2f, 4.5f, 5.5f);
                    rock.GetComponent<MeshRenderer>().sharedMaterial = rockMat;
                }
                var rc = rock.GetComponent<Collider>();
                if (rc != null) { if (Application.isPlaying) Destroy(rc); else DestroyImmediate(rc); }
                rock.name = $"DistantSceneryRock_{i}";
                _sceneryRocks.Add(rock.transform);
            }

            BuildDepartureStationAndTransitBeacon();
            BuildTransitDustStreaks();

            var beamGo = new GameObject("OrbitalBeamVfx");
            beamGo.transform.SetParent(transform, false);
            _activeBeamRenderer = beamGo.AddComponent<LineRenderer>();
            _activeBeamRenderer.positionCount = 2;
            _activeBeamRenderer.startWidth = 0.55f;
            _activeBeamRenderer.endWidth = 0.32f;
            _activeBeamRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("MiningBeamMat", new Color(0.25f, 0.95f, 1.0f, 0.92f));
            _activeBeamRenderer.enabled = false;

            var glowGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            glowGo.name = "BeamImpactSparks";
            glowGo.transform.SetParent(transform, false);
            glowGo.transform.localScale = Vector3.one * 2.8f;
            var gc = glowGo.GetComponent<Collider>();
            if (gc != null) { if (Application.isPlaying) Destroy(gc); else DestroyImmediate(gc); }
            glowGo.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetEmissive("SlagGlow", new Color(1f, 0.65f, 0.2f), new Color(1f, 0.72f, 0.25f) * 2.5f);
            _activeBeamEndGlow = glowGo.transform;
            _activeBeamEndGlow.gameObject.SetActive(false);

            var torpGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            torpGo.name = "TorpedoStreak";
            torpGo.transform.SetParent(transform, false);
            torpGo.transform.localScale = new Vector3(0.65f, 1.8f, 0.65f);
            var tc = torpGo.GetComponent<Collider>();
            if (tc != null) { if (Application.isPlaying) Destroy(tc); else DestroyImmediate(tc); }
            torpGo.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetEmissive("TorpFlare", new Color(1f, 0.45f, 0.15f), new Color(1f, 0.55f, 0.2f) * 2.8f);
            _activeTorpedoVisual = torpGo.transform;
            _activeTorpedoVisual.gameObject.SetActive(false);

            var burstGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            burstGo.name = "NavalImpactBurst";
            burstGo.transform.SetParent(transform, false);
            burstGo.transform.localScale = Vector3.one * 3.4f;
            var bc = burstGo.GetComponent<Collider>();
            if (bc != null) { if (Application.isPlaying) Destroy(bc); else DestroyImmediate(bc); }
            _navalImpactBurstRenderer = burstGo.GetComponent<MeshRenderer>();
            if (_navalImpactBurstRenderer != null)
            {
                _navalImpactBurstRenderer.sharedMaterial = UrpMaterialFactory.GetEmissive(
                    "NavalImpactPlasma",
                    new Color(1f, 0.56f, 0.16f),
                    new Color(1f, 0.64f, 0.22f) * 3.2f);
            }
            _navalImpactBurst = burstGo.transform;
            _navalImpactBurst.gameObject.SetActive(false);

            var pdcRingGo = new GameObject("PdcDefenseScreenRing");
            pdcRingGo.transform.SetParent(transform, false);
            _pdcDefenseRing = pdcRingGo.AddComponent<LineRenderer>();
            const int ringSegs = 40;
            _pdcDefenseRing.positionCount = ringSegs;
            _pdcDefenseRing.loop = true;
            _pdcDefenseRing.useWorldSpace = false;
            _pdcDefenseRing.startWidth = 0.24f;
            _pdcDefenseRing.endWidth = 0.24f;
            _pdcDefenseRing.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("PdcDefenseRingMat", new Color(0.28f, 0.88f, 1.0f, 0.72f));
            for (int r = 0; r < ringSegs; r++)
            {
                float ang = (r / (float)ringSegs) * Mathf.PI * 2f;
                _pdcDefenseRing.SetPosition(r, new Vector3(Mathf.Cos(ang) * 19f, 0f, Mathf.Sin(ang) * 19f));
            }
            _pdcDefenseRing.enabled = false;

            BuildLockAspectIndicator();
        }

        private void BuildDepartureStationAndTransitBeacon()
        {
            var stationGo = new GameObject("DepartureStationComplex");
            stationGo.transform.SetParent(transform, false);
            stationGo.transform.position = OrbitalStageOrigin + new Vector3(-24f, -3f, -14f);
            _departureStationAnchor = stationGo.transform;

            Material hullMat = UrpMaterialFactory.GetOpaque("DepStationHull", new Color(0.28f, 0.33f, 0.40f), 0.48f, 0.55f);
            Material trussMat = UrpMaterialFactory.GetOpaque("DepStationTruss", new Color(0.18f, 0.22f, 0.28f), 0.55f, 0.62f);
            Material amberMat = UrpMaterialFactory.GetEmissive("DepStationAmber", new Color(1.0f, 0.68f, 0.16f), new Color(1.0f, 0.72f, 0.20f) * 2.1f);
            Material dockCyanMat = UrpMaterialFactory.GetEmissive("DepStationCyan", new Color(0.22f, 0.84f, 1.0f), new Color(0.28f, 0.90f, 1.0f) * 1.8f);

            // Central axial hub spine & berth gantry arm reaching toward the departing ship
            CreateDockBox(_departureStationAnchor, "AxialHub", Vector3.zero, new Vector3(14f, 14f, 44f), hullMat);
            CreateDockBox(_departureStationAnchor, "BerthGantryArm", new Vector3(11.5f, 1.2f, 6f), new Vector3(13f, 3.2f, 4.6f), trussMat);
            CreateDockBox(_departureStationAnchor, "BerthClampCollar", new Vector3(18.5f, 1.2f, 6f), new Vector3(2.2f, 4.8f, 5.4f), dockCyanMat);
            CreateDockBox(_departureStationAnchor, "WarningBeaconPort", new Vector3(19.2f, 4.0f, 6f), new Vector3(0.9f, 0.9f, 0.9f), amberMat);
            CreateDockBox(_departureStationAnchor, "WarningBeaconStbd", new Vector3(19.2f, -1.6f, 6f), new Vector3(0.9f, 0.9f, 0.9f), amberMat);

            // Rotating centrifugal habitat ring around the station axis
            var ringRoot = new GameObject("SpinHabitatRing");
            ringRoot.transform.SetParent(_departureStationAnchor, false);
            ringRoot.transform.localPosition = new Vector3(0f, 0f, -10f);
            _departureStationRing = ringRoot.transform;
            const int RingSegs = 8;
            const float RingRadius = 26f;
            for (int i = 0; i < RingSegs; i++)
            {
                float ang = (i / (float)RingSegs) * Mathf.PI * 2f;
                Vector3 segPos = new Vector3(Mathf.Cos(ang) * RingRadius, Mathf.Sin(ang) * RingRadius, 0f);
                var seg = CreateDockBox(_departureStationRing, $"RingHab_{i}", segPos, new Vector3(7.2f, 20.5f, 9.0f), hullMat);
                seg.transform.localRotation = Quaternion.Euler(0f, 0f, ang * Mathf.Rad2Deg);
                if (i % 2 == 0)
                {
                    Vector3 spokePos = new Vector3(Mathf.Cos(ang) * (RingRadius * 0.5f), Mathf.Sin(ang) * (RingRadius * 0.5f), 0f);
                    var spoke = CreateDockBox(_departureStationRing, $"RingSpoke_{i}", spokePos, new Vector3(RingRadius - 5f, 2.2f, 2.6f), trussMat);
                    spoke.transform.localRotation = Quaternion.Euler(0f, 0f, ang * Mathf.Rad2Deg);
                    var winStrip = CreateDockBox(_departureStationRing, $"RingGlow_{i}", segPos + new Vector3(0f, 0f, 4.7f), new Vector3(1.1f, 14.0f, 0.4f), dockCyanMat);
                    winStrip.transform.localRotation = Quaternion.Euler(0f, 0f, ang * Mathf.Rad2Deg);
                }
            }

            stationGo.SetActive(false);
            BuildOriginStationLight();

            // The station at the destination, ahead of the bow near the end of the passage
            var approachGo = new GameObject("DestinationStationComplex");
            approachGo.transform.SetParent(transform, false);
            approachGo.transform.position = OrbitalStageOrigin + new Vector3(45f, 14f, 340f);
            _approachStationAnchor = approachGo.transform;

            Material appGreenMat = UrpMaterialFactory.GetEmissive("AppStationGreen", new Color(0.24f, 0.96f, 0.64f), new Color(0.28f, 1.0f, 0.68f) * 2.0f);
            CreateDockBox(_approachStationAnchor, "DestAxialHub", Vector3.zero, new Vector3(14f, 14f, 44f), hullMat);
            CreateDockBox(_approachStationAnchor, "DestBerthGantry", new Vector3(-11.5f, 1.2f, -6f), new Vector3(13f, 3.2f, 4.6f), trussMat);
            CreateDockBox(_approachStationAnchor, "DestClampCollar", new Vector3(-18.5f, 1.2f, -6f), new Vector3(2.2f, 4.8f, 5.4f), appGreenMat);
            CreateDockBox(_approachStationAnchor, "DestBeaconPort", new Vector3(-19.2f, 4.0f, -6f), new Vector3(0.95f, 0.95f, 0.95f), amberMat);
            CreateDockBox(_approachStationAnchor, "DestBeaconStbd", new Vector3(-19.2f, -1.6f, -6f), new Vector3(0.95f, 0.95f, 0.95f), appGreenMat);

            var appRingRoot = new GameObject("DestSpinHabitatRing");
            appRingRoot.transform.SetParent(_approachStationAnchor, false);
            appRingRoot.transform.localPosition = new Vector3(0f, 0f, 10f);
            _approachStationRing = appRingRoot.transform;
            for (int i = 0; i < RingSegs; i++)
            {
                float ang = (i / (float)RingSegs) * Mathf.PI * 2f;
                Vector3 segPos = new Vector3(Mathf.Cos(ang) * RingRadius, Mathf.Sin(ang) * RingRadius, 0f);
                var seg = CreateDockBox(_approachStationRing, $"DestRingHab_{i}", segPos, new Vector3(7.2f, 20.5f, 9.0f), hullMat);
                seg.transform.localRotation = Quaternion.Euler(0f, 0f, ang * Mathf.Rad2Deg);
                if (i % 2 == 0)
                {
                    Vector3 spokePos = new Vector3(Mathf.Cos(ang) * (RingRadius * 0.5f), Mathf.Sin(ang) * (RingRadius * 0.5f), 0f);
                    var spoke = CreateDockBox(_approachStationRing, $"DestRingSpoke_{i}", spokePos, new Vector3(RingRadius - 5f, 2.2f, 2.6f), trussMat);
                    spoke.transform.localRotation = Quaternion.Euler(0f, 0f, ang * Mathf.Rad2Deg);
                    var winStrip = CreateDockBox(_approachStationRing, $"DestRingGlow_{i}", segPos + new Vector3(0f, 0f, -4.7f), new Vector3(1.1f, 14.0f, 0.4f), appGreenMat);
                    winStrip.transform.localRotation = Quaternion.Euler(0f, 0f, ang * Mathf.Rad2Deg);
                }
            }
            approachGo.SetActive(false);

            // Forward corridor destination heading callout (shown cleanly during departure & final approach;
            // hidden during steady orbital cruise since the HUD bar already displays the burn status without cluttering the overview)
            var beaconGo = new GameObject("TransitDestinationBeacon");
            beaconGo.transform.SetParent(transform, false);
            beaconGo.transform.position = OrbitalStageOrigin + new Vector3(0f, 18f, 195f);
            var bb = beaconGo.AddComponent<WorldBillboard>();
            var txtGo = new GameObject("Label");
            txtGo.transform.SetParent(beaconGo.transform, false);
            _transitDestBeaconText = txtGo.AddComponent<TextMeshPro>();
            _transitDestBeaconText.richText = false;
            _transitDestBeaconText.fontSize = 9.5f;
            _transitDestBeaconText.color = new Color(0.42f, 0.92f, 1.0f);
            _transitDestBeaconText.alignment = TextAlignmentOptions.Center;
            _transitDestBeaconText.textWrappingMode = TextWrappingModes.NoWrap;
            _transitDestBeaconText.rectTransform.sizeDelta = new Vector2(80f, 8f);
            bb.NameplateText = _transitDestBeaconText;
            beaconGo.SetActive(false);
            _transitDestBeacon = beaconGo.transform;
        }

        private void BuildOriginStationLight()
        {
            var root = new GameObject("OriginStationLight");
            root.transform.SetParent(transform, false);
            _originStationLight = root.transform;

            var dot = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            dot.name = "Light";
            dot.transform.SetParent(root.transform, false);
            dot.transform.localScale = Vector3.one * 0.9f;
            var col = dot.GetComponent<Collider>();
            if (col != null) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
            dot.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetEmissive(
                "OriginStationLight", new Color(1.0f, 0.90f, 0.70f), new Color(1.0f, 0.86f, 0.58f) * 2.4f);

            var bbGo = new GameObject("Billboard");
            bbGo.transform.SetParent(root.transform, false);
            bbGo.transform.localPosition = new Vector3(0f, 3.4f, 0f);
            var bb = bbGo.AddComponent<WorldBillboard>();
            var txtGo = new GameObject("Label");
            txtGo.transform.SetParent(bbGo.transform, false);
            _originStationLightText = txtGo.AddComponent<TextMeshPro>();
            _originStationLightText.richText = false;
            _originStationLightText.fontSize = 24f;
            _originStationLightText.color = new Color(0.80f, 0.90f, 1.0f);
            _originStationLightText.alignment = TextAlignmentOptions.Center;
            _originStationLightText.textWrappingMode = TextWrappingModes.NoWrap;
            _originStationLightText.rectTransform.sizeDelta = new Vector2(80f, 5f);
            bb.NameplateText = _originStationLightText;
            root.SetActive(false);
        }

        /// <summary>
        /// After the departure the station shrinks away toward the body that the ship left. Then its light stays beside that body
        /// for as long as the body is in sight. A passage that was under way when the player came has only the light, and one
        /// that began at a mining site has neither.
        /// </summary>
        private void SyncOriginStation(float dt)
        {
            if (IsDepartureSequenceActive || _departureStationAnchor == null || _originStationLight == null) return;
            bool inSight = IsInOrbitalCruiseMode && _ceresBody != null && _ceresBody.gameObject.activeSelf;
            // Beside the disc, on the side of the line of flight, and nearer than its middle.
            Vector3 beside = inSight
                ? OriginBodyStageOffset + new Vector3(1.3f, 0.4f, 0.2f) * (75f * _ceresBody.localScale.x / _originBodyBaseScale.x)
                : Vector3.zero;

            bool receding = _departureStationAnchor.gameObject.activeSelf;
            if (receding)
            {
                _stationRecedeSec += dt;
                float t = Mathf.Clamp01(_stationRecedeSec / StationRecedeDurationSec);
                receding = inSight && t < 1f;
                _departureStationAnchor.gameObject.SetActive(receding);
                _departureStationAnchor.position = OrbitalStageOrigin + Vector3.Lerp(DepartureEndOffset, beside, t);
                _departureStationAnchor.localScale = Vector3.one * Mathf.Pow(StationSmallestScale, t);
            }

            bool lit = inSight && !receding && _origin.HasStation;
            _originStationLight.gameObject.SetActive(lit);
            if (!lit) return;
            _originStationLight.position = OrbitalStageOrigin + beside;
            // The same size to the eye at each distance.
            _originStationLight.localScale = Vector3.one * (beside.magnitude / 200f);
            _originStationLightText.text = MushProtocolLiteEscape(DepartureOriginLabel.ToUpperInvariant());
        }

        /// <summary>
        /// Wave 169: Classifies a brachistochrone flip-and-burn corridor transit into its flight phase,
        /// hull turnover yaw (0 deg prograde accel -> 180 deg retrograde braking burn), and drive plume scale.
        /// </summary>
        /// <param name="flight">The plan that she flies. The fixed limits here are for a passage without one.</param>
        public static void ComputeFlipBurnTelemetry(
            bool isDeparting,
            float progress01,
            out OrbitalBurnPhase phase,
            out float yawDeg,
            out float plumeScaleMul,
            TacSimFlight flight = null)
        {
            float p = Mathf.Clamp01(float.IsNaN(progress01) ? 0f : progress01);
            if (isDeparting)
            {
                phase = OrbitalBurnPhase.Departing;
                yawDeg = 0f;
                plumeScaleMul = 1.28f;
                return;
            }
            var (kind, turned, isLast) = flight?.Now(p)
                ?? (p < 0.5f ? TacSimFlight.Part.Burn : TacSimFlight.Part.Brake, Mathf.Clamp01((p - 0.47f) / 0.06f), true);
            float turnedDeg = Mathf.Round(turned * turned * (3f - 2f * turned) * 1800f) * 0.1f;
            if (kind == TacSimFlight.Part.Coast)
            {
                phase = OrbitalBurnPhase.Coast;
                yawDeg = turnedDeg;
                plumeScaleMul = 0f;
                return;
            }
            if (turned <= 0f)
            {
                phase = OrbitalBurnPhase.AccelBurn;
                yawDeg = 0f;
                plumeScaleMul = 0.96f;
                return;
            }
            if (turned < 1f)
            {
                phase = OrbitalBurnPhase.FlipTurnover;
                yawDeg = turnedDeg;
                plumeScaleMul = 0.20f + Mathf.Abs(turned - 0.5f) * 2f * 0.65f;
                return;
            }
            if (!isLast || p < FinalApproachStartProgress01)
            {
                phase = OrbitalBurnPhase.BrakingBurn;
                yawDeg = 180f;
                plumeScaleMul = 1.04f;
                return;
            }
            phase = OrbitalBurnPhase.FinalApproach;
            yawDeg = 180f;
            plumeScaleMul = 0.58f;
        }

        public static string FormatOrbitalBurnPhaseTag(OrbitalBurnPhase phase)
        {
            switch (phase)
            {
                case OrbitalBurnPhase.Departing: return "CLEARING BERTH";
                case OrbitalBurnPhase.AccelBurn: return "ACCEL BURN";
                case OrbitalBurnPhase.FlipTurnover: return "FLIP TURNOVER";
                case OrbitalBurnPhase.BrakingBurn: return "BRAKING BURN";
                case OrbitalBurnPhase.FinalApproach: return "FINAL APPROACH";
                case OrbitalBurnPhase.Coast: return "COAST";
                default: return "ORBITAL CRUISE";
            }
        }

        public void BeginStationDepartureSequence(string originPort, string destinationPort)
        {
            _origin = _origin.Named(string.IsNullOrWhiteSpace(originPort) ? "Station" : originPort.Trim());
            _destination = _destination.Named(string.IsNullOrWhiteSpace(destinationPort) ? "Corridor" : destinationPort.Trim());
            IsDepartureSequenceActive = true;
            IsInOrbitalCruiseMode = true;
            IsDestinationApproachActive = false;
            CurrentOrbitalBurnPhase = OrbitalBurnPhase.Departing;
            CurrentOrbitalShipYawDeg = 0f;
            _departureElapsedSec = 0f;
            DeparturePhaseProgress01 = 0f;
            _transitProgress01 = 0f;
            if (PlayerShipTransform != null)
                PlayerShipTransform.rotation = Quaternion.identity;

            if (_approachStationAnchor != null)
                _approachStationAnchor.gameObject.SetActive(false);
            if (_departureStationAnchor != null)
            {
                _departureStationAnchor.position = OrbitalStageOrigin + new Vector3(-24f, -3f, -14f);
                _departureStationAnchor.rotation = Quaternion.identity;
                _departureStationAnchor.localScale = Vector3.one;
                _departureStationAnchor.gameObject.SetActive(_origin.HasStation);
            }
            _stationRecedeSec = 0f;
            if (_originStationLight != null) _originStationLight.gameObject.SetActive(false);
            SyncTransitBeacon();
            SyncTransitCelestialBodies();
            UpdateDrivePlume();
        }

        /// <summary>The line ahead of the bow. It is there while the ship leaves, and on the final approach.</summary>
        private void SyncTransitBeacon()
        {
            if (_transitDestBeacon == null) return;
            bool shown = IsDepartureSequenceActive || IsDestinationApproachActive;
            if (shown && _transitDestBeaconText != null)
            {
                string from = MushProtocolLiteEscape(DepartureOriginLabel.ToUpperInvariant());
                string to = MushProtocolLiteEscape(TransitDestinationLabel.ToUpperInvariant());
                int pct = Mathf.Clamp(Mathf.RoundToInt(_transitProgress01 * 100f), 0, 100);
                _transitDestBeaconText.text = IsDepartureSequenceActive
                    ? $"{(_origin.IsSite ? "LIFTING FROM" : "CLEARING")} {from} -> {to}"
                    : $"FINAL APPROACH -> {to} · PREPARING TO {(_destination.IsSite ? "LAND" : "DOCK")} ({pct}%)";
            }
            _transitDestBeacon.gameObject.SetActive(shown);
        }

        /// <summary>
        /// Gives a ball the surface of a body. It keeps the one that it has when the body is not known, and also when the body
        /// is the same: each call for a surface makes a new material.
        /// </summary>
        private void ShowBody(MeshRenderer[] ball, ref string shown, string body)
        {
            if (body.Length == 0 || body == shown) return;
            shown = body;
            Material surface = ShipInteriorController.VistaBodyMaterial(Catalog, body, out _);
            foreach (var part in ball) part.sharedMaterial = surface;
        }

        private void BuildOrbitalStarfieldAndSun()
        {
            var sunGo = new GameObject("SolarLight");
            sunGo.transform.SetParent(transform, false);
            sunGo.transform.position = OrbitalStageOrigin + new Vector3(920f, 380f, -860f);
            sunGo.transform.rotation = Quaternion.Euler(22f, -42f, 0f);
            _sunVisualRoot = sunGo;

            var sunCore = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            sunCore.name = "SolarCoreDisc";
            sunCore.transform.SetParent(sunGo.transform, false);
            sunCore.transform.localPosition = Vector3.zero;
            sunCore.transform.localScale = Vector3.one * 30f;
            var sc = sunCore.GetComponent<Collider>();
            if (sc != null) { if (Application.isPlaying) Destroy(sc); else DestroyImmediate(sc); }
            sunCore.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetEmissive(
                "OrbitalSunCore",
                new Color(1.0f, 0.96f, 0.86f),
                new Color(1.0f, 0.94f, 0.78f) * 3.4f);

            // The sun is so far off that the glow faces the camera well enough from its fixed place.
            var sunHalo = GameObject.CreatePrimitive(PrimitiveType.Quad);
            sunHalo.name = "SolarCoronaHalo";
            sunHalo.transform.SetParent(sunGo.transform, false);
            sunHalo.transform.localPosition = Vector3.zero;
            sunHalo.transform.rotation = Quaternion.LookRotation(sunGo.transform.position - OrbitalStageOrigin, Vector3.up);
            sunHalo.transform.localScale = Vector3.one * 230f;
            var hc = sunHalo.GetComponent<Collider>();
            if (hc != null) { if (Application.isPlaying) Destroy(hc); else DestroyImmediate(hc); }
            sunHalo.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetSunGlow(new Color(1.0f, 0.84f, 0.50f));

            // Procedural 3D starfield dome (3 batched emissive star buckets = 3 draw calls, crisp pinpoints in URP)
            var starRoot = new GameObject("OrbitalStarfieldDome");
            starRoot.transform.SetParent(transform, false);
            starRoot.transform.position = OrbitalStageOrigin;
            _starfieldRoot = starRoot;

            const int totalStars = 240;
            StarfieldStarCount = totalStars;
            var bucketVerts = new[] { new List<Vector3>(600), new List<Vector3>(600), new List<Vector3>(600) };
            var bucketTris = new[] { new List<int>(1200), new List<int>(1200), new List<int>(1200) };
            var rng = new System.Random(240107);
            for (int i = 0; i < totalStars; i++)
            {
                double u = rng.NextDouble() * 2.0 - 1.0;
                double theta = rng.NextDouble() * Math.PI * 2.0;
                double s = Math.Sqrt(Math.Max(0.0, 1.0 - u * u));
                Vector3 dir = new Vector3((float)(s * Math.Cos(theta)), (float)u, (float)(s * Math.Sin(theta)));
                float dist = 1650f + (float)rng.NextDouble() * 750f;
                Vector3 center = dir * dist;
                float radius = (i % 9 == 0) ? 5.2f : ((i % 3 == 0) ? 3.4f : 2.1f);

                int bucket = i % 3;
                var verts = bucketVerts[bucket];
                var tris = bucketTris[bucket];
                int baseIdx = verts.Count;
                // Octahedron star gem: always visible from any viewing angle without per-frame billboarding
                verts.Add(center + Vector3.up * radius);
                verts.Add(center + Vector3.down * radius);
                verts.Add(center + Vector3.right * radius);
                verts.Add(center + Vector3.left * radius);
                verts.Add(center + Vector3.forward * radius);
                verts.Add(center + Vector3.back * radius);

                // Top 4 faces + bottom 4 faces
                int[] oct =
                {
                    0, 4, 2,  0, 2, 5,  0, 5, 3,  0, 3, 4,
                    1, 2, 4,  1, 5, 2,  1, 3, 5,  1, 4, 3
                };
                for (int t = 0; t < oct.Length; t++)
                    tris.Add(baseIdx + oct[t]);
            }

            Material[] bucketMats =
            {
                UrpMaterialFactory.GetEmissive("StarWhiteBlue", new Color(0.88f, 0.94f, 1.0f), new Color(0.86f, 0.94f, 1.0f) * 2.6f),
                UrpMaterialFactory.GetEmissive("StarWarmGold", new Color(1.0f, 0.92f, 0.78f), new Color(1.0f, 0.90f, 0.72f) * 2.3f),
                UrpMaterialFactory.GetEmissive("StarPaleCyan", new Color(0.76f, 0.88f, 1.0f), new Color(0.72f, 0.86f, 1.0f) * 1.9f)
            };
            for (int b = 0; b < 3; b++)
            {
                var go = new GameObject($"StarfieldLayer_{b}");
                go.transform.SetParent(starRoot.transform, false);
                var mf = go.AddComponent<MeshFilter>();
                var mesh = new Mesh { name = $"OrbitalStarsMesh_{b}" };
                mesh.SetVertices(bucketVerts[b]);
                mesh.SetTriangles(bucketTris[b], 0);
                mesh.RecalculateBounds();
                mf.sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>();
                mr.sharedMaterial = bucketMats[b];
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }
        }

        private void BuildTransitDustStreaks()
        {
            var dustRoot = new GameObject("OrbitalTransitDustStreaks");
            dustRoot.transform.SetParent(transform, false);
            dustRoot.transform.position = OrbitalStageOrigin;
            // Faint by its color: the hologram material draws every color at full strength, whatever its alpha.
            Material streakMat = UrpMaterialFactory.GetHologramUnlit("TransitDustStreakMat", new Color(0.20f, 0.25f, 0.28f));

            var rng = new System.Random(88421);
            const int streakCount = 36;
            for (int i = 0; i < streakCount; i++)
            {
                var sGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
                sGo.name = $"TransitDust_{i}";
                sGo.transform.SetParent(dustRoot.transform, false);
                var col = sGo.GetComponent<Collider>();
                if (col != null) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
                var mr = sGo.GetComponent<MeshRenderer>();
                mr.sharedMaterial = streakMat;
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;

                float ang = (float)(rng.NextDouble() * Math.PI * 2.0);
                float rad = 22f + (float)rng.NextDouble() * 88f;
                float z = -180f + (float)rng.NextDouble() * 380f;
                float len = 1.5f + (float)rng.NextDouble() * 2.0f;
                sGo.transform.localPosition = new Vector3(Mathf.Cos(ang) * rad, Mathf.Sin(ang) * rad * 0.65f, z);
                sGo.transform.localScale = new Vector3(0.11f, 0.11f, len);
                sGo.SetActive(false);
                _transitDustStreaks.Add(sGo.transform);
            }
            ActiveTransitDustStreakCount = 0;
        }

        private void SyncTransitCelestialBodies()
        {
            bool inTransit = IsInOrbitalCruiseMode || IsDepartureSequenceActive;
            // Between two places on one body only the ball ahead is seen: two of them would be the same body twice. While she
            // leaves, the camera looks back at this one, so it goes off after that. Only the drawing goes off, since the
            // station that the ship left still goes by this ball.
            bool oneBody = inTransit && _origin.Body.Length > 0 && _origin.Body == _destination.Body;
            foreach (var part in _originBodyRenderers) part.enabled = !oneBody || IsDepartureSequenceActive;
            ShowBody(_originBodyRenderers, ref _originBodyShown, inTransit ? _origin.Body : _destination.Body);
            if (!inTransit)
            {
                if (_ceresBody != null)
                {
                    _ceresBody.gameObject.SetActive(true);
                    _ceresBody.position = OrbitalStageOrigin + new Vector3(160f, -55f, 340f);
                    _ceresBody.localScale = _originBodyBaseScale;
                }
                if (_destinationBody != null)
                    _destinationBody.gameObject.SetActive(false);
                HideTransitDustStreaks();
                return;
            }

            float p = Mathf.Clamp01(_transitProgress01);
            if (_ceresBody != null)
            {
                bool showOrigin = p < 0.68f;
                _ceresBody.gameObject.SetActive(showOrigin);
                if (showOrigin)
                {
                    float departT = Mathf.Clamp01(p / 0.68f);
                    _ceresBody.position = OrbitalStageOrigin + new Vector3(
                        Mathf.Lerp(-135f, -420f, departT),
                        Mathf.Lerp(-38f, -105f, departT),
                        Mathf.Lerp(-230f, -1480f, departT));
                    _ceresBody.localScale = _originBodyBaseScale * Mathf.Lerp(0.95f, 0.16f, departT);
                }
            }

            if (_destinationBody != null)
            {
                _destinationBody.gameObject.SetActive(true);
                float approachEase = p * p * 0.60f + p * 0.40f;
                _destinationBody.position = OrbitalStageOrigin + new Vector3(
                    Mathf.Lerp(320f, 155f, p),
                    Mathf.Lerp(78f, -38f, p),
                    Mathf.Lerp(oneBody ? 700f : 1580f, 330f, p));
                _destinationBody.localScale = Vector3.one * Mathf.Lerp(oneBody ? 110f : 26f, 146f, approachEase);
                ShowBody(_destinationBodyRenderers, ref _destinationBodyShown, _destination.Body);
            }
        }

        private void HideTransitDustStreaks()
        {
            foreach (var streak in _transitDustStreaks)
                if (streak != null) streak.gameObject.SetActive(false);
            ActiveTransitDustStreakCount = 0;
        }

        /// <summary>The dust passes only while the ship leaves the station. In cruise it looked like a warp drive.</summary>
        private void StepTransitDustStreaks(float dt, float speedMul)
        {
            int active = 0;
            float baseSpeed = 88f * Mathf.Clamp(speedMul, 0.15f, 1.8f);
            for (int i = 0; i < _transitDustStreaks.Count; i++)
            {
                var st = _transitDustStreaks[i];
                if (st == null) continue;
                if (!st.gameObject.activeSelf)
                    st.gameObject.SetActive(true);
                Vector3 lp = st.localPosition;
                lp.z -= dt * baseSpeed * (0.75f + (i % 5) * 0.18f);
                if (lp.z < -180f)
                    lp.z = 200f;
                st.localPosition = lp;
                active++;
            }
            ActiveTransitDustStreakCount = active;
        }

        /// <summary>
        /// The view of a passage, or its end. At the end `destinationPort` is the port that the ship came to, and empty for a
        /// ship that left the lane: she keeps the body that she had behind her.
        /// </summary>
        public void SetOrbitalTransitCruise(bool underWay, string destinationPort, float progress01, string originPort = null, TacSimFlight flight = null)
        {
            _flight = flight;
            if (!underWay)
            {
                IsDepartureSequenceActive = false;
                IsInOrbitalCruiseMode = false;
                IsDestinationApproachActive = false;
                CurrentOrbitalBurnPhase = OrbitalBurnPhase.Idle;
                CurrentOrbitalShipYawDeg = 0f;
                DeparturePhaseProgress01 = 0f;
                _departureElapsedSec = 0f;
                _transitProgress01 = 0f;
                _origin = PassageEnd.Nowhere;
                _destination = _destination.Named((destinationPort ?? string.Empty).Trim());
                if (_departureStationAnchor != null) _departureStationAnchor.gameObject.SetActive(false);
                if (_originStationLight != null) _originStationLight.gameObject.SetActive(false);
                if (_approachStationAnchor != null) _approachStationAnchor.gameObject.SetActive(false);
                if (_transitDestBeacon != null) _transitDestBeacon.gameObject.SetActive(false);
                if (PlayerShipTransform != null)
                {
                    PlayerShipTransform.position = OrbitalStageOrigin;
                    PlayerShipTransform.rotation = Quaternion.identity;
                }
                SyncTransitCelestialBodies();
                UpdateDrivePlume();
                return;
            }

            if (!string.IsNullOrWhiteSpace(destinationPort))
                _destination = _destination.Named(destinationPort.Trim());
            if (!string.IsNullOrWhiteSpace(originPort))
                _origin = _origin.Named(originPort.Trim());
            // The feed can name the port after the ship has left it.
            if (IsDepartureSequenceActive && _departureStationAnchor != null)
                _departureStationAnchor.gameObject.SetActive(_origin.HasStation);
            _transitProgress01 = Mathf.Clamp01(progress01);
            IsInOrbitalCruiseMode = true;
            ComputeFlipBurnTelemetry(IsDepartureSequenceActive, _transitProgress01, out var phase, out float yawDeg, out _, _flight);
            CurrentOrbitalBurnPhase = phase;
            CurrentOrbitalShipYawDeg = yawDeg;
            if (PlayerShipTransform != null)
                PlayerShipTransform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            IsDestinationApproachActive = phase == OrbitalBurnPhase.FinalApproach;
            SyncDestinationApproachStationPose();
            SyncTransitBeacon();
            SyncTransitCelestialBodies();
            SyncOriginStation(0f);
            UpdateDrivePlume();
        }

        /// <summary>
        /// The station of the destination grows out of a point far ahead, and glides to the bow on the final approach. A mining
        /// site has none.
        /// </summary>
        private void SyncDestinationApproachStationPose()
        {
            if (_approachStationAnchor == null) return;
            bool shown = _destination.HasStation && !IsDepartureSequenceActive && _transitProgress01 >= StationInSightProgress01;
            _approachStationAnchor.gameObject.SetActive(shown);
            if (!shown) return;
            float grown = Mathf.InverseLerp(StationInSightProgress01, FinalApproachStartProgress01, _transitProgress01);
            _approachStationAnchor.localScale = Vector3.one * Mathf.Pow(StationSmallestScale, 1f - grown);
            float t = Mathf.InverseLerp(FinalApproachStartProgress01, 1f, _transitProgress01);
            float ease = 1f - (1f - t) * (1f - t);
            _approachStationAnchor.position = OrbitalStageOrigin + new Vector3(
                Mathf.Lerp(45f, 16f, ease),
                Mathf.Lerp(14f, 2f, ease),
                Mathf.Lerp(340f, 38f, ease));
        }

        public void StepDepartureAndCruise(float dt)
        {
            if (dt <= 0f) return;
            _cruisePulseClock += dt;

            if (IsDepartureSequenceActive)
            {
                _departureElapsedSec += dt;
                DeparturePhaseProgress01 = Mathf.Clamp01(_departureElapsedSec / DepartureClearDurationSec);
                float p = DeparturePhaseProgress01;
                float ease = p * p * (1.25f - 0.25f * p);

                if (_departureStationAnchor != null && _departureStationAnchor.gameObject.activeSelf)
                {
                    _departureStationAnchor.position = OrbitalStageOrigin + new Vector3(
                        Mathf.Lerp(-24f, DepartureEndOffset.x, ease),
                        Mathf.Lerp(-3f, DepartureEndOffset.y, ease),
                        Mathf.Lerp(-14f, DepartureEndOffset.z, ease));
                }
                if (_departureStationRing != null)
                {
                    _departureStationRing.Rotate(Vector3.forward, dt * 11f, UnityEngine.Space.Self);
                }
                if (PlayerShipTransform != null)
                {
                    float vib = (1f - p * 0.65f) * 0.08f;
                    PlayerShipTransform.position = OrbitalStageOrigin + new Vector3(
                        Mathf.Sin(_cruisePulseClock * 21f) * vib,
                        Mathf.Cos(_cruisePulseClock * 17f) * vib,
                        0f);
                }
                bool depAllowPlume = !IsHullWrecked && !IsDockingActive;
                if (_mainDrivePlume != null)
                {
                    _mainDrivePlume.gameObject.SetActive(depAllowPlume);
                    if (depAllowPlume)
                    {
                        float pulse = 0.92f + 0.14f * Mathf.Sin(_cruisePulseClock * 18f);
                        _mainDrivePlume.localScale = new Vector3(1.9f * pulse, (4.2f + p * 2.1f) * pulse, 1.9f * pulse);
                    }
                }
                if (_particlePlumeInstance != null)
                {
                    _particlePlumeInstance.gameObject.SetActive(depAllowPlume);
                    if (depAllowPlume)
                        _particlePlumeInstance.localScale = Vector3.one * (1.15f + p * 0.35f);
                }
                SyncTransitCelestialBodies();
                StepTransitDustStreaks(dt, 0.55f + p * 0.75f);

                if (DeparturePhaseProgress01 >= 1f)
                {
                    IsDepartureSequenceActive = false;
                    HideTransitDustStreaks();
                    if (PlayerShipTransform != null) PlayerShipTransform.position = OrbitalStageOrigin;
                    IsDestinationApproachActive = _transitProgress01 >= FinalApproachStartProgress01;
                    SyncDestinationApproachStationPose();
                    SyncTransitBeacon();
                    SyncTransitCelestialBodies();
                    UpdateDrivePlume();
                    if (_origin.HasStation) OnStationClearedLineOfSight?.Invoke(TransitDestinationLabel);
                }
            }
            else if (IsInOrbitalCruiseMode)
            {
                ComputeFlipBurnTelemetry(false, _transitProgress01, out var phase, out float yawDeg, out float plumeScaleMul, _flight);
                CurrentOrbitalBurnPhase = phase;
                CurrentOrbitalShipYawDeg = yawDeg;
                IsDestinationApproachActive = phase == OrbitalBurnPhase.FinalApproach;
                if (PlayerShipTransform != null)
                    PlayerShipTransform.rotation = Quaternion.Euler(0f, yawDeg, 0f);

                bool approaching = IsDestinationApproachActive;
                SyncDestinationApproachStationPose();
                if (_approachStationRing != null)
                    _approachStationRing.Rotate(Vector3.forward, -dt * 9.5f, UnityEngine.Space.Self);

                // Keep a living brachistochrone torch burn (throttled through midpoint flip, softened on approach; suppressed when wrecked or docking)
                bool cruiseAllowPlume = !IsHullWrecked && !IsDockingActive && phase != OrbitalBurnPhase.Coast;
                float pulseAmp = phase == OrbitalBurnPhase.FlipTurnover ? 0.03f : 0.08f;
                if (_mainDrivePlume != null)
                {
                    _mainDrivePlume.gameObject.SetActive(cruiseAllowPlume);
                    if (cruiseAllowPlume)
                    {
                        float pulse = Mathf.Max(0.15f, (0.94f + pulseAmp * Mathf.Sin(_cruisePulseClock * 4.5f)) * plumeScaleMul);
                        _mainDrivePlume.localScale = new Vector3(1.55f * pulse, 3.1f * pulse, 1.55f * pulse);
                    }
                }
                if (_particlePlumeInstance != null)
                {
                    _particlePlumeInstance.gameObject.SetActive(cruiseAllowPlume);
                    if (cruiseAllowPlume)
                        _particlePlumeInstance.localScale = Vector3.one * (0.82f * plumeScaleMul);
                }
                float rockSpeedMul = approaching ? 0.35f : 1.0f;
                SyncTransitCelestialBodies();
                SyncOriginStation(dt);
                if (_departureStationRing != null)
                    _departureStationRing.Rotate(Vector3.forward, dt * 11f, UnityEngine.Space.Self);
                for (int i = 0; i < _sceneryRocks.Count; i++)
                {
                    var rk = _sceneryRocks[i];
                    if (rk == null) continue;
                    Vector3 pos = rk.position;
                    pos.z -= dt * (18f + (i % 3) * 6.5f) * rockSpeedMul;
                    if (pos.z < OrbitalStageOrigin.z - 220f)
                        pos.z = OrbitalStageOrigin.z + 240f;
                    rk.position = pos;
                    rk.Rotate(Vector3.up, dt * (3f + (i % 4)), UnityEngine.Space.Self);
                }
                if (PlayerShipTransform != null && ActiveDockingSession == null)
                {
                    float swayY = Mathf.Sin(_cruisePulseClock * 0.55f) * (approaching ? 0.16f : 0.32f);
                    PlayerShipTransform.position = OrbitalStageOrigin + new Vector3(0f, swayY, 0f);
                }
            }
        }

        private void BuildLockAspectIndicator()
        {
            var root = new GameObject("LockedAspectIndicator");
            root.transform.SetParent(transform, false);
            _lockAspectIndicator = root.transform;

            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "AspectBaseRing";
            ring.transform.SetParent(_lockAspectIndicator, false);
            ring.transform.localScale = new Vector3(26f, 0.12f, 26f);
            var rc = ring.GetComponent<Collider>();
            if (rc != null) { if (Application.isPlaying) Destroy(rc); else DestroyImmediate(rc); }
            ring.GetComponent<MeshRenderer>().sharedMaterial =
                UrpMaterialFactory.GetHologramUnlit("LockAspectRing", new Color(1.0f, 0.62f, 0.18f, 0.24f));

            var sector = GameObject.CreatePrimitive(PrimitiveType.Cube);
            sector.name = "StrikeBandArc";
            sector.transform.SetParent(_lockAspectIndicator, false);
            sector.transform.localPosition = new Vector3(0f, 0.35f, 12.5f);
            sector.transform.localScale = new Vector3(9.5f, 1.4f, 1.6f);
            var sc = sector.GetComponent<Collider>();
            if (sc != null) { if (Application.isPlaying) Destroy(sc); else DestroyImmediate(sc); }
            sector.GetComponent<MeshRenderer>().sharedMaterial =
                UrpMaterialFactory.GetEmissive("StrikeBandGlow", new Color(1.0f, 0.36f, 0.22f), new Color(1.0f, 0.45f, 0.25f) * 2.4f);
            _lockAspectSectorPlate = sector.transform;

            var bbGo = new GameObject("AspectCallout");
            bbGo.transform.SetParent(_lockAspectIndicator, false);
            bbGo.transform.localPosition = new Vector3(0f, 12.8f, 0f);
            var bb = bbGo.AddComponent<WorldBillboard>();
            var txtGo = new GameObject("Label");
            txtGo.transform.SetParent(bbGo.transform, false);
            _lockAspectLabel = txtGo.AddComponent<TextMeshPro>();
            _lockAspectLabel.richText = false;
            _lockAspectLabel.fontSize = 14f;
            _lockAspectLabel.color = new Color(1.0f, 0.78f, 0.36f);
            _lockAspectLabel.alignment = TextAlignmentOptions.Center;
            _lockAspectLabel.textWrappingMode = TextWrappingModes.NoWrap;
            _lockAspectLabel.rectTransform.sizeDelta = new Vector2(60f, 6f);
            bb.NameplateText = _lockAspectLabel;

            _lockAspectIndicator.gameObject.SetActive(false);
            BuildOrbitalTacticalGrid();
        }

        private void BuildOrbitalTacticalGrid()
        {
            _dropLinePool.Clear();
            ActiveDropLineCount = 0;
            ActiveTorpedoDropLineCount = 0;

            _tacticalGridRoot = new GameObject("OrbitalTacticalHoloGrid");
            _tacticalGridRoot.transform.SetParent(transform, false);
            _tacticalGridRoot.transform.position = OrbitalStageOrigin;

            Material ringMat = UrpMaterialFactory.GetHologramUnlit("OrbitalTacRingMat", new Color(0.18f, 0.72f, 0.88f, 0.28f));
            float[] ringRadii = { 36f, 82f, 148f };
            const int Segments = 48;
            for (int r = 0; r < ringRadii.Length; r++)
            {
                var rGo = new GameObject($"TacRing_{r}");
                rGo.transform.SetParent(_tacticalGridRoot.transform, false);
                var lr = rGo.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.loop = true;
                lr.startWidth = 0.28f;
                lr.endWidth = 0.28f;
                lr.sharedMaterial = ringMat;
                lr.positionCount = Segments;
                float rad = ringRadii[r];
                for (int s = 0; s < Segments; s++)
                {
                    float ang = (s / (float)Segments) * Mathf.PI * 2f;
                    lr.SetPosition(s, OrbitalStageOrigin + new Vector3(Mathf.Cos(ang) * rad, TacticalPlaneOffsetY, Mathf.Sin(ang) * rad));
                }
            }

            Material axisMat = UrpMaterialFactory.GetHologramUnlit("OrbitalTacAxisMat", new Color(0.20f, 0.64f, 0.78f, 0.20f));
            CreateTacGridAxis(_tacticalGridRoot.transform, "AxisNS",
                OrbitalStageOrigin + new Vector3(0f, TacticalPlaneOffsetY, -152f),
                OrbitalStageOrigin + new Vector3(0f, TacticalPlaneOffsetY, 152f), axisMat);
            CreateTacGridAxis(_tacticalGridRoot.transform, "AxisEW",
                OrbitalStageOrigin + new Vector3(-152f, TacticalPlaneOffsetY, 0f),
                OrbitalStageOrigin + new Vector3(152f, TacticalPlaneOffsetY, 0f), axisMat);

            var hdgGo = new GameObject("OwnshipHeadingVector");
            hdgGo.transform.SetParent(_tacticalGridRoot.transform, false);
            _headingVectorLine = hdgGo.AddComponent<LineRenderer>();
            _headingVectorLine.useWorldSpace = true;
            _headingVectorLine.positionCount = 2;
            _headingVectorLine.startWidth = 0.42f;
            _headingVectorLine.endWidth = 0.14f;
            _headingVectorLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("OwnHeadingMat", new Color(0.28f, 0.96f, 1.0f, 0.78f));

            var velGo = new GameObject("OwnshipVelocityVector");
            velGo.transform.SetParent(_tacticalGridRoot.transform, false);
            _velocityVectorLine = velGo.AddComponent<LineRenderer>();
            _velocityVectorLine.useWorldSpace = true;
            _velocityVectorLine.positionCount = 2;
            _velocityVectorLine.startWidth = 0.34f;
            _velocityVectorLine.endWidth = 0.16f;
            _velocityVectorLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("OwnVelocityMat", new Color(0.32f, 1.0f, 0.56f, 0.85f));
            _velocityVectorLine.enabled = false;

            var tipGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            tipGo.name = "VelocityProgradeTip";
            tipGo.transform.SetParent(_tacticalGridRoot.transform, false);
            tipGo.transform.localScale = Vector3.one * 1.15f;
            var tipCol = tipGo.GetComponent<Collider>();
            if (tipCol != null) { if (Application.isPlaying) Destroy(tipCol); else DestroyImmediate(tipCol); }
            tipGo.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetEmissive("ProgradeTipGlow", new Color(0.26f, 1.0f, 0.55f), new Color(0.35f, 1.0f, 0.65f) * 2.2f);
            tipGo.SetActive(false);
            _velocityProgradeTip = tipGo.transform;

            var burnGo = new GameObject("OwnshipBurnVector");
            burnGo.transform.SetParent(_tacticalGridRoot.transform, false);
            _burnVectorLine = burnGo.AddComponent<LineRenderer>();
            _burnVectorLine.useWorldSpace = true;
            _burnVectorLine.positionCount = 2;
            _burnVectorLine.startWidth = 0.36f;
            _burnVectorLine.endWidth = 0.16f;
            _burnVectorLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("OwnBurnMat", new Color(1.0f, 0.56f, 0.22f, 0.90f));
            _burnVectorLine.enabled = false;

            var bTipGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            bTipGo.name = "BurnVectorTip";
            bTipGo.transform.SetParent(_tacticalGridRoot.transform, false);
            bTipGo.transform.localScale = Vector3.one * 1.15f;
            var bTipCol = bTipGo.GetComponent<Collider>();
            if (bTipCol != null) { if (Application.isPlaying) Destroy(bTipCol); else DestroyImmediate(bTipCol); }
            bTipGo.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetEmissive("BurnTipGlow", new Color(1.0f, 0.58f, 0.22f), new Color(1.0f, 0.68f, 0.32f) * 2.2f);
            bTipGo.SetActive(false);
            _burnVectorTip = bTipGo.transform;

            var rockScanGo = new GameObject("AsteroidSpectralScannerHalo");
            rockScanGo.transform.SetParent(_tacticalGridRoot.transform, false);
            var outerRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            outerRing.name = "ScannerOuterRing";
            outerRing.transform.SetParent(rockScanGo.transform, false);
            outerRing.transform.localScale = new Vector3(16.5f, 0.08f, 16.5f);
            var oc = outerRing.GetComponent<Collider>();
            if (oc != null) { if (Application.isPlaying) Destroy(oc); else DestroyImmediate(oc); }
            _rockScannerOuterRenderer = outerRing.GetComponent<MeshRenderer>();
            _rockScannerOuterRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("RockScanCyan", new Color(0.24f, 0.92f, 1.0f, 0.24f));

            var innerRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            innerRing.name = "ScannerInnerBand";
            innerRing.transform.SetParent(rockScanGo.transform, false);
            innerRing.transform.localScale = new Vector3(12.2f, 0.16f, 12.2f);
            var ic = innerRing.GetComponent<Collider>();
            if (ic != null) { if (Application.isPlaying) Destroy(ic); else DestroyImmediate(ic); }
            _rockScannerInnerRenderer = innerRing.GetComponent<MeshRenderer>();
            _rockScannerInnerRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("RockScanBandCyan", new Color(0.35f, 1.0f, 0.88f, 0.36f));
            rockScanGo.SetActive(false);
            _rockScannerRing = rockScanGo.transform;

            var tetherGo = new GameObject("TargetLockTether");
            tetherGo.transform.SetParent(_tacticalGridRoot.transform, false);
            _lockTetherLine = tetherGo.AddComponent<LineRenderer>();
            _lockTetherLine.useWorldSpace = true;
            _lockTetherLine.positionCount = 2;
            _lockTetherLine.startWidth = 0.30f;
            _lockTetherLine.endWidth = 0.22f;
            _lockTetherLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("LockTetherMat", new Color(1.0f, 0.40f, 0.24f, 0.75f));
            _lockTetherLine.enabled = false;

            var leadLineGo = new GameObject("BallisticLeadVector");
            leadLineGo.transform.SetParent(_tacticalGridRoot.transform, false);
            _ballisticLeadLine = leadLineGo.AddComponent<LineRenderer>();
            _ballisticLeadLine.useWorldSpace = true;
            _ballisticLeadLine.positionCount = 2;
            _ballisticLeadLine.startWidth = 0.26f;
            _ballisticLeadLine.endWidth = 0.20f;
            _ballisticLeadLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("BallisticLeadLineMat", new Color(0.45f, 0.96f, 0.72f, 0.90f));
            _ballisticLeadLine.enabled = false;

            var leadPipGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            leadPipGo.name = "BallisticLeadPip";
            leadPipGo.transform.SetParent(_tacticalGridRoot.transform, false);
            leadPipGo.transform.localScale = Vector3.one * 2.2f;
            var leadCol = leadPipGo.GetComponent<Collider>();
            if (leadCol != null) { if (Application.isPlaying) Destroy(leadCol); else DestroyImmediate(leadCol); }
            leadPipGo.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetEmissive("BallisticLeadPipGlow", new Color(0.98f, 0.86f, 0.24f), new Color(1.0f, 0.90f, 0.35f) * 2.4f);
            leadPipGo.SetActive(false);
            _ballisticLeadPip = leadPipGo.transform;

            Material dropMat = UrpMaterialFactory.GetHologramUnlit("ContactDropLineMat", new Color(0.32f, 0.85f, 0.98f, 0.38f));
            for (int i = 0; i < MaxDropLines; i++)
            {
                var dGo = new GameObject($"ContactDropLine_{i}");
                dGo.transform.SetParent(_tacticalGridRoot.transform, false);
                var dlr = dGo.AddComponent<LineRenderer>();
                dlr.useWorldSpace = true;
                dlr.positionCount = 2;
                dlr.startWidth = 0.22f;
                dlr.endWidth = 0.16f;
                dlr.sharedMaterial = dropMat;
                dlr.enabled = false;
                _dropLinePool.Add(dlr);
            }

            SyncOrbitalTacticalVisuals();
        }

        private static void CreateTacGridAxis(Transform parent, string name, Vector3 a, Vector3 b, Material mat)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.positionCount = 2;
            lr.startWidth = 0.20f;
            lr.endWidth = 0.20f;
            lr.sharedMaterial = mat;
            lr.SetPosition(0, a);
            lr.SetPosition(1, b);
        }

        private void SyncOrbitalTacticalVisuals()
        {
            if (_headingVectorLine != null && PlayerShipTransform != null)
            {
                float len = 18f + Mathf.Clamp01(ThrottlePermille / 1000f) * 32f;
                Vector3 fwd = PlayerShipTransform.rotation * Vector3.forward;
                _headingVectorLine.SetPosition(0, PlayerShipTransform.position + fwd * 8f);
                _headingVectorLine.SetPosition(1, PlayerShipTransform.position + fwd * (8f + len));
            }

            if (_velocityVectorLine != null && PlayerShipTransform != null)
            {
                float speedMps = OwnVelocityUnityMps.magnitude;
                if (speedMps > 0.5f)
                {
                    Vector3 vDir = OwnVelocityUnityMps / speedMps;
                    float vLen = Mathf.Clamp(14f + Mathf.Log(1f + speedMps / 15f) * 14f, 14f, 64f);
                    Vector3 vStart = PlayerShipTransform.position + vDir * 7f;
                    Vector3 vEnd = PlayerShipTransform.position + vDir * (7f + vLen);
                    _velocityVectorLine.SetPosition(0, vStart);
                    _velocityVectorLine.SetPosition(1, vEnd);
                    _velocityVectorLine.enabled = true;
                    if (_velocityProgradeTip != null)
                    {
                        _velocityProgradeTip.position = vEnd;
                        if (!_velocityProgradeTip.gameObject.activeSelf) _velocityProgradeTip.gameObject.SetActive(true);
                    }
                }
                else
                {
                    _velocityVectorLine.enabled = false;
                    if (_velocityProgradeTip != null && _velocityProgradeTip.gameObject.activeSelf)
                        _velocityProgradeTip.gameObject.SetActive(false);
                }
            }

            if (_burnVectorLine != null && PlayerShipTransform != null)
            {
                float accelMps2 = OwnAccelUnityMps2.magnitude;
                if (!IsHullWrecked && !IsDockingActive && accelMps2 >= 0.5f)
                {
                    Vector3 aDir = OwnAccelUnityMps2 / accelMps2;
                    float aLen = Mathf.Clamp(12f + Mathf.Log(1f + accelMps2) * 14f, 12f, 54f);
                    Vector3 aStart = PlayerShipTransform.position + aDir * 7f;
                    Vector3 aEnd = PlayerShipTransform.position + aDir * (7f + aLen);
                    _burnVectorLine.SetPosition(0, aStart);
                    _burnVectorLine.SetPosition(1, aEnd);
                    _burnVectorLine.enabled = true;
                    if (_burnVectorTip != null)
                    {
                        _burnVectorTip.position = aEnd;
                        if (!_burnVectorTip.gameObject.activeSelf) _burnVectorTip.gameObject.SetActive(true);
                    }
                }
                else
                {
                    _burnVectorLine.enabled = false;
                    if (_burnVectorTip != null && _burnVectorTip.gameObject.activeSelf)
                        _burnVectorTip.gameObject.SetActive(false);
                }
            }

            if (_rockScannerRing != null)
            {
                string scanRock = !string.IsNullOrEmpty(AuthoritativeMatchedRockId)
                    ? AuthoritativeMatchedRockId
                    : (!string.IsNullOrEmpty(AuthoritativeApproachingRockId) ? AuthoritativeApproachingRockId : SelectedRockId);
                if (!IsHullWrecked && !IsDockingActive && !string.IsNullOrEmpty(scanRock) && _knownRockIds.Contains(scanRock) && TryGetTargetPosition(scanRock, out Vector3 rockPos))
                {
                    _rockScannerRing.position = rockPos;
                    if (!_rockScannerRing.gameObject.activeSelf) _rockScannerRing.gameObject.SetActive(true);
                    bool matched = string.Equals(scanRock, AuthoritativeMatchedRockId, StringComparison.OrdinalIgnoreCase);
                    bool approaching = !matched && string.Equals(scanRock, AuthoritativeApproachingRockId, StringComparison.OrdinalIgnoreCase);
                    if (_rockScannerOuterRenderer != null && _rockScannerInnerRenderer != null)
                    {
                        if (matched)
                        {
                            _rockScannerOuterRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("RockScanMatched", new Color(0.22f, 1.0f, 0.55f, 0.30f));
                            _rockScannerInnerRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("RockScanBandMatched", new Color(0.32f, 1.0f, 0.65f, 0.48f));
                        }
                        else if (approaching)
                        {
                            _rockScannerOuterRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("RockScanApproach", new Color(1.0f, 0.78f, 0.24f, 0.28f));
                            _rockScannerInnerRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("RockScanBandApproach", new Color(1.0f, 0.85f, 0.32f, 0.44f));
                        }
                        else
                        {
                            _rockScannerOuterRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("RockScanCyan", new Color(0.24f, 0.92f, 1.0f, 0.24f));
                            _rockScannerInnerRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("RockScanBandCyan", new Color(0.35f, 1.0f, 0.88f, 0.36f));
                        }
                    }
                }
                else if (_rockScannerRing.gameObject.activeSelf)
                {
                    _rockScannerRing.gameObject.SetActive(false);
                }
            }

            int usedDrops = 0;
            int torpDrops = 0;
            float planeY = OrbitalStageOrigin.y + TacticalPlaneOffsetY;
            Material dropHostileMat = UrpMaterialFactory.GetHologramUnlit("ContactDropHostileMat", new Color(1.0f, 0.36f, 0.32f, 0.52f));
            Material dropFriendlyMat = UrpMaterialFactory.GetHologramUnlit("ContactDropFriendlyMat", new Color(0.28f, 0.92f, 0.68f, 0.46f));
            Material dropRockMat = UrpMaterialFactory.GetHologramUnlit("ContactDropRockMat", new Color(1.0f, 0.80f, 0.30f, 0.44f));
            Material dropNeutralMat = UrpMaterialFactory.GetHologramUnlit("ContactDropLineMat", new Color(0.32f, 0.85f, 0.98f, 0.38f));
            Material dropTorpMat = UrpMaterialFactory.GetHologramUnlit("ContactDropTorpMat", new Color(1.0f, 0.48f, 0.22f, 0.58f));

            foreach (var kv in _namedOrbitalTargets)
            {
                if (usedDrops >= _dropLinePool.Count) break;
                if (kv.Value == null) continue;
                Vector3 p = kv.Value.position;
                var dlr = _dropLinePool[usedDrops++];
                Material chosen = dropNeutralMat;
                if (_knownRockIds.Contains(kv.Key))
                {
                    chosen = dropRockMat;
                }
                else
                {
                    for (int bi = 0; bi < _radarBlips.Count; bi++)
                    {
                        var bl = _radarBlips[bi];
                        if (!bl.IsTorpedo && string.Equals(bl.Id, kv.Key, StringComparison.OrdinalIgnoreCase))
                        {
                            if (bl.IsDerelict || bl.IsFriendly) chosen = dropFriendlyMat;
                            else if (bl.IsLocked || bl.IsHostile) chosen = dropHostileMat;
                            break;
                        }
                    }
                }
                dlr.sharedMaterial = chosen;
                dlr.SetPosition(0, p);
                dlr.SetPosition(1, new Vector3(p.x, planeY, p.z));
                dlr.enabled = true;
            }
            foreach (var kv in _liveTorpedoMarkers)
            {
                if (usedDrops >= _dropLinePool.Count) break;
                if (kv.Value == null) continue;
                Vector3 p = kv.Value.position;
                var dlr = _dropLinePool[usedDrops++];
                dlr.sharedMaterial = dropTorpMat;
                dlr.SetPosition(0, p);
                dlr.SetPosition(1, new Vector3(p.x, planeY, p.z));
                dlr.enabled = true;
                torpDrops++;
            }
            ActiveDropLineCount = usedDrops;
            ActiveTorpedoDropLineCount = torpDrops;
            for (int i = usedDrops; i < _dropLinePool.Count; i++)
                _dropLinePool[i].enabled = false;

            if (_lockTetherLine != null && PlayerShipTransform != null)
            {
                string targetKey = ActiveLock != null && !string.IsNullOrEmpty(ActiveLock.ShipId)
                    ? ActiveLock.ShipId
                    : (!string.IsNullOrEmpty(LockedContactId) ? LockedContactId : SelectedRockId);
                if (!IsHullWrecked && !IsDockingActive && !string.IsNullOrEmpty(targetKey) && TryGetTargetPosition(targetKey, out Vector3 tPos))
                {
                    bool isRock = _knownRockIds.Contains(targetKey);
                    bool isDerelict = false;
                    bool isFriendly = false;
                    bool isNeutral = false;
                    if (!isRock)
                    {
                        for (int bi = 0; bi < _radarBlips.Count; bi++)
                        {
                            if (!_radarBlips[bi].IsRock && !_radarBlips[bi].IsTorpedo &&
                                string.Equals(_radarBlips[bi].Id, targetKey, StringComparison.OrdinalIgnoreCase))
                            {
                                isDerelict = _radarBlips[bi].IsDerelict;
                                isFriendly = _radarBlips[bi].IsFriendly;
                                isNeutral = !isDerelict && !isFriendly && !_radarBlips[bi].IsHostile;
                                break;
                            }
                        }
                    }

                    Color col;
                    if (isRock)
                    {
                        col = new Color(0.95f, 0.78f, 0.25f, 0.72f);
                        LockTetherState = "rock";
                    }
                    else if (isDerelict)
                    {
                        col = new Color(0.22f, 0.90f, 0.72f, 0.80f);
                        LockTetherState = "derelict";
                    }
                    else if (isFriendly)
                    {
                        col = new Color(0.32f, 0.86f, 1.0f, 0.80f);
                        LockTetherState = "friendly";
                    }
                    else if (isNeutral)
                    {
                        col = new Color(0.58f, 0.72f, 0.84f, 0.80f);
                        LockTetherState = "neutral";
                    }
                    else
                    {
                        var sol = TacSimSpaceCombatTactics.EvaluateSpaceEngagementSolution(_fireMounts, hasLock: true, lockId: targetKey);
                        if (sol.Valid && sol.Kind == "weapons_hot")
                        {
                            col = new Color(0.28f, 0.96f, 0.56f, 0.85f);
                            LockTetherState = "weapons_hot";
                        }
                        else if (sol.Valid && (sol.Kind == "cycling" || sol.Kind == "past_reach" || sol.Kind == "thermal_hold" || sol.Kind == "defense_only"))
                        {
                            col = new Color(1.0f, 0.76f, 0.22f, 0.82f);
                            LockTetherState = "caution";
                        }
                        else
                        {
                            col = new Color(1.0f, 0.36f, 0.22f, 0.80f);
                            LockTetherState = "locked";
                        }
                    }
                    _lockTetherLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit($"LockTetherMat_{LockTetherState}", col);
                    _lockTetherLine.startColor = col;
                    _lockTetherLine.endColor = col;
                    _lockTetherLine.SetPosition(0, PlayerShipTransform.position);
                    _lockTetherLine.SetPosition(1, tPos);
                    _lockTetherLine.enabled = true;
                }
                else
                {
                    _lockTetherLine.enabled = false;
                    LockTetherState = string.Empty;
                }
            }

            SyncPdcDefenseRingVisual(0f);

            if (_ballisticLeadLine != null && _ballisticLeadPip != null)
            {
                bool showLead = false;
                int flightMs = BestBallisticFlightMs;
                string lid = !string.IsNullOrEmpty(LockedContactId)
                    ? LockedContactId
                    : (ActiveLock != null ? ActiveLock.ShipId : string.Empty);
                if (!IsHullWrecked && !IsDockingActive && flightMs > 0)
                {
                    for (int i = 0; i < _radarBlips.Count; i++)
                    {
                        var b = _radarBlips[i];
                        if (b.IsRock || b.IsTorpedo || b.IsDerelict || b.IsFriendly || !b.IsHostile) continue;
                        bool isTarget = b.IsLocked || (!string.IsNullOrEmpty(lid) && string.Equals(b.Id, lid, StringComparison.OrdinalIgnoreCase));
                        if (!isTarget) continue;
                        if (TryGetTargetPosition(b.Id, out Vector3 targetPos) &&
                            TacSimSpaceCombatTactics.ComputeBallisticLeadOffsetKm(
                                b.OffsetXKm, b.OffsetYKm, b.OffsetZKm,
                                b.RelVelXKmS, b.RelVelYKmS, b.RelVelZKmS,
                                flightMs,
                                out double leadXKm, out double leadYKm, out double leadZKm))
                        {
                            double distKm = Math.Sqrt(leadXKm * leadXKm + leadYKm * leadYKm + leadZKm * leadZKm);
                            float stageR = distKm > 1e-4 ? Mathf.Clamp(22f + (float)(Math.Log10(1.0 + distKm) * 58.0), 22f, 220f) : 48f;
                            Vector3 leadDir = distKm > 1e-4
                                ? new Vector3((float)(leadYKm / distKm), (float)(leadZKm / distKm), (float)(leadXKm / distKm))
                                : Vector3.forward;
                            Vector3 leadPos = OrbitalStageOrigin + leadDir * stageR;
                            _ballisticLeadLine.SetPosition(0, targetPos);
                            _ballisticLeadLine.SetPosition(1, leadPos);
                            _ballisticLeadLine.enabled = true;
                            _ballisticLeadPip.position = leadPos;
                            if (!_ballisticLeadPip.gameObject.activeSelf) _ballisticLeadPip.gameObject.SetActive(true);
                            showLead = true;
                        }
                        break;
                    }
                }
                if (!showLead)
                {
                    _ballisticLeadLine.enabled = false;
                    if (_ballisticLeadPip.gameObject.activeSelf) _ballisticLeadPip.gameObject.SetActive(false);
                }
            }
        }

        private void SyncPdcDefenseRingVisual(float deltaTime)
        {
            if (_pdcDefenseRing == null) return;
            if (IsHullWrecked || IsDockingActive)
            {
                if (_pdcDefenseRing.enabled) _pdcDefenseRing.enabled = false;
                _pdcDefenseRing.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("PdcDefenseRingMat", new Color(0.28f, 0.88f, 1.0f, 0.72f));
                return;
            }
            bool flash = Time.time <= _pdcFlashExpireTime;
            bool intrusion = !IsDockingActive && IncomingTorpedoesInPdcRange > 0;
            bool pdcEnvelopeActive = PdcRangeKm > 0.05 && string.Equals(PdcModeLabel, "AUTO", StringComparison.OrdinalIgnoreCase);
            bool showPdc = flash || intrusion || HasDefenseLaserActive || LiveTorpedoCount > 0 || pdcEnvelopeActive;
            if (_pdcDefenseRing.enabled != showPdc)
                _pdcDefenseRing.enabled = showPdc;
            if (!showPdc) return;

            if (PlayerShipTransform != null)
                _pdcDefenseRing.transform.position = PlayerShipTransform.position;
            float targetScale = PdcRangeKm > 0.05
                ? Mathf.Clamp((float)(PdcRangeKm / Math.Max(1.0, RadarRangeKm)) * 8.5f, 0.75f, 2.4f)
                : 1f;
            _pdcDefenseRing.transform.localScale = new Vector3(targetScale, 1f, targetScale);
            _pdcDefenseRing.sharedMaterial = intrusion
                ? UrpMaterialFactory.GetHologramUnlit("PdcDefenseRingAlertMat", new Color(1.0f, 0.26f, 0.24f, 0.92f))
                : UrpMaterialFactory.GetHologramUnlit("PdcDefenseRingMat", new Color(0.28f, 0.88f, 1.0f, 0.72f));
            if (deltaTime > 0f)
                _pdcDefenseRing.transform.Rotate(0f, (flash || intrusion ? 95f : 26f) * deltaTime, 0f, UnityEngine.Space.Self);
            float w = (flash || intrusion) ? 0.44f : (0.18f + 0.08f * Mathf.Sin(Time.time * 5f));
            _pdcDefenseRing.startWidth = w;
            _pdcDefenseRing.endWidth = w;
        }

        /// <summary>
        /// Clears all session-scoped orbital contacts, locks, weapons VFX, and active docking state on disconnect/re-login.
        /// </summary>
        public void ResetSessionState()
        {
            StopDockingSession();
            StopMiningLaser();
            ToggleDroneSortie(false);
            SetOrbitalTransitCruise(false, string.Empty, 0f);
            _origin = PassageEnd.Nowhere;
            _destination = PassageEnd.Nowhere;
            ShowBody(_originBodyRenderers, ref _originBodyShown, "ceres");
            GuidanceAssistEnabled = false;
            KeyboardSuspended = false;
            ShipYawDeg = 0f;
            ShipPitchDeg = 0f;
            ShipRollDeg = 0f;
            HasShipSpeed = false;
            ShipSpeedMps = 0f;
            HasProgradeVector = false;
            ProgradeBearingDeg = 0f;
            ProgradePitchDeg = 0f;
            ThrottlePermille = 0f;
            ClearHullState();
            HasAuthoritativeFireBlock = false;
            HeatPermille = 0;
            HasDeltaV = false;
            DeltaVMps = 0;
            HasPropellantKg = false;
            PropellantKg = 0;
            HasDecoysRemaining = false;
            DecoysRemaining = 0;
            ActiveDecoyMs = 0;
            _activeSubsystemCrits.Clear();
            ClearBubbleAndPicketState();
            PdcModeLabel = string.Empty;
            PdcRangeKm = 0.0;
            MinTorpedoTtiSeconds = -1;
            IncomingTorpedoCount = 0;
            IncomingTorpedoesInPdcRange = 0;
            NearestIncomingTorpedoKm = -1.0;
            _prevInPdcTorpedoCount = 0;
            _wasSpaceVitalsCritical = false;
            OutboundTorpedoCount = 0;
            MinOutboundTorpedoTtiSeconds = -1;
            EmconPosture = "standard";
            ActiveSiteId = string.Empty;
            BubbleTitle = string.Empty;
            ShipCallsign = string.Empty;
            _canopyBodies.Clear();
            SelectedRockId = string.Empty;
            LockedContactId = string.Empty;
            LockTetherState = string.Empty;
            OwnShipHolotankId = string.Empty;
            _radarBlips.Clear();
            RadarRangeKm = 1000.0;
            ActiveLock = null;
            _fireMounts.Clear();
            HasClusterMiningTelemetry = false;
            AuthoritativeMiningClusterId = string.Empty;
            AuthoritativeMiningClusterLabel = string.Empty;
            AuthoritativeMiningZone = string.Empty;
            HasAuthoritativeProspectorFlag = false;
            AuthoritativeIsProspector = false;
            AuthoritativeMaxDrones = 0;
            AuthoritativeFreeDroneSlots = 0;
            AuthoritativeFrontierBloomHeat = 0;
            MiningBloomPermille = -1;
            AuthoritativeMiningHoldCapacityTonnes = 0;
            AuthoritativeMatchedRockId = string.Empty;
            AuthoritativeApproachingRockId = string.Empty;
            AuthoritativeMiningLaserRockId = string.Empty;
            AuthoritativeActiveDroneCount = 0;
            AuthoritativeLaserFamily = string.Empty;
            AuthoritativeLaserYieldTonnes = 0;
            AuthoritativeLaserStartedIc = 0;
            AuthoritativeLaserDueIc = 0;
            _authoritativeDroneWing.Clear();
            _lastHolotankBurnPermille = 0f;
            _hasLastCockpitSpeed = false;
            _lastCockpitSpeedMps = 0f;
            OwnVelocityUnityMps = Vector3.zero;
            OwnAccelUnityMps2 = Vector3.zero;
            OwnBurnGLoad = 0f;
            if (_burnVectorLine != null) _burnVectorLine.enabled = false;
            if (_burnVectorTip != null) _burnVectorTip.gameObject.SetActive(false);
            if (_ballisticLeadLine != null) _ballisticLeadLine.enabled = false;
            if (_ballisticLeadPip != null) _ballisticLeadPip.gameObject.SetActive(false);
            _beamExpireTime = 0f;
            if (_activeBeamRenderer != null)
                _activeBeamRenderer.enabled = false;
            if (_activeBeamEndGlow != null)
                _activeBeamEndGlow.gameObject.SetActive(false);
            _pdcFlashExpireTime = 0f;
            if (_pdcDefenseRing != null)
                _pdcDefenseRing.enabled = false;
            _torpProgress = -1f;
            if (_activeTorpedoVisual != null)
                _activeTorpedoVisual.gameObject.SetActive(false);
            _navalImpactExpireTime = 0f;
            LastNavalImpactWasKill = false;
            if (_navalImpactBurst != null)
                _navalImpactBurst.gameObject.SetActive(false);

            if (_contactsContainer != null)
            {
                for (int i = _contactsContainer.childCount - 1; i >= 0; i--)
                {
                    var ch = _contactsContainer.GetChild(i).gameObject;
                    if (Application.isPlaying) Destroy(ch);
                    else DestroyImmediate(ch);
                }
            }
            _namedOrbitalTargets.Clear();
            _targetLabelTexts.Clear();
            _contactVelocityLines.Clear();
            _contactBurnLines.Clear();
            _contactStyleKeys.Clear();
            _liveTorpedoMarkers.Clear();
            _torpedoLabelTexts.Clear();
            _torpedoTrajectoryLines.Clear();
            _knownRockIds.Clear();

            if (PlayerShipTransform != null)
                PlayerShipTransform.rotation = Quaternion.identity;
            UpdateDrivePlume();
            SyncPdcDefenseRingVisual(0f);
            SyncLockedAspectIndicator();
            SyncOrbitalTacticalVisuals();
            OnSpaceTelemetryChanged?.Invoke();
        }

        private bool HasAnyNonRockRadarBlip()
        {
            for (int i = 0; i < _radarBlips.Count; i++)
            {
                if (!_radarBlips[i].IsRock) return true;
            }
            return false;
        }

        /// <summary>
        /// Computes Unity ship rotation matching `crates/tacsim/src/space/bubble.rs:951-991`:
        /// positive `rollDeg` tilts starboard (`+X`) UP toward `+Y` (CCW looking forward along `+Z`).
        /// </summary>
        public static Quaternion ComputePlayerShipRotation(float yawDeg, float pitchDeg, float rollDeg)
        {
            return Quaternion.Euler(-pitchDeg, yawDeg, rollDeg);
        }

        public static Quaternion ComputeContactRotation(JsonNode c, Vector3 contactStagePos, Vector3 observerStagePos)
        {
            if (c != null && c.IsObject)
            {
                if (c.ContainsKey("yaw_deg") || c.ContainsKey("pitch_deg") || c.ContainsKey("roll_deg"))
                {
                    return ComputePlayerShipRotation(
                        c.Float("yaw_deg", 0f),
                        c.Float("pitch_deg", 0f),
                        c.Float("roll_deg", 0f));
                }

                if (c.ContainsKey("vx_kms") || c.ContainsKey("vy_kms") || c.ContainsKey("vz_kms"))
                {
                    // Same bubble -> Unity axis mapping as ComputeRelativeStageOffset: +x->+Z, +y->+X, +z->+Y
                    Vector3 velUnity = new Vector3(
                        c.Float("vy_kms", 0f),
                        c.Float("vz_kms", 0f),
                        c.Float("vx_kms", 0f));
                    if (velUnity.sqrMagnitude > 1e-8f)
                        return Quaternion.LookRotation(velUnity.normalized, Vector3.up);
                }
            }

            Vector3 towardObserver = observerStagePos - contactStagePos;
            if (towardObserver.sqrMagnitude > 1e-4f)
                return Quaternion.LookRotation(towardObserver.normalized, Vector3.up);
            return Quaternion.Euler(0f, 180f, 0f);
        }

        /// <summary>
        /// Reconciles 3D orbital contacts, live torpedoes, and asteroid cluster rocks strictly from authoritative
        /// `space.holotank` JSON (`x_km`/`y_km`/`z_km`, filtering `you: true` as the observer's own hull reference origin).
        /// Reuses existing GameObjects by ID to avoid per-frame destroy/create churn.
        /// </summary>
        public void ApplyHolotankFeed(JsonNode holotank)
        {
            if (holotank == null || !holotank.IsObject || _contactsContainer == null)
                return;
            // Review B-195: Clear stale tactical contacts/blips/title when server sends `refused: true`.
            if (holotank.Bool("refused", false))
            {
                HasAuthoritativeFireBlock = false;
                _knownRockIds.Clear();
                OwnShipHolotankId = string.Empty;
                _radarBlips.Clear();
                BubbleTitle = string.Empty;
                PdcRangeKm = 0.0;
                MinTorpedoTtiSeconds = -1;
                IncomingTorpedoCount = 0;
                IncomingTorpedoesInPdcRange = 0;
                NearestIncomingTorpedoKm = -1.0;
                OutboundTorpedoCount = 0;
                MinOutboundTorpedoTtiSeconds = -1;
                for (int i = _contactsContainer.childCount - 1; i >= 0; i--)
                {
                    var ch = _contactsContainer.GetChild(i).gameObject;
                    if (Application.isPlaying) Destroy(ch);
                    else DestroyImmediate(ch);
                }
                _namedOrbitalTargets.Clear();
                _targetLabelTexts.Clear();
                _contactVelocityLines.Clear();
                _contactBurnLines.Clear();
                _contactStyleKeys.Clear();
                _liveTorpedoMarkers.Clear();
                _torpedoLabelTexts.Clear();
                _torpedoTrajectoryLines.Clear();
                SyncPdcDefenseRingVisual(0f);
                SyncLockedAspectIndicator();
                SyncOrbitalTacticalVisuals();
                OnSpaceTelemetryChanged?.Invoke();
                return;
            }

            var seenTargets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var seenTorpedoes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            _knownRockIds.Clear();
            OwnShipHolotankId = string.Empty;
            _radarBlips.Clear();
            RadarRangeKm = Math.Max(1.0, holotank.Double("range_km", 1000.0));
            BubbleTitle = holotank.Str("title", string.Empty).Trim();
            PdcRangeKm = Math.Max(0.0, holotank.Double("pdc_range_km", 0.0));
            MinTorpedoTtiSeconds = -1;
            IncomingTorpedoCount = 0;
            IncomingTorpedoesInPdcRange = 0;
            NearestIncomingTorpedoKm = -1.0;
            OutboundTorpedoCount = 0;
            MinOutboundTorpedoTtiSeconds = -1;

            Material rockMat = UrpMaterialFactory.GetOpaque("AsteroidOre", new Color(0.32f, 0.28f, 0.24f), 0.15f, 0.2f);
            Material veinMat = UrpMaterialFactory.GetEmissive("OreVein", new Color(0.22f, 0.72f, 0.85f), new Color(0.25f, 0.95f, 1.0f) * 1.4f);

            double obsXKm = 0.0;
            double obsYKm = 0.0;
            double obsZKm = 0.0;
            double obsVxKms = 0.0;
            double obsVyKms = 0.0;
            double obsVzKms = 0.0;
            var contactsArr = holotank["contacts"].AsArray() ?? holotank["blips"].AsArray();
            if (contactsArr != null)
            {
                for (int i = 0; i < contactsArr.Count; i++)
                {
                    var c = contactsArr[i];
                    if (c.IsObject && c.Bool("you", false))
                    {
                        OwnShipHolotankId = c.Str("id", string.Empty).Trim();
                        obsXKm = c.Double("x_km", 0.0);
                        obsYKm = c.Double("y_km", 0.0);
                        obsZKm = c.Double("z_km", 0.0);
                        // Bubble velocity -> Unity axis mapping: +x->+Z, +y->+X, +z->+Y (km/s -> m/s)
                        if (c.ContainsKey("vx_kms") || c.ContainsKey("vy_kms") || c.ContainsKey("vz_kms"))
                        {
                            obsVxKms = c.Double("vx_kms", 0.0);
                            obsVyKms = c.Double("vy_kms", 0.0);
                            obsVzKms = c.Double("vz_kms", 0.0);
                            OwnVelocityUnityMps = new Vector3(
                                (float)(obsVyKms * 1000.0),
                                (float)(obsVzKms * 1000.0),
                                (float)(obsVxKms * 1000.0));
                        }
                        double obsAx = c.Double("ax_mps2", 0.0);
                        double obsAy = c.Double("ay_mps2", 0.0);
                        double obsAz = c.Double("az_mps2", 0.0);
                        OwnAccelUnityMps2 = new Vector3((float)obsAy, (float)obsAz, (float)obsAx);
                        float ownAccMag = OwnAccelUnityMps2.magnitude;
                        OwnBurnGLoad = ownAccMag >= 0.5f ? ownAccMag / 9.80665f : 0f;
                        double burnMag = Math.Abs(obsAx) + Math.Abs(obsAy) + Math.Abs(obsAz);
                        _lastHolotankBurnPermille = burnMag > 0.01
                            ? Mathf.Clamp((float)(burnMag * 100.0), 150f, 1000f)
                            : 0f;
                        ThrottlePermille = _lastHolotankBurnPermille;
                        UpdateDrivePlume();
                        break;
                    }
                }
            }

            const int MaxOrbitalRocks = 32;
            const int MaxOrbitalContacts = 64;
            const int MaxLiveTorpedoes = 64;

            var rocksArr = holotank["rocks"].AsArray() ?? holotank["cluster"]?["rocks"].AsArray();
            if (rocksArr != null)
            {
                int rocksSpawned = 0;
                for (int r = 0; r < rocksArr.Count && rocksSpawned < MaxOrbitalRocks; r++)
                {
                    var rk = rocksArr[r];
                    if (!rk.IsObject) continue;
                    string rawRockId = rk.Str("id", rk.Str("letter", string.Empty));
                    if (!MushProtocol.TryValidateSafeCommandToken(rawRockId, out string validRockId)) continue;
                    string rId = validRockId.ToUpperInvariant();
                    string spectral = rk.Str("spectral", rk.Str("label", "Pocket"));
                    string spectralTok = ExtractRockSpectralToken(rk, spectral);
                    Vector3 offset = ComputeRelativeStageOffset(rk, obsXKm, obsYKm, obsZKm, defaultRadius: 48f, index: r);
                    UpsertOreRockTarget(rId, $"ROCK {rId} [{spectral}]", OrbitalStageOrigin + offset, r, rockMat, veinMat);
                    double rdx = rk.Double("x_km", 0.0) - obsXKm;
                    double rdy = rk.Double("y_km", 0.0) - obsYKm;
                    double rdz = rk.Double("z_km", 0.0) - obsZKm;
                    bool rkHasVel = rk.ContainsKey("vx_kms") || rk.ContainsKey("vy_kms") || rk.ContainsKey("vz_kms") ||
                                    Math.Abs(obsVxKms) > 1e-6 || Math.Abs(obsVyKms) > 1e-6 || Math.Abs(obsVzKms) > 1e-6;
                    double rdvx = rkHasVel ? rk.Double("vx_kms", 0.0) - obsVxKms : 0.0;
                    double rdvy = rkHasVel ? rk.Double("vy_kms", 0.0) - obsVyKms : 0.0;
                    double rdvz = rkHasVel ? rk.Double("vz_kms", 0.0) - obsVzKms : 0.0;
                    bool rkHasPinged = rk.ContainsKey("pinged") && !rk["pinged"].IsNull;
                    bool rkPinged = rkHasPinged && rk.Bool("pinged", false);
                    string rkTenureKind = rk.Str("tenure_kind", string.Empty).Trim().ToLowerInvariant();
                    string rkTenureHolder = rk.Str("tenure_holder", string.Empty).Trim();
                    bool rkContestable = rk.Bool("contestable", false);
                    _radarBlips.Add(new OrbitalRadarBlip(rId, $"ROCK {rId}", rdx, rdy, Math.Sqrt(rdx * rdx + rdy * rdy + rdz * rdz), isRock: true, isHostile: false, isFriendly: false, isTorpedo: false, isLocked: string.Equals(SelectedRockId, rId, StringComparison.OrdinalIgnoreCase), relVelXKmS: rdvx, relVelYKmS: rdvy, offsetZKm: rdz, spectralClass: spectralTok, relVelZKmS: rdvz, hasPinged: rkHasPinged, pinged: rkPinged, tenureKind: rkTenureKind, tenureHolder: rkTenureHolder, contestable: rkContestable, reserves: rk["reserves_t"]));
                    seenTargets.Add(rId);
                    rocksSpawned++;
                }
            }

            if (contactsArr != null)
            {
                int contactsSpawned = 0;
                for (int i = 0; i < contactsArr.Count && contactsSpawned < MaxOrbitalContacts; i++)
                {
                    var c = contactsArr[i];
                    if (!c.IsObject) continue;
                    // Never spawn the observer's own hull (`you: true`) as an external targetable contact!
                    if (c.Bool("you", false))
                        continue;

                    string kind = c.Str("kind", string.Empty);
                    bool isInlineTorpedo = c.Bool("torpedo", false) ||
                                           string.Equals(kind, "torpedo", StringComparison.OrdinalIgnoreCase) ||
                                           string.Equals(kind, "missile", StringComparison.OrdinalIgnoreCase);
                    if (isInlineTorpedo)
                    {
                        if (seenTorpedoes.Count < MaxLiveTorpedoes)
                        {
                            string inlineTid = c.Str("id", c.Str("designator", i.ToString())).Trim();
                            ProcessHolotankTorpedo(c, inlineTid, i, obsXKm, obsYKm, obsZKm, seenTorpedoes);
                        }
                        continue;
                    }

                    string rawId = c.Str("designator", c.Str("id", string.Empty));
                    if (!MushProtocol.TryValidateSafeCommandToken(rawId, out string id)) continue;

                    if (string.Equals(kind, "rock", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(kind, "asteroid", StringComparison.OrdinalIgnoreCase))
                    {
                        string rKey = id.ToUpperInvariant();
                        string lbl = c.Str("label", c.Str("name", $"ROCK {rKey}"));
                        string spectralTok = ExtractRockSpectralToken(c, lbl);
                        Vector3 offset = ComputeRelativeStageOffset(c, obsXKm, obsYKm, obsZKm, defaultRadius: 50f, index: i);
                        UpsertOreRockTarget(rKey, lbl, OrbitalStageOrigin + offset, i, rockMat, veinMat);
                        double cdx = c.Double("x_km", 0.0) - obsXKm;
                        double cdy = c.Double("y_km", 0.0) - obsYKm;
                        double cdz = c.Double("z_km", 0.0) - obsZKm;
                        bool ckHasVel = c.ContainsKey("vx_kms") || c.ContainsKey("vy_kms") || c.ContainsKey("vz_kms") ||
                                        Math.Abs(obsVxKms) > 1e-6 || Math.Abs(obsVyKms) > 1e-6 || Math.Abs(obsVzKms) > 1e-6;
                        double cdvx = ckHasVel ? c.Double("vx_kms", 0.0) - obsVxKms : 0.0;
                        double cdvy = ckHasVel ? c.Double("vy_kms", 0.0) - obsVyKms : 0.0;
                        double cdvz = ckHasVel ? c.Double("vz_kms", 0.0) - obsVzKms : 0.0;
                        bool rkLocked = c.Bool("locked", false);
                        bool rkHasPinged = c.ContainsKey("pinged") && !c["pinged"].IsNull;
                        bool rkPinged = rkHasPinged && c.Bool("pinged", false);
                        string rkTenureKind = c.Str("tenure_kind", string.Empty).Trim().ToLowerInvariant();
                        string rkTenureHolder = c.Str("tenure_holder", string.Empty).Trim();
                        bool rkContestable = c.Bool("contestable", false);
                        _radarBlips.Add(new OrbitalRadarBlip(rKey, lbl, cdx, cdy, Math.Sqrt(cdx * cdx + cdy * cdy + cdz * cdz), isRock: true, isHostile: false, isFriendly: false, isTorpedo: false, isLocked: rkLocked, relVelXKmS: cdvx, relVelYKmS: cdvy, offsetZKm: cdz, spectralClass: spectralTok, relVelZKmS: cdvz, hasPinged: rkHasPinged, pinged: rkPinged, tenureKind: rkTenureKind, tenureHolder: rkTenureHolder, contestable: rkContestable, reserves: c["reserves_t"]));
                        seenTargets.Add(rKey);
                        contactsSpawned++;
                        if (rkLocked)
                            SelectedRockId = rKey;
                        continue;
                    }

                    string relation = c.Str("relation", c.Str("iff", "neutral"));
                    bool hostile = relation.IndexOf("hostile", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                   relation.IndexOf("enemy", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool friendly = !hostile && (c.Bool("friendly", false) ||
                                                 relation.IndexOf("friend", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                 relation.IndexOf("ally", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                 string.Equals(relation.Trim(), "own", StringComparison.OrdinalIgnoreCase));
                    bool derelict = string.Equals(kind, "derelict", StringComparison.OrdinalIgnoreCase) ||
                                    c.Bool("derelict", false) || c.Bool("disabled", false);
                    string name = c.Str("name", c.Str("label", id));
                    Vector3 pos = OrbitalStageOrigin + ComputeRelativeStageOffset(c, obsXKm, obsYKm, obsZKm, defaultRadius: 85f, index: i);
                    Quaternion rot = ComputeContactRotation(c, pos, OrbitalStageOrigin);
                    Color col = derelict ? new Color(0.28f, 0.90f, 0.68f)
                              : (hostile ? new Color(1f, 0.42f, 0.36f)
                                : (friendly ? new Color(0.45f, 1.0f, 0.65f) : new Color(0.45f, 0.82f, 1f)));
                    string displayLabel = derelict ? $"{id} — {name} [DERELICT]" : $"{id} — {name}";
                    double ndx = c.Double("x_km", 0.0) - obsXKm;
                    double ndy = c.Double("y_km", 0.0) - obsYKm;
                    double ndz = c.Double("z_km", 0.0) - obsZKm;
                    bool hasVel = c.ContainsKey("vx_kms") || c.ContainsKey("vy_kms") || c.ContainsKey("vz_kms") ||
                                  obsVxKms != 0.0 || obsVyKms != 0.0 || obsVzKms != 0.0;
                    double dvxKms = c.Double("vx_kms", 0.0) - obsVxKms;
                    double dvyKms = c.Double("vy_kms", 0.0) - obsVyKms;
                    double dvzKms = c.Double("vz_kms", 0.0) - obsVzKms;
                    Vector3? relVelUnityMps = hasVel
                        ? new Vector3((float)(dvyKms * 1000.0), (float)(dvzKms * 1000.0), (float)(dvxKms * 1000.0))
                        : (Vector3?)null;
                    double cax = c.Double("ax_mps2", 0.0);
                    double cay = c.Double("ay_mps2", 0.0);
                    double caz = c.Double("az_mps2", 0.0);
                    float accelMag = (float)Math.Sqrt(cax * cax + cay * cay + caz * caz);
                    if (float.IsNaN(accelMag) || float.IsInfinity(accelMag) || accelMag < 0.05f) accelMag = 0f;
                    Vector3? burnAccelUnityMps2 = accelMag >= 0.5f
                        ? new Vector3((float)cay, (float)caz, (float)cax)
                        : (Vector3?)null;
                    UpsertNavalContact(id, displayLabel, pos, rot, col, hostile, friendly, relVelUnityMps, burnAccelUnityMps2, isDerelict: derelict);
                    int closingMps = hasVel
                        ? TacSimSpaceCombatTactics.ComputeClosingSpeedMps(
                            ndx, ndy, ndz,
                            dvxKms,
                            dvyKms,
                            dvzKms)
                        : 0;
                    bool hasBp = TacSimSpaceCombatTactics.TryComputeBearingPitchDeg(ndx, ndy, ndz, out int ctBrg, out int ctPit);
                    bool ctLocked = c.Bool("locked", false);
                    _radarBlips.Add(new OrbitalRadarBlip(id, name, ndx, ndy, Math.Sqrt(ndx * ndx + ndy * ndy + ndz * ndz), isRock: false, isHostile: hostile, isFriendly: friendly, isTorpedo: false, isLocked: ctLocked, hasClosingSpeed: hasVel, closingMps: closingMps, accelMps2: accelMag, hasBearingPitch: hasBp, bearingDeg: ctBrg, pitchDeg: ctPit, isDerelict: derelict, relVelXKmS: hasVel ? dvxKms : 0.0, relVelYKmS: hasVel ? dvyKms : 0.0, offsetZKm: ndz, relVelZKmS: hasVel ? dvzKms : 0.0));
                    seenTargets.Add(id);
                    contactsSpawned++;
                    if (ctLocked)
                        LockedContactId = id;
                }
            }

            // Render live server-perceived torpedoes (`space.holotank.torpedoes[]`)
            var torpsArr = holotank["torpedoes"].AsArray();
            if (torpsArr != null)
            {
                for (int t = 0; t < torpsArr.Count && seenTorpedoes.Count < MaxLiveTorpedoes; t++)
                {
                    var tp = torpsArr[t];
                    if (!tp.IsObject) continue;
                    string tid = tp.Str("id", t.ToString()).Trim();
                    ProcessHolotankTorpedo(tp, tid, t, obsXKm, obsYKm, obsZKm, seenTorpedoes);
                }
            }

            PruneStalePooledTargets(seenTargets);
            PruneStalePooledTorpedoes(seenTorpedoes);

            if (!string.IsNullOrEmpty(SelectedRockId) && !_knownRockIds.Contains(SelectedRockId))
                SelectedRockId = string.Empty;
            if (string.IsNullOrEmpty(SelectedRockId))
            {
                foreach (string rid in _knownRockIds) { SelectedRockId = rid; break; }
            }

            if (!string.IsNullOrEmpty(LockedContactId) && !HasPerceivedContact(LockedContactId))
                LockedContactId = string.Empty;

            if (IncomingTorpedoesInPdcRange > _prevInPdcTorpedoCount && IncomingTorpedoesInPdcRange > 0)
                OnSpaceCriticalAlarm?.Invoke("pdc_intrusion");
            _prevInPdcTorpedoCount = IncomingTorpedoesInPdcRange;

            if (!HasAnyNonRockRadarBlip())
                HasAuthoritativeFireBlock = false;

            SyncLockedAspectIndicator();
            SyncOrbitalTacticalVisuals();
            OnSpaceTelemetryChanged?.Invoke();
        }

        private void ProcessHolotankTorpedo(
            JsonNode tp,
            string tid,
            int index,
            double obsXKm,
            double obsYKm,
            double obsZKm,
            HashSet<string> seenTorpedoes)
        {
            if (tp == null || !tp.IsObject || string.IsNullOrEmpty(tid) || !seenTorpedoes.Add(tid))
                return;

            Vector3 torpPos = OrbitalStageOrigin + ComputeRelativeStageOffset(tp, obsXKm, obsYKm, obsZKm, defaultRadius: 65f, index: index);
            Vector3 aimTargetPos = OrbitalStageOrigin;
            bool isOutbound = false;
            string torpRel = tp.Str("relation", tp.Str("iff", string.Empty)).Trim();
            bool hasExplicitRelation = tp.ContainsKey("friendly") || !string.IsNullOrEmpty(torpRel);
            if (tp.Bool("friendly", false) ||
                torpRel.IndexOf("friend", StringComparison.OrdinalIgnoreCase) >= 0 ||
                torpRel.IndexOf("ally", StringComparison.OrdinalIgnoreCase) >= 0 ||
                string.Equals(torpRel, "own", StringComparison.OrdinalIgnoreCase))
            {
                isOutbound = true;
            }
            bool hasTorpTargetKm = false;
            double torpTgtOffXKm = 0.0;
            double torpTgtOffYKm = 0.0;
            if (tp.ContainsKey("target_x_km") || tp.ContainsKey("target_y_km") || tp.ContainsKey("target_z_km"))
            {
                double tx = tp.Double("target_x_km", obsXKm);
                double ty = tp.Double("target_y_km", obsYKm);
                double tz = tp.Double("target_z_km", obsZKm);
                hasTorpTargetKm = true;
                torpTgtOffXKm = tx - obsXKm;
                torpTgtOffYKm = ty - obsYKm;
                // Review B-12: Trust server party relation directly; only fall back to distance heuristic
                // for legacy frames that omit `relation`/`iff`/`friendly`.
                if (!hasExplicitRelation)
                {
                    double distToObsKm = Math.Sqrt((tx - obsXKm) * (tx - obsXKm) + (ty - obsYKm) * (ty - obsYKm) + (tz - obsZKm) * (tz - obsZKm));
                    isOutbound |= distToObsKm > 1.0;
                }
                var tgtNode = JsonNode.NewObject();
                tgtNode["x_km"] = JsonNode.FromDouble(tx);
                tgtNode["y_km"] = JsonNode.FromDouble(ty);
                tgtNode["z_km"] = JsonNode.FromDouble(tz);
                aimTargetPos = OrbitalStageOrigin + ComputeRelativeStageOffset(tgtNode, obsXKm, obsYKm, obsZKm, defaultRadius: 65f, index: index);
            }
            int ttiS = tp.Int("tti_s", -1);
            if (isOutbound)
            {
                OutboundTorpedoCount++;
                if (ttiS >= 0 && (MinOutboundTorpedoTtiSeconds < 0 || ttiS < MinOutboundTorpedoTtiSeconds))
                    MinOutboundTorpedoTtiSeconds = ttiS;
            }
            else
            {
                IncomingTorpedoCount++;
                if (ttiS >= 0 && (MinTorpedoTtiSeconds < 0 || ttiS < MinTorpedoTtiSeconds))
                    MinTorpedoTtiSeconds = ttiS;
                if (tp.ContainsKey("x_km") && tp.ContainsKey("y_km"))
                {
                    double tdx = tp.Double("x_km", obsXKm) - obsXKm;
                    double tdy = tp.Double("y_km", obsYKm) - obsYKm;
                    double tdz = tp.Double("z_km", obsZKm) - obsZKm;
                    double torpKm = Math.Sqrt(tdx * tdx + tdy * tdy + tdz * tdz);
                    if (!double.IsNaN(torpKm) && !double.IsInfinity(torpKm))
                    {
                        if (NearestIncomingTorpedoKm < 0.0 || torpKm < NearestIncomingTorpedoKm)
                            NearestIncomingTorpedoKm = torpKm;
                        if (PdcRangeKm > 0.05 && torpKm <= PdcRangeKm)
                            IncomingTorpedoesInPdcRange++;
                    }
                }
            }
            string tLabel = ttiS >= 0 ? $"TORP-{tid} ({ttiS}s)" : $"TORP-{tid}";
            UpsertLiveTorpedoMarker(tid, tLabel, torpPos, aimTargetPos, isOutbound);
            if (tp.ContainsKey("x_km") && tp.ContainsKey("y_km"))
            {
                double bdx = tp.Double("x_km", obsXKm) - obsXKm;
                double bdy = tp.Double("y_km", obsYKm) - obsYKm;
                double bdz = tp.Double("z_km", obsZKm) - obsZKm;
                double bRange = Math.Sqrt(bdx * bdx + bdy * bdy + bdz * bdz);
                _radarBlips.Add(new OrbitalRadarBlip(
                    $"torp.{tid}",
                    tLabel,
                    bdx,
                    bdy,
                    bRange,
                    isRock: false,
                    isHostile: !isOutbound,
                    isFriendly: isOutbound,
                    isTorpedo: true,
                    isLocked: false,
                    hasTargetOffset: hasTorpTargetKm || !isOutbound,
                    targetOffsetXKm: hasTorpTargetKm ? torpTgtOffXKm : 0.0,
                    targetOffsetYKm: hasTorpTargetKm ? torpTgtOffYKm : 0.0,
                    torpedoTtiSeconds: ttiS,
                    offsetZKm: bdz));
            }
        }

        private void PruneStalePooledTargets(HashSet<string> seenTargets)
        {
            List<string> stale = null;
            foreach (var kv in _namedOrbitalTargets)
            {
                if (!seenTargets.Contains(kv.Key))
                {
                    if (stale == null) stale = new List<string>();
                    stale.Add(kv.Key);
                }
            }
            if (stale == null) return;
            for (int i = 0; i < stale.Count; i++)
            {
                string key = stale[i];
                if (_namedOrbitalTargets.TryGetValue(key, out var tr) && tr != null)
                {
                    if (Application.isPlaying) Destroy(tr.gameObject);
                    else DestroyImmediate(tr.gameObject);
                }
                _namedOrbitalTargets.Remove(key);
                _targetLabelTexts.Remove(key);
                _contactVelocityLines.Remove(key);
                _contactBurnLines.Remove(key);
                _contactStyleKeys.Remove(key);
            }
        }

        private void PruneStalePooledTorpedoes(HashSet<string> seenTorpedoes)
        {
            List<string> stale = null;
            foreach (var kv in _liveTorpedoMarkers)
            {
                if (!seenTorpedoes.Contains(kv.Key))
                {
                    if (stale == null) stale = new List<string>();
                    stale.Add(kv.Key);
                }
            }
            if (stale == null) return;
            for (int i = 0; i < stale.Count; i++)
            {
                string key = stale[i];
                if (_liveTorpedoMarkers.TryGetValue(key, out var tr) && tr != null)
                {
                    if (Application.isPlaying) Destroy(tr.gameObject);
                    else DestroyImmediate(tr.gameObject);
                }
                _liveTorpedoMarkers.Remove(key);
                _torpedoLabelTexts.Remove(key);
                _torpedoTrajectoryLines.Remove(key);
            }
        }

        public static Vector3 ComputeRelativeStageOffset(
            JsonNode node,
            double obsXKm,
            double obsYKm,
            double obsZKm,
            float defaultRadius,
            int index)
        {
            // 1. Canonical `mushd` `space.holotank` 3D coordinates (`x_km`, `y_km`, `z_km`)
            if (node != null && node.IsObject &&
                (node.ContainsKey("x_km") || node.ContainsKey("y_km") || node.ContainsKey("z_km")))
            {
                double dxKm = node.Double("x_km", 0.0) - obsXKm;
                double dyKm = node.Double("y_km", 0.0) - obsYKm;
                double dzKm = node.Double("z_km", 0.0) - obsZKm;
                // Bubble axes: +x = bearing 0° (Unity +Z), +y = bearing 90° (Unity +X), +z = elevation up (Unity +Y)
                Vector3 deltaMeters = new Vector3(
                    (float)(dyKm * 1000.0),
                    (float)(dzKm * 1000.0),
                    (float)(dxKm * 1000.0));
                float distMeters = deltaMeters.magnitude;
                if (distMeters <= 0.01f)
                    return new Vector3(0f, 0f, 18f);
                float visualRadius = Mathf.Clamp(22f + 16f * Mathf.Log(1f + distMeters / 250f), 18f, 220f);
                return (deltaMeters / distMeters) * visualRadius;
            }

            // 2. Explicit metre offset arrays (`rel_pos_m` / `pos_m`)
            var rel = node?["rel_pos_m"].AsArray() ?? node?["pos_m"].AsArray();
            if (rel != null && rel.Count >= 3)
            {
                Vector3 deltaMeters = new Vector3(rel[1].AsFloat(0f), rel[2].AsFloat(0f), rel[0].AsFloat(0f));
                float distMeters = deltaMeters.magnitude;
                if (distMeters > 0.01f)
                {
                    float visualRadius = Mathf.Clamp(22f + 16f * Mathf.Log(1f + distMeters / 250f), 18f, 220f);
                    return (deltaMeters / distMeters) * visualRadius;
                }
            }

            // 3. Spherical `bearing_deg` / `pitch_deg` / `range_m` (e.g. `space.cockpit` contact projection)
            float bearingDeg = node != null ? node.Float("bearing_deg", index * 55f) : index * 55f;
            float pitchDeg = node != null ? node.Float("pitch_deg", 0f) : 0f;
            float rangeM = node != null ? node.Float("range_m", defaultRadius * 25f) : defaultRadius * 25f;
            float scaledDist = Mathf.Clamp(22f + 16f * Mathf.Log(1f + Mathf.Max(1f, rangeM) / 250f), 24f, 180f);
            float bRad = bearingDeg * Mathf.Deg2Rad;
            float pRad = pitchDeg * Mathf.Deg2Rad;
            float cosP = Mathf.Cos(pRad);
            return new Vector3(
                Mathf.Sin(bRad) * cosP * scaledDist,
                Mathf.Sin(pRad) * scaledDist,
                Mathf.Cos(bRad) * cosP * scaledDist);
        }

        private void UpsertOreRockTarget(string id, string label, Vector3 pos, int idx, Material rockMat, Material veinMat)
        {
            if (_namedOrbitalTargets.TryGetValue(id, out var existing) && existing != null &&
                _contactStyleKeys.TryGetValue(id, out string styleKey) && styleKey == "rock")
            {
                existing.position = pos;
                if (_targetLabelTexts.TryGetValue(id, out var existingTmp) && existingTmp != null)
                    existingTmp.text = MushProtocolLiteEscape(label);
                _knownRockIds.Add(id);
                return;
            }
            if (existing != null)
            {
                if (Application.isPlaying) Destroy(existing.gameObject);
                else DestroyImmediate(existing.gameObject);
            }

            var pocketRoot = new GameObject($"OreRock_{id}");
            pocketRoot.transform.SetParent(_contactsContainer, false);
            pocketRoot.transform.position = pos;

            var sc = pocketRoot.AddComponent<SphereCollider>();
            sc.radius = 6.5f;

            List<GameObject> orePool = (Catalog != null && Catalog.oreAsteroidPrefabs != null && Catalog.oreAsteroidPrefabs.Count > 0)
                ? Catalog.oreAsteroidPrefabs
                : (Catalog != null ? Catalog.asteroidPrefabs : null);

            if (orePool != null && orePool.Count > 0 && orePool[idx % orePool.Count] != null)
            {
                PrefabFittingHelper.SpawnCentered(orePool[idx % orePool.Count], pocketRoot.transform, "OreMesh", pos, Quaternion.Euler(idx * 35f, idx * 62f, 0f), 11f, keepColliders: false);
            }
            else
            {
                var sp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                sp.transform.SetParent(pocketRoot.transform, false);
                sp.transform.localScale = new Vector3(9.5f, 7.2f, 8.4f);
                var col = sp.GetComponent<Collider>();
                if (col != null) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
                sp.GetComponent<MeshRenderer>().sharedMaterial = rockMat;
                CreateDockBox(pocketRoot.transform, "OreSeam", new Vector3(0f, 1.2f, -3.2f), new Vector3(4.5f, 0.65f, 2.2f), veinMat);
            }

            var tmp = AddOrbitalTag(pocketRoot.transform, label, new Vector3(0f, 7.2f, 0f), new Color(0.55f, 1f, 0.85f));
            _namedOrbitalTargets[id] = pocketRoot.transform;
            _targetLabelTexts[id] = tmp;
            _contactStyleKeys[id] = "rock";
            _knownRockIds.Add(id);
        }

        public string GetContactStyleKeyForTests(string id)
        {
            if (string.IsNullOrEmpty(id)) return string.Empty;
            return _contactStyleKeys.TryGetValue(id, out string styleKey) ? styleKey : string.Empty;
        }

        private void UpsertNavalContact(string id, string label, Vector3 pos, Quaternion rot, Color tagColor, bool isHostile, bool isFriendly, Vector3? relVelUnityMps = null, Vector3? burnAccelUnityMps2 = null, bool isDerelict = false)
        {
            string factionKey = isDerelict ? "ship_derelict" : (isHostile ? "ship_hostile" : (isFriendly ? "ship_friendly" : "ship_neutral"));
            if (_namedOrbitalTargets.TryGetValue(id, out var existing) && existing != null &&
                _contactStyleKeys.TryGetValue(id, out string styleKey) && styleKey == factionKey)
            {
                existing.position = pos;
                existing.rotation = rot;
                if (_targetLabelTexts.TryGetValue(id, out var existingTmp) && existingTmp != null)
                {
                    existingTmp.text = MushProtocolLiteEscape(label);
                    existingTmp.color = tagColor;
                }
                UpdateContactVelocityVector(id, existing, pos, relVelUnityMps, tagColor, factionKey);
                UpdateContactBurnVector(id, existing, pos, burnAccelUnityMps2);
                return;
            }
            if (existing != null)
            {
                if (Application.isPlaying) Destroy(existing.gameObject);
                else DestroyImmediate(existing.gameObject);
                _contactVelocityLines.Remove(id);
                _contactBurnLines.Remove(id);
            }

            var cRoot = new GameObject($"NavalContact_{id}");
            cRoot.transform.SetParent(_contactsContainer, false);
            cRoot.transform.position = pos;
            cRoot.transform.rotation = rot;

            var bc = cRoot.AddComponent<BoxCollider>();
            bc.size = new Vector3(10f, 8f, 24f);

            GameObject prefab = Catalog != null
                ? (Catalog.corvetteExteriorPrefab != null ? Catalog.corvetteExteriorPrefab : Catalog.visitingFreighterPrefab)
                : null;
            if (prefab != null)
            {
                var inst = PrefabFittingHelper.SpawnCentered(prefab, cRoot.transform, "HullMesh", pos, rot, 24f, keepColliders: false);
                SealExteriorHullBayDoors(inst);
            }
            else
            {
                string matKey = isDerelict ? "ContactHull_Derelict" : (isHostile ? "ContactHull_Hostile" : (isFriendly ? "ContactHull_Friendly" : "ContactHull_Neutral"));
                Color hullCol = isDerelict ? new Color(0.24f, 0.34f, 0.32f)
                              : (isHostile ? new Color(0.38f, 0.22f, 0.22f)
                              : (isFriendly ? new Color(0.24f, 0.38f, 0.30f) : new Color(0.32f, 0.38f, 0.46f)));
                Material cHull = UrpMaterialFactory.GetOpaque(matKey, hullCol, 0.5f, 0.65f);
                Material cTrim = UrpMaterialFactory.GetOpaque("ContactTrim", new Color(0.18f, 0.20f, 0.24f), 0.5f, 0.7f);
                var sculpted = StationWorldController.BuildSculptedDrayExterior(cRoot.transform, pos, cHull, cTrim, "CutterSilhouette");
                if (sculpted != null)
                {
                    sculpted.transform.localPosition = Vector3.zero;
                    sculpted.transform.localRotation = Quaternion.identity;
                }
            }

            var tmp = AddOrbitalTag(cRoot.transform, label, new Vector3(0f, 8.5f, 0f), tagColor);
            _namedOrbitalTargets[id] = cRoot.transform;
            _targetLabelTexts[id] = tmp;
            _contactStyleKeys[id] = factionKey;
            UpdateContactVelocityVector(id, cRoot.transform, pos, relVelUnityMps, tagColor, factionKey);
            UpdateContactBurnVector(id, cRoot.transform, pos, burnAccelUnityMps2);
        }

        private void UpdateContactBurnVector(string id, Transform contactRoot, Vector3 pos, Vector3? burnAccelUnityMps2)
        {
            if (contactRoot == null) return;
            float mag = burnAccelUnityMps2.HasValue ? burnAccelUnityMps2.Value.magnitude : 0f;
            if (mag < 0.5f || float.IsNaN(mag) || float.IsInfinity(mag))
            {
                if (_contactBurnLines.TryGetValue(id, out var existingLr) && existingLr != null)
                    existingLr.enabled = false;
                return;
            }

            if (!_contactBurnLines.TryGetValue(id, out var lr) || lr == null)
            {
                var burnGo = new GameObject("BurnVector");
                burnGo.transform.SetParent(contactRoot, false);
                lr = burnGo.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.positionCount = 2;
                lr.startWidth = 0.85f;
                lr.endWidth = 0.18f;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.sharedMaterial = UrpMaterialFactory.GetHologramUnlit(
                    "ContactBurnVector",
                    new Color(1.0f, 0.65f, 0.14f, 0.95f));
                _contactBurnLines[id] = lr;
            }

            Vector3 dir = burnAccelUnityMps2.Value / mag;
            float burnLen = Mathf.Clamp(10f + 8f * (float)Math.Log10(1.0 + mag * 0.5), 10f, 34f);
            lr.SetPosition(0, pos);
            lr.SetPosition(1, pos + dir * burnLen);
            lr.enabled = true;
        }

        private void UpdateContactVelocityVector(string id, Transform contactRoot, Vector3 pos, Vector3? relVelUnityMps, Color tagColor, string factionKey)
        {
            if (contactRoot == null) return;
            float speedMps = relVelUnityMps.HasValue ? relVelUnityMps.Value.magnitude : 0f;
            if (speedMps <= 5f || float.IsNaN(speedMps) || float.IsInfinity(speedMps))
            {
                if (_contactVelocityLines.TryGetValue(id, out var existingLr) && existingLr != null)
                    existingLr.enabled = false;
                return;
            }

            if (!_contactVelocityLines.TryGetValue(id, out var lr) || lr == null)
            {
                var vecGo = new GameObject("VelocityVector");
                vecGo.transform.SetParent(contactRoot, false);
                lr = vecGo.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.positionCount = 2;
                lr.startWidth = 0.65f;
                lr.endWidth = 0.14f;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                lr.sharedMaterial = UrpMaterialFactory.GetHologramUnlit(
                    $"ContactVel_{factionKey}",
                    new Color(tagColor.r, tagColor.g, tagColor.b, 0.85f));
                _contactVelocityLines[id] = lr;
            }

            Vector3 dir = relVelUnityMps.Value / speedMps;
            float leaderLen = Mathf.Clamp(12f + 10f * (float)Math.Log10(1.0 + speedMps / 15.0), 12f, 44f);
            lr.SetPosition(0, pos);
            lr.SetPosition(1, pos + dir * leaderLen);
            lr.enabled = true;
        }

        private void UpsertLiveTorpedoMarker(string torpId, string label, Vector3 pos, Vector3 aimTargetPos, bool isOutbound = false)
        {
            Vector3 dir = aimTargetPos - pos;
            Quaternion rot = dir.sqrMagnitude > 1e-4f
                ? Quaternion.LookRotation(dir.normalized, Vector3.up) * Quaternion.Euler(90f, 0f, 0f)
                : Quaternion.Euler(90f, 0f, 0f);

            if (_liveTorpedoMarkers.TryGetValue(torpId, out var existing) && existing != null)
            {
                existing.position = pos;
                existing.rotation = rot;
                if (_torpedoLabelTexts.TryGetValue(torpId, out var existingTmp) && existingTmp != null)
                    existingTmp.text = MushProtocolLiteEscape(label);
                UpdateTorpedoTrajectoryLine(torpId, existing, pos, aimTargetPos, isOutbound);
                return;
            }

            var torpRoot = new GameObject($"LiveTorpedo_{torpId}");
            torpRoot.transform.SetParent(_contactsContainer, false);
            torpRoot.transform.position = pos;
            torpRoot.transform.rotation = rot;

            var meshGo = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            meshGo.name = "TorpedoBody";
            meshGo.transform.SetParent(torpRoot.transform, false);
            meshGo.transform.localScale = new Vector3(0.85f, 2.2f, 0.85f);
            var col = meshGo.GetComponent<Collider>();
            if (col != null) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
            meshGo.GetComponent<MeshRenderer>().sharedMaterial = isOutbound
                ? UrpMaterialFactory.GetEmissive("OutboundTorpFlare", new Color(0.22f, 0.74f, 0.97f), new Color(0.28f, 0.82f, 1.0f) * 2.4f)
                : UrpMaterialFactory.GetEmissive("LiveTorpFlare", new Color(1.0f, 0.38f, 0.14f), new Color(1.0f, 0.50f, 0.18f) * 2.8f);

            var tmp = AddOrbitalTag(torpRoot.transform, label, new Vector3(0f, 4.0f, 0f), isOutbound ? new Color(0.45f, 0.86f, 1.0f) : new Color(1.0f, 0.55f, 0.25f));
            _liveTorpedoMarkers[torpId] = torpRoot.transform;
            _torpedoLabelTexts[torpId] = tmp;
            UpdateTorpedoTrajectoryLine(torpId, torpRoot.transform, pos, aimTargetPos, isOutbound);
        }

        private void UpdateTorpedoTrajectoryLine(string torpId, Transform torpRoot, Vector3 pos, Vector3 aimTargetPos, bool isOutbound = false)
        {
            if (torpRoot == null) return;
            if ((aimTargetPos - pos).sqrMagnitude <= 4f)
            {
                if (_torpedoTrajectoryLines.TryGetValue(torpId, out var existingLr) && existingLr != null)
                    existingLr.enabled = false;
                return;
            }
            if (!_torpedoTrajectoryLines.TryGetValue(torpId, out var lr) || lr == null)
            {
                var lineGo = new GameObject("TorpedoTrajectoryLine");
                lineGo.transform.SetParent(torpRoot, false);
                lr = lineGo.AddComponent<LineRenderer>();
                lr.useWorldSpace = true;
                lr.positionCount = 2;
                lr.startWidth = 0.55f;
                lr.endWidth = 0.18f;
                lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                lr.receiveShadows = false;
                _torpedoTrajectoryLines[torpId] = lr;
            }
            lr.sharedMaterial = isOutbound
                ? UrpMaterialFactory.GetHologramUnlit("OutboundTorpTrajectory", new Color(0.22f, 0.74f, 0.97f, 0.82f))
                : UrpMaterialFactory.GetHologramUnlit("LiveTorpTrajectory", new Color(1.0f, 0.42f, 0.14f, 0.88f));
            lr.SetPosition(0, pos);
            lr.SetPosition(1, aimTargetPos);
            lr.enabled = true;
        }

        private static TextMeshPro AddOrbitalTag(Transform parent, string label, Vector3 localOffset, Color color)
        {
            var bbGo = new GameObject("OrbitalBillboard");
            bbGo.transform.SetParent(parent, false);
            bbGo.transform.localPosition = localOffset;
            var bb = bbGo.AddComponent<WorldBillboard>();
            var txtGo = new GameObject("Label");
            txtGo.transform.SetParent(bbGo.transform, false);
            var tmp = txtGo.AddComponent<TextMeshPro>();
            tmp.richText = false;
            tmp.text = MushProtocolLiteEscape(label);
            tmp.fontSize = 16f;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(45f, 6f);
            bb.NameplateText = tmp;
            return tmp;
        }

        private static string MushProtocolLiteEscape(string s) =>
            string.IsNullOrEmpty(s) ? string.Empty : s.Replace("<", "‹").Replace(">", "›");

        public void SelectRock(string rockId)
        {
            if (!string.IsNullOrWhiteSpace(rockId))
                SelectedRockId = rockId.Trim().ToUpperInvariant();
        }

        public void NotifyApproachOrdered(string rockId)
        {
            if (string.IsNullOrWhiteSpace(rockId)) return;
            string r = rockId.Trim().ToUpperInvariant();
            SelectedRockId = r;
            // `+helm/approach` clears `session.matched_rock = None`; wait for `space.cockpit` to report authoritative approach.
            AuthoritativeMatchedRockId = string.Empty;
        }

        public void SetLockedContact(string designator)
        {
            if (!string.IsNullOrWhiteSpace(designator))
                LockedContactId = designator.Trim();
        }

        public void TriggerMiningLaser(string rockId = null, float durationSec = 4.2f)
        {
            if (IsHullWrecked || IsDockingActive) return;
            if (!string.IsNullOrWhiteSpace(rockId)) SelectedRockId = rockId.Trim().ToUpperInvariant();
            Transform target = ResolveExactTarget(SelectedRockId);
            if (target == null || PlayerShipTransform == null || _activeBeamRenderer == null) return;

            Vector3 dir = (target.position - PlayerShipTransform.position).normalized;
            if (dir.sqrMagnitude > 0.01f)
                PlayerShipTransform.rotation = Quaternion.LookRotation(dir, Vector3.up);

            _activeBeamRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("MiningBeamCyan", new Color(0.20f, 0.96f, 0.85f, 0.95f));
            _activeBeamRenderer.startWidth = 0.65f;
            _activeBeamRenderer.endWidth = 0.42f;
            _activeBeamRenderer.SetPosition(0, PlayerShipTransform.position + PlayerShipTransform.forward * 11f);
            _activeBeamRenderer.SetPosition(1, target.position);
            _activeBeamRenderer.enabled = true;

            if (_activeBeamEndGlow != null)
            {
                _activeBeamEndGlow.position = target.position - dir * 4.2f;
                _activeBeamEndGlow.gameObject.SetActive(true);
            }
            _beamExpireTime = Time.time + durationSec;
        }

        public void StopMiningLaser()
        {
            IsAuthoritativeMiningLaserActive = false;
            _beamExpireTime = 0f;
            if (_activeBeamRenderer != null)
                _activeBeamRenderer.enabled = false;
            if (_activeBeamEndGlow != null)
                _activeBeamEndGlow.gameObject.SetActive(false);
        }

        public void ToggleDroneSortie(bool active)
        {
            _droneSortieActive = active;
            for (int i = 0; i < _collectorDrones.Count; i++)
            {
                if (_collectorDrones[i] != null)
                    _collectorDrones[i].gameObject.SetActive(active);
            }
        }

        private void ExtinguishOwnWeaponAndMiningVfx()
        {
            StopMiningLaser();
            _torpProgress = -1f;
            if (_activeTorpedoVisual != null)
                _activeTorpedoVisual.gameObject.SetActive(false);
            _pdcFlashExpireTime = 0f;
            SyncPdcDefenseRingVisual(0f);
        }

        public void TriggerNavalWeaponVfx(string weaponKind, string targetDesignator = null)
        {
            string wk = (weaponKind ?? "beam").ToLowerInvariant();
            bool isImpact = wk.Contains("impact") || wk.Contains("kill");
            if (!isImpact && (IsHullWrecked || IsDockingActive))
                return;
            if (wk.Contains("pdc"))
            {
                _pdcFlashExpireTime = Time.time + 1.4f;
                if (_pdcDefenseRing != null)
                {
                    if (PlayerShipTransform != null)
                        _pdcDefenseRing.transform.position = PlayerShipTransform.position;
                    _pdcDefenseRing.enabled = true;
                }
                return;
            }

            if (wk.Contains("impact") || wk.Contains("kill"))
            {
                bool isKill = wk.Contains("kill");
                string impactKey = !string.IsNullOrWhiteSpace(targetDesignator) ? targetDesignator : LockedContactId;
                Transform impactTarget = ResolveExactTarget(impactKey);
                Vector3 burstPos = impactTarget != null
                    ? impactTarget.position
                    : (PlayerShipTransform != null ? PlayerShipTransform.position + PlayerShipTransform.forward * 48f : Vector3.zero);
                LastNavalImpactWasKill = isKill;
                _navalImpactDurationSec = isKill ? 1.45f : 0.85f;
                _navalImpactExpireTime = Time.time + _navalImpactDurationSec;
                if (_navalImpactBurst != null)
                {
                    _navalImpactBurst.position = burstPos;
                    _navalImpactBurst.localScale = Vector3.one * (isKill ? 4.8f : 3.2f);
                    if (_navalImpactBurstRenderer != null)
                    {
                        _navalImpactBurstRenderer.sharedMaterial = isKill
                            ? UrpMaterialFactory.GetEmissive("NavalKillSupernova", new Color(1f, 0.92f, 0.52f), new Color(1f, 0.86f, 0.36f) * 4.2f)
                            : UrpMaterialFactory.GetEmissive("NavalImpactPlasma", new Color(1f, 0.56f, 0.16f), new Color(1f, 0.64f, 0.22f) * 3.2f);
                    }
                    _navalImpactBurst.gameObject.SetActive(true);
                }
                return;
            }

            if (PlayerShipTransform == null) return;
            string tgtKey = !string.IsNullOrWhiteSpace(targetDesignator) ? targetDesignator : LockedContactId;
            Transform target = ResolveExactTarget(tgtKey);
            Vector3 muzzle = PlayerShipTransform.position + PlayerShipTransform.forward * 12f;
            Vector3 targetPos = target != null
                ? target.position
                : (PlayerShipTransform.position + PlayerShipTransform.forward * 64f);
            if (wk.Contains("torp"))
            {
                _torpStart = muzzle;
                _torpEnd = targetPos;
                _torpProgress = 0f;
                if (_activeTorpedoVisual != null)
                {
                    _activeTorpedoVisual.position = muzzle;
                    _activeTorpedoVisual.gameObject.SetActive(true);
                }
                return;
            }

            if (_activeBeamRenderer == null)
                return;

            Color beamCol = wk.Contains("rail") ? new Color(0.55f, 0.85f, 1.0f, 0.98f) : new Color(1.0f, 0.24f, 0.32f, 0.95f);
            _activeBeamRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit($"Weapon_{wk}", beamCol);
            _activeBeamRenderer.startWidth = wk.Contains("rail") ? 0.28f : 0.52f;
            _activeBeamRenderer.endWidth = wk.Contains("rail") ? 0.18f : 0.35f;
            _activeBeamRenderer.SetPosition(0, muzzle);
            _activeBeamRenderer.SetPosition(1, targetPos);
            _activeBeamRenderer.enabled = true;

            if (_activeBeamEndGlow != null)
            {
                _activeBeamEndGlow.position = targetPos;
                _activeBeamEndGlow.gameObject.SetActive(true);
            }
            _beamExpireTime = Time.time + (wk.Contains("rail") ? 0.45f : 1.6f);
        }

        private Transform ResolveExactTarget(string id)
        {
            if (ResolveContactKey(id, out string key) && _namedOrbitalTargets.TryGetValue(key, out var tr) && tr != null)
                return tr;
            return null;
        }

        /// <summary>
        /// Disables built-in looping Animator/Animation clips on third-party freighter prefabs
        /// (e.g. FreighterClassIIDoorGrey ventral cargo bay doors) so hull bay doors stay sealed during flight.
        /// </summary>
        public static void SealExteriorHullBayDoors(GameObject hullRoot)
        {
            if (hullRoot == null) return;
            var animators = hullRoot.GetComponentsInChildren<Animator>(true);
            for (int i = 0; i < animators.Length; i++)
                if (animators[i] != null) animators[i].enabled = false;
            var legacyAnims = hullRoot.GetComponentsInChildren<Animation>(true);
            for (int i = 0; i < legacyAnims.Length; i++)
            {
                if (legacyAnims[i] != null)
                {
                    legacyAnims[i].Stop();
                    legacyAnims[i].enabled = false;
                }
            }
        }

        private void BuildBowDockingRig()
        {
            var dockRoot = new GameObject("BowDockingRig").transform;
            dockRoot.SetParent(transform, true);
            dockRoot.position = DockingStageOrigin;
            _dockingStageRoot = dockRoot.gameObject;

            _dockingCollarTarget = new GameObject("TargetCollarPort").transform;
            _dockingCollarTarget.SetParent(dockRoot, false);
            _dockingCollarTarget.localPosition = Vector3.zero;

            Material portBulkhead = UrpMaterialFactory.GetOpaque("DockPortWall", new Color(0.16f, 0.19f, 0.23f), 0.4f, 0.65f);
            Material collarRim = UrpMaterialFactory.GetOpaque("CollarRim", new Color(0.35f, 0.38f, 0.42f), 0.55f, 0.8f);
            Material crossMat = UrpMaterialFactory.GetEmissive("AlignmentCross", new Color(0.9f, 0.7f, 0.15f), new Color(1.0f, 0.75f, 0.2f) * 1.6f);

            if (Catalog != null && Catalog.shipyardCradlePrefab != null)
            {
                PrefabFittingHelper.SpawnCentered(Catalog.shipyardCradlePrefab, dockRoot, "CeresDockingCradleBackdrop", DockingStageOrigin + new Vector3(0f, 0f, 14f), Quaternion.identity, 28f, keepColliders: false);
            }

            CreateDockBox(_dockingCollarTarget, "StationBulkhead_Top", new Vector3(0f, 2.2f, 0.4f), new Vector3(8f, 2.4f, 0.8f), portBulkhead);
            CreateDockBox(_dockingCollarTarget, "StationBulkhead_Bot", new Vector3(0f, -2.2f, 0.4f), new Vector3(8f, 2.4f, 0.8f), portBulkhead);
            CreateDockBox(_dockingCollarTarget, "StationBulkhead_L", new Vector3(-2.6f, 0f, 0.4f), new Vector3(3.2f, 2.0f, 0.8f), portBulkhead);
            CreateDockBox(_dockingCollarTarget, "StationBulkhead_R", new Vector3(2.6f, 0f, 0.4f), new Vector3(3.2f, 2.0f, 0.8f), portBulkhead);

            for (int i = 0; i < 8; i++)
            {
                float a = i * 45f * Mathf.Deg2Rad;
                var seg = CreateDockBox(_dockingCollarTarget, $"CollarClamp_{i}", new Vector3(Mathf.Cos(a) * 0.95f, Mathf.Sin(a) * 0.95f, 0f), new Vector3(0.32f, 0.78f, 0.35f), collarRim);
                seg.transform.localRotation = Quaternion.Euler(0f, 0f, i * 45f);
            }
            CreateDockBox(_dockingCollarTarget, "TopRollIndexChevron", new Vector3(0f, 1.18f, -0.1f), new Vector3(0.14f, 0.42f, 0.14f), crossMat);
            CreateDockBox(_dockingCollarTarget, "StandoffCross_H", new Vector3(0f, 0f, 0.65f), new Vector3(0.75f, 0.04f, 0.04f), crossMat);
            CreateDockBox(_dockingCollarTarget, "StandoffCross_V", new Vector3(0f, 0f, 0.65f), new Vector3(0.04f, 0.75f, 0.04f), crossMat);

            Material defaultGateMat = UrpMaterialFactory.GetHologramUnlit("DockGate_Amber", new Color(1.0f, 0.58f, 0.16f, 0.38f));
            for (int g = 0; g < 5; g++)
            {
                var gateRoot = new GameObject($"ApproachGate_{g}").transform;
                gateRoot.SetParent(_dockingCollarTarget, false);
                gateRoot.localPosition = new Vector3(0f, 0f, -(g + 1) * 0.48f);
                float half = (0.58f + g * 0.14f) * 0.5f;
                const float barT = 0.028f;
                float span = half * 2f + barT;

                var topBar = CreateDockBox(gateRoot, "TopRail", new Vector3(0f, half, 0f), new Vector3(span, barT, barT), defaultGateMat);
                var botBar = CreateDockBox(gateRoot, "BotRail", new Vector3(0f, -half, 0f), new Vector3(span, barT, barT), defaultGateMat);
                var leftBar = CreateDockBox(gateRoot, "LeftRail", new Vector3(-half, 0f, 0f), new Vector3(barT, span, barT), defaultGateMat);
                var rightBar = CreateDockBox(gateRoot, "RightRail", new Vector3(half, 0f, 0f), new Vector3(barT, span, barT), defaultGateMat);

                _gateRingRenderers.Add(topBar.GetComponent<MeshRenderer>());
                _gateRingRenderers.Add(botBar.GetComponent<MeshRenderer>());
                _gateRingRenderers.Add(leftBar.GetComponent<MeshRenderer>());
                _gateRingRenderers.Add(rightBar.GetComponent<MeshRenderer>());
                _dockingGateFrames.Add(gateRoot);
            }

            // 4 longitudinal holographic corridor guide rails leading directly into the collar
            Material railMat = UrpMaterialFactory.GetHologramUnlit("DockCorridorRail", new Color(0.32f, 0.82f, 1.0f, 0.25f));
            float[] signs = { -1f, 1f };
            for (int sx = 0; sx < 2; sx++)
            {
                for (int sy = 0; sy < 2; sy++)
                {
                    var rail = CreateDockBox(
                        _dockingCollarTarget,
                        $"CorridorGuideRail_{sx}_{sy}",
                        new Vector3(signs[sx] * 0.52f, signs[sy] * 0.52f, -1.35f),
                        new Vector3(0.018f, 0.018f, 2.55f),
                        railMat);
                    _dockingCorridorRails.Add(rail.GetComponent<MeshRenderer>());
                }
            }

            // Live 3D bow alignment ghost reticle moving laterally across the collar plane
            var ghostGo = CreateDockBox(
                _dockingCollarTarget,
                "BowAlignmentGhostSight",
                new Vector3(0f, 0f, -0.14f),
                new Vector3(0.16f, 0.16f, 0.02f),
                UrpMaterialFactory.GetHologramUnlit("DockGhost_Amber", new Color(1.0f, 0.68f, 0.22f, 0.72f)));
            _dockingGhostSight = ghostGo.transform;
            _dockingGhostRenderer = ghostGo.GetComponent<MeshRenderer>();

            var flood = new GameObject("BowSpotLight");
            flood.transform.SetParent(dockRoot, false);
            flood.transform.localPosition = new Vector3(0f, 1.5f, -4.5f);
            var lt = flood.AddComponent<Light>();
            lt.type = LightType.Point;
            lt.range = 18f;
            lt.intensity = 6.5f;
            lt.color = new Color(0.88f, 0.95f, 1f);

            BowDockingCameraAnchor = new GameObject("BowCollarCamera").transform;
            BowDockingCameraAnchor.SetParent(dockRoot, false);
            BowDockingCameraAnchor.localPosition = new Vector3(0f, 0f, -2.4f);
            BowDockingCameraAnchor.localRotation = Quaternion.identity;

            // Keep the 6-DOF Bow Docking Rig hidden when not actively docking so its shipyard cradle
            // never appears 90 degrees off starboard during normal orbital cruise!
            if (_dockingStageRoot != null)
                _dockingStageRoot.SetActive(false);
        }

        public static string NormalizeLaserModeWord(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
            string lower = raw.Trim().ToLowerInvariant();
            if (lower == "offence" || lower == "offense") return "offense";
            if (lower == "defence" || lower == "defense" || lower == "point") return "defense";
            return lower;
        }

        public static void ParseSpaceFireTelemetry(
            JsonNode fireObj,
            List<SpaceMountTelemetry> mountsOut,
            out SpaceLockTelemetry lockOut)
        {
            mountsOut?.Clear();
            lockOut = null;
            if (fireObj == null || !fireObj.IsObject)
                return;

            var mountsArr = fireObj["mounts"].AsArray();
            if (mountsArr != null && mountsOut != null)
            {
                for (int i = 0; i < mountsArr.Count; i++)
                {
                    var m = mountsArr[i];
                    if (!m.IsObject) continue;
                    string id = m.Str("id", string.Empty).Trim();
                    if (string.IsNullOrEmpty(id)) continue;

                    mountsOut.Add(new SpaceMountTelemetry
                    {
                        Id = id,
                        Family = m.Str("family", "laser").Trim().ToLowerInvariant(),
                        State = m.Str("state", "ready").Trim().ToLowerInvariant(),
                        ReadyInMs = Math.Max(0, m.Int("ready_in_ms", 0)),
                        Mode = NormalizeLaserModeWord(m.Str("mode", string.Empty)),
                        Rounds = m.ContainsKey("rounds") && !m["rounds"].IsNull ? m.Int("rounds", -1) : -1,
                        RoundsMax = m.ContainsKey("rounds_max") && !m["rounds_max"].IsNull ? m.Int("rounds_max", -1) : -1,
                        DamageAtLock = m.ContainsKey("damage") && !m["damage"].IsNull ? m.Int("damage", -1) : -1,
                        FlightMsAtLock = m.ContainsKey("flight_ms") && !m["flight_ms"].IsNull ? m.Int("flight_ms", -1) : -1,
                    });
                }
            }

            var lockNode = fireObj["lock"];
            if (lockNode.IsObject)
            {
                string lockId = lockNode.Str("id", string.Empty).Trim();
                if (!string.IsNullOrEmpty(lockId))
                {
                    string facet = lockNode.Str("facet", "front").Trim().ToLowerInvariant();
                    if (string.IsNullOrEmpty(facet)) facet = "front";
                    lockOut = new SpaceLockTelemetry
                    {
                        ShipId = lockId,
                        Label = lockNode.Str("label", lockId).Trim(),
                        RangeM = Math.Max(0L, lockNode.Long("range_m", 0L)),
                        Facet = facet,
                    };
                }
            }
        }

        public static bool ExtractLockedContactIdFromFireNode(JsonNode fireObj, out string lockId, out bool explicitClear)
        {
            lockId = string.Empty;
            explicitClear = false;
            if (fireObj == null || !fireObj.IsObject)
                return false;

            var lockNode = fireObj["lock"];
            string serverLock = lockNode.IsObject
                ? lockNode.Str("id", string.Empty)
                : fireObj.Str("lock_id", fireObj.Str("lock", fireObj.Str("locked", string.Empty)));
            if (!string.IsNullOrEmpty(serverLock))
            {
                lockId = serverLock.Trim();
                return true;
            }
            if ((fireObj.ContainsKey("lock_id") && fireObj["lock_id"].IsNull) ||
                (fireObj.ContainsKey("lock") && fireObj["lock"].IsNull))
            {
                explicitClear = true;
                return true;
            }
            return false;
        }

        public static void ParseClusterMiningState(
            JsonNode cockpit,
            out bool hasMiningBlock,
            out string matchedRock,
            out string approachingRock,
            out int activeDrones,
            out string activeLaserRock)
        {
            hasMiningBlock = false;
            matchedRock = string.Empty;
            approachingRock = string.Empty;
            activeDrones = -1;
            activeLaserRock = string.Empty;
            if (cockpit == null || !cockpit.IsObject)
                return;

            var miningObj = cockpit["mining"];
            if (miningObj.IsObject)
            {
                hasMiningBlock = true;
                if (miningObj.ContainsKey("matched_rock") && !miningObj["matched_rock"].IsNull)
                    matchedRock = miningObj.Str("matched_rock", string.Empty).Trim().ToUpperInvariant();
                if (miningObj.ContainsKey("approaching_rock") && !miningObj["approaching_rock"].IsNull)
                    approachingRock = miningObj.Str("approaching_rock", string.Empty).Trim().ToUpperInvariant();
                activeDrones = miningObj.Int("active_drones", 0);
                if (miningObj["laser"].IsObject)
                    activeLaserRock = miningObj["laser"].Str("rock", matchedRock).Trim().ToUpperInvariant();
                return;
            }

            if (cockpit.ContainsKey("matched_rock") && !cockpit["matched_rock"].IsNull)
                matchedRock = cockpit.Str("matched_rock", string.Empty).Trim().ToUpperInvariant();
            activeDrones = cockpit.Int("active_drones", -1);
        }

        /// <summary>The server tells only the people aboard how the hull is, so off the ship the last word on it lapses.</summary>
        public void ClearHullState()
        {
            HasExplicitHullDisabled = false;
            IsExplicitHullDisabled = false;
            HasHullVitals = false;
            HullIntegrityPct = 100;
            ApplyBridgeState(null);
        }

        /// <summary>At a berth nothing flies her. `space.cockpit` says the same, but a frame can be lost with the connection.</summary>
        public void EndFlight()
        {
            FlightMode = "docked";
            GuidanceMode = string.Empty;
            AutopilotDestination = string.Empty;
            ClampedContactId = ClampedName = _clampedHullId = HailedBy = string.Empty;
            ClampedAt = null;
            _goesOnToldS = null;
            ApproachFlies = false;
        }

        /// <summary>Every frame is whole, so what it does not say has ended.</summary>
        public void ApplyBridgeState(JsonNode cockpit)
        {
            bool wasTold = _orderFrame != null;
            _orderFrame = cockpit;
            HasEmcon = cockpit != null && !string.IsNullOrWhiteSpace(cockpit.Str("emcon", string.Empty));
            (HasHeat, HasHullPct) = (cockpit != null && cockpit["heat_permille"].IsNumber, cockpit != null && cockpit["hull_pct"].IsNumber);
            HasPdcMode = !string.IsNullOrWhiteSpace(cockpit?.Str("pdc_mode", string.Empty));
            HasFaults = cockpit != null && FaultsOf(cockpit).IsArray;
            var bridge = cockpit?["bridge"];
            bool seated = bridge != null && bridge.IsObject;
            FlightMode = cockpit?.Str("mode", string.Empty) ?? string.Empty;
            ActiveBridgeSeat = seated ? bridge.Str("seat", string.Empty)
                : cockpit != null && cockpit.ContainsKey("bridge") ? "none"
                : string.Empty;
            BridgeSeatAssigned = seated && bridge.Bool("assigned", false);
            GuidanceMode = seated ? bridge.Str("guidance", string.Empty) : string.Empty;
            AutopilotDestination = seated ? bridge.Str("autopilot", string.Empty) : string.Empty;
            string HullWord(string key, string word)
            {
                var hull = cockpit?[key];
                return hull != null && hull.IsObject ? hull.Str(word, string.Empty) : string.Empty;
            }
            _goesOnToldS = cockpit != null && cockpit["goes_on_in_s"].IsNumber ? cockpit.Int("goes_on_in_s", 0) : (int?)null;
            GoesOnToldAt = Time.unscaledTime;
            ApproachFlies = cockpit != null && cockpit["hold"].IsObject && cockpit["hold"].Bool("flies", false);
            HailedBy = cockpit != null && cockpit["picket"].IsObject && cockpit["picket"].Bool("hailed", false) ? HullWord("picket", "by")
                : HullWord("interdictor", "state") == "hails" ? HullWord("interdictor", "id")
                : string.Empty;
            ActiveTowTargetId = HullWord("tow", "hull_id");
            TowedContactId = HullWord("tow", "contact_id");
            ClampedContactId = HullWord("clamp", "contact_id");
            (TowedName, ClampedName) = (HullWord("tow", "name"), HullWord("clamp", "name"));
            string clamped = HullWord("clamp", "hull_id");
            if (clamped != _clampedHullId) ClampedAt = clamped.Length > 0 && wasTold ? Time.unscaledTime : (float?)null;
            _clampedHullId = clamped;
            ToldSpeedMps = cockpit != null && cockpit["speed_mps"].IsNumber ? cockpit.Float("speed_mps", 0f) : (float?)null;
            ToldThrustPermille = cockpit != null && cockpit["thrust_permille"].IsNumber ? cockpit.Int("thrust_permille", 0) : (int?)null;
        }

        private void ClearBubbleAndPicketState()
        {
            _damagedSubsystems.Clear();
            _subsystemPatchMs.Clear();
            _patchesInTurn.Clear();
            HasPicketState = false;
            PicketHailed = false;
            PicketPending = string.Empty;
        }

        private static void ReadSubsystemSlugs(JsonNode slugs, List<string> into)
        {
            into.Clear();
            for (int i = 0; slugs.IsArray && i < slugs.Count; i++)
            {
                string slug = (slugs[i].AsString() ?? string.Empty).Trim().ToLowerInvariant();
                if (slug.Length > 0 && !into.Contains(slug)) into.Add(slug);
            }
        }

        /// <summary>A server without the first field says only what a repair takes.</summary>
        private static JsonNode FaultsOf(JsonNode cockpit) => cockpit.ContainsKey("damaged_subsystems") ? cockpit["damaged_subsystems"] : cockpit["crits"];

        private void ApplyBubbleAndPicketState(JsonNode cockpit)
        {
            ClearBubbleAndPicketState();
            ReadSubsystemSlugs(FaultsOf(cockpit), _damagedSubsystems);
            var patches = cockpit["patches"];
            for (int i = 0; patches.IsArray && i < patches.Count; i++)
            {
                string slug = patches[i].Str("subsystem", string.Empty).Trim().ToLowerInvariant();
                _subsystemPatchMs[slug] = Math.Max(0, patches[i].Int("remaining_ms", 0));
                if (_subsystemPatchMs[slug] > 0) _patchesInTurn.Add(slug);
            }
            HasPicketState = cockpit["picket"].IsObject;
            if (!HasPicketState) return;
            PicketHailed = cockpit["picket"].Bool("hailed", false);
            PicketPending = cockpit["picket"].Str("pending", string.Empty);
        }

        public void ApplyCockpitFeed(JsonNode cockpit)
        {
            if (cockpit == null || !cockpit.IsObject) return;
            // Review B-195: Clear stale fire/lock/mining state when server sends `refused: true` or `active: false`.
            if (cockpit.Bool("refused", false) || (cockpit.ContainsKey("active") && !cockpit.Bool("active", true)))
            {
                ClearHullState();
                HasAuthoritativeFireBlock = false;
                _fireMounts.Clear();
                ActiveLock = null;
                LockedContactId = string.Empty;
                HasClusterMiningTelemetry = false;
                AuthoritativeMiningClusterId = string.Empty;
                AuthoritativeMiningClusterLabel = string.Empty;
                AuthoritativeMiningZone = string.Empty;
                HasAuthoritativeProspectorFlag = false;
                AuthoritativeIsProspector = false;
                AuthoritativeMaxDrones = 0;
                AuthoritativeFreeDroneSlots = 0;
                AuthoritativeFrontierBloomHeat = 0;
                MiningBloomPermille = -1;
                ClearBubbleAndPicketState();
                AuthoritativeMiningHoldCapacityTonnes = 0;
                AuthoritativeMatchedRockId = string.Empty;
                AuthoritativeApproachingRockId = string.Empty;
                AuthoritativeMiningLaserRockId = string.Empty;
                AuthoritativeActiveDroneCount = 0;
                AuthoritativeLaserFamily = string.Empty;
                AuthoritativeLaserYieldTonnes = 0;
                AuthoritativeLaserStartedIc = 0;
                AuthoritativeLaserDueIc = 0;
                _authoritativeDroneWing.Clear();
                SyncLockedAspectIndicator();
                SyncOrbitalTacticalVisuals();
                OnSpaceTelemetryChanged?.Invoke();
                return;
            }
            ApplyBridgeState(cockpit);
            ShipYawDeg = cockpit.Float("yaw_deg", ShipYawDeg);
            ShipPitchDeg = cockpit.Float("pitch_deg", ShipPitchDeg);
            ShipRollDeg = cockpit.Float("roll_deg", ShipRollDeg);
            if (cockpit.ContainsKey("speed_mps"))
            {
                HasShipSpeed = true;
                ShipSpeedMps = Math.Max(0f, cockpit.Float("speed_mps", ShipSpeedMps));
            }
            if (cockpit.ContainsKey("prograde_bearing_deg") && cockpit.ContainsKey("prograde_pitch_deg"))
            {
                HasProgradeVector = true;
                ProgradeBearingDeg = ((cockpit.Float("prograde_bearing_deg", ProgradeBearingDeg) % 360f) + 360f) % 360f;
                ProgradePitchDeg = Mathf.Clamp(cockpit.Float("prograde_pitch_deg", ProgradePitchDeg), -90f, 90f);
            }

            if (cockpit.ContainsKey("thrust_permille") || cockpit.ContainsKey("throttle_permille"))
            {
                ThrottlePermille = Mathf.Clamp(cockpit.Float("thrust_permille", cockpit.Float("throttle_permille", 0f)), 0f, 1000f);
            }
            else if (cockpit.ContainsKey("accel_mps2"))
            {
                ThrottlePermille = Mathf.Clamp(Mathf.Abs(cockpit.Float("accel_mps2", 0f)) * 100f, 0f, 1000f);
            }
            else if (cockpit.ContainsKey("thrust"))
            {
                ThrottlePermille = Mathf.Clamp(Mathf.Abs(cockpit.Float("thrust", 0f)) * 1000f, 0f, 1000f);
            }
            else if (cockpit.ContainsKey("burning"))
            {
                ThrottlePermille = cockpit.Bool("burning", false) ? 350f : 0f;
            }
            else if (_lastHolotankBurnPermille > 0f)
            {
                ThrottlePermille = _lastHolotankBurnPermille;
            }
            else if (cockpit.ContainsKey("speed_mps"))
            {
                float speedMps = cockpit.Float("speed_mps", 0f);
                if (_hasLastCockpitSpeed && Mathf.Abs(speedMps - _lastCockpitSpeedMps) > 0.25f)
                    ThrottlePermille = 350f;
                else if (_hasLastCockpitSpeed)
                    ThrottlePermille = 0f;
                _lastCockpitSpeedMps = speedMps;
                _hasLastCockpitSpeed = true;
            }

            string rawEmcon = cockpit.Str("emcon", EmconPosture).Trim();
            if (string.Equals(rawEmcon, "std", StringComparison.OrdinalIgnoreCase))
                EmconPosture = "standard";
            else if (!string.IsNullOrEmpty(rawEmcon))
                EmconPosture = rawEmcon.ToLowerInvariant();
            if (cockpit.ContainsKey("disabled") && !cockpit["disabled"].IsNull)
            {
                HasExplicitHullDisabled = true;
                IsExplicitHullDisabled = cockpit.Bool("disabled", false);
            }
            else if (cockpit.ContainsKey("hull_status") && !cockpit["hull_status"].IsNull)
            {
                string hs = cockpit.Str("hull_status", string.Empty).Trim().ToLowerInvariant();
                if (hs == "disabled" || hs == "operational")
                {
                    HasExplicitHullDisabled = true;
                    IsExplicitHullDisabled = hs == "disabled";
                }
            }
            else if (cockpit.ContainsKey("hull_pct"))
            {
                HasExplicitHullDisabled = false;
                IsExplicitHullDisabled = false;
            }
            ApplyBubbleAndPicketState(cockpit);
            bool hasVitals = cockpit.ContainsKey("hull_pct") ||
                             cockpit.ContainsKey("disabled") ||
                             cockpit.ContainsKey("hull_status") ||
                             cockpit.ContainsKey("heat_permille") ||
                             cockpit.ContainsKey("delta_v_mps") ||
                             cockpit.ContainsKey("propellant_kg") ||
                             cockpit.ContainsKey("crits") ||
                             cockpit.ContainsKey("decoys_remaining") ||
                             cockpit.ContainsKey("active_decoy_ms") ||
                             cockpit.ContainsKey("pdc_mode");
            HasHullVitals = hasVitals;
            if (hasVitals)
            {
                HullIntegrityPct = Mathf.Clamp(cockpit.Int("hull_pct", HullIntegrityPct), 0, 100);
                if (IsHullWrecked)
                    GuidanceAssistEnabled = false;
                HeatPermille = Mathf.Clamp(cockpit.Int("heat_permille", HeatPermille), 0, 1000);
                HasDeltaV = cockpit.ContainsKey("delta_v_mps");
                DeltaVMps = Math.Max(0, cockpit.Int("delta_v_mps", DeltaVMps));
                if (cockpit.ContainsKey("propellant_kg") && !cockpit["propellant_kg"].IsNull)
                {
                    HasPropellantKg = true;
                    PropellantKg = Math.Max(0, cockpit.Int("propellant_kg", PropellantKg));
                }
                else
                {
                    HasPropellantKg = false;
                    PropellantKg = 0;
                }
                if (cockpit.ContainsKey("decoys_remaining") && !cockpit["decoys_remaining"].IsNull)
                {
                    HasDecoysRemaining = true;
                    DecoysRemaining = Math.Max(0, cockpit.Int("decoys_remaining", DecoysRemaining));
                }
                else
                {
                    HasDecoysRemaining = false;
                    DecoysRemaining = 0;
                }
                ActiveDecoyMs = cockpit.ContainsKey("active_decoy_ms") && !cockpit["active_decoy_ms"].IsNull
                    ? Math.Max(0, cockpit.Int("active_decoy_ms", 0))
                    : 0;
                ReadSubsystemSlugs(cockpit["crits"], _activeSubsystemCrits);
                string pdcRaw = cockpit.Str("pdc_mode", string.Empty).Trim().ToUpperInvariant();
                if (pdcRaw == "AUTO")
                    PdcModeLabel = "AUTO";
                else if (pdcRaw == "MAN" || pdcRaw == "MANUAL")
                    PdcModeLabel = "MAN";
                // Not DamagedSubsystems: an old fault outside a fight is no new alarm.
                bool vitalsCrit = IsHullWrecked || HullIntegrityPct < 30 || HeatPermille >= 950 || _activeSubsystemCrits.Count > 0;
                if (vitalsCrit && !_wasSpaceVitalsCritical)
                    OnSpaceCriticalAlarm?.Invoke("vitals_critical");
                _wasSpaceVitalsCritical = vitalsCrit;
            }
            // A frame that says nothing of the ship does not say how many are left.
            else (HasDecoysRemaining, DecoysRemaining) = (false, 0);
            string siteId = cockpit.Str("site_id", string.Empty).Trim();
            if (!string.IsNullOrEmpty(siteId))
                ActiveSiteId = siteId;
            string callsign = cockpit.Str("callsign", string.Empty).Trim();
            if (!string.IsNullOrEmpty(callsign))
                ShipCallsign = callsign;

            var bodiesArr = cockpit["bodies"].AsArray();
            if (bodiesArr != null)
            {
                _canopyBodies.Clear();
                int bCap = Math.Min(bodiesArr.Count, 12);
                for (int bi = 0; bi < bCap; bi++)
                {
                    var b = bodiesArr[bi];
                    if (b == null || !b.IsObject) continue;
                    string bid = b.Str("id", string.Empty).Trim();
                    string blbl = b.Str("label", string.Empty).Trim();
                    if (string.IsNullOrEmpty(blbl)) blbl = b.Str("name", bid).Trim();
                    if (string.IsNullOrEmpty(blbl)) continue;
                    int bBrg = (((b.Int("bearing_deg", 0) % 360) + 360) % 360);
                    int bPit = Math.Max(-90, Math.Min(90, b.Int("pitch_deg", 0)));
                    long bDist = Math.Max(0L, b.Long("distance_km", 0L));
                    _canopyBodies.Add(new SpaceCanopyBodyInfo(string.IsNullOrEmpty(bid) ? blbl.ToLowerInvariant() : bid, blbl, bBrg, bPit, bDist));
                }
            }

            // Fallback contact/torpedo projection from `space.cockpit.contacts[]` when `space.holotank` has not populated contacts/torpedoes yet
            var cockpitContacts = cockpit["contacts"].AsArray();
            if (cockpitContacts != null && cockpitContacts.Count > 0 && _contactsContainer != null)
            {
                bool allowFallbackShips = _namedOrbitalTargets.Count == 0 && _liveTorpedoMarkers.Count == 0;
                bool allowFallbackTorps = _liveTorpedoMarkers.Count == 0;
                bool cockpitContactMarkedLocked = false;
                if (allowFallbackShips || allowFallbackTorps)
                {
                    // Review B-195: Reset fallback torpedo counters before populating from cockpit contacts
                    // so repeated cockpit frames never double-count incoming/outbound torpedoes.
                    if (allowFallbackTorps)
                    {
                        IncomingTorpedoCount = 0;
                        IncomingTorpedoesInPdcRange = 0;
                        NearestIncomingTorpedoKm = -1.0;
                        OutboundTorpedoCount = 0;
                        MinTorpedoTtiSeconds = -1;
                        MinOutboundTorpedoTtiSeconds = -1;
                    }
                    int fallbackCap = Math.Min(cockpitContacts.Count, 64);
                    for (int i = 0; i < fallbackCap; i++)
                    {
                        var c = cockpitContacts[i];
                        if (!c.IsObject) continue;
                        string rawCid = c.Str("id", string.Empty);
                        if (!MushProtocol.TryValidateSafeCommandToken(rawCid, out string cid)) continue;
                        string kind = c.Str("kind", "ship");
                        string label = c.Str("label", cid);
                        bool isTorp = c.Bool("torpedo", false) ||
                                      string.Equals(kind, "torpedo", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(kind, "missile", StringComparison.OrdinalIgnoreCase);
                        if (isTorp)
                        {
                            if (!allowFallbackTorps || _liveTorpedoMarkers.ContainsKey(cid)) continue;
                            string torpRel = c.Str("relation", c.Str("iff", "hostile"));
                            bool isFriendlyTorp = c.Bool("friendly", false) ||
                                                  torpRel.IndexOf("friend", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                  torpRel.IndexOf("own", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                  torpRel.IndexOf("ally", StringComparison.OrdinalIgnoreCase) >= 0;
                            int tti = c.Int("tti_s", -1);
                            double torpRangeKm = c.ContainsKey("range_km")
                                ? Math.Max(0.0, c.Double("range_km", 0.0))
                                : (c.ContainsKey("range_m") ? Math.Max(0.0, c.Double("range_m", 0.0) / 1000.0) : -1.0);
                            if (isFriendlyTorp)
                            {
                                OutboundTorpedoCount++;
                                if (tti >= 0 && (MinOutboundTorpedoTtiSeconds < 0 || tti < MinOutboundTorpedoTtiSeconds))
                                    MinOutboundTorpedoTtiSeconds = tti;
                            }
                            else
                            {
                                IncomingTorpedoCount++;
                                if (tti >= 0 && (MinTorpedoTtiSeconds < 0 || tti < MinTorpedoTtiSeconds))
                                    MinTorpedoTtiSeconds = tti;
                                if (torpRangeKm >= 0.0)
                                {
                                    if (NearestIncomingTorpedoKm < 0.0 || torpRangeKm < NearestIncomingTorpedoKm)
                                        NearestIncomingTorpedoKm = torpRangeKm;
                                    if (PdcRangeKm > 0.05 && torpRangeKm <= PdcRangeKm)
                                        IncomingTorpedoesInPdcRange++;
                                }
                            }
                            Vector3 pos = OrbitalStageOrigin + ComputeRelativeStageOffset(c, 0.0, 0.0, 0.0, defaultRadius: 85f, index: i);
                            string torpDisplay = tti >= 0 ? $"{label} ({tti}s)" : label;
                            UpsertLiveTorpedoMarker(cid, torpDisplay, pos, OrbitalStageOrigin, isFriendlyTorp);
                            int tBrg = (((int)Math.Round(c.Double("bearing_deg", 0.0)) % 360) + 360) % 360;
                            int tPit = Math.Max(-90, Math.Min(90, (int)Math.Round(c.Double("pitch_deg", 0.0))));
                            double tApproxKm = torpRangeKm > 0.0 ? Math.Max(0.1, torpRangeKm) : 15.0;
                            double tBrgRad = tBrg * Math.PI / 180.0;
                            double tPitRad = tPit * Math.PI / 180.0;
                            double tHorizKm = tApproxKm * Math.Cos(tPitRad);
                            _radarBlips.Add(new OrbitalRadarBlip(
                                cid,
                                torpDisplay,
                                tHorizKm * Math.Cos(tBrgRad),
                                tHorizKm * Math.Sin(tBrgRad),
                                tApproxKm,
                                isRock: false,
                                isHostile: !isFriendlyTorp,
                                isFriendly: isFriendlyTorp,
                                isTorpedo: true,
                                isLocked: false,
                                hasClosingSpeed: false,
                                closingMps: 0,
                                accelMps2: 0f,
                                hasBearingPitch: true,
                                bearingDeg: tBrg,
                                pitchDeg: tPit,
                                isDerelict: false,
                                offsetZKm: tApproxKm * Math.Sin(tPitRad)));
                        }
                        else if (allowFallbackShips)
                        {
                            Vector3 pos = OrbitalStageOrigin + ComputeRelativeStageOffset(c, 0.0, 0.0, 0.0, defaultRadius: 85f, index: i);
                            string relation = c.Str("relation", c.Str("iff", "neutral"));
                            bool hostile = relation.IndexOf("hostile", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                           relation.IndexOf("enemy", StringComparison.OrdinalIgnoreCase) >= 0;
                            bool friendly = !hostile && (c.Bool("friendly", false) ||
                                                         relation.IndexOf("friend", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                         relation.IndexOf("ally", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                                         string.Equals(relation.Trim(), "own", StringComparison.OrdinalIgnoreCase));
                            bool derelict = string.Equals(kind, "derelict", StringComparison.OrdinalIgnoreCase) ||
                                            c.Bool("derelict", false) || c.Bool("disabled", false);
                            Color col = derelict ? new Color(0.28f, 0.90f, 0.68f)
                                      : (hostile ? new Color(1f, 0.42f, 0.36f)
                                        : (friendly ? new Color(0.45f, 1.0f, 0.65f) : new Color(0.45f, 0.82f, 1f)));
                            string displayLabel = derelict ? $"{cid} — {label} [DERELICT]" : $"{cid} — {label}";
                            UpsertNavalContact(cid, displayLabel, pos, ComputeContactRotation(c, pos, OrbitalStageOrigin), col, hostile, friendly, isDerelict: derelict);
                            bool ctLocked = c.Bool("locked", false);
                            bool burning = c.Bool("burning", false);
                            int brg = (((int)Math.Round(c.Double("bearing_deg", 0.0)) % 360) + 360) % 360;
                            int pit = Math.Max(-90, Math.Min(90, (int)Math.Round(c.Double("pitch_deg", 0.0))));
                            double approxKm = c.ContainsKey("range_km")
                                ? Math.Max(0.1, c.Double("range_km", 25.0))
                                : (c.ContainsKey("range_m") ? Math.Max(0.1, c.Double("range_m", 25000.0) / 1000.0) : 25.0);
                            double brgRad = brg * Math.PI / 180.0;
                            double pitRad = pit * Math.PI / 180.0;
                            double horizKm = approxKm * Math.Cos(pitRad);
                            // Bubble axes: +x = bearing 0° (radar up), +y = bearing 90° (radar right), +z = elevation up
                            double offX = horizKm * Math.Cos(brgRad);
                            double offY = horizKm * Math.Sin(brgRad);
                            double offZ = approxKm * Math.Sin(pitRad);
                            _radarBlips.Add(new OrbitalRadarBlip(
                                cid,
                                label,
                                offX,
                                offY,
                                approxKm,
                                isRock: false,
                                isHostile: hostile,
                                isFriendly: friendly,
                                isTorpedo: false,
                                isLocked: ctLocked,
                                hasClosingSpeed: false,
                                closingMps: 0,
                                accelMps2: burning ? 9.81f : 0f,
                                hasBearingPitch: true,
                                bearingDeg: brg,
                                pitchDeg: pit,
                                isDerelict: derelict,
                                offsetZKm: offZ));
                            if (ctLocked)
                            {
                                LockedContactId = cid;
                                cockpitContactMarkedLocked = true;
                            }
                        }
                    }
                }
                if (!cockpitContactMarkedLocked && !cockpit["fire"].IsObject && _namedOrbitalTargets.Count == 0)
                    LockedContactId = string.Empty;
            }

            var fireNode = cockpit["fire"];
            if (fireNode.IsObject)
            {
                HasAuthoritativeFireBlock = true;
                ParseSpaceFireTelemetry(fireNode, _fireMounts, out var parsedLock);
                ActiveLock = parsedLock;
                if (ExtractLockedContactIdFromFireNode(fireNode, out string serverLock, out bool clearLock))
                {
                    if (!string.IsNullOrEmpty(serverLock))
                        LockedContactId = serverLock;
                    else if (clearLock)
                        LockedContactId = string.Empty;
                }
            }
            else
            {
                HasAuthoritativeFireBlock = false;
                _fireMounts.Clear();
                ActiveLock = null;
            }

            ParseClusterMiningState(
                cockpit,
                out bool hasMining,
                out string matchedRock,
                out string approachingRock,
                out int activeDrones,
                out string activeLaserRock);

            HasClusterMiningTelemetry = hasMining;
            AuthoritativeMiningClusterId = hasMining && cockpit["mining"].IsObject
                ? cockpit["mining"].Str("cluster", cockpit["mining"].Str("cluster_id", string.Empty)).Trim()
                : string.Empty;
            AuthoritativeMiningClusterLabel = string.Empty;
            AuthoritativeMiningZone = string.Empty;
            HasAuthoritativeProspectorFlag = false;
            AuthoritativeIsProspector = false;
            AuthoritativeMaxDrones = 0;
            AuthoritativeFreeDroneSlots = 0;
            AuthoritativeFrontierBloomHeat = 0;
            MiningBloomPermille = -1;
            AuthoritativeMiningHoldCapacityTonnes = 0;
            AuthoritativeMatchedRockId = matchedRock;
            AuthoritativeApproachingRockId = approachingRock;
            AuthoritativeMiningLaserRockId = hasMining ? activeLaserRock : string.Empty;
            AuthoritativeActiveDroneCount = hasMining && activeDrones > 0 ? activeDrones : 0;
            AuthoritativeLaserFamily = string.Empty;
            AuthoritativeLaserYieldTonnes = 0;
            AuthoritativeLaserStartedIc = 0;
            AuthoritativeLaserDueIc = 0;
            _authoritativeDroneWing.Clear();
            if (hasMining)
            {
                var miningObj = cockpit["mining"];
                if (miningObj.IsObject)
                {
                    AuthoritativeMiningClusterLabel = miningObj.Str("cluster_label", string.Empty).Trim();
                    string rawZone = miningObj.Str("zone", string.Empty).Trim().ToLowerInvariant();
                    if (rawZone == "core" || rawZone == "frontier")
                        AuthoritativeMiningZone = rawZone;
                    if (miningObj.ContainsKey("is_prospector") && !miningObj["is_prospector"].IsNull)
                    {
                        HasAuthoritativeProspectorFlag = true;
                        AuthoritativeIsProspector = miningObj.Bool("is_prospector", false);
                    }
                    AuthoritativeMaxDrones = Math.Max(0, miningObj.Int("max_drones", 0));
                    AuthoritativeFreeDroneSlots = Math.Max(0, miningObj.Int("free_drone_slots", 0));
                    AuthoritativeFrontierBloomHeat = Math.Max(0, miningObj.Int("frontier_bloom_heat", 0));
                    MiningBloomPermille = Mathf.Clamp(miningObj.Int("bloom_permille", -1), -1, 1000);
                    AuthoritativeMiningHoldCapacityTonnes = Math.Max(0, miningObj.Int("hold_capacity_t", 0));
                    var laserObj = miningObj["laser"];
                    if (laserObj.IsObject)
                    {
                        AuthoritativeLaserFamily = laserObj.Str("family", string.Empty).Trim();
                        AuthoritativeLaserYieldTonnes = Math.Max(0, laserObj.Int("yield_t", 0));
                        AuthoritativeLaserStartedIc = Math.Max(0L, laserObj.Long("started_ic", 0L));
                        AuthoritativeLaserDueIc = Math.Max(0L, laserObj.Long("due_ic", 0L));
                    }
                    var dronesArr = miningObj["drones"].AsArray();
                    if (dronesArr != null)
                    {
                        for (int di = 0; di < dronesArr.Count; di++)
                        {
                            var dn = dronesArr[di];
                            if (!dn.IsObject) continue;
                            int slot = dn.Int("slot", di + 1);
                            string rk = dn.Str("rock", string.Empty).Trim().ToUpperInvariant();
                            string fam = dn.Str("family", string.Empty).Trim();
                            if (slot > 0 && !string.IsNullOrEmpty(rk))
                                _authoritativeDroneWing.Add(new OrbitalDroneWingSlot(slot, rk, fam));
                        }
                    }
                }
            }

            if (!hasMining)
            {
                // Left asteroid cluster: clear stale drone sortie & mining laser state!
                SelectedRockId = string.Empty;
                ToggleDroneSortie(false);
                StopMiningLaser();
            }
            else
            {
                if (!string.IsNullOrEmpty(matchedRock))
                    SelectedRockId = matchedRock;
                else if (!string.IsNullOrEmpty(approachingRock))
                    SelectedRockId = approachingRock;

                if (activeDrones >= 0)
                    ToggleDroneSortie(activeDrones > 0);

                if (!string.IsNullOrEmpty(activeLaserRock))
                {
                    IsAuthoritativeMiningLaserActive = true;
                    SelectedRockId = activeLaserRock;
                    TriggerMiningLaser(activeLaserRock, durationSec: 8.0f);
                }
                else if (IsAuthoritativeMiningLaserActive)
                {
                    StopMiningLaser();
                }
            }

            if (IsHullWrecked || IsDockingActive)
            {
                ExtinguishOwnWeaponAndMiningVfx();
            }

            if (PlayerShipTransform != null)
                // A frame comes every few seconds of a passage. There the phase of the burn turns her, not her place in the sky.
                PlayerShipTransform.rotation = IsInOrbitalCruiseMode || IsDepartureSequenceActive
                    ? Quaternion.Euler(0f, CurrentOrbitalShipYawDeg, 0f)
                    : ComputePlayerShipRotation(ShipYawDeg, ShipPitchDeg, ShipRollDeg);
            UpdateDrivePlume();
            SyncPdcDefenseRingVisual(0f);
            SyncLockedAspectIndicator();
            SyncOrbitalTacticalVisuals();
            OnSpaceTelemetryChanged?.Invoke();
        }

        private void SyncLockedAspectIndicator()
        {
            if (_lockAspectIndicator == null)
                return;

            if (IsHullWrecked)
            {
                _lockAspectIndicator.gameObject.SetActive(false);
                SyncOrbitalTacticalVisuals();
                return;
            }

            string lockTargetId = ActiveLock != null && !string.IsNullOrEmpty(ActiveLock.ShipId)
                ? ActiveLock.ShipId
                : LockedContactId;
            Transform targetTr = ResolveExactTarget(lockTargetId);
            if (targetTr == null)
            {
                _lockAspectIndicator.gameObject.SetActive(false);
                SyncOrbitalTacticalVisuals();
                return;
            }

            _lockAspectIndicator.position = targetTr.position;
            _lockAspectIndicator.rotation = targetTr.rotation;

            string facet = ActiveLock != null && !string.IsNullOrEmpty(ActiveLock.Facet)
                ? ActiveLock.Facet
                : "front";
            bool lockNonThreat = IsLockedContactDerelictOrFriendly(out bool lockIsDerelict);

            if (_lockAspectSectorPlate != null)
            {
                if (lockNonThreat || IsDockingActive)
                {
                    _lockAspectSectorPlate.gameObject.SetActive(false);
                }
                else
                {
                    _lockAspectSectorPlate.gameObject.SetActive(true);
                    switch (facet)
                    {
                        case "rear":
                            _lockAspectSectorPlate.localPosition = new Vector3(0f, 0.35f, -12.5f);
                            _lockAspectSectorPlate.localRotation = Quaternion.identity;
                            _lockAspectSectorPlate.localScale = new Vector3(9.5f, 1.4f, 1.6f);
                            break;
                        case "left":
                            _lockAspectSectorPlate.localPosition = new Vector3(-12.5f, 0.35f, 0f);
                            _lockAspectSectorPlate.localRotation = Quaternion.Euler(0f, 90f, 0f);
                            _lockAspectSectorPlate.localScale = new Vector3(9.5f, 1.4f, 1.6f);
                            break;
                        case "right":
                            _lockAspectSectorPlate.localPosition = new Vector3(12.5f, 0.35f, 0f);
                            _lockAspectSectorPlate.localRotation = Quaternion.Euler(0f, 90f, 0f);
                            _lockAspectSectorPlate.localScale = new Vector3(9.5f, 1.4f, 1.6f);
                            break;
                        case "top":
                            _lockAspectSectorPlate.localPosition = new Vector3(0f, 6.4f, 0f);
                            _lockAspectSectorPlate.localRotation = Quaternion.identity;
                            _lockAspectSectorPlate.localScale = new Vector3(9.0f, 0.65f, 9.0f);
                            break;
                        default: // "front"
                            _lockAspectSectorPlate.localPosition = new Vector3(0f, 0.35f, 12.5f);
                            _lockAspectSectorPlate.localRotation = Quaternion.identity;
                            _lockAspectSectorPlate.localScale = new Vector3(9.5f, 1.4f, 1.6f);
                            break;
                    }
                }
            }

            if (_lockAspectLabel != null)
            {
                bool lockIsNeutral = lockNonThreat && !lockIsDerelict && IsLockedContactNeutral();
                if (ActiveLock != null)
                {
                    string rangeStr = ActiveLock.RangeM >= 1000
                        ? $"{ActiveLock.RangeM / 1000f:0.0} KM"
                        : $"{ActiveLock.RangeM} M";
                    string lbl = string.IsNullOrEmpty(ActiveLock.Label) ? ActiveLock.ShipId : ActiveLock.Label;
                    string aspectTag = lockNonThreat
                        ? (lockIsDerelict ? "SALVAGE HULK" : (lockIsNeutral ? "NEUTRAL" : "FRIENDLY"))
                        : (IsDockingActive ? "DOCKING" : $"{facet.ToUpperInvariant()} BAND");
                    _lockAspectLabel.text = MushProtocolLiteEscape(
                        $"LOCK: {lbl.ToUpperInvariant()} · {rangeStr} · [{aspectTag}]");
                }
                else if (lockNonThreat)
                {
                    string roleTag = lockIsDerelict ? "SALVAGE HULK" : (lockIsNeutral ? "NEUTRAL" : "FRIENDLY");
                    _lockAspectLabel.text = MushProtocolLiteEscape(
                        $"LOCK: {lockTargetId.ToUpperInvariant()} · [{roleTag}]");
                }
                else
                {
                    _lockAspectLabel.text = MushProtocolLiteEscape($"LOCK: {lockTargetId.ToUpperInvariant()}");
                }
            }

            _lockAspectIndicator.gameObject.SetActive(true);
            SyncOrbitalTacticalVisuals();
        }

        public void SetLocalHelmPreview(float yawDeg, float pitchDeg, float throttlePermille)
        {
            ShipYawDeg = (yawDeg % 360f + 360f) % 360f;
            ShipPitchDeg = Mathf.Clamp(pitchDeg, -85f, 85f);
            ThrottlePermille = Mathf.Clamp(throttlePermille, 0f, 1000f);
            if (PlayerShipTransform != null)
                PlayerShipTransform.rotation = ComputePlayerShipRotation(ShipYawDeg, ShipPitchDeg, ShipRollDeg);
            UpdateDrivePlume();
        }

        private static Mesh _drivePlumeMesh;

        /// <summary>
        /// The drive flame: an open cone, wide at the nozzles (y = 0, v = 0), with its tip at y = -2 (v = 1). It is as
        /// long as the engine's own cylinder, and it grows away from the hull when the throttle scales it.
        /// </summary>
        private static Mesh GetDrivePlumeMesh()
        {
            if (_drivePlumeMesh != null) return _drivePlumeMesh;
            const int Sides = 20;
            const float NozzleRadius = 0.8f;
            var verts = new List<Vector3>(Sides + 2);
            var uvs = new List<Vector2>(Sides + 2);
            var tris = new List<int>(Sides * 3);
            verts.Add(new Vector3(0f, -2f, 0f));
            uvs.Add(new Vector2(0.5f, 1f));
            for (int i = 0; i <= Sides; i++)
            {
                float ang = i / (float)Sides * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(ang) * NozzleRadius, 0f, Mathf.Sin(ang) * NozzleRadius));
                uvs.Add(new Vector2(i / (float)Sides, 0f));
                if (i < Sides) tris.AddRange(new[] { i + 1, i + 2, 0 });
            }
            _drivePlumeMesh = new Mesh { name = "DrivePlumeCone" };
            _drivePlumeMesh.SetVertices(verts);
            _drivePlumeMesh.SetUVs(0, uvs);
            _drivePlumeMesh.SetTriangles(tris, 0);
            _drivePlumeMesh.RecalculateBounds();
            return _drivePlumeMesh;
        }

        private void UpdateDrivePlume()
        {
            bool burning = !IsHullWrecked && !IsDockingActive && CurrentOrbitalBurnPhase != OrbitalBurnPhase.Coast && (ThrottlePermille > 5f || IsDepartureSequenceActive || IsInOrbitalCruiseMode);
            float effectiveThrottle = ThrottlePermille > 5f
                ? ThrottlePermille
                : (IsDepartureSequenceActive ? 820f : (IsInOrbitalCruiseMode ? 360f : 0f));
            float t = Mathf.Clamp01(effectiveThrottle / 1000f);
            // On a passage the cruise step gives the flame its size, by the phase of the burn.
            bool sized = burning && (IsDepartureSequenceActive || !IsInOrbitalCruiseMode);

            if (_mainDrivePlume != null)
            {
                _mainDrivePlume.gameObject.SetActive(burning);
                if (sized)
                    _mainDrivePlume.localScale = new Vector3(1.4f + t * 1.1f, 1.8f + t * 5.2f, 1.4f + t * 1.1f);
            }

            if (_particlePlumeInstance != null)
            {
                _particlePlumeInstance.gameObject.SetActive(burning);
                if (sized)
                    _particlePlumeInstance.localScale = Vector3.one * (0.65f + t * 0.95f);
            }
            SyncOrbitalTacticalVisuals();
        }

        public void StartDockingFromFeed(JsonNode dockingFeed)
        {
            if (dockingFeed == null || !dockingFeed.IsObject || dockingFeed.Bool("closed", false) || dockingFeed.Bool("refused", false))
            {
                bool hadSession = ActiveDockingSession != null || _tapeSubmittedAwaitingServer;
                ActiveDockingSession = null;
                ClearDockingInput();
                if (_dockingStageRoot != null) _dockingStageRoot.SetActive(false);
                if (hadSession)
                {
                    string outcome = dockingFeed != null && dockingFeed.IsObject
                        ? dockingFeed.Str("outcome", "closed")
                        : "closed";
                    OnDockingEndedByServer?.Invoke(outcome);
                }
                SyncLockedAspectIndicator();
                UpdateDrivePlume();
                return;
            }
            string sid = dockingFeed.Str("session_id", string.Empty);
            if (!MushProtocol.TryValidateSafeCommandToken(sid, out string safeSid)) return;
            if (ActiveDockingSession != null && ActiveDockingSession.SessionId == safeSid)
                return;

            ActiveDockingSession = DockingClientSession.FromFeed(dockingFeed);
            _dockingAccumulatorS = 0f;
            ClearDockingInput();
            GuidanceAssistEnabled = false;
            if (_dockingStageRoot != null) _dockingStageRoot.SetActive(true);
            ExtinguishOwnWeaponAndMiningVfx();
            SyncBowDockingCameraPose();
            SyncLockedAspectIndicator();
            UpdateDrivePlume();
        }

        /// <summary>Drops what was pressed or sent for one docking run, so that it cannot reach the next (B-320).</summary>
        private void ClearDockingInput()
        {
            _tapeSubmittedAwaitingServer = false;
            _pendingAbort = false;
            _pendingDampenerToggle = false;
            _pendingBrakePulseFrames = 0;
        }

        public void StopDockingSession()
        {
            ActiveDockingSession = null;
            ClearDockingInput();
            LastDockingCorridorDangerAlert = false;
            if (_dockingStageRoot != null) _dockingStageRoot.SetActive(false);
            SyncPdcDefenseRingVisual(0f);
            SyncLockedAspectIndicator();
            UpdateDrivePlume();
        }

        private void Update()
        {
            if (_ceresBody != null && _ceresBody.gameObject.activeSelf)
                _ceresBody.Rotate(Vector3.up, Time.deltaTime * 1.4f, UnityEngine.Space.World);
            if (_destinationBody != null && _destinationBody.gameObject.activeSelf)
                _destinationBody.Rotate(Vector3.up, Time.deltaTime * 1.1f, UnityEngine.Space.World);

            StepDepartureAndCruise(Time.deltaTime);
            UpdateOrbitalMiningAndWeaponAnimations();

            if (_tapeSubmittedAwaitingServer)
            {
                if (Time.unscaledTime - _tapeSubmittedAtUnscaledTime > DockingSubmitTimeoutSec)
                {
                    ActiveDockingSession = null;
                    _tapeSubmittedAwaitingServer = false;
                    if (_dockingStageRoot != null) _dockingStageRoot.SetActive(false);
                    OnSpaceAlert?.Invoke("Docking verification timed out waiting for server response.");
                    OnDockingEndedByServer?.Invoke("timeout");
                }
                return;
            }
            if (ActiveDockingSession == null)
                return;

            bool flies = !SamplePilotDockingInput().Equals(default(DockingControlInput));
            if (flies && !_dockingKeyHeld) MayOrder(DockingOrder);
            _dockingKeyHeld = flies;
            ProcessDockingHotkeys(
                Input.GetKeyDown(KeyCode.X),
                Input.GetKeyDown(KeyCode.Backspace));

            _dockingAccumulatorS += Mathf.Min(0.1f, Time.unscaledDeltaTime);
            const float StepDt = 1f / 60f;

            while (_dockingAccumulatorS >= StepDt && ActiveDockingSession != null && !_tapeSubmittedAwaitingServer)
            {
                _dockingAccumulatorS -= StepDt;
                DockingControlInput input = ResolveEffectiveDockingInput(SamplePilotDockingInput());

                if (_pendingBrakePulseFrames > 0)
                {
                    input.ClosurePulse = -1;
                    _pendingBrakePulseFrames--;
                }
                if (_pendingDampenerToggle)
                {
                    input.ToggleDampeners = true;
                    _pendingDampenerToggle = false;
                }
                if (_pendingAbort)
                {
                    input.Abort = true;
                    _pendingAbort = false;
                    ActiveDockingSession.Step60Fps(input);
                    ActiveDockingSession = null;
                    if (_dockingStageRoot != null) _dockingStageRoot.SetActive(false);
                    OnDockingAborted?.Invoke();
                    return;
                }

                ActiveDockingSession.Step60Fps(input);

                if (ActiveDockingSession.IsClamped)
                {
                    string tapeCmd = ActiveDockingSession.FormatTapeCommand();
                    if (string.IsNullOrEmpty(tapeCmd) || tapeCmd.Length > DockingClientSession.MaxSafeCommandChars)
                    {
                        ActiveDockingSession = null;
                        if (_dockingStageRoot != null) _dockingStageRoot.SetActive(false);
                        OnSpaceAlert?.Invoke("Docking tape invalid or exceeded safe command length — aborting session; re-initiate approach.");
                        OnDockingAborted?.Invoke();
                        return;
                    }
                    _tapeSubmittedAwaitingServer = true;
                    _tapeSubmittedAtUnscaledTime = Time.unscaledTime;
                    SyncBowDockingCameraPose();
                    OnDockingTapeReadyToSubmit?.Invoke(tapeCmd, true);
                    return;
                }

                if (ActiveDockingSession.IsCollarScrapeBounce)
                {
                    string tapeCmd = ActiveDockingSession.FormatTapeCommand();
                    if (string.IsNullOrEmpty(tapeCmd) || tapeCmd.Length > DockingClientSession.MaxSafeCommandChars)
                    {
                        ActiveDockingSession = null;
                        if (_dockingStageRoot != null) _dockingStageRoot.SetActive(false);
                        OnDockingAborted?.Invoke();
                        return;
                    }
                    _tapeSubmittedAwaitingServer = true;
                    _tapeSubmittedAtUnscaledTime = Time.unscaledTime;
                    SyncBowDockingCameraPose();
                    OnSpaceAlert?.Invoke($"Collar contact out of gate at {ActiveDockingSession.VzMmps} mm/s — awaiting server bounce check...");
                    OnDockingTapeReadyToSubmit?.Invoke(tapeCmd, false);
                    return;
                }

                if (ActiveDockingSession.IsTapeBudgetExhausted)
                {
                    ActiveDockingSession = null;
                    if (_dockingStageRoot != null) _dockingStageRoot.SetActive(false);
                    OnSpaceAlert?.Invoke("Docking approach reached 60s / RLE frame limit — aborting approach.");
                    OnDockingAborted?.Invoke();
                    return;
                }
            }

            SyncBowDockingCameraPose();
        }

        private void UpdateOrbitalMiningAndWeaponAnimations()
        {
            if (_rockScannerRing != null && _rockScannerRing.gameObject.activeSelf)
            {
                _rockScannerRing.Rotate(0f, 28f * Time.deltaTime, 0f, UnityEngine.Space.Self);
            }

            if (_activeBeamEndGlow != null && _activeBeamEndGlow.gameObject.activeSelf)
            {
                if (Time.time <= _beamExpireTime)
                {
                    float remain = Mathf.Clamp01((_beamExpireTime - Time.time) / 0.85f);
                    float pulse = 1.15f + 0.55f * Mathf.Sin(Time.time * 24f) + remain * 1.1f;
                    _activeBeamEndGlow.localScale = Vector3.one * pulse;
                }
                else
                {
                    _activeBeamEndGlow.gameObject.SetActive(false);
                }
            }
            if (_activeBeamRenderer != null && _activeBeamRenderer.enabled && Time.time > _beamExpireTime)
            {
                _activeBeamRenderer.enabled = false;
            }

            if (_navalImpactBurst != null && _navalImpactBurst.gameObject.activeSelf)
            {
                if (Time.time <= _navalImpactExpireTime)
                {
                    float dur = Mathf.Max(0.1f, _navalImpactDurationSec);
                    float remain = Mathf.Clamp01((_navalImpactExpireTime - Time.time) / dur);
                    float baseScale = LastNavalImpactWasKill ? 4.8f : 3.2f;
                    _navalImpactBurst.localScale = Vector3.one * (baseScale * (1.0f + (1.0f - remain) * 1.85f));
                }
                else
                {
                    _navalImpactBurst.gameObject.SetActive(false);
                }
            }

            SyncPdcDefenseRingVisual(Time.deltaTime);

            if (_torpProgress >= 0f && _activeTorpedoVisual != null)
            {
                _torpProgress += Time.deltaTime * 1.35f;
                if (_torpProgress >= 1f)
                {
                    _torpProgress = -1f;
                    _activeTorpedoVisual.gameObject.SetActive(false);
                    if (_activeBeamEndGlow != null)
                    {
                        _activeBeamEndGlow.position = _torpEnd;
                        _activeBeamEndGlow.gameObject.SetActive(true);
                        _beamExpireTime = Time.time + 0.65f;
                    }
                }
                else
                {
                    _activeTorpedoVisual.position = Vector3.Lerp(_torpStart, _torpEnd, _torpProgress);
                    Vector3 fwd = (_torpEnd - _torpStart).normalized;
                    if (fwd.sqrMagnitude > 0.01f)
                        _activeTorpedoVisual.rotation = Quaternion.LookRotation(fwd) * Quaternion.Euler(90f, 0f, 0f);
                }
            }

            if (_droneSortieActive && _collectorDrones.Count > 0 && PlayerShipTransform != null)
            {
                Transform rock = ResolveExactTarget(SelectedRockId);
                Vector3 dst = rock != null ? rock.position : OrbitalStageOrigin + new Vector3(0f, 0f, 45f);
                Vector3 src = PlayerShipTransform.position + new Vector3(0f, 2f, 0f);
                for (int i = 0; i < _collectorDrones.Count; i++)
                {
                    var d = _collectorDrones[i];
                    if (d == null || !d.gameObject.activeSelf) continue;
                    float phase = Mathf.PingPong(Time.time * 0.28f + i * 0.5f, 1f);
                    Vector3 lateral = new Vector3(i == 0 ? -4.5f : 4.5f, 1.5f + Mathf.Sin(Time.time * 2f + i) * 0.8f, 0f);
                    d.position = Vector3.Lerp(src + lateral, dst + lateral * 0.5f, phase);
                    d.LookAt(phase < 0.5f ? dst : src);
                }
            }

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (!overUi && Input.GetMouseButtonDown(0) && !IsDockingActive)
            {
                Camera cam = Camera.main;
                if (cam != null && Vector3.Distance(cam.transform.position, OrbitalStageOrigin) < 280f)
                {
                    Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                    if (Physics.Raycast(ray, out RaycastHit hit, 350f))
                    {
                        foreach (var kv in _namedOrbitalTargets)
                        {
                            if (kv.Value != null && (hit.transform == kv.Value || hit.transform.IsChildOf(kv.Value)))
                            {
                                TryHandleOrbital3DClick(kv.Key);
                                break;
                            }
                        }
                    }
                }
            }
        }

        public bool TryHandleOrbital3DClick(string targetKey)
        {
            if (IsDockingActive || string.IsNullOrWhiteSpace(targetKey))
                return false;
            if (!MushProtocol.TryValidateSafeCommandToken(targetKey, out string safeKey))
                return false;
            bool isRock = _knownRockIds.Contains(targetKey);
            if (!MayOrder(isRock ? $"+helm/approach {safeKey}" : $"+tac/lock {safeKey}"))
                return false;
            if (isRock) SelectedRockId = safeKey;
            else LockedContactId = safeKey;
            OnOrbitalTargetClicked?.Invoke(safeKey, isRock);
            return true;
        }

        /// <summary>One row stands for the whole session: its pulses, its tape and its end.</summary>
        private const string DockingOrder = "+helm/dock abort";
        private bool _dockingKeyHeld;

        public bool TriggerDockingBrakePulse()
        {
            if (ActiveDockingSession == null || !MayOrder(DockingOrder)) return false;
            _pendingBrakePulseFrames = 12;
            if (!Application.isPlaying)
            {
                ActiveDockingSession.Step60Fps(new DockingControlInput { ClosurePulse = -1 });
                SyncBowDockingCameraPose();
            }
            return true;
        }

        public bool TriggerDockingDampenerToggle()
        {
            if (ActiveDockingSession == null || !MayOrder(DockingOrder)) return false;
            _pendingDampenerToggle = true;
            if (!Application.isPlaying)
            {
                ActiveDockingSession.Step60Fps(new DockingControlInput { ToggleDampeners = true });
                SyncBowDockingCameraPose();
            }
            return true;
        }

        public bool TriggerDockingAssistToggle()
        {
            if (ActiveDockingSession == null || !MayOrder(DockingOrder)) return false;
            GuidanceAssistEnabled = !GuidanceAssistEnabled;
            return true;
        }

        public bool TriggerDockingAbort()
        {
            if (ActiveDockingSession == null || _tapeSubmittedAwaitingServer || !MayOrder(DockingOrder)) return false;
            _pendingAbort = true;
            return true;
        }

        public bool ProcessDockingHotkeys(bool keyXDown, bool keyBackspaceDown)
        {
            if (KeyboardSuspended || ActiveDockingSession == null || _tapeSubmittedAwaitingServer)
                return false;
            bool handled = false;
            if ((keyXDown || keyBackspaceDown) && !MayOrder(DockingOrder))
                return true;
            if (keyXDown)
            {
                _pendingDampenerToggle = true;
                handled = true;
            }
            if (keyBackspaceDown)
            {
                _pendingAbort = true;
                handled = true;
            }
            return handled;
        }

        public DockingControlInput SamplePilotDockingInput()
        {
            return KeyboardSuspended ? default : SanitizePilotDockingInput(DockingInputOf(Input.GetKey));
        }

        /// <summary>What the held keys ask of the thrusters, as on the other two clients (`bridge_keys.json`).</summary>
        public static DockingControlInput DockingInputOf(Func<KeyCode, bool> held)
        {
            var inp = new DockingControlInput();
            if (held(KeyCode.D)) inp.TransX = 1;
            else if (held(KeyCode.A)) inp.TransX = -1;

            if (held(KeyCode.W)) inp.TransY = 1;
            else if (held(KeyCode.S)) inp.TransY = -1;

            if (held(KeyCode.R)) inp.ClosurePulse = 1;
            else if (held(KeyCode.F)) inp.ClosurePulse = -1;

            if (held(KeyCode.UpArrow)) inp.PitchTrim = 1;
            else if (held(KeyCode.DownArrow)) inp.PitchTrim = -1;

            if (held(KeyCode.RightArrow)) inp.YawTrim = 1;
            else if (held(KeyCode.LeftArrow)) inp.YawTrim = -1;

            if (held(KeyCode.E)) inp.RollTrim = 1;
            else if (held(KeyCode.Q)) inp.RollTrim = -1;

            return inp;
        }

        public DockingControlInput ResolveEffectiveDockingInput(DockingControlInput manualInput)
        {
            if (!OrderGate(DockingOrder).Interactable)
            {
                GuidanceAssistEnabled = false;
                return default;
            }
            if (GuidanceAssistEnabled && ActiveDockingSession != null)
            {
                return SanitizePilotDockingInput(ActiveDockingSession.ComputeGuidanceAssistInput());
            }
            return SanitizePilotDockingInput(manualInput);
        }

        public DockingControlInput SanitizePilotDockingInput(DockingControlInput inp)
        {
            if (!OrderGate(DockingOrder).Interactable)
                return default;
            if (inp.ClosurePulse > 0 &&
                ActiveDockingSession != null &&
                ActiveDockingSession.VzMmps > DockingClientSession.GateClosureMaxMmps)
            {
                inp.ClosurePulse = 0;
            }
            return inp;
        }

        private void SyncBowDockingCameraPose()
        {
            if (ActiveDockingSession == null || BowDockingCameraAnchor == null)
                return;

            float xM = ActiveDockingSession.DxMm * 0.001f;
            float yM = ActiveDockingSession.DyMm * 0.001f;
            float zM = -Mathf.Max(0.18f, ActiveDockingSession.DzMm * 0.001f);

            float pitchDeg = ActiveDockingSession.PitchMdeg * 0.001f;
            float yawDeg = ActiveDockingSession.YawMdeg * 0.001f;
            float rollDeg = ActiveDockingSession.RollMdeg * 0.001f;

            BowDockingCameraAnchor.localPosition = new Vector3(xM, yM, zM);
            BowDockingCameraAnchor.localRotation = Quaternion.Euler(-pitchDeg, yawDeg, -rollDeg);

            var gates = ActiveDockingSession.EvaluateGates();
            bool closureDanger = ActiveDockingSession.VzMmps > DockingClientSession.GateClosureMaxMmps;
            LastDockingGreenGateCount = gates.GreenCount;
            LastDockingCorridorDangerAlert = closureDanger;

            Material greenMat = UrpMaterialFactory.GetHologramUnlit("DockGate_Green", new Color(0.20f, 1.0f, 0.55f, 0.52f));
            Material cyanMat = UrpMaterialFactory.GetHologramUnlit("DockGate_Cyan", new Color(0.35f, 0.88f, 1.0f, 0.36f));
            Material amberMat = UrpMaterialFactory.GetHologramUnlit("DockGate_Amber", new Color(1.0f, 0.58f, 0.16f, 0.28f));
            Material dangerMat = UrpMaterialFactory.GetHologramUnlit("DockGate_Danger", new Color(1.0f, 0.24f, 0.20f, 0.58f));
            Material passedMat = UrpMaterialFactory.GetHologramUnlit("DockGate_Passed", new Color(0.22f, 0.65f, 0.52f, 0.10f));

            Material activeGateMat = closureDanger
                ? dangerMat
                : (gates.AllGreen
                    ? greenMat
                    : (gates.LateralOk && gates.AttitudeOk && gates.RollOk ? cyanMat : amberMat));

            for (int g = 0; g < _dockingGateFrames.Count; g++)
            {
                float gateZ = -(g + 1) * 0.48f;
                bool passedBehindBow = zM > gateZ + 0.08f;
                Material chosen = passedBehindBow ? passedMat : activeGateMat;
                int baseIdx = g * 4;
                for (int r = 0; r < 4 && baseIdx + r < _gateRingRenderers.Count; r++)
                {
                    var mr = _gateRingRenderers[baseIdx + r];
                    if (mr != null && mr.sharedMaterial != chosen)
                        mr.sharedMaterial = chosen;
                }
            }

            Material railMat = closureDanger ? dangerMat : (gates.AllGreen ? greenMat : cyanMat);
            for (int i = 0; i < _dockingCorridorRails.Count; i++)
            {
                if (_dockingCorridorRails[i] != null && _dockingCorridorRails[i].sharedMaterial != railMat)
                    _dockingCorridorRails[i].sharedMaterial = railMat;
            }

            if (_dockingGhostSight != null)
            {
                _dockingGhostSight.localPosition = new Vector3(Mathf.Clamp(xM, -0.75f, 0.75f), Mathf.Clamp(yM, -0.75f, 0.75f), -0.14f);
                _dockingGhostSight.localRotation = Quaternion.Euler(0f, 0f, -rollDeg);
                if (_dockingGhostRenderer != null)
                {
                    _dockingGhostRenderer.sharedMaterial = closureDanger
                        ? dangerMat
                        : (gates.LateralOk && gates.RollOk ? greenMat : amberMat);
                }
            }
        }

        private static GameObject CreateDockBox(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            var c = go.GetComponent<Collider>();
            if (c != null)
            {
                if (Application.isPlaying) Destroy(c);
                else DestroyImmediate(c);
            }
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }
    }
}
